using System.Text.RegularExpressions;
using IzzyBlazor.Generation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IzzyBlazor.Cli;

/// <summary>A database command that can't go on, with a kind a front end can act on; nothing was written.</summary>
sealed class DatabaseRefusedException(string kind, string message) : Exception(message)
{
    /// <summary>own-migrations (the app's migrations are another provider's) or new-migration (EF Core couldn't make one).</summary>
    public string Kind => kind;

    /// <summary>The migrations in the way, by id.</summary>
    public IReadOnlyList<string> Migrations { get; init; } = [];
}

// izzy database set --new-migrations: the app's migrations replaced with one first migration for its new provider,
// which EF Core makes from the models. It's made in a copy of the app with the other changes in it, so a preview shows
// the real migration, and an app that doesn't build is left as it was.
static partial class Database
{
    /// <summary>A line of an old migration's that the models can't make again: SQL of its own, data, a helper's call.</summary>
    public sealed record CustomStep(string Path, int Line, string Call, string Text);

    /// <summary>What --new-migrations did: the migrations it takes out, the one it makes and what that one hasn't got.</summary>
    public sealed record Replacement(IReadOnlyList<string> Old, string New, IReadOnlyList<CustomStep> Custom);

    const string FirstMigration = "InitialCreate";

    /// <summary>The files of the registered context's migrations and their snapshot.</summary>
    static List<string> MigrationFiles(State state)
    {
        var context = state.Registration!.Context;
        var files = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var migration in state.Own)
        {
            files.Add(migration.Path);
            // The operations are in the file beside the designer's.
            if (migration.Path.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase)
                && migration.Path[..^".Designer.cs".Length] + ".cs" is var main && state.Project.ReadFile(main) is not null) files.Add(main);
        }
        foreach (var (path, text) in ServerSources(state.Project))
            if (IsSnapshot(text, context)) files.Add(path);
        return [.. files];
    }

    static bool IsSnapshot(string code, string context) =>
        Regex.IsMatch(code, @":\s*ModelSnapshot\b") && Regex.IsMatch(code, $@"typeof\((?:[\w.]+\.)?{Regex.Escape(context)}\)");

    /// <summary>
    /// <paramref name="changes"/> with the migrations replaced by one for <paramref name="provider"/>. The id is today's
    /// date with no time, so a preview and the run after it write the same files.
    /// </summary>
    static (Changeset Changes, Replacement Made) WithNewMigration(State state, Changeset changes, string provider, string connection)
    {
        var project = state.Project;
        var old = MigrationFiles(state);
        var own = state.Own;
        var last = own.Count > 0 ? own[^1] : null;
        var folder = last is null ? project.Host + "Data/Migrations/" : last.Path[..(last.Path.LastIndexOf('/') + 1)];
        var ns = last?.Namespace ?? project.RootNamespace + ".Data.Migrations";

        var copy = Path.Combine(state.ContentRoot, "obj", "izzy-migration-" + Environment.ProcessId);
        var made = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            CopyApp(Path.GetFullPath(project.Directory!), copy);
            ChangesetWriter.Apply(changes, copy);
            foreach (var file in old) File.Delete(Path.Combine(copy, file));
            // With the folder's own path, since ef.dll's paths are the project's.
            var staged = state with { Project = ProjectInfo.FromProject(Path.Combine(copy, state.Csproj)) };
            var (built, errors) = Build(staged.Project);
            if (built is null)
                throw Failed($"the app doesn't build on {Title(provider)}: {string.Join(" ", errors.Take(3))}");
            var ef = EfDll(built, out var design);
            if (!design) throw Failed($"{project.Name} doesn't reference Microsoft.EntityFrameworkCore.Design. Add it with dotnet add package Microsoft.EntityFrameworkCore.Design.");
            if (ef is null) throw Failed("izzy couldn't find EF Core's ef.dll.");
            var (exit, lines) = RunEf(staged, built, ef,
                ["migrations", "add", FirstMigration, "--output-dir", folder[project.Host.Length..].TrimEnd('/') is { Length: > 0 } output ? output : ".", "--namespace", ns],
                "so no migration was made.",
                // In place of a user secret or a variable of this machine's that has the old provider's string.
                new() { ["ConnectionStrings__" + state.ConnectionName] = connection });
            if (exit != 0)
                throw Failed(lines.LastOrDefault(l => l.StartsWith("error:", StringComparison.Ordinal) && !l["error:".Length..].TrimStart().StartsWith("at ", StringComparison.Ordinal))?["error:".Length..].Trim()
                    ?? string.Join(" ", lines.Where(l => l.Trim().Length > 0).Take(3)));

            var madeIn = Path.Combine(copy, folder);
            var main = Directory.GetFiles(madeIn, "*_" + FirstMigration + ".cs").Single();
            var givenId = Path.GetFileNameWithoutExtension(main);
            var id = DateTime.UtcNow.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture) + "000000_" + FirstMigration;
            var windows = old.Count > 0 && project.ReadFile(old[0])!.Contains("\r\n", StringComparison.Ordinal);
            string Mine(string file) => File.ReadAllText(file).Replace(givenId, id, StringComparison.Ordinal).ReplaceLineEndings(windows ? "\r\n" : "\n");
            foreach (var file in Directory.GetFiles(madeIn, givenId + "*.cs")) made[folder + Path.GetFileName(file).Replace(givenId, id, StringComparison.Ordinal)] = Mine(file);
            // EF Core puts the snapshot in the namespace's folder, which needn't be the migrations': it goes where the old one was.
            var snapshot = Directory.EnumerateFiles(Path.Combine(copy, project.Host), "*ModelSnapshot.cs", SearchOption.AllDirectories)
                .FirstOrDefault(f => IsSnapshot(File.ReadAllText(f), state.Registration!.Context)) ?? throw Failed("EF Core made no snapshot of the models.");
            made[old.FirstOrDefault(f => IsSnapshot(project.ReadFile(f)!, state.Registration!.Context)) ?? folder + Path.GetFileName(snapshot)] = Mine(snapshot);
            var custom = Custom(project, old, made[folder + id + ".cs"]);
            var creates = changes.Creates.ToList();
            var inserts = changes.Inserts.ToList();
            foreach (var (path, text) in made.OrderBy(m => m.Key, StringComparer.Ordinal))
            {
                if (project.ReadFile(path) is not { } there) creates.Add(new FileCreate(path, text, null));
                else if (there != text) inserts.Add(AppSettings.Replace(path, there, text));
            }
            return (new Changeset
            {
                Creates = creates, Inserts = inserts, Deletes = [.. old.Where(f => !made.ContainsKey(f))],
                Packages = changes.Packages, Conflicts = changes.Conflicts, Warnings = changes.Warnings, Settings = changes.Settings,
            }, new Replacement([.. own.Select(m => m.Id)], id, custom));
        }
        finally
        {
            // A file still open (a virus scanner's) isn't worth failing for: it's in obj.
            try { if (Directory.Exists(copy)) Directory.Delete(copy, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        DatabaseRefusedException Failed(string why) => new("new-migration", $"izzy couldn't make a migration for {Title(provider)}, so nothing was changed: {why}");
    }

    // The app's files, without what a build makes and databases. Paths in its project files that lead out of the app
    // (a shared project beside it) are made whole, since the copy isn't where the app is.
    static void CopyApp(string from, string to)
    {
        string[] skipped = ["bin", "obj", "node_modules", "artifacts", "TestResults"];
        Copy(from, to);

        void Copy(string source, string target)
        {
            Directory.CreateDirectory(target);
            foreach (var file in Directory.EnumerateFiles(source))
            {
                var name = Path.GetFileName(file);
                if (Regex.IsMatch(name, @"\.(db|sqlite|sqlite3|mdf|ldf)(-shm|-wal)?$", RegexOptions.IgnoreCase)) continue;
                if (Regex.IsMatch(name, @"\.(csproj|props|targets)$", RegexOptions.IgnoreCase))
                    File.WriteAllText(Path.Combine(target, name), WholePaths(File.ReadAllText(file), source));
                else File.Copy(file, Path.Combine(target, name));
            }
            foreach (var folder in Directory.EnumerateDirectories(source))
                if (Path.GetFileName(folder) is var name && !name.StartsWith('.') && !skipped.Contains(name, StringComparer.OrdinalIgnoreCase)) Copy(folder, Path.Combine(target, name));
        }

        string WholePaths(string project, string folder) =>
            Regex.Replace(project, @"(?<before>\b(?:Include|Project|Update)=""|<HintPath>\s*)(?<path>\.\.[\\/][^""<;*$]*)", m =>
            {
                var full = Path.GetFullPath(Path.Combine(folder, m.Groups["path"].Value.Trim().Replace('\\', '/')));
                return ProjectInfo.Inside(from, full) ? m.Value : m.Groups["before"].Value + full;
            });
    }

    // What EF Core writes from the models; anything else in an Up is the person's own.
    static readonly HashSet<string> WrittenByEf =
    [
        "CreateTable", "DropTable", "RenameTable", "AlterTable", "AddColumn", "AlterColumn", "DropColumn", "RenameColumn", "CreateIndex", "DropIndex", "RenameIndex",
        "AddPrimaryKey", "DropPrimaryKey", "AddForeignKey", "DropForeignKey", "AddUniqueConstraint", "DropUniqueConstraint", "AddCheckConstraint", "DropCheckConstraint",
        "CreateSequence", "AlterSequence", "RenameSequence", "DropSequence", "RestartSequence", "AlterDatabase", "EnsureSchema", "DropSchema",
    ];

    // The old migrations' steps the new one hasn't got. Data the models have (HasData) is in the new one too.
    static List<CustomStep> Custom(ProjectInfo project, IEnumerable<string> files, string made)
    {
        var seeded = Calls(made).Where(c => c.Name == "InsertData").Select(c => Table(c.Call)).ToHashSet(StringComparer.Ordinal);
        var found = new List<CustomStep>();
        foreach (var file in files)
        {
            if (project.ReadFile(file) is not { } text) continue;
            foreach (var (name, call) in Calls(text))
                if (!WrittenByEf.Contains(name) && !(name is "InsertData" or "UpdateData" or "DeleteData" && seeded.Contains(Table(call))))
                    found.Add(new CustomStep(file, call.GetLocation().GetLineSpan().StartLinePosition.Line + 1, name, call.ToString()));
        }
        return found;

        // Each call in Up on its MigrationBuilder, or given it (a helper's).
        static IEnumerable<(string Name, InvocationExpressionSyntax Call)> Calls(string code)
        {
            foreach (var up in CSharpSyntaxTree.ParseText(code).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                if (up.Identifier.Text != "Up" || up.ParameterList.Parameters is not [{ Type: { } type, Identifier.Text: var builder }] || !type.ToString().EndsWith("MigrationBuilder", StringComparison.Ordinal)) continue;
                foreach (var call in up.DescendantNodes().OfType<InvocationExpressionSyntax>())
                {
                    if (call.Expression is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: var on } } member && on == builder)
                        yield return (member.Name.Identifier.Text, call);
                    else if (call.ArgumentList.Arguments.Any(a => a.Expression is IdentifierNameSyntax { Identifier.Text: var given } && given == builder))
                        yield return (call.Expression.ToString(), call);
                }
            }
        }

        static string Table(InvocationExpressionSyntax call) =>
            (call.ArgumentList.Arguments.FirstOrDefault(a => a.NameColon?.Name.Identifier.Text == "table") ?? call.ArgumentList.Arguments.FirstOrDefault())?.Expression.ToString() ?? "";
    }
}
