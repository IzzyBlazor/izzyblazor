using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

/// <summary>
/// The app's routed pages and who may open each (izzy routes): the page's own [Authorize] or [AllowAnonymous],
/// else the nearest _Imports.razor's, else Program.cs's fallback policy, else everyone.
/// </summary>
static class AppRoutes
{
    /// <summary>Who may open a page, and the file that says so when it isn't the page.</summary>
    public sealed record Access(string Kind, string? Policy, IReadOnlyList<string>? Roles, string? From);

    /// <summary>A routed page: its file, the line of its first @page, its routes, its title and its access.</summary>
    public sealed record Page(string Path, int Line, IReadOnlyList<string> Routes, string? Title, Access Access);

    static readonly Regex PageLine = new(@"^[ \t]*@page\s+""(?<r>[^""]*)""", RegexOptions.Multiline);
    static readonly Regex Attribute = new(@"^[ \t]*@attribute\s+\[\s*(?:global::)?(?:Microsoft\.AspNetCore\.Authorization\.)?(?<a>Authorize|AllowAnonymous)(?:Attribute)?\b(?<args>[^\]\r\n]*)\]", RegexOptions.Multiline);
    static readonly Regex CodeBlock = new(@"^[ \t]*@(code|functions)\b", RegexOptions.Multiline);
    static readonly Regex Title =new(@"<(?<t>AppTitle|PageTitle)>(?<x>[^<@\r\n]*)</\k<t>>");

    /// <summary>Every routed .razor file of the app, by path.</summary>
    public static List<Page> Read(ProjectInfo project)
    {
        var fallback = AppPolicies.HasFallback(project);
        var pages = new List<Page>();
        foreach (var path in ReleaseChanges.Files(project.Directory!).Where(p => p.EndsWith(".razor", StringComparison.OrdinalIgnoreCase)))
        {
            if (project.ReadFile(path) is not { } text) continue;
            // Not a @page in the @code block's strings (a page that shows its own source).
            var head = CodeBlock.Match(text) is { Success: true } code ? text[..code.Index] : text;
            var routes = PageLine.Matches(head);
            if (routes.Count == 0) continue;
            var line = text[..routes[0].Index].Count(c => c == '\n') + 1;
            var title = Title.Match(text) is { Success: true } t && t.Groups["x"].Value.Trim() is { Length: > 0 } words ? words : null;
            pages.Add(new Page(path, line, [.. routes.Select(r => r.Groups["r"].Value)], title, AccessOf(project, path, head, fallback)));
        }
        return pages;
    }

    /// <summary>Who may open the page at <paramref name="path"/>, whose text is <paramref name="text"/>.</summary>
    public static Access AccessOf(ProjectInfo project, string path, string text, bool fallback)
    {
        if (Own(text, null) is { } own) return own;
        foreach (var imports in ImportsFiles(path))
            if (project.ReadFile(imports) is { } importsText && Own(importsText, imports) is { } inherited) return inherited;
        return fallback ? new Access("authenticated", null, null, project.Host + "Program.cs") : new Access("everyone", null, null, null);
    }

    /// <summary>The _Imports.razor above <paramref name="path"/> whose @attribute [Authorize…] makes its pages ask for login, or null.</summary>
    public static string? AuthorizingImports(ProjectInfo project, string path) =>
        ImportsFiles(path).Select(f => project.ReadFile(f) is { } text ? Own(text, f) : null).FirstOrDefault(a => a is not null) is { Kind: not "everyone" } access
            ? access.From : null;

    // The access a file's own attribute lines give, or null with none. [AllowAnonymous] wins, as ASP.NET Core has it.
    static Access? Own(string text, string? from)
    {
        var attributes = Attribute.Matches(text);
        if (attributes.Count == 0) return null;
        if (attributes.Any(a => a.Groups["a"].Value == "AllowAnonymous")) return new Access("everyone", null, null, from);
        var args = string.Concat(attributes.Select(a => a.Groups["args"].Value));
        if (Regex.Match(args, @"Policy\s*=\s*(?:""(?<p>[^""]+)""|(?:[\w.]+\.)?Policies\.(?<p>\w+)|nameof\((?:[\w.]+\.)?(?<p>\w+)\))") is { Success: true } policy)
            return new Access("policy", policy.Groups["p"].Value, null, from);
        if (Regex.Match(args, @"Roles\s*=\s*""(?<r>[^""]*)""") is { Success: true } roles)
            return new Access("roles", null, [.. roles.Groups["r"].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)], from);
        // A policy by its constant's name as a bare argument: [Authorize(Policies.Admins)].
        if (Regex.Match(args, @"\(\s*(?:[\w.]+\.)?Policies\.(?<p>\w+)\s*\)") is { Success: true } bare)
            return new Access("policy", bare.Groups["p"].Value, null, from);
        return new Access("authenticated", null, null, from);
    }

    // The _Imports.razor files that apply to a file, its own folder's first.
    static IEnumerable<string> ImportsFiles(string file)
    {
        for (var dir = Path.GetDirectoryName(file)?.Replace('\\', '/'); dir is not null; dir = dir.Length == 0 ? null : Path.GetDirectoryName(dir)?.Replace('\\', '/'))
            yield return (dir.Length > 0 ? dir + "/" : "") + "_Imports.razor";
    }

    public static JsonObject Json(Page page) => new()
    {
        ["path"] = page.Path, ["line"] = page.Line,
        ["routes"] = new JsonArray([.. page.Routes.Select(r => (JsonNode)r)]),
        ["title"] = page.Title,
        ["access"] = new JsonObject
        {
            ["kind"] = page.Access.Kind, ["policy"] = page.Access.Policy,
            ["roles"] = page.Access.Roles is { } roles ? new JsonArray([.. roles.Select(r => (JsonNode)r)]) : null,
            ["from"] = page.Access.From,
        },
    };
}

// izzy routes: the app's pages, each with its routes and who may open it.
sealed partial class Cli
{
    int Routes(Args args)
    {
        Words(args, 1, "izzy routes [--project <path>] [--json]");
        var json = args.Switch("json");
        _projectFolder = args.Take("project");
        NoSettings(args);
        var project = AppProject();
        var pages = AppRoutes.Read(project);
        if (json)
        {
            Print(new JsonObject
            {
                ["version"] = Generator.IzzyBlazorVersion,
                ["project"] = new JsonObject { ["name"] = project.Name, ["folder"] = project.Directory, ["server"] = project.Host },
                ["pages"] = new JsonArray([.. pages.Select(p => (JsonNode)AppRoutes.Json(p))]),
            });
            return 0;
        }
        if (pages.Count == 0)
        {
            output.WriteLine($"{project.Name} has no pages with a route.");
            return 0;
        }
        var width = pages.Max(p => string.Join(", ", p.Routes).Length) + 2;
        foreach (var page in pages)
        {
            var who = page.Access switch
            {
                { Kind: "everyone" } => "everyone",
                { Kind: "authenticated" } => "anyone logged in",
                { Kind: "policy" } a => $"policy {a.Policy}",
                var a => $"roles {string.Join(", ", a.Roles ?? [])}",
            };
            output.WriteLine($"{string.Join(", ", page.Routes).PadRight(width)}{who}{(page.Access.From is { } from ? $" (from {from})" : "")}  {page.Path}:{page.Line}");
        }
        output.WriteLine("izzy set <file> --access Everyone|Authenticated|<Policy> changes who may open a page.");
        return 0;
    }
}
