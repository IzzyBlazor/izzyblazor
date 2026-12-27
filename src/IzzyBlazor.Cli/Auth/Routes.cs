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

    /// <summary>A page's @page lines: the address in the group r. Not one in the @code block's strings (<see cref="Head"/>).</summary>
    internal static readonly Regex PageLine = new(@"^[ \t]*@page\s+""(?<r>[^""]*)""", RegexOptions.Multiline);
    static readonly Regex Attribute = new(@"^[ \t]*@attribute\s+\[\s*(?:global::)?(?:Microsoft\.AspNetCore\.Authorization\.)?(?<a>Authorize|AllowAnonymous)(?:Attribute)?\b(?<args>[^\]\r\n]*)\]", RegexOptions.Multiline);
    static readonly Regex CodeBlock = new(@"^[ \t]*@(code|functions)\b", RegexOptions.Multiline);
    static readonly Regex Title =new(@"<(?<t>AppTitle|PageTitle)>(?<x>[^<@\r\n]*)</\k<t>>");

    /// <summary>The page above its @code block, where its @page lines are.</summary>
    internal static string Head(string text) => CodeBlock.Match(text) is { Success: true } code ? text[..code.Index] : text;

    /// <summary>Every routed .razor file of the app, by path.</summary>
    public static List<Page> Read(ProjectInfo project)
    {
        var fallback = AppPolicies.HasFallback(project);
        var pages = new List<Page>();
        foreach (var path in ReleaseChanges.Files(project.Directory!).Where(p => p.EndsWith(".razor", StringComparison.OrdinalIgnoreCase)))
        {
            if (project.ReadFile(path) is not { } text) continue;
            // Not a @page in the @code block's strings (a page that shows its own source).
            var head = Head(text);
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
        const string usage = "izzy routes [<address>] [--project <path>] [--json]";
        var address = args.Words.Count > 1 ? args.Words[1] : null;
        Words(args, address is null ? 1 : 2, usage);
        var json = args.Switch("json");
        _projectFolder = args.Take("project");
        NoSettings(args);
        var project = AppProject();
        var pages = AppRoutes.Read(project);
        if (address is not null) return RoutePage(project, pages, address, json);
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
        var links = PageLinks.Read(project, PageLinks.Addresses(pages)).Where(l => l.Path != l.To.Path).ToLookup(l => l.To.Path);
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
            output.WriteLine($"{string.Join(", ", page.Routes).PadRight(width)}{who}{(page.Access.From is { } from ? $" (from {from})" : "")}  {page.Path}:{page.Line}  {Links(links[page.Path].Count())}");
        }
        output.WriteLine("izzy routes <address> lists the links to a page; izzy set <file> --route <address> moves it, with its links.");
        output.WriteLine("izzy set <file> --access Everyone|Authenticated|<Policy> changes who may open a page.");
        return 0;
    }

    static string Links(int count) => count switch { 0 => "no links", 1 => "1 link", _ => $"{count} links" };

    static (int Line, int Column) LineOf(string text, int offset)
    {
        var line = text.AsSpan(0, offset).Count('\n') + 1;
        return (line, offset - (offset == 0 ? 0 : text.LastIndexOf('\n', offset - 1) + 1) + 1);
    }

    // izzy routes deals: that page, with every place that links to it.
    int RoutePage(ProjectInfo project, List<AppRoutes.Page> pages, string address, bool json)
    {
        var key = Pages.RouteKey(address);
        var page = pages.FirstOrDefault(p => p.Routes.Any(r => Pages.RouteKey(r) == key))
            ?? throw new UsageException($"{project.Name} has no page at /{address.Trim().Trim('/')}. izzy routes lists its pages.");
        // Every address the page has: it's the page they would lose.
        var links = PageLinks.Read(project, PageLinks.Addresses(pages)).Where(l => l.To.Path == page.Path)
            .Select(l => (Link: l, Place: LineOf(project.ReadFile(l.Path)!, l.Offset))).ToList();
        if (json)
        {
            var shown = AppRoutes.Json(page);
            shown["links"] = new JsonArray([.. links.Select(l => (JsonNode)new JsonObject
            {
                ["path"] = l.Link.Path, ["line"] = l.Place.Line, ["column"] = l.Place.Column, ["text"] = l.Link.Text,
                ["route"] = "/" + l.Link.To.Route, ["sure"] = l.Link.Reason is null, ["reason"] = l.Link.Reason,
            })]);
            Print(new JsonObject
            {
                ["version"] = Generator.IzzyBlazorVersion,
                ["project"] = new JsonObject { ["name"] = project.Name, ["folder"] = project.Directory, ["server"] = project.Host },
                ["pages"] = new JsonArray(shown),
            });
            return 0;
        }
        output.WriteLine($"{string.Join(", ", page.Routes)}  {page.Path}:{page.Line}  {Links(links.Count)}");
        foreach (var (link, place) in links)
            output.WriteLine($"  {link.Path}:{place.Line}:{place.Column}  {link.Text}{(link.Reason is { } why ? $"  (may be: {why})" : "")}");
        return 0;
    }

    // izzy set Components/Pages/Deals/Index.razor --route sales/deals: the page's @page line, and the links to it.
    int SetRoute(Args args)
    {
        const string usage = "izzy set <file> --route <address> [--from <address>] [--with-pages-under] [--project <path>] [--dry-run] [--diff] [--json]";
        Words(args, 2, usage);
        _projectFolder = args.Take("project");
        var given = args.Take("route") ?? throw new UsageException($"Give the page's new address. Usage: {usage}");
        var fromGiven = args.Take("from");
        var withUnder = args.Switch("with-pages-under");
        var flags = Flags(args);
        NoSettings(args);
        var project = AppProject();
        var path = PagePath(project, args.Words[1]);
        var pages = AppRoutes.Read(project);
        var page = pages.FirstOrDefault(p => p.Path == path) ?? throw new UsageException($"{path} has no @page line: --route is for a page, which has an address.");
        var to = given.Trim().Trim('/');
        Pages.CheckRoute(to, given);

        var own = page.Routes.Select(r => r.Trim().Trim('/')).ToList();
        var from = fromGiven is null
            ? own is [var only] ? only : throw new UsageException($"{path} has {own.Count} addresses ({string.Join(", ", own.Select(r => "/" + r))}). Say which one changes: --from {own[0]}.")
            : own.FirstOrDefault(r => Pages.RouteKey(r) == Pages.RouteKey(fromGiven)) ?? throw new UsageException($"{path} isn't at /{fromGiven.Trim().Trim('/')}: its address is {string.Join(", ", own.Select(r => "/" + r))}.");
        // The page reads each parameter into a property of its type, so the new address keeps them as they are.
        static List<string> Parameters(string route) => [.. route.Split('/').Where(p => p.StartsWith('{')).Order(StringComparer.OrdinalIgnoreCase)];
        if (!Parameters(from).SequenceEqual(Parameters(to), StringComparer.OrdinalIgnoreCase))
            throw new UsageException(Parameters(from) is { Count: > 0 } has
                ? $"The page reads {string.Join(" and ", has)} from its address, so the new one needs {(has.Count == 1 ? "it" : "them")} as written, and no other: --route \"{string.Join('/', to.Split('/').Where(p => p.Length > 0 && !p.StartsWith('{')).Concat(has))}\"."
                : $"The page has no parameter in its address, so it can't take one: /{to}.");

        // The pages whose addresses start with this one's, and where each would go.
        var under = pages.SelectMany(p => p.Routes.Select(r => r.Trim().Trim('/')).Where(r => p.Path != path || r != from)
            .Select(r => (p.Path, From: r, To: PageLinks.Under(r, from, to)))).Where(u => u.To is not null).ToList();
        var moves = new List<(string Path, string From, string To)> { (path, from, to) };
        if (withUnder) moves.AddRange(under.Select(u => (u.Path, u.From, u.To!)));
        moves.RemoveAll(m => m.From == m.To);
        foreach (var move in moves)
            if (pages.FirstOrDefault(p => p.Routes.Any(r => Pages.RouteKey(r) == Pages.RouteKey(move.To) && !moves.Any(m => m.Path == p.Path && m.From == r.Trim().Trim('/')))) is { } taken)
                throw new UsageException($"/{move.To} is already the route of {taken.Path}. Choose another --route.");
        if (moves.GroupBy(m => Pages.RouteKey(m.To)).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new UsageException($"{string.Join(" and ", twice.Select(m => m.Path))} would both be at /{twice.First().To}. Choose another --route.");

        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        string Text(string file) => texts.TryGetValue(file, out var text) ? text : texts[file] = project.ReadFile(file)!;
        var inserts = new List<TextInsert>();
        void Change(string file, int start, int end, string text)
        {
            if (Text(file)[start..end] != text) inserts.Add(new TextInsert(file, start, text, Inserts.Hash(Text(file))) { Length = end - start });
        }
        foreach (var move in moves)
            foreach (Match line in AppRoutes.PageLine.Matches(AppRoutes.Head(Text(move.Path))))
                if (line.Groups["r"] is var r && r.Value.Trim().Trim('/') == move.From) Change(move.Path, r.Index, r.Index + r.Length, "/" + move.To);

        var unsure = new List<(PageLinks.Link Link, string Reason)>();
        var changed = 0;
        foreach (var link in moves.Count == 0 ? [] : PageLinks.Read(project, PageLinks.Addresses(pages)))
        {
            if (moves.FirstOrDefault(m => m.Path == link.To.Path && m.From == link.To.Route) is not { Path: not null } move) continue;
            if (link.Reason is { } reason) unsure.Add((link, reason));
            else if (PageLinks.Moved(link, move.From, move.To) is not { } address) unsure.Add((link, "leaves out a part the new address needs"));
            else
            {
                Change(link.Path, link.Span.Start, link.Span.End, address);
                changed++;
            }
        }

        // What izzy made the pages with, so a run again makes them at the new address: when every page under it moves too.
        const string record = ".izzy/items.json";
        var notes = new List<string>();
        if (moves.Count > 0 && project.ReadFile(record) is { } items)
        {
            var routes = Regex.Matches(items, $@"(?<=""Route"":\s*""/?){Regex.Escape(from)}(?=/?"")", RegexOptions.IgnoreCase);
            if (from.Length > 0 && routes.Count > 0)
            {
                if (under.Count == 0 || withUnder) foreach (Match m in routes) Change(record, m.Index, m.Index + m.Length, to);
                else notes.Add($"izzy made this page with others at /{from}, and running that command again makes them all there. --with-pages-under moves them together.");
            }
        }

        var changes = new Changeset { Creates = [], Inserts = inserts, Packages = [], Conflicts = [], Warnings = notes };
        JsonObject Place(PageLinks.Link link)
        {
            var (line, column) = LineOf(Text(link.Path), link.Offset);
            return new JsonObject { ["path"] = link.Path, ["line"] = line, ["column"] = column, ["text"] = link.Text };
        }
        var extra = new JsonObject
        {
            ["route"] = new JsonObject { ["path"] = path, ["from"] = "/" + from, ["to"] = "/" + to },
            ["links"] = changed,
            ["unsure"] = new JsonArray([.. unsure.Select(u => { var place = Place(u.Link); place["reason"] = u.Reason; return (JsonNode)place; })]),
            ["under"] = new JsonArray([.. under.Select(u => (JsonNode)new JsonObject { ["path"] = u.Path, ["from"] = "/" + u.From, ["to"] = "/" + u.To, ["moved"] = withUnder })]),
        };
        if (inserts.Count == 0 && !flags.Json)
        {
            Expect(changes);
            output.WriteLine($"Nothing to change: {path} is at /{to} already.");
            return 0;
        }
        var exit = Edited(changes, project, flags, stdin: false, extra);
        if (flags.Json) return exit;
        output.WriteLine($"/{from} {(flags.DryRun || flags.Diff ? "would be" : "is now")} /{to}, with {Links(changed)} to {(moves.Count > 1 ? $"it and the {(moves.Count == 2 ? "page" : $"{moves.Count - 1} pages")} under it" : "it")}.");
        if (under.Count > 0 && !withUnder)
            output.WriteLine($"Still at {string.Join(", ", under.Select(u => "/" + u.From))}: --with-pages-under moves {(under.Count == 1 ? "it" : "them")} too.");
        if (unsure.Count > 0)
        {
            output.WriteLine($"Look at {(unsure.Count == 1 ? "this place" : "these places")}, which may lead there and {(unsure.Count == 1 ? "wasn't" : "weren't")} changed:");
            foreach (var (link, reason) in unsure)
            {
                // The file as it is now: a change above may have moved the line's columns, not its lines.
                var place = Place(link);
                output.WriteLine($"  {link.Path}:{place["line"]}  {link.Text}  ({reason})");
            }
        }
        return exit;
    }
}
