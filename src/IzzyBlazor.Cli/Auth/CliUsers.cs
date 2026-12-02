using System.Text.Json.Nodes;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

// izzy add page users, and izzy new … --auth individual --users.
sealed partial class Cli
{
    // izzy add page users --admin you@example.com
    int AddUsers(Args args)
    {
        const string usage = "izzy add page users [--mode grid|pages] [--admin <email> ...] [--project <path>] [--dry-run] [--diff] [--json]";
        Words(args, 3, usage);
        _projectFolder = args.Take("project");
        var mode = args.Take("mode") is { } given
            ? given.ToLowerInvariant() switch { "grid" => "Grid", "pages" => "Pages", _ => throw new UsageException($"--mode is grid (one page, with dialogs) or pages (a list, a page per person and an invite page), not \"{given}\".") }
            : null;
        var admins = Admins(args);
        var flags = Flags(args);
        NoSettings(args);
        if (!HasPro) return UsersNeedPro();
        var project = AppProject();
        var item = Catalog["users"];
        var change = AppUsers.Add(project, Auth.Read(project, userSecrets), item, admins, mode);
        var changes = change.Changeset;
        Expect(changes);
        var write = !flags.DryRun;
        if (flags.Diff && !flags.Json) _data.Write(MaskedDiff(changes, project));
        if (flags.Json)
        {
            var json = ChangesetJson(changes, write, item.Manifest);
            json["page"] = AppUsers.PageOf(project) ?? project.Host + (mode == "Pages" ? AppUsers.PagesList : AppUsers.Page);
            json["route"] = "/" + AppUsers.Route;
            json["policy"] = AppUsers.Policy;
            json["notes"] = new JsonArray([.. change.Notes.Select(n => (JsonNode)n)]);
            Print(json);
        }
        foreach (var warning in changes.Warnings) error.WriteLine($"warning: {warning}");
        if (changes.Creates.Count == 0 && changes.Inserts.Count == 0)
        {
            if (!flags.Json) output.WriteLine($"Nothing to change: {project.Name} has the Users page (/{AppUsers.Route}).");
            return 0;
        }
        if (!write)
        {
            if (!flags.Json && !flags.Diff) Summary(changes, "Would create", "Would change", "Would add package");
            if (!flags.Json) foreach (var note in change.Notes) output.WriteLine(note);
            return 0;
        }
        ChangesetWriter.Apply(changes, project.Directory!);
        RecordUsers(project.Directory!, change);
        if (flags.Json) return 0;
        Summary(changes, "Created", "Changed", "Added package");
        foreach (var note in change.Notes) output.WriteLine(note);
        return 0;
    }

    int UsersNeedPro()
    {
        error.WriteLine("The Users page (izzy add page users) comes with IzzyBlazor Pro. If your account has Pro, run izzy login. Without it, izzy user set --role gives an account a role.");
        return 3;
    }

    // --admin, once per Admin.
    static List<string> Admins(Args args)
    {
        var admins = new List<string>();
        while (args.Take("admin") is { } admin) admins.AddRange(admin.Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        return admins;
    }

    // .izzy/items.json's users entry: the item's own files, one entry however often it runs.
    void RecordUsers(string directory, AppUsers.Change change) =>
        Record(directory, Catalog["users"].Manifest, new Changeset
        {
            Creates = [.. change.ItemFiles.Select(p => new FileCreate(p, null, null))], Inserts = [], Packages = [], Conflicts = [], Warnings = [],
        });

    // izzy new --users: the Users page added to the new app's files, in memory, as add page users adds it. Only with
    // Individual accounts; --admin names the first Admin.
    Changeset NewUsers(Changeset changes, ProjectInfo project, string directory, bool users, List<string> admins, List<string> notes, out AppUsers.Change? usersChange)
    {
        usersChange = null;
        if (!users)
        {
            if (admins.Count > 0) throw new UsageException("--admin names the Users page's first Admin: izzy new starter blazor --auth individual --users --admin you@example.com.");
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
        var change = usersChange = AppUsers.Add(made, Auth.Read(made, userSecrets), Catalog["users"], admins);
        foreach (var insert in change.Changeset.Inserts)
        {
            var file = files[insert.Path];
            files[insert.Path] = file with { Text = file.Text![..insert.Offset] + insert.Text + file.Text[(insert.Offset + insert.Length)..] };
        }
        foreach (var create in change.Changeset.Creates) files[create.Path] = create;
        notes.AddRange(change.Notes);
        return new Changeset
        {
            Creates = [.. files.Values.OrderBy(c => c.Path, StringComparer.Ordinal)], Inserts = changes.Inserts, Packages = changes.Packages, Conflicts = changes.Conflicts,
            Warnings = [.. changes.Warnings, .. change.Changeset.Warnings], Settings = changes.Settings, Generated = changes.Generated, Restore = changes.Restore,
        };
    }
}
