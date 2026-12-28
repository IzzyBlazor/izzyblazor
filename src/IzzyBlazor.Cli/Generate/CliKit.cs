using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

sealed partial class Cli
{
    // izzy new kit: the kit's steps (izzy.json "steps"), each run over the new app's files in memory as the command
    // would run in the app, and folded into the one changeset izzy new writes, so --dry-run, --diff, --json and
    // --expect see the whole app. A kit is made of the pages those commands make, not copies of them.
    // Each step's item is recorded in .izzy/items.json after the write, as the command records it (records).
    Changeset KitSteps(ItemDefinition item, Changeset changes, ProjectInfo project, string directory, List<string> admins,
        List<string> notes, List<(ItemManifest Item, Changeset Record)> records, List<string> afterWrite, out AppUsers.Change? usersChange)
    {
        usersChange = null;
        var steps = Generator.Steps(item, changes.Settings, project);
        if (steps.Count == 0) return changes;
        var files = changes.Creates.ToDictionary(c => c.Path, c => c, StringComparer.Ordinal);
        List<string> warnings = [.. changes.Warnings];
        List<PackageReference> packages = [.. changes.Packages];
        // The kit's files that win over a step's (Replaces): out of the app while the steps run, so a step makes
        // its own as it would, then back in its place.
        var kept = files.Where(f => item.Manifest.Replaces.Any(r => f.Key == r || f.Key.EndsWith("/" + r, StringComparison.Ordinal))).ToList();
        foreach (var (path, _) in kept) files.Remove(path);
        foreach (var step in steps)
        {
            // A dotnet command (the kit's migrations applied) runs in the app once it's written: KitCommands.
            if (step.Run.StartsWith("dotnet ", StringComparison.Ordinal))
            {
                afterWrite.Add(step.Run);
                continue;
            }
            var args = Args.Parse(StepWords(step.Run));
            var made = InMemory(project, directory, files);
            Changeset change;
            switch (args.Words)
            {
                case ["add", "page", "users"]:
                {
                    var mode = args.Take("mode") is { } given ? given.Equals("pages", StringComparison.OrdinalIgnoreCase) ? "Pages" : "Grid" : null;
                    var users = usersChange = AppUsers.Add(made, Auth.Read(made, userSecrets), Catalog["users"], admins, mode);
                    notes.AddRange(users.Notes);
                    change = users.Changeset;
                    break;
                }
                case ["add", "page", "roles"]:
                {
                    var roles = AppRoles.Add(made, Auth.Read(made, userSecrets), Catalog["roles"]);
                    notes.AddRange(roles.Notes);
                    records.Add((Catalog["roles"].Manifest, Own(roles.ItemFiles)));
                    change = roles.Changeset;
                    break;
                }
                case ["add", "page", "audit-log"]:
                {
                    var log = AppAuditLog.Add(made, Auth.Read(made, userSecrets), Catalog["audit-log"]);
                    notes.AddRange(log.Notes);
                    records.Add((Catalog["audit-log"].Manifest, Own(log.ItemFiles)));
                    change = log.Changeset;
                    break;
                }
                case ["add", "page", "notifications"]:
                {
                    var sent = AppNotifications.Add(made, Auth.Read(made, userSecrets), Catalog["notifications"]);
                    notes.AddRange(sent.Notes);
                    records.Add((Catalog["notifications"].Manifest, Own(sent.ItemFiles)));
                    change = sent.Changeset;
                    break;
                }
                case ["add", "page", "notes"]:
                {
                    var notesMade = AppNotes.Add(made, Auth.Read(made, userSecrets), Catalog["notes"]);
                    notes.AddRange(notesMade.Notes);
                    records.Add((Catalog["notes"].Manifest, Own(notesMade.ItemFiles)));
                    change = notesMade.Changeset;
                    break;
                }
                case ["add", "page", "help-center"]:
                {
                    var center = Catalog["help-center"];
                    var help = AppHelpCenter.Add(made, Auth.Read(made, userSecrets), center, Settings(center.Manifest, args));
                    notes.AddRange(help.Notes);
                    records.Add((center.Manifest, Own(help.ItemFiles, help.Changeset.Settings)));
                    change = help.Changeset;
                    break;
                }
                case ["policy", "add", var name]:
                {
                    // A permission of the kit's own, such as the Requests kit's ViewAllRequests: Admin has it, and the
                    // Roles page gives it to other roles. Steps after add page roles, which makes policies permissions.
                    var description = args.Take("description");
                    var policy = AppPolicies.Add(AppPolicies.Read(made), Auth.Read(made, userSecrets), name, [], false, [], description);
                    change = policy.Changeset;
                    break;
                }
                case ["add", "crud", var model]:
                {
                    var crud = Catalog["crud"];
                    var settings = Settings(crud.Manifest, args);
                    var written = new List<string>();
                    var prepared = Crud.Prepare(made, model, settings, notes, written, Plan == ItemTier.Pro);
                    change = WithRecordPermissions(WithAudited(Generator.Generate(crud, settings, prepared, null, BlockMerge(prepared)), prepared, notes), prepared, notes);
                    records.Add((crud.Manifest, change));
                    break;
                }
                case ["email", "add", "smtp"]:
                {
                    // The kit's settings as the command takes them (--from-name= leaves the name empty for the app to fill).
                    var given = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var (option, value) in args.Options)
                        given[(AppEmail.Fields.FirstOrDefault(f => f.Option == option) ?? throw new GenerationException($"{item.Manifest.Id}'s step \"{step.Run}\": email has no setting --{option}.")).Name] = value ?? "";
                    var email = Catalog["email"];
                    var mail = AppEmail.Set(AppEmail.Read(made, userSecrets), true, given, null, email);
                    // The kit's mail isn't logged without a server (its Mailer sends nothing until Email:Host is
                    // set), so the command's note on that gives way to what the kit does.
                    notes.AddRange(mail.Notes.Where(n => !n.StartsWith("No SMTP server is set", StringComparison.Ordinal)));
                    if (mail.Notes.Any(n => n.StartsWith("No SMTP server is set", StringComparison.Ordinal)))
                        notes.Add("No SMTP server is set, so the app sends no email yet: a person's page gives the admin their invitation or reset link to pass on. izzy email set --host smtp.example.com --from app@example.com --user … --password-stdin sends real email; Mailpit on this machine is --host localhost --port 1025 --security none.");
                    records.Add((email.Manifest, Own(mail.ItemFiles)));
                    change = mail.Changeset;
                    break;
                }
                default:
                    throw new GenerationException($"{item.Manifest.Id}'s step \"{step.Run}\" isn't one a kit can run: add page users|roles|audit-log|notifications|notes|help-center, add crud <Model>, policy add <Name>, or email add smtp.");
            }
            if (change.Conflicts.Count > 0)
                throw new GenerationException($"{item.Manifest.Id}'s step \"{step.Run}\" would overwrite {string.Join(", ", change.Conflicts)}.");
            foreach (var (path, inserts) in change.Inserts.GroupBy(i => i.Path).Select(g => (g.Key, g.OrderByDescending(i => i.Offset))))
            {
                var text = files[path].Text!;
                foreach (var insert in inserts) text = text[..insert.Offset] + insert.Text + text[(insert.Offset + insert.Length)..];
                files[path] = files[path] with { Text = text };
            }
            foreach (var create in change.Creates) files[create.Path] = create;
            warnings.AddRange(change.Warnings);
            packages.AddRange(change.Packages.Where(p => !packages.Any(q => q.Id == p.Id && q.Project == p.Project)));
        }
        foreach (var (path, file) in kept) files[path] = file;
        // A note a later step answered: the audit log has a logged model once crud has made pages for one.
        if (steps.Any(t => t.Run.StartsWith("add crud ", StringComparison.Ordinal)))
            notes.RemoveAll(n => n.StartsWith("No model is logged yet", StringComparison.Ordinal));
        return new Changeset
        {
            Creates = [.. files.Values.OrderBy(c => c.Path, StringComparer.Ordinal)], Inserts = changes.Inserts, Packages = packages, Conflicts = changes.Conflicts,
            Warnings = warnings, Settings = changes.Settings, Generated = changes.Generated, Restore = changes.Restore,
        };
    }

    // A kit's dotnet steps, run in the new app once its files are written and its packages restored: its migrations
    // applied (the kit has one for the tables the other steps add, so the notes that ask for it go). Not run
    // (--dry-run, --no-restore) or failed, one note says what to run, izzy's own update in place of dotnet ef's.
    void KitCommands(List<string> commands, string directory, bool ran, bool quiet, List<string> notes)
    {
        if (commands.Count == 0) return;
        if (ran && commands.All(c => Dotnet(directory, quiet, [.. c.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1)])))
        {
            notes.RemoveAll(n => n.Contains("dotnet ef migrations add", StringComparison.Ordinal));
            notes.Insert(0, $"Ran {string.Join(", then ", commands)}.");
        }
        else
        {
            notes.RemoveAll(n => n.Contains("dotnet ef migrations add", StringComparison.Ordinal));
            notes.Insert(0, $"Then, in the app's folder: {string.Join(", then ", commands.Select(c => c == "dotnet ef database update" ? "izzy database update" : c))}.");
        }
    }

    // A step's command line as words: split on spaces, but "a quoted value" is one word, without its quotes.
    static string[] StepWords(string line) =>
        [.. System.Text.RegularExpressions.Regex.Matches(line, "\"([^\"]*)\"|(\\S+)").Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value)];

    // An item's own files, as add page roles and add page audit-log record them.
    static Changeset Own(List<string> itemFiles, IReadOnlyDictionary<string, string>? settings = null) => new()
    {
        Creates = [.. itemFiles.Select(p => new FileCreate(p, null, null))], Inserts = [], Packages = [], Conflicts = [], Warnings = [], Settings = settings ?? new Dictionary<string, string>(),
    };

    // The new app as its files stand so far, read and listed from memory, for a command that reads the app.
    static ProjectInfo InMemory(ProjectInfo project, string directory, Dictionary<string, FileCreate> files)
    {
        var wasm = files.Keys.Any(k => k.StartsWith(project.Name + ".Client/", StringComparison.Ordinal));
        return project with
        {
            Directory = directory, Host = wasm ? project.Name + "/" : "", Client = wasm ? project.Name + ".Client/" : null,
            ClientNamespace = wasm ? project.RootNamespace + ".Client" : null,
            LayoutInBrowser = wasm && files.ContainsKey(project.Name + ".Client/Layout/MainLayout.razor"),
            ReadFile = path => files.TryGetValue(path, out var f) ? f.Text : null,
            ListFiles = () => [.. files.Keys],
        };
    }
}
