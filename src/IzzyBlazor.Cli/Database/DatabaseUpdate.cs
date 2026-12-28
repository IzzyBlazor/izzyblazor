using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Npgsql;

namespace IzzyBlazor.Cli;

// izzy database update: the app's migrations applied without the dotnet-ef tool. izzy builds the server project,
// then runs EF Core's own ef.dll in the app's runtime (dotnet exec with the app's deps.json and runtimeconfig.json),
// as dotnet ef and Visual Studio's Package Manager Console do: the app's own EF Core, provider and DbContext
// set-up apply the migrations, so the result is dotnet ef database update's.
static partial class Database
{
    /// <summary>izzy database update, for this connection: the line izzy's messages give to make the database.</summary>
    public static string UpdateLine(State state) => "izzy database update" + (state.Named ? " --connection " + state.ConnectionName : "");

    /// <summary>
    /// Whether the app makes its database itself when it starts: a call to Database.Migrate, MigrateAsync,
    /// EnsureCreated or EnsureCreatedAsync in the server project's code (the CRM kit's Data/Setup.cs), and where.
    /// </summary>
    public static string? MigratesOnStart(State state)
    {
        foreach (var (path, text) in Crud.SourceFiles(state.Project))
        {
            if (!path.StartsWith(state.Project.Host, StringComparison.Ordinal) || state.Project.Client is { } client && path.StartsWith(client, StringComparison.Ordinal)) continue;
            if (Regex.IsMatch(path, @"(^|/)Migrations/")) continue;
            // Comments left out: a call commented out doesn't run.
            var code = Regex.Replace(text, @"//[^\n]*|/\*.*?\*/", "", RegexOptions.Singleline);
            foreach (Match call in OnStart().Matches(code))
            {
                // The context the call is on, where the code says it (GetRequiredService<AppDbContext>(), a
                // parameter or variable typed as one): another context's migrations don't make this one's tables.
                if (state.Registration?.Context is { } context && ContextOfCall(code, call.Index, call.Groups["on"].Value) is { } other && other != context) continue;
                return path;
            }
        }
        return null;
    }

    // The context a .Database call is made on, when the code shows its type: <c>GetRequiredService&lt;X&gt;()</c>
    // (or GetService) right before it, or a variable or parameter declared as X; null when it can't tell.
    static string? ContextOfCall(string code, int at, string receiver)
    {
        if (Regex.Match(receiver, @"Get(?:Required)?Service<\s*(?:[\w.]+\.)?(?<t>\w+)\s*>") is { Success: true } service) return service.Groups["t"].Value;
        if (Regex.Match(receiver, @"(?<v>\w+)\s*$") is not { Success: true } name) return null;
        var before = code[..at];
        var declared = Regex.Matches(before, $@"\b(?:[\w.]+\.)?(?<t>\w+)\??\s+{Regex.Escape(name.Groups["v"].Value)}\s*[=,;)]");
        return declared.Count > 0 && declared[^1].Groups["t"].Value is var t && t != "var" ? t : null;
    }

    [GeneratedRegex(@"(?<on>(?:\w+(?:<[\w.]+>)?(?:\(\))?\.)*\w+(?:<[\w.]+>)?(?:\(\))?)\s*\.Database\s*\.\s*(Migrate|MigrateAsync|EnsureCreated|EnsureCreatedAsync)\s*\(")]
    private static partial Regex OnStart();

    // A missing database, as Check reports it: with whether the app makes it when it starts.
    static JsonObject Missing(State state, string field, string message)
    {
        var failed = Failed("database-missing", field, message);
        failed["error"]!["migratesOnStart"] = MigratesOnStart(state) is not null;
        return failed;
    }

    /// <summary>What database update applies to, for its messages: the SQLite file as the app names it, or the database's name.</summary>
    public static string? Label(State state) => state.Provider is { } p && state.Connection is { } c && TryParse(p, c) is { } b
        ? b switch
        {
            SqliteConnectionStringBuilder q => q.DataSource,
            SqlConnectionStringBuilder s => s.InitialCatalog is { Length: > 0 } n ? n : null,
            NpgsqlConnectionStringBuilder n => n.Database,
            _ => null,
        }
        : null;

    /// <summary>The server project's build, as database update needs it: where the app's assembly is, and how it's made.</summary>
    public sealed record Built(string TargetPath, string TargetDir, string AssemblyName, string? AssetsFile, string? RootNamespace, string? TargetFramework, bool Nullable);

    /// <summary>
    /// Builds the server project and reads where its assembly went; or, when it doesn't build, its errors (each
    /// once, the file from the app's folder).
    /// </summary>
    public static (Built? Built, List<string> Errors) Build(ProjectInfo project)
    {
        var csproj = Path.Combine(project.Directory!, project.Host, project.Name + ".csproj");
        string[] properties = ["TargetPath", "TargetDir", "AssemblyName", "ProjectAssetsFile", "RootNamespace", "TargetFramework", "Nullable"];
        // -t:Build: with -getProperty alone, MSBuild only evaluates. The properties are JSON, its braces at the
        // start of a line, among the build's warnings.
        using var process = DotnetHost.Start(project.Directory!, ["build", csproj, "-nologo", "-t:Build", .. properties.Select(p => "-getProperty:" + p)], "so no migration was applied.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        var text = (stdout.Result + "\n" + stderr.Result).Replace("\r\n", "\n", StringComparison.Ordinal);
        if (process.ExitCode == 0 && text.LastIndexOf("\"Properties\"", StringComparison.Ordinal) is var at and >= 0
            && text.LastIndexOf("\n{", at, StringComparison.Ordinal) is var open && text.IndexOf("\n}", at, StringComparison.Ordinal) is var close and >= 0)
        {
            try
            {
                if (JsonNode.Parse(text[(open + 1)..(close + 2)])?["Properties"] is JsonObject p && (string?)p["TargetPath"] is { Length: > 0 } target)
                {
                    string? Of(string name) => (string?)p[name] is { Length: > 0 } v ? v : null;
                    return (new Built(target, Of("TargetDir") ?? Path.GetDirectoryName(target)!, Of("AssemblyName") ?? Path.GetFileNameWithoutExtension(target),
                        Of("ProjectAssetsFile"), Of("RootNamespace"), Of("TargetFramework"), Of("Nullable") is "enable" or "annotations"), []);
                }
            }
            catch (System.Text.Json.JsonException) { }
        }
        var root = Path.GetFullPath(project.Directory!).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var errors = text.Split('\n').Select(l => l.Trim())
            .Where(l => l.Contains(": error ", StringComparison.Ordinal))
            .Select(l => Regex.Replace(l.Replace(root, "", StringComparison.OrdinalIgnoreCase), @"\s*\[[^\]]+\.csproj\]$", ""))
            .Distinct().ToList();
        var tail = text.Trim() is var all && all.Length > 600 ? "…" + all[^600..] : all.Trim();
        if (errors.Count == 0) errors.Add(process.ExitCode == 0 ? "dotnet build didn't say where the app's assembly is: " + tail : tail);
        return (null, errors);
    }

    /// <summary>
    /// ef.dll, EF Core's design-time runner: the app's own (its Microsoft.EntityFrameworkCore.Tools package, the
    /// version of its EF Core) when the app references it, else the one beside izzy. Null when the app has no
    /// Microsoft.EntityFrameworkCore.Design, which ef.dll needs in the app (<paramref name="design"/> false).
    /// </summary>
    public static string? EfDll(Built built, out bool design)
    {
        design = true;
        JsonObject? assets = null;
        try { if (built.AssetsFile is { } file && File.Exists(file)) assets = JsonNode.Parse(File.ReadAllText(file)) as JsonObject; }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException) { }
        var own = Path.Combine(AppContext.BaseDirectory, "ef", "ef.dll");
        if (assets?["libraries"] is not JsonObject libraries) return File.Exists(own) ? own : null;
        design = libraries.Any(l => l.Key.StartsWith("Microsoft.EntityFrameworkCore.Design/", StringComparison.OrdinalIgnoreCase));
        if (!design) return null;
        var tools = libraries.FirstOrDefault(l => l.Key.StartsWith("Microsoft.EntityFrameworkCore.Tools/", StringComparison.OrdinalIgnoreCase));
        if (tools.Value?["path"] is JsonValue path && assets["packageFolders"] is JsonObject folders)
            foreach (var folder in folders.Select(f => f.Key))
            {
                var tool = Path.Combine(folder, (string)path!, "tools");
                if (!Directory.Exists(tool)) continue;
                // tools/net8.0/any/ef.dll in EF Core 8 to 10, tools/net/ef.dll in 11; the newest framework's when
                // there are several. Not .NET Framework's (tools/net472).
                if (Directory.GetFiles(tool, "ef.dll", SearchOption.AllDirectories)
                    .Where(f => !Path.GetRelativePath(tool, f).Replace('\\', '/').StartsWith("net4", StringComparison.Ordinal))
                    .OrderByDescending(f => f, StringComparer.Ordinal).FirstOrDefault() is { } found) return found;
            }
        return File.Exists(own) ? own : null;
    }

    /// <summary>
    /// Runs ef.dll's database update in the app's runtime for <paramref name="state"/>'s context; null when it
    /// applied what it had to, else EF Core's error, its stack traces left out.
    /// </summary>
    public static string? RunUpdate(State state, Built built, string efDll)
    {
        var (exit, lines) = RunEf(state, built, efDll, ["database", "update"], "so no migration was applied.");
        if (exit == 0) return null;
        // --prefix-output marks EF Core's own lines: the failed command's log comes first as error: lines, then its
        // stack trace, and the exception's message last ("SQLite Error 1: 'table "AspNetRoles" already exists'.").
        // The message can be several lines: SQL Server's says what's wrong first and ends "See previous errors".
        var last = lines.FindLastIndex(l => l.StartsWith("error:", StringComparison.Ordinal));
        if (last >= 0)
        {
            var first = last;
            while (first > 0 && lines[first - 1].StartsWith("error:", StringComparison.Ordinal) && !lines[first - 1].AsSpan("error:".Length).TrimStart().StartsWith("at ")) first--;
            var message = lines[first..(last + 1)].Select(l => l["error:".Length..].Trim()).Where(l => l.Length > 0).ToList();
            if (message.Count > 1) message.RemoveAll(l => l.EndsWith("See previous errors.", StringComparison.Ordinal));
            if (message.Count > 0) return string.Join(" ", message);
        }
        return string.Join(" ", lines.Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("at ", StringComparison.Ordinal) && !l.StartsWith("info:", StringComparison.Ordinal) && !l.StartsWith("verbose:", StringComparison.Ordinal)).Take(3));
    }

    /// <summary>
    /// Whether the models have changes no migration has, as EF Core says (HasPendingModelChanges): the app is built
    /// and asked, since only its own model can tell. Null, with why, when it can't be asked: the app doesn't build,
    /// has no Microsoft.EntityFrameworkCore.Design, or its context can't be made.
    /// </summary>
    public static (bool? Changes, string? Why) ModelChanges(State state)
    {
        var (built, errors) = Build(state.Project);
        if (built is null) return (null, $"{state.Project.Name} doesn't build: {string.Join(" ", errors.Take(3))}");
        var ef = EfDll(built, out var design);
        if (!design) return (null, $"{state.Project.Name} doesn't reference Microsoft.EntityFrameworkCore.Design.");
        if (ef is null) return (null, "izzy couldn't find EF Core's ef.dll.");
        var (exit, lines) = RunEf(state, built, ef, ["migrations", "has-pending-model-changes"], "so the models weren't compared.");
        if (exit == 0) return (false, null);
        // EF Core's only way to say it: this error, with the same exit code as any other.
        if (lines.Any(l => l.Contains("Changes have been made to the model since the last migration", StringComparison.Ordinal))) return (true, null);
        return (null, lines.LastOrDefault(l => l.StartsWith("error:", StringComparison.Ordinal))?["error:".Length..].Trim() ?? "EF Core couldn't compare them.");
    }

    /// <summary>What the models' changes need: the command that adds a migration, then the one that applies it.</summary>
    public static string ModelChangesLine(State state) =>
        $"{state.Registration!.Context}'s models have changes no migration has, so the database would miss tables or columns the app uses. Add one with {state.Ef("migrations add <Name>")}, then run {UpdateLine(state)}.";

    /// <summary>EF Core's own refusal to update a database while the models have changes no migration has (EF Core 9 and later).</summary>
    public static bool SaysModelChanges(string error) => error.Contains("has pending changes", StringComparison.Ordinal);

    // Runs one of ef.dll's commands in the app's runtime: its exit code and its lines, EF Core's own marked error:, info: ...
    static (int Exit, List<string> Lines) RunEf(State state, Built built, string efDll, string[] command, string unstarted, Dictionary<string, string>? environment = null)
    {
        var project = state.Project;
        var dir = Path.GetFullPath(Path.Combine(project.Directory!, project.Host));
        var csproj = Path.Combine(dir, project.Name + ".csproj");
        var arguments = new List<string> { "exec", "--depsfile", Path.Combine(built.TargetDir, built.AssemblyName + ".deps.json") };
        var runtimeConfig = Path.Combine(built.TargetDir, built.AssemblyName + ".runtimeconfig.json");
        if (File.Exists(runtimeConfig)) arguments.AddRange(["--runtimeconfig", runtimeConfig]);
        try
        {
            if (built.AssetsFile is { } file && File.Exists(file) && JsonNode.Parse(File.ReadAllText(file))?["packageFolders"] is JsonObject folders)
                foreach (var folder in folders) arguments.AddRange(["--additionalprobingpath", folder.Key.TrimEnd('/', '\\')]);
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException) { }
        arguments.AddRange([efDll, .. command,
            "--assembly", built.TargetPath, "--project", csproj, "--startup-assembly", built.TargetPath, "--startup-project", csproj,
            "--project-dir", dir + Path.DirectorySeparatorChar, "--language", "C#", "--working-dir", dir, "--no-color", "--prefix-output"]);
        if (built.TargetFramework is { } framework) arguments.AddRange(["--framework", framework]);
        if (built.RootNamespace is { } ns) arguments.AddRange(["--root-namespace", ns]);
        if (built.Nullable) arguments.Add("--nullable");
        // Always the context izzy means: ef.dll also finds contexts the app's source doesn't have (a package's, a
        // referenced project's), and with two it refuses to pick.
        if (state.Registration?.Context is { } context) arguments.AddRange(["--context", context]);
        using var process = DotnetHost.Start(dir, arguments, unstarted, environment);
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        return (process.ExitCode, [.. (stdout.Result + "\n" + stderr.Result).Split('\n').Select(l => l.TrimEnd('\r'))]);
    }
}
