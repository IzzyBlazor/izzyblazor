using System.Data.Common;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text.Json.Nodes;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

// izzy preview, preview add and preview persona: Preview as a role.
sealed partial class Cli
{
    // izzy preview: whether the app has it, the personas to preview as, and where the run's token is.
    int ShowPreview(Args args)
    {
        const string usage = "izzy preview [show] [--project <path>] [--json]";
        Words(args, 2, usage);
        _projectFolder = args.Take("project");
        var json = args.Switch("json");
        NoSettings(args);
        var project = AppProject();
        var state = AppPreview.Read(project);
        var personas = PreviewPersonas(project, users: true);
        if (json)
        {
            Print(new JsonObject
            {
                ["version"] = Generator.IzzyBlazorVersion,
                ["contract"] = Commands.Contract,
                ["project"] = new JsonObject { ["name"] = project.Name, ["folder"] = project.Directory, ["server"] = project.Host },
                ["installed"] = state.Installed,
                ["accounts"] = AppPreview.Accounts(state, ProjectVersion(_projectFolder)),
                ["header"] = AppPreview.AsHeader,
                ["tokenHeader"] = AppPreview.TokenHeader,
                ["tokenEnv"] = AppPreview.TokenEnvironmentVariable,
                ["tokenFile"] = AppPreview.TokenFile,
                ["personas"] = new JsonArray([.. personas.Select(p => (JsonNode)p.Json())]),
                ["warnings"] = new JsonArray([.. state.Warnings.Select(w => (JsonNode)w)]),
                ["warningsDetail"] = WarningDetails.Of(state.Warnings),
            });
            return 0;
        }
        output.WriteLine(state.Installed
            ? $"Preview as a role is in {state.ProgramCs}: the VS Code preview and izzy audit --as can show the app as one of these."
            : state.Login
                ? "Preview as a role isn't set up: izzy preview add sets it up (Development only). The personas it would offer:"
                : "The app has no login, so there's no one to preview as. izzy auth add individual adds accounts.");
        if (state.Login) WritePersonas(personas);
        if (state.Installed)
        {
            output.WriteLine();
            output.WriteLine($"Each request carries {AppPreview.AsHeader} and {AppPreview.TokenHeader}, the run's token ({AppPreview.TokenEnvironmentVariable}, else {project.Host}{AppPreview.TokenFile}).");
            if (AppPreview.Accounts(state, ProjectVersion(_projectFolder))) output.WriteLine("Any account works too, by its email: user:<email>. izzy user lists them.");
            output.WriteLine("izzy preview persona add <name> --role <Role> adds one of your own; izzy audit <path> --run --as <persona> audits a page as one.");
        }
        foreach (var warning in state.Warnings.Where(w => w != AppPreview.NoLogin)) error.WriteLine($"warning: {warning}");
        return 0;
    }

    void WritePersonas(IReadOnlyList<PreviewPersona> personas)
    {
        var width = Math.Min(32, personas.Max(p => p.Name.Length) + 2);
        var asWidth = Math.Min(40, personas.Max(p => p.As.Length) + 2);
        foreach (var p in personas)
            output.WriteLine($"  {p.Name.PadRight(width)}{p.As.PadRight(asWidth)}{p.User ?? ""}".TrimEnd());
    }

    // izzy preview add: the middleware's lines in Program.cs, and the revalidating provider's.
    int AddPreview(Args args)
    {
        const string usage = "izzy preview add [--project <path>] [--dry-run] [--diff] [--json]";
        Words(args, 2, usage);
        _projectFolder = args.Take("project");
        var flags = Flags(args);
        NoSettings(args);
        var project = AppProject();
        var state = AppPreview.Read(project);
        var changes = new Changeset { Creates = [], Inserts = AppPreview.Changes(state), Packages = [], Conflicts = [], Warnings = [] };
        // Code the app's IzzyBlazor can't compile is refused, with the move that makes it possible.
        if (changes.Inserts.Count > 0 && AppPreview.TooOld(ProjectVersion(_projectFolder)) is { } old) throw new UsageException(old);
        return PreviewChanged(changes, project, flags, $"Nothing to change: {state.ProgramCs} has Preview as a role.");
    }

    // izzy preview persona [list], persona add <name> --role <Role> ..., persona remove <name>.
    int PreviewPersonaCommand(Args args)
    {
        var verb = args.Words.Count > 2 ? args.Words[2].ToLowerInvariant() : "list";
        switch (verb)
        {
            case "list":
            {
                const string usage = "izzy preview persona [list] [--project <path>] [--json]";
                if (args.Words.Count > 3) throw new UsageException($"Usage: {usage}");
                _projectFolder = args.Take("project");
                var json = args.Switch("json");
                NoSettings(args);
                var project = AppProject();
                var personas = PreviewPersonas(project, users: true);
                if (json)
                {
                    Print(new JsonObject
                    {
                        ["version"] = Generator.IzzyBlazorVersion,
                        ["project"] = new JsonObject { ["name"] = project.Name, ["folder"] = project.Directory, ["server"] = project.Host },
                        ["path"] = project.Host + AppPreview.PersonaFile,
                        ["personas"] = new JsonArray([.. personas.Select(p => (JsonNode)p.Json())]),
                    });
                    return 0;
                }
                WritePersonas(personas);
                output.WriteLine();
                output.WriteLine($"Your own are in {project.Host}{AppPreview.PersonaFile}: izzy preview persona add <name> --role <Role> adds one.");
                return 0;
            }
            case "add":
            {
                const string usage = "izzy preview persona add <name> [--role <Role> ...] [--claim <type>=<value> ...] [--user <email>] [--project <path>] [--dry-run] [--diff] [--json]";
                Words(args, 4, usage);
                _projectFolder = args.Take("project");
                var roles = new List<string>();
                while (args.Take("role") is { } role) roles.AddRange(role.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
                var claims = new Dictionary<string, string>(StringComparer.Ordinal);
                while (args.Take("claim") is { } claim)
                {
                    var equals = claim.IndexOf('=');
                    if (equals <= 0) throw new UsageException($"--claim takes <type>=<value>, such as Region=West: \"{claim}\" has no value.");
                    claims[claim[..equals].Trim()] = claim[(equals + 1)..].Trim();
                }
                var user = args.Take("user")?.Trim();
                var flags = Flags(args);
                NoSettings(args);
                var name = args.Words[3].Trim();
                if (!AppPreview.ValidName(name))
                    throw new UsageException($"\"{name}\" can't be a persona's name: use letters, digits, spaces, - _ and . (it goes in a header as persona:<name>).");
                if (roles.Count == 0 && claims.Count == 0 && user is null)
                    throw new UsageException($"Say who the persona is: --role, --claim, --user or a mix. Usage: {usage}");
                var project = AppProject();
                var (path, text, personas) = AppPreview.ReadPersonas(project);
                if (personas.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                    throw new UsageException($"{path} has a persona named {name}. izzy preview persona remove {name} takes it out first.");
                // Written all the same: a persona for a login or role the app gets later.
                var warnings = new List<string>();
                if (!AppPreview.Read(project).Login)
                    warnings.Add("The app has no login, so there's no one to preview as and the persona does nothing yet. izzy auth add individual adds accounts.");
                else if (AppPolicies.Read(project) is { Permissions: false } policies)
                {
                    var known = AppPolicies.KnownRoles(policies).Select(r => r.Name).ToList();
                    foreach (var r in roles.Distinct(StringComparer.Ordinal).Where(r => !known.Contains(r, StringComparer.Ordinal)))
                        warnings.Add(known.FirstOrDefault(k => k.Equals(r, StringComparison.OrdinalIgnoreCase)) is { } spelled
                            ? $"The app's role is {spelled}, and roles are compared by case, so {r} opens nothing {spelled} does. Give --role {spelled}."
                            : $"{r} isn't one of the app's roles{(known.Count == 0 ? "" : $" ({string.Join(", ", known)})")}, so no page asks for it. izzy policy add <Name> --role {r} adds a policy that does.");
                }
                var changes = AppPreview.WritePersonas(path, text, [.. personas, new AppPreview.Persona(name, [.. roles.Distinct(StringComparer.Ordinal)], claims, user)], warnings);
                return PreviewChanged(changes, project, flags, "");
            }
            case "remove":
            {
                const string usage = "izzy preview persona remove <name> [--project <path>] [--dry-run] [--diff] [--json]";
                Words(args, 4, usage);
                _projectFolder = args.Take("project");
                var flags = Flags(args);
                NoSettings(args);
                var name = args.Words[3].Trim();
                var project = AppProject();
                var (path, text, personas) = AppPreview.ReadPersonas(project);
                var gone = personas.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    ?? throw new UsageException(personas.Count == 0
                        ? $"The app has no personas of its own ({path}), so there's no {name} to remove."
                        : $"{path} has no persona named {name}: {string.Join(", ", personas.Select(p => p.Name))}.");
                var changes = AppPreview.WritePersonas(path, text, personas.Where(p => p != gone));
                return PreviewChanged(changes, project, flags, "");
            }
            default:
                throw new UsageException($"izzy preview persona takes list, add or remove, not \"{args.Words[2]}\".");
        }
    }

    // A preview command's changeset, previewed or written.
    int PreviewChanged(Changeset changes, ProjectInfo project, (bool Json, bool DryRun, bool Diff, bool Overwrite) flags, string nothing)
    {
        Expect(changes);
        var write = !flags.DryRun;
        if (flags.Diff && !flags.Json) _data.Write(ChangesetWriter.Diff(changes, project));
        if (flags.Json) Print(ChangesetJson(changes, write));
        foreach (var warning in changes.Warnings) error.WriteLine($"warning: {warning}");
        if (changes.Creates.Count == 0 && changes.Inserts.Count == 0)
        {
            if (!flags.Json && nothing.Length > 0) output.WriteLine(nothing);
            return 0;
        }
        if (!write)
        {
            if (!flags.Json && !flags.Diff) Summary(changes, "Would create", "Would change", "Would add package");
            return 0;
        }
        ChangesetWriter.Apply(changes, project.Directory!);
        if (!flags.Json) Summary(changes, "Created", "Changed", "Added package");
        return 0;
    }

    /// <summary>A persona to preview as: what the menu says, the header's value, and who it is.</summary>
    sealed record PreviewPersona(string Name, string As, IReadOnlyList<string> Roles, IReadOnlyDictionary<string, string> Claims, string? User, string Source)
    {
        public JsonObject Json() => new()
        {
            ["name"] = Name, ["as"] = As,
            ["roles"] = new JsonArray([.. Roles.Select(r => (JsonNode)r)]),
            ["claims"] = new JsonObject(Claims.Select(c => KeyValuePair.Create(c.Key, (JsonNode?)c.Value))),
            ["user"] = User, ["source"] = Source,
        };
    }

    /// <summary>
    /// Me and Signed out, one per role and one per policy (as izzy policy reads them), then the app's own from
    /// .izzy/preview.json. With <paramref name="users"/>, a role's persona names the account the app would use for
    /// it (the first with that role by email), when izzy can open the accounts' database.
    /// </summary>
    List<PreviewPersona> PreviewPersonas(ProjectInfo project, bool users)
    {
        var personas = new List<PreviewPersona>
        {
            new("Me", "me", [], new Dictionary<string, string>(), null, "builtin"),
            new("Signed out", "signed-out", [], new Dictionary<string, string>(), null, "builtin"),
        };
        var policies = AppPolicies.Read(project);
        var (accounts, storeRoles) = users ? PreviewAccounts(project) : (null, []);
        // The account the app uses for a role: the first by user name, as the library picks it.
        string? UserWith(string? role) => role is null ? null
            : accounts?.Where(a => a.Roles.Contains(role, StringComparer.Ordinal)).OrderBy(a => a.UserName, StringComparer.Ordinal).FirstOrDefault()?.Email;
        // The policies' roles, then any a page names itself ([Authorize(Roles = "…")]), then the role store's.
        var roles = AppPolicies.KnownRoles(policies).Select(r => r.Name).ToList();
        var pageRoles = project.Directory is null ? [] : AppRoutes.Read(project).SelectMany(p => p.Access.Roles ?? []);
        foreach (var role in pageRoles.Concat(storeRoles))
            if (!roles.Contains(role, StringComparer.Ordinal)) roles.Add(role);
        foreach (var role in roles)
            personas.Add(new(role, "role:" + role, [role], new Dictionary<string, string>(), UserWith(role), "derived"));
        foreach (var p in policies.Policies)
        {
            var claims = p.Claims.ToDictionary(c => c.Type, c => c.Values.FirstOrDefault() ?? "preview", StringComparer.Ordinal);
            var name = string.IsNullOrWhiteSpace(p.Summary) ? p.Value : p.Summary.Trim().TrimEnd('.');
            personas.Add(new(name, "policy:" + p.Value, p.Roles, claims, UserWith(p.Roles.FirstOrDefault()), "policy"));
        }
        foreach (var p in AppPreview.ReadPersonas(project).Personas)
            personas.Add(new(p.Name, "persona:" + p.Name, p.Roles, p.Claims, p.User, "custom"));
        return personas;
    }

    // The app's accounts and the role store's roles, read as izzy user list reads them; none when it has no accounts or
    // izzy can't open the database.
    (List<Accounts.Account>? Accounts, List<string> Roles) PreviewAccounts(ProjectInfo project)
    {
        try
        {
            var auth = Auth.Read(project, userSecrets);
            if (!auth.Individual) return (null, []);
            var (model, database, _) = AccountsModel(project, auth);
            var (connection, _, failed) = Database.Connect(database, 3);
            if (failed is not null || connection is null) return (null, []);
            using (connection)
            {
                connection.Open();
                return Accounts.List(connection, model, database.Provider ?? "sqlite");
            }
        }
        catch (Exception e) when (e is UsageException or GenerationException or DbException or SocketException or TimeoutException or InvalidOperationException
            or AuthenticationException or IOException or ArgumentException) { return (null, []); }
    }

    /// <summary>
    /// izzy audit --as: the header's value for what was given, me, signed-out, role:Sales, policy:ViewRecords,
    /// persona:Lead, or a persona's name as izzy preview lists it (Sales, Lead).
    /// </summary>
    string PreviewAs(string given, ProjectInfo? project)
    {
        var value = given.Trim();
        if (value is "me" or "signed-out" || value.StartsWith("role:", StringComparison.Ordinal) || value.StartsWith("policy:", StringComparison.Ordinal)
            || value.StartsWith("persona:", StringComparison.Ordinal) || value.StartsWith("user:", StringComparison.Ordinal))
            return value;
        if (project is null)
            throw new UsageException($"--as {value}: izzy reads the personas from the app's files. Run it in the app's folder or name the app with --project, or give the header's value (me, signed-out, role:<Role>, policy:<Policy>, persona:<Name>, user:<email>).");
        var personas = PreviewPersonas(project, users: false);
        return (personas.FirstOrDefault(p => p.Source == "custom" && p.Name.Equals(value, StringComparison.OrdinalIgnoreCase))
                ?? personas.FirstOrDefault(p => p.Name.Equals(value, StringComparison.OrdinalIgnoreCase)))?.As
            ?? throw new UsageException($"The app has no persona {value}. izzy preview lists them: {string.Join(", ", personas.Select(p => p.Name))}.");
    }
}
