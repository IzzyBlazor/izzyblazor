using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

/// <summary>
/// izzy add page notes (Pro): notes on a record. The catalog's notes item is the model, the people a note can
/// mention, what tells them, and the RecordNotes section; this writes what depends on the app: the Note DbSet in the
/// accounts' context, Program.cs's lines, the ManageNotes policy (role Admin), and with notifications the Mentioned
/// kind in NotificationTypes.cs. izzy add crud puts RecordNotes on the record pages it makes after this.
/// </summary>
static class AppNotes
{
    /// <summary>The policy that deletes anyone's note.</summary>
    public const string Policy = "ManageNotes";

    /// <summary>Where the section is, from the server project's folder.</summary>
    public const string Section = "Components/Notes/RecordNotes.razor";

    const string Admin = "Admin";

    /// <summary>What add page notes does: the changeset, what to tell the person, and the item's own files (for .izzy/items.json).</summary>
    public sealed record Change(Changeset Changeset, List<string> Notes, List<string> ItemFiles, string Context);

    public static Change Add(ProjectInfo project, Auth.State auth, ItemDefinition item)
    {
        if (!auth.Individual)
            throw new UsageException(auth.Entra || auth.Oidc
                ? $"{project.Name} logs people in with {(auth.Entra ? "Microsoft Entra ID" : "OpenID Connect")}, so it keeps no accounts for notes to name and mention. Notes are for Individual accounts."
                : $"{project.Name} doesn't log people in, so a note couldn't say who wrote it. izzy auth add individual adds accounts first.");
        var policies = AppPolicies.Read(project);
        if (policies.RoleList || policies.RoleConstants.Count > 0)
            throw new UsageException($"{policies.Path} keeps the app's roles and who has them (the CRM kit's), and the CRM kit has its own notes.");

        var programCs = project.Host + "Program.cs";
        var notes = new List<string>();
        var warnings = new List<string>();
        var originals = new Dictionary<string, string?>(StringComparer.Ordinal);
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        string? Text(string path)
        {
            if (texts.TryGetValue(path, out var t)) return t;
            if (!originals.ContainsKey(path)) originals[path] = project.ReadFile(path);
            return originals[path];
        }
        void Write(string path, string text)
        {
            Text(path);
            texts[path] = text;
        }
        var overlay = project with { ReadFile = path => Text(path) };

        var program = Text(programCs) ?? throw new UsageException($"{programCs} isn't there, so izzy can't add notes.");
        // The accounts' context: notes are kept beside the people who write them.
        var main = IdentityModel.ContextOf(program);
        if (main is null || !Regex.IsMatch(program, $@"\bAddEntityFrameworkStores<\s*(?:[\w.]+\.)?{Regex.Escape(main)}\s*>"))
            throw new UsageException($"{project.Name}'s accounts aren't in an Entity Framework Core database (AddEntityFrameworkStores in {programCs}), where notes are kept beside them.");
        var sources = Crud.SourceFiles(project);
        var (contextFile, contextNamespace) = AppAuditLog.ContextFile(sources, main)
            ?? throw new UsageException($"izzy couldn't find the class {main} (the accounts' DbContext) in {project.Name}'s files.");
        var contextText = Text(contextFile)!;
        if (!Regex.IsMatch(contextText, @"DbSet<\s*(?:[\w.]+\.)?Note\s*>"))
            Write(contextFile, AppAuditLog.WithMembers(contextText, main,
                [("Notes on records, for the team (Notes/Note.cs).", "public DbSet<Note> Notes => Set<Note>();")], project.RootNamespace + ".Notes")
                ?? throw new UsageException($"izzy couldn't add the notes' table to {contextFile}: add public DbSet<Note> Notes => Set<Note>(); to {main} (using {project.RootNamespace}.Notes;), then run izzy again."));

        // The policy that deletes anyone's note: the Admin role. One the app has already is kept as it is.
        if (policies.Find(Policy) is null)
        {
            var change = AppPolicies.Add(policies, auth, Policy, [Admin], false, [], "Delete anyone's note.");
            foreach (var insert in change.Changeset.Inserts)
            {
                var text = Text(insert.Path)!;
                Write(insert.Path, text[..insert.Offset] + insert.Text + text[(insert.Offset + insert.Length)..]);
            }
            foreach (var create in change.Changeset.Creates)
            {
                originals[create.Path] = null;
                texts[create.Path] = create.Text!;
            }
            warnings.AddRange(change.Changeset.Warnings);
        }
        policies = AppPolicies.Read(overlay);
        var rolesPath = AppUsers.RolesPath(policies.Path);
        if (Text(rolesPath) is { } roles && AppUsers.WithRoles(roles, [Admin]) is { } withAdmin && withAdmin != roles) Write(rolesPath, withAdmin);

        // Program.cs: the roles the policy asks for, and the services.
        program = Text(programCs)!;
        var before = program;
        program = AppPolicies.AddIdentityRoles(project, program, programCs, warnings);
        if (!program.Contains("AddScoped<NotePeople>", StringComparison.Ordinal))
            program = Auth.Code.BeforeBuild(program,
                [
                    "// Notes on records (Notes/, izzy add page notes): who a note can mention, and what tells them.",
                    "builder.Services.AddScoped<NotePeople>();",
                    "builder.Services.AddScoped<NoteMentions>();",
                ], programCs);
        if (program != before) Write(programCs, Auth.Code.Usings(program, [project.RootNamespace + ".Notes"]));

        // With notifications, a mention is a kind of its own, on the preferences page.
        var notified = AppNotifications.In(project);
        if (notified)
        {
            var typesFile = project.Host + "Notifications/NotificationTypes.cs";
            if (Text(typesFile) is { } types && !Regex.IsMatch(types, @"\bconst\s+string\s+Mentioned\b"))
            {
                if (WithMentioned(types) is { } withKind) Write(typesFile, withKind);
                else notes.Add($"izzy couldn't add the Mentioned kind to {typesFile}: add public const string Mentioned = \"mentioned\"; and new(Mentioned, \"Team\", \"Someone mentions you\", \"When you're @mentioned in a note.\", Lucide.AtSign, Status.Info) to its list.");
            }
        }

        // The item's own files, with the app's names.
        var tokens = new Dictionary<string, string>(project.Tokens)
        {
            ["ContextType"] = main,
            ["ContextNamespace"] = contextNamespace,
            ["SecurityNamespace"] = policies.Namespace,
        };
        var facts = new Dictionary<string, object>(project.Facts)
        {
            ["HasNotifications"] = notified,
            ["HasAuditLog"] = AppAuditLog.In(project),
        };
        var generated = Generator.Generate(item, new Dictionary<string, string>(), project with { Tokens = tokens, Facts = facts });

        foreach (var kept in generated.Conflicts) notes.Add($"{kept} is there already, with your changes: izzy kept it.");
        var creates = generated.Creates.Where(c => project.ReadFile(c.Path) is null).ToList();
        var inserts = new List<TextInsert>(generated.Inserts);
        foreach (var (path, text) in texts.OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            if (originals[path] is not { } original) creates.Add(new FileCreate(path, text, null));
            else if (original != text) inserts.Add(AppSettings.Replace(path, original, text));
        }

        notes.Add($"The notes are a new table in {main}'s database: make it with {Database.Ef(project, "migrations add Notes", main)}, then {Database.Update(project, main)}.");
        var pages = RecordPages(project);
        if (pages.Count > 0)
            foreach (var (file, modelName) in pages)
                notes.Add($"{file} was made before notes: put {Line(modelName)} where its notes go, with @using {project.RootNamespace}.Components.Notes.");
        else
            notes.Add($"izzy add crud puts notes on the record pages it makes from now on. On a page of your own, put {Line("Customer")} (the model's name and the record's key).");
        if (!notified)
            notes.Add("Mentions tell no one yet: izzy add page notifications adds notifications, then Notes/NoteMentions.cs is where a mention sends one.");
        return new Change(new Changeset
        {
            Creates = [.. creates.OrderBy(c => c.Path, StringComparer.Ordinal)], Inserts = inserts, Packages = generated.Packages, Conflicts = [],
            Warnings = [.. warnings, .. generated.Warnings],
        }, notes, [.. generated.Creates.Select(c => c.Path).Concat(generated.Conflicts).Distinct().Order(StringComparer.Ordinal)], main);
    }

    /// <summary>Whether the app has notes (izzy add page notes): their model's file is there.</summary>
    public static bool In(ProjectInfo project) => project.ReadFile(project.Host + "Notes/Note.cs") is not null;

    /// <summary>What a details page puts where its notes go.</summary>
    public static string Line(string model) => $"<RecordNotes Type=\"{model}\" Id=\"@FormattableString.Invariant($\"{{Id}}\")\" Name=\"@Title\" />";

    // The record pages crud made (Pages mode, with View) that have no notes yet, and their models.
    static List<(string File, string Model)> RecordPages(ProjectInfo project)
    {
        var found = new List<(string, string)>();
        if (project.ReadFile(".izzy/items.json") is not { } record || JsonNode.Parse(record)?["items"] is not JsonArray items) return found;
        foreach (var s in items.OfType<JsonObject>().Where(i => (string?)i["id"] == "crud").Select(i => i["settings"]).OfType<JsonObject>())
        {
            if ((string?)s["Mode"] != "Pages" || (string?)s["Part"] is not (null or "" or "Details") || !((string?)s["Actions"] ?? "View").Split(',').Contains("View")
                || "Http".Equals((string?)s["Store"], StringComparison.OrdinalIgnoreCase) || (string?)s["Model"] is not { } model) continue;
            var file = project.Host + ((string?)s["Folder"] is { Length: > 0 } folder ? folder.Replace('\\', '/').Trim('/') : "Components/Pages") + $"/{s["Name"]}/Details.razor";
            if (project.ReadFile(file) is { } page && !page.Contains("<RecordNotes", StringComparison.Ordinal) && !found.Contains((file, model))) found.Add((file, model));
        }
        return found;
    }

    // NotificationTypes.cs with the Mentioned kind: its id after the last id, and its entry last in All.
    static string? WithMentioned(string types)
    {
        var lastConst = Regex.Matches(types, @"^[ \t]*public const string \w+ = ""[^""]*"";[ \t]*\r?$", RegexOptions.Multiline).LastOrDefault();
        var list = Regex.Match(types, @"IReadOnlyList<NotificationType> All =\s*\[(?<body>.*?)\r?\n(?<indent>[ \t]*)\];", RegexOptions.Singleline);
        if (lastConst is null || !list.Success) return null;
        var nl = types.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var indent = Regex.Match(lastConst.Value, @"^[ \t]*").Value;
        var entry = list.Groups["indent"].Value + "    new(Mentioned, \"Team\", \"Someone mentions you\", \"When you're @mentioned in a note.\", Lucide.AtSign, Status.Info)," ;
        var body = list.Groups["body"];
        var withEntry = types.Insert(body.Index + body.Length, nl + entry);
        return withEntry.Insert(lastConst.Index + lastConst.Value.TrimEnd('\r').Length, nl + indent + "public const string Mentioned = \"mentioned\";");
    }
}
