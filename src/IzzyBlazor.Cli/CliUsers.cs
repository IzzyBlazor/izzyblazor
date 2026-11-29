using System.Text.Json.Nodes;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

// izzy add users, and izzy new … --auth individual --users.
sealed partial class Cli
{
    // izzy add users --admin you@example.com
    int AddUsers(Args args)
    {
        const string usage = "izzy add users [--admin <email>] [--project <path>] [--dry-run] [--diff] [--json] [--overwrite]";
        Words(args, 2, $"Usage: {usage}");
        _projectFolder = args.Take("project");
        var admin = args.Take("admin");
        var flags = Flags(args);
        NoSettings(args);
        var project = AppProject();
        var item = Catalog["users"];
        var change = AppUsers.Add(project, Auth.Read(project, userSecrets), item, admin);
        var changes = change.Changeset;
        Expect(changes);
        var blocked = changes.Conflicts.Count > 0 && !flags.Overwrite;
        var write = !flags.DryRun && !blocked;
        if (flags.Diff && !flags.Json) _data.Write(MaskedDiff(changes, project));
        if (flags.Json)
        {
            var json = ChangesetJson(changes, write, item.Manifest);
            json["page"] = project.Host + AppUsers.Page;
            json["route"] = "/" + AppUsers.Route;
            json["policy"] = AppUsers.Policy;
            json["notes"] = new JsonArray([.. change.Notes.Select(n => (JsonNode)n)]);
            Print(json);
        }
        foreach (var warning in changes.Warnings) error.WriteLine($"warning: {warning}");
        if (blocked)
        {
            error.WriteLine($"These files exist with other content, so nothing was written: {string.Join(", ", changes.Conflicts)}. Compare them with --diff, or replace them with --overwrite.");
            return 2;
        }
        if (changes.Creates.Count == 0 && changes.Inserts.Count == 0)
        {
            if (!flags.Json) output.WriteLine($"Nothing to change: {project.Name} has the Users page (/{AppUsers.Route}).");
            return 0;
        }
        if (!write)
        {
            if (!flags.Json && !flags.Diff) Summary(changes, "Would create", "Would change", "Would add package");
            return 0;
        }
        ChangesetWriter.Apply(changes, project.Directory!, flags.Overwrite);
        Record(project.Directory!, item.Manifest, changes);
        if (flags.Json) return 0;
        Summary(changes, "Created", "Changed", "Added package");
        foreach (var note in change.Notes) output.WriteLine(note);
        return 0;
    }

    // izzy new --users: the Users page added to the new app's files, in memory, as add users adds it. Only with
    // Individual accounts; --admin names the first Admin.
    Changeset NewUsers(Changeset changes, ProjectInfo project, string directory, bool users, string? admin, List<string> notes)
    {
        if (!users)
        {
            if (admin is not null) throw new UsageException("--admin names the Users page's first Admin: izzy new starter blazor --auth individual --users --admin you@example.com.");
            return changes;
        }
        if (changes.Settings.GetValueOrDefault("Auth") != "Individual")
            throw new UsageException("--users adds the Users page, which lists the app's Individual accounts: izzy new starter blazor --auth individual --users. With Entra ID or OpenID Connect, roles are given at the provider.");
        var files = changes.Creates.ToDictionary(c => c.Path, c => c, StringComparer.Ordinal);
        var wasm = files.Keys.Any(k => k.StartsWith(project.Name + ".Client/", StringComparison.Ordinal));
        var made = project with
        {
            Directory = directory, Host = wasm ? project.Name + "/" : "", Client = wasm ? project.Name + ".Client/" : null,
            ClientNamespace = wasm ? project.RootNamespace + ".Client" : null,
            LayoutInBrowser = wasm && files.ContainsKey(project.Name + ".Client/Layout/MainLayout.razor"),
            ReadFile = path => files.TryGetValue(path, out var f) ? f.Text : null,
        };
        var change = AppUsers.Add(made, Auth.Read(made, userSecrets), Catalog["users"], admin);
        foreach (var insert in change.Changeset.Inserts)
        {
            var file = files[insert.Path];
            files[insert.Path] = file with { Text = file.Text![..insert.Offset] + insert.Text + file.Text[(insert.Offset + insert.Length)..] };
        }
        foreach (var create in change.Changeset.Creates) files[create.Path] = create;
        notes.AddRange(change.Notes);
        var settings = new Dictionary<string, string>(changes.Settings, StringComparer.Ordinal) { ["Users"] = "true" };
        return new Changeset
        {
            Creates = [.. files.Values.OrderBy(c => c.Path, StringComparer.Ordinal)], Inserts = changes.Inserts, Packages = changes.Packages, Conflicts = changes.Conflicts,
            Warnings = [.. changes.Warnings, .. change.Changeset.Warnings], Settings = settings, Generated = changes.Generated, Restore = changes.Restore,
        };
    }
}
