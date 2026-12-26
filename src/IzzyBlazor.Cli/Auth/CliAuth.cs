using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

// izzy auth add, izzy auth, and izzy new --auth entra|oidc.
sealed partial class Cli
{
    // The options a provider's settings take, by the CLI's names, for auth add and izzy new --auth.
    static readonly string[] AuthOptions = ["client-id", "tenant-id", "instance", "callback-path", "authority", "scope", "client-secret"];

    // izzy auth add google --client-id … --client-secret-stdin
    int AddAuth(Args args)
    {
        const string usage = "izzy auth add individual|google|microsoft|github|entra|oidc [--<setting> <value> ...] [--client-secret-stdin] [--project <path>] [--dry-run] [--diff] [--json] (izzy auth lists the settings)";
        Words(args, 3, usage);
        var provider = Auth.Find(args.Words[2]);
        _projectFolder = args.Take("project");
        var flags = Flags(args);
        var databaseProvider = args.Take("database");
        if (databaseProvider is not null && provider.Kind != "individual") throw new UsageException("--database is where Individual accounts are kept: izzy auth add individual --database sqlite|sqlserver|postgres.");
        var (given, secret) = AuthSettings(args, provider);
        var project = AppProject();
        var state = Auth.Read(project, userSecrets);
        var database = provider.Kind == "individual" && !state.Individual ? Database.Read(project, userSecrets) : null;
        var change = Auth.Add(state, provider, given, secret, StarterOf(project), StarterFile, database, databaseProvider, created: false, preview: AppPreview.TooOld(ProjectVersion(_projectFolder)) is null);
        var changes = change.Changeset;
        Expect(changes);
        var blocked = changes.Conflicts.Count > 0 && !flags.Overwrite;
        var secretChanges = secret is not null;
        var write = !flags.DryRun && !blocked;
        if (flags.Diff && !flags.Json) _data.Write(MaskedDiff(changes, project));
        if (flags.Json)
        {
            var json = ChangesetJson(changes, write);
            json["provider"] = provider.Id;
            json["redirectUris"] = new JsonArray([.. change.RedirectUris.Select(u => (JsonNode)u)]);
            json["registerAt"] = provider.RegisterAt.Length > 0 ? provider.RegisterAt : null;
            // Where the secret goes, never the secret.
            json["secrets"] = new JsonObject
            {
                ["id"] = change.SecretsId, ["path"] = change.SecretsPath ?? state.SecretsPath, ["key"] = change.SecretKey,
                ["action"] = secretChanges ? "set" : null, ["written"] = write && secretChanges,
            };
            json["notes"] = new JsonArray([.. change.Notes.Select(n => (JsonNode)n)]);
            Print(json);
        }
        foreach (var warning in changes.Warnings) error.WriteLine($"warning: {warning}");
        if (blocked)
        {
            error.WriteLine($"These files exist with other content, so nothing was written: {string.Join(", ", changes.Conflicts)}. Compare them with --diff, or replace them with --overwrite.");
            return 2;
        }
        if (changes.Creates.Count == 0 && changes.Inserts.Count == 0 && !secretChanges)
        {
            if (!flags.Json) output.WriteLine($"Nothing to change: {project.Name} logs people in with {provider.Title} with these settings.");
            return 0;
        }
        if (!write)
        {
            if (!flags.Json)
            {
                if (!flags.Diff) Summary(changes, "Would create", "Would change", "Would add package");
                if (secretChanges) output.WriteLine($"Would put {change.SecretKey} in the user secrets of {project.Name}");
            }
            return 0;
        }
        ChangesetWriter.Apply(changes, project.Directory!, flags.Overwrite);
        if (secretChanges) Auth.Secrets.Set(change.SecretsPath!, change.SecretKey!, secret!);
        RecordAuth(project.Directory!, change.Recorded);
        if (flags.Json) return 0;
        Summary(changes, "Created", "Changed", "Added package");
        if (secretChanges) output.WriteLine($"Put {change.SecretKey} in the user secrets of {project.Name} ({change.SecretsPath})");
        AuthNext(change);
        return 0;
    }

    // izzy auth remove google, izzy auth remove individual
    int RemoveAuth(Args args)
    {
        const string usage = "izzy auth remove individual|google|microsoft|github|entra|oidc [--project <path>] [--dry-run] [--diff] [--json]";
        Words(args, 3, usage);
        var provider = Auth.Find(args.Words[2]);
        _projectFolder = args.Take("project");
        var flags = Flags(args);
        NoSettings(args);
        var project = AppProject();
        var state = Auth.Read(project, userSecrets);
        var removal = Auth.Remove(state, provider, provider.Kind == "external" ? null : StarterOf(project), AppPolicies.Read(project));
        var changes = removal.Changeset;
        Expect(changes);
        var write = !flags.DryRun;
        if (flags.Diff && !flags.Json) _data.Write(MaskedDiff(changes, project));
        if (flags.Json)
        {
            var json = ChangesetJson(changes, write);
            json["provider"] = provider.Id;
            json["notes"] = new JsonArray([.. removal.Notes.Select(n => (JsonNode)n)]);
            Print(json);
        }
        foreach (var warning in changes.Warnings) error.WriteLine($"warning: {warning}");
        if (!write)
        {
            if (flags.Json) return 0;
            if (!flags.Diff) Summary(changes, "Would create", "Would change", "Would add package");
            // What goes with it, before anything does.
            foreach (var note in removal.Notes) output.WriteLine(note);
            return 0;
        }
        ChangesetWriter.Apply(changes, project.Directory!);
        if (removal.Recorded.Count > 0) RecordAuth(project.Directory!, removal.Recorded);
        if (flags.Json) return 0;
        Summary(changes, "Created", "Changed", "Added package");
        foreach (var note in removal.Notes) output.WriteLine(note);
        return 0;
    }

    // Where to register the app, the redirect URIs, and the notes.
    void AuthNext(Auth.Change change)
    {
        var p = change.Provider;
        if (p.RegisterAt.Length > 0 && change.RedirectUris.Count > 0)
        {
            output.WriteLine();
            output.WriteLine($"Register the app at {p.RegisterAt}.");
            output.WriteLine($"Redirect URI: {change.RedirectUris[0]}" + (change.RedirectUris.Count > 1 ? $" (and after logout: {string.Join(", ", change.RedirectUris.Skip(1))})" : ""));
            output.WriteLine("Add the same paths at your production address too.");
        }
        foreach (var note in change.Notes) output.WriteLine(note);
        output.WriteLine("izzy auth shows the app's login.");
    }

    // The provider's settings from the command line, and its client secret (from standard input, or given).
    (Dictionary<string, string> Given, string? Secret) AuthSettings(Args args, Auth.Provider provider)
    {
        var fromStdin = args.Switch("client-secret-stdin");
        var given = new Dictionary<string, string>(StringComparer.Ordinal);
        string? secret = null;
        var fields = Auth.Fields.Where(f => f.Provider == provider.Id && !f.ReadOnly).ToList();
        foreach (var (option, value) in args.Options)
        {
            var field = fields.FirstOrDefault(f => f.Option == option || f.Name.Equals(option, StringComparison.OrdinalIgnoreCase))
                ?? throw new UsageException(fields.Count == 0 && provider.Kind != "individual"
                    ? $"{provider.Title} has no settings."
                    : $"{provider.Title} has no setting --{option}. Its settings: {string.Join(", ", fields.Select(f => f.Secret ? "--client-secret-stdin" : "--" + f.Option))}.");
            if (field.Secret)
            {
                secret = value ?? throw new UsageException("--client-secret needs a value; --client-secret-stdin reads it from standard input, so it isn't on the command line.");
                continue;
            }
            given[field.Name] = (value ?? (field.Type == "boolean" ? "true" : throw new UsageException($"--{field.Option} needs a value."))).Trim();
        }
        if (fromStdin)
        {
            if (secret is not null) throw new UsageException("Give the client secret once: --client-secret or --client-secret-stdin.");
            if (!fields.Any(f => f.Secret)) throw new UsageException($"{provider.Title} takes no client secret.");
            secret = ReadStdin().TrimEnd('\r', '\n');
            if (secret.Length == 0) throw new UsageException("--client-secret-stdin read no secret from standard input.");
        }
        args.Options.Clear();
        return (given, secret);
    }

    // The starter the app was made from (.izzy/items.json), to make the login's files with the app's settings;
    // the blazor starter with settings read from the app when there's no record.
    Auth.Starter? StarterOf(ProjectInfo project)
    {
        IReadOnlyDictionary<string, string>? recorded = null;
        ItemDefinition? item = null;
        var path = Path.Combine(project.Directory!, ".izzy", "items.json");
        try
        {
            if (File.Exists(path) && JsonNode.Parse(File.ReadAllText(path))?["items"] is JsonArray items)
                foreach (var entry in items.Reverse())
                    if ((string?)entry?["id"] is { } id && Catalog.Items.TryGetValue(id, out var made) && made.Manifest.Kind == ItemKind.Starter && entry["settings"] is JsonObject settings
                        && made.Manifest.Parameters.Any(p => p.Name == "Auth"))
                    {
                        item = made;
                        recorded = settings.Where(s => s.Value is JsonValue).ToDictionary(s => s.Key, s => (string)s.Value!, StringComparer.Ordinal);
                        break;
                    }
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException) { }
        if (item is null)
        {
            if (!Catalog.Items.TryGetValue("blazor", out item)) return null;
            var program = project.ReadFile(project.Host + "Program.cs") ?? "";
            var serverMode = program.Contains("AddInteractiveServerComponents(", StringComparison.Ordinal);
            var wasm = program.Contains("AddInteractiveWebAssemblyComponents(", StringComparison.Ordinal);
            var layout = project.ReadFile(project.Host + "Components/Layout/MainLayout.razor") ?? "";
            recorded = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["Interactivity"] = serverMode && wasm ? "Auto" : wasm ? "WebAssembly" : serverMode ? "Server" : "None",
                ["AllInteractive"] = project.LayoutInBrowser || (project.ReadFile(project.Host + "Components/App.razor") ?? "").Contains("<Routes @rendermode", StringComparison.Ordinal) ? "true" : "false",
                ["Nav"] = layout.Contains("<SiteNav", StringComparison.Ordinal) ? "Top" : "Sidebar",
                ["Empty"] = project.ReadFile(project.Host + "Components/Pages/Weather.razor") is null && (project.Client is null || project.ReadFile(project.Client + "Pages/Weather.razor") is null) ? "true" : "false",
                ["NoRestore"] = "true", ["KestrelHttpPort"] = "5000", ["KestrelHttpsPort"] = "7000", ["UserSecretsGuid"] = "00000000-0000-0000-0000-000000000000",
            };
        }
        var definition = item;
        var parameters = definition.Manifest.Parameters.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        var known = recorded!.Where(r => parameters.Contains(r.Key)).ToDictionary(r => r.Key, r => r.Value, StringComparer.Ordinal);
        return new Auth.Starter(known, settings =>
        {
            var given = settings.Where(s => parameters.Contains(s.Key)).ToDictionary(s => s.Key, s => s.Value, StringComparer.Ordinal);
            var made = Generator.Generate(definition, given, new ProjectInfo(project.Name, project.RootNamespace));
            var wasm = made.Creates.Any(c => c.Path.StartsWith(project.Name + ".Client/", StringComparison.Ordinal));
            var files = new Dictionary<string, FileCreate>(StringComparer.Ordinal);
            foreach (var c in made.Creates)
            {
                string? at = c.Path.StartsWith(project.Name + ".Client/", StringComparison.Ordinal)
                    ? project.Client is { } client ? client + c.Path[(project.Name.Length + 8)..] : null
                    : wasm && c.Path.StartsWith(project.Name + "/", StringComparison.Ordinal) ? project.Host + c.Path[(project.Name.Length + 1)..]
                    : wasm ? c.Path : project.Host + c.Path;
                if (at is not null) files[at] = c with { Path = at };
            }
            return files;
        });
    }

    // .izzy/items.json's record of the starter: its login settings as they are now.
    static void RecordAuth(string root, IReadOnlyDictionary<string, string> recorded)
    {
        var path = Path.Combine(root, ".izzy", "items.json");
        try
        {
            if (!File.Exists(path) || JsonNode.Parse(File.ReadAllText(path)) is not JsonObject doc || doc["items"] is not JsonArray items) return;
            var entry = items.LastOrDefault(i => i?["settings"]?["Auth"] is not null);
            if (entry?["settings"] is not JsonObject settings) return;
            foreach (var (key, value) in recorded) settings[key] = value;
            File.WriteAllText(path, doc.ToJsonString(Json) + "\n");
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or IOException) { }
    }

    // izzy new's --auth: what a kit fixed to Individual accounts refuses, and the provider's settings for Entra
    // and OpenID Connect (taken out, so the rest are the starter's).
    (Dictionary<string, string> Given, string? Secret) NewAuthSettings(ItemManifest manifest, Args args)
    {
        var auth = args.Options.LastOrDefault(o => o.Name == "auth").Value;
        if (auth is not null && manifest.Fixed.TryGetValue("Auth", out var fixedAuth) && !auth.Equals(fixedAuth as string, StringComparison.OrdinalIgnoreCase))
            throw new UsageException($"{manifest.Name} logs people in with Individual accounts: its team, roles and invites are written for them, so it takes no --auth {auth}. izzy auth add google (or microsoft, github) adds a login on top; izzy new starter blazor --auth {auth.ToLowerInvariant()} starts an app without the kit.");
        // Individual accounts' settings, for an app with no login: refused, not left out without a word.
        var login = auth ?? (manifest.Fixed.TryGetValue("Auth", out var fixedLogin) ? fixedLogin as string : null) ?? manifest.Parameters.FirstOrDefault(p => p.Name == "Auth")?.Default;
        if ("None".Equals(login, StringComparison.OrdinalIgnoreCase) && args.Options.FirstOrDefault(o => o.Name is "registration" or "passwords" or "confirm-email" or "two-factor") is { Name: { } individual })
            throw new UsageException($"--{individual} is a setting of Individual accounts, and {(auth is null ? "without --auth the app has no login" : "--auth none makes an app with no login")}. For accounts kept in the app, add --auth individual.");
        // As auth add has it: with no passwords, logging in by email confirms the address and is the second step.
        if (string.Equals(args.Options.LastOrDefault(o => o.Name == "passwords").Value, "false", StringComparison.OrdinalIgnoreCase)
            && args.Options.FirstOrDefault(o => o.Name is "confirm-email" or "two-factor") is { Name: { } refused })
            throw new UsageException($"--{refused} is for accounts with passwords. With --passwords false, logging in by email confirms the address, and the email is the second step.");
        var provider = auth?.ToLowerInvariant() switch { "entra" => "entra", "oidc" => "oidc", _ => null };
        var options = args.Options.Where(o => AuthOptions.Contains(o.Name) || o.Name == "client-secret-stdin").ToList();
        if (options.Count == 0) return ([], null);
        if (provider is null)
            throw new UsageException($"--{options[0].Name} is a setting of --auth entra or oidc. With Individual accounts, add Google, Microsoft or GitHub after: izzy auth add google --client-id … --client-secret-stdin.");
        var taken = new Args();
        foreach (var o in options) { taken.Options.Add(o); args.Options.Remove(o); }
        return AuthSettings(taken, Auth.Find(provider));
    }

    // izzy new --auth entra|oidc: the starter's files for it, then auth add's changes to the new app's files, in memory.
    Changeset NewAuth(Changeset changes, ProjectInfo project, string directory, Dictionary<string, string> given, string? secret, out Auth.Change? change)
    {
        change = null;
        var auth = changes.Settings.GetValueOrDefault("Auth");
        if (auth is not ("Entra" or "Oidc"))
        {
            if (given.Count > 0 || secret is not null)
                throw new UsageException("--client-id, --tenant-id, --authority and the other provider settings are for --auth entra or oidc. With Individual accounts, add Google, Microsoft or GitHub after: izzy auth add google --client-id … --client-secret-stdin.");
            return changes;
        }
        var files = changes.Creates.ToDictionary(c => c.Path, c => c, StringComparer.Ordinal);
        var wasm = files.Keys.Any(k => k.StartsWith(project.Name + ".Client/", StringComparison.Ordinal));
        var made = project with
        {
            Directory = directory, Host = wasm ? project.Name + "/" : "", Client = wasm ? project.Name + ".Client/" : null,
            ClientNamespace = wasm ? project.RootNamespace + ".Client" : null,
            ReadFile = path => files.TryGetValue(path, out var f) ? f.Text : null,
        };
        var state = Auth.Read(made, userSecrets);
        change = Auth.Add(state, Auth.Find(auth == "Entra" ? "entra" : "oidc"), given, secret, null, StarterFile, null, null, created: true);
        foreach (var insert in change.Changeset.Inserts)
        {
            var file = files[insert.Path];
            files[insert.Path] = file with { Text = file.Text![..insert.Offset] + insert.Text + file.Text[(insert.Offset + insert.Length)..] };
        }
        foreach (var create in change.Changeset.Creates) files[create.Path] = create;
        return new Changeset
        {
            Creates = [.. files.Values.OrderBy(c => c.Path, StringComparer.Ordinal)], Inserts = changes.Inserts, Packages = changes.Packages, Conflicts = changes.Conflicts,
            Warnings = [.. changes.Warnings, .. change.Changeset.Warnings], Settings = changes.Settings, Generated = changes.Generated, Restore = changes.Restore,
        };
    }

    // The Users page izzy add page users writes, when the app has it.
    static string? UsersPage(ProjectInfo project) => AppUsers.PageOf(project);

    // The emails appsettings.json's Users:Admins names.
    static List<string> Admins(ProjectInfo project) =>
        [.. (Auth.Settings.Get(project.ReadFile(project.Host + "appsettings.json") ?? "{}", "Users:Admins") ?? "")
            .Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)];

    // izzy auth: the providers, their settings (a secret only as set or not), the redirect URIs and the
    // settings as JSON Schema.
    int DescribeAuth(Args args)
    {
        Words(args, 2, "izzy auth [--project <path>] [--json]");
        var json = args.Switch("json");
        _projectFolder = args.Take("project");
        NoSettings(args);
        var project = AppProject();
        var state = Auth.Read(project, userSecrets);
        var policies = AppPolicies.Read(project);
        if (policies.Text is not null && !policies.ServerRegisters)
            state.Warnings.Add($"{project.Host}Program.cs doesn't call AddAppPolicies, so a page asking for one of {policies.Path}'s policies fails: builder.Services.AddAuthorization(options => options.AddAppPolicies()).");
        if (policies.Text is not null && policies.ClientRegisters is false && policies.Path.StartsWith(project.Client!, StringComparison.Ordinal))
            state.Warnings.Add($"{project.Client}Program.cs doesn't call AddAppPolicies, so pages and links running in the browser can't check the policies: builder.Services.AddAuthorizationCore(options => options.AddAppPolicies()).");
        if (state.Individual && policies.Policies.Any(p => p.Roles.Count > 0) && IdentityModel.Read(project, state.Program, IdentityModel.ContextOf(state.Program)) is { HasRoles: false } model)
            state.Warnings.Add($"{state.ProgramCs}'s AddIdentityCore has no .AddRoles<{model.RoleType}>(), so the accounts have no roles and the role policies let no one in.");
        JsonObject Provider(string id)
        {
            var p = Auth.Find(id);
            var settings = new JsonObject();
            foreach (var f in Auth.Fields.Where(f => f.Provider == id && f.Key is not null && !f.Secret)) settings[f.Name] = state.Values.GetValueOrDefault(f.Key!);
            var secret = Auth.Fields.FirstOrDefault(f => f.Provider == id && f.Secret);
            return new JsonObject
            {
                ["id"] = p.Id, ["title"] = p.Title, ["kind"] = p.Kind,
                ["package"] = p.Package,
                ["settings"] = settings,
                ["secret"] = secret is null ? null : new JsonObject { ["key"] = secret.Key, ["set"] = state.SecretsSet.Contains(secret.Key!), ["environment"] = secret.Key!.Replace(":", "__", StringComparison.Ordinal) },
                ["redirectUris"] = new JsonArray([.. Auth.RedirectUris(state, p).Select(u => (JsonNode)u)]),
                ["registerAt"] = p.RegisterAt.Length > 0 ? p.RegisterAt : null,
            };
        }
        var uses = json ? AppPolicies.Uses(policies, policies.Policies) : null;
        if (json)
        {
            Print(new JsonObject
            {
                ["version"] = Generator.IzzyBlazorVersion,
                ["project"] = new JsonObject { ["name"] = project.Name, ["folder"] = project.Directory, ["server"] = project.Host, ["client"] = project.Client },
                ["providers"] = new JsonArray([.. state.Active.Select(a => (JsonNode)Provider(a))]),
                ["individual"] = !state.Individual ? null : new JsonObject
                {
                    ["registration"] = state.Registration, ["passwords"] = !state.EmailLogin, ["confirmEmail"] = state.ConfirmEmail, ["twoFactor"] = state.TwoFactor, ["passkeys"] = state.Passkeys,
                },
                ["devUrl"] = state.DevUrl,
                ["forwardedHeaders"] = state.ForwardedHeaders,
                ["authStateSerialization"] = state.UsesWebAssembly ? state.Serialization : null,
                ["userSecrets"] = new JsonObject { ["id"] = state.SecretsId, ["path"] = state.SecretsPath, ["exists"] = state.SecretsPath is { } sp && File.Exists(sp) },
                ["settings"] = Auth.Schema(state),
                // The Users page (izzy add page users) and who Users:Admins makes an Admin.
                ["users"] = UsersPage(project) is { } page ? new JsonObject
                {
                    ["page"] = page, ["route"] = "/" + AppUsers.Route,
                    ["admins"] = new JsonArray([.. Admins(project).Select(a => (JsonNode)a)]),
                } : null,
                // Who may open what: the app's policies, for add page --access and set --access.
                ["policies"] = new JsonArray([.. policies.Policies.Select(p => (JsonNode)PolicyJson(policies, p, uses![p.Name]))]),
                // The roles izzy user set --role takes.
                ["roles"] = RolesJson(policies),
                ["policiesFile"] = policies.Text is null ? null : new JsonObject
                {
                    ["path"] = policies.Path, ["namespace"] = policies.Namespace, ["server"] = policies.ServerRegisters, ["client"] = policies.ClientRegisters,
                },
                ["warnings"] = new JsonArray([.. state.Warnings.Select(w => (JsonNode)w)]),
                ["warningsDetail"] = WarningDetails.Of(state.Warnings),
            });
            return 0;
        }
        output.WriteLine($"{project.Name} ({project.Host}{project.Name}.csproj)");
        string Row(string title, string value) => $"  {title,-12}{value}";
        output.WriteLine(Row("Login", state.Active.Count == 0 ? "(none)" : string.Join(", ", state.Active.Select(a => Auth.Find(a).Title))));
        if (state.Individual)
            output.WriteLine(Row("Accounts", string.Join(", ", state.EmailLogin ? new[]
            {
                "no passwords: a link or code by email",
                state.Registration ? "the first login makes the account" : "accounts made for people",
                state.Passkeys ? "passkeys" : "no passkeys",
            } : new[]
            {
                state.Registration ? "people register" : "no Register page",
                state.ConfirmEmail is false ? "no email confirmation" : "email confirmed before login",
                state.TwoFactor ? "two-factor linked" : "no two-factor",
                state.Passkeys ? "passkeys" : "no passkeys",
            })));
        foreach (var id in state.Active.Where(a => a != "individual"))
        {
            var p = Auth.Find(id);
            var values = Auth.Fields.Where(f => f.Provider == id && f.Key is not null && !f.Secret).Select(f => $"{f.Name} {(state.Values.GetValueOrDefault(f.Key!) is { Length: > 0 } v ? f.IsSet(v) ? v : v + " (a placeholder)" : "(not set)")}");
            var secret = Auth.Fields.FirstOrDefault(f => f.Provider == id && f.Secret);
            output.WriteLine(Row(p.Id == "microsoft" ? "Microsoft" : p.Title.Split(' ')[0], string.Join(", ", values) + (secret is null ? "" : state.SecretsSet.Contains(secret.Key!) ? ", secret in user secrets" : ", no secret in user secrets")));
            foreach (var uri in Auth.RedirectUris(state, p).Take(1)) output.WriteLine(Row("", $"redirect URI {uri}"));
        }
        if (UsersPage(project) is not null)
        {
            var admins = Admins(project);
            output.WriteLine(Row("Users", $"/{AppUsers.Route}, Admins from Users:Admins: {(admins.Count == 0 ? "(none named)" : string.Join(", ", admins))}"));
        }
        foreach (var (p, i) in policies.Policies.Select((p, i) => (p, i)))
            output.WriteLine(Row(i == 0 ? "Policies" : "", $"{p.Name}: {AppPolicies.Describe(p)}"));
        if (policies.Policies.Count > 0) output.WriteLine(Row("", $"in {policies.Path}"));
        output.WriteLine();
        if (state.Active.Count > 0)
            output.WriteLine(policies.Policies.Count == 0
                ? "izzy policy add <Name> --role <Role> adds a policy; izzy add page --access Authenticated puts a page behind login."
                : "izzy add page --access <Policy> (or set <file> --access) lets only its people open a page; izzy policy add adds another.");
        output.WriteLine(state.Active.Count == 0
            ? "izzy auth add individual|entra|oidc adds login."
            : state.Individual ? "izzy auth add google|microsoft|github --client-id <id> --client-secret-stdin adds a login." : $"izzy auth add {state.Active[0]} --<setting> <value> changes its settings.");
        foreach (var warning in state.Warnings) error.WriteLine($"warning: {warning}");
        return 0;
    }
}
