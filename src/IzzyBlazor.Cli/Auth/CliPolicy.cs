using System.Text.Json.Nodes;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

// izzy policy, policy add, set, remove and rename, and izzy set --access.
sealed partial class Cli
{
    // izzy policy add Admin --role Admin
    int AddPolicy(Args args)
    {
        const string usage = "izzy policy add <Name> [--role <Role> ...] [--authenticated [true|false]] [--claim <type>[=<value>] ...] [--description <text>] [--project <path>] [--dry-run] [--diff] [--json]";
        Words(args, 3, usage);
        _projectFolder = args.Take("project");
        var (roles, authenticated, claims) = PolicyRule(args);
        var description = args.Take("description");
        var flags = Flags(args);
        NoSettings(args);
        var project = AppProject();
        var change = AppPolicies.Add(AppPolicies.Read(project), Auth.Read(project, userSecrets), args.Words[2], roles ?? [], authenticated ?? false, claims ?? [], description);
        return PolicyChanged(change, project, flags);
    }

    // izzy policy set Admin --role Admin --role Owner: the rule replaced by the one given.
    int SetPolicy(Args args)
    {
        const string usage = "izzy policy set <Name> [--role <Role> ...] [--authenticated true|false] [--claim <type>[=<value>] ...] [--description <text>] [--project <path>] [--dry-run] [--diff] [--json]";
        Words(args, 3, usage);
        _projectFolder = args.Take("project");
        var (roles, authenticated, claims) = PolicyRule(args);
        var description = args.Take("description");
        var flags = Flags(args);
        NoSettings(args);
        var project = AppProject();
        var change = AppPolicies.Set(AppPolicies.Read(project), Auth.Read(project, userSecrets), args.Words[2], roles, authenticated, claims, description);
        return PolicyChanged(change, project, flags);
    }

    // izzy policy rename Admin --to Admins
    int RenamePolicy(Args args)
    {
        const string usage = "izzy policy rename <Name> --to <New name> [--project <path>] [--dry-run] [--diff] [--json]";
        Words(args, 3, usage);
        _projectFolder = args.Take("project");
        var to = args.Take("to") ?? throw new UsageException($"Give the new name with --to. Usage: {usage}");
        var flags = Flags(args);
        NoSettings(args);
        var project = AppProject();
        return PolicyChanged(AppPolicies.Rename(AppPolicies.Read(project), args.Words[2], to.Trim()), project, flags);
    }

    // izzy policy remove Admin: refused, exit 7, while the app names it.
    int RemovePolicy(Args args)
    {
        const string usage = "izzy policy remove <Name> [--project <path>] [--dry-run] [--diff] [--json]";
        Words(args, 3, usage);
        _projectFolder = args.Take("project");
        var flags = Flags(args);
        NoSettings(args);
        var project = AppProject();
        AppPolicies.Change change;
        try
        {
            change = AppPolicies.Remove(AppPolicies.Read(project), args.Words[2]);
        }
        catch (AppPolicies.InUseException e)
        {
            // As color remove: its own exit code, and with --json the places, so a front end can offer them.
            if (flags.Json)
                Print(new JsonObject
                {
                    ["removed"] = false, ["reason"] = "in-use", ["message"] = e.Message,
                    ["uses"] = new JsonArray([.. e.Uses.Select(UseJson)]),
                });
            error.WriteLine(e.Message);
            return 7;
        }
        return PolicyChanged(change, project, flags);
    }

    // --role (once per role, or a comma list), --authenticated [true|false] and --claim: null when not given.
    static (List<string>? Roles, bool? Authenticated, List<(string, string?)>? Claims) PolicyRule(Args args)
    {
        List<string>? roles = null;
        while (args.Take("role") is { } role) (roles ??= []).AddRange(role.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        List<(string, string?)>? claims = null;
        while (args.Take("claim") is { } claim)
        {
            var equals = claim.IndexOf('=');
            (claims ??= []).Add(equals < 0 ? (claim.Trim(), null) : (claim[..equals].Trim(), claim[(equals + 1)..].Trim()));
        }
        bool? authenticated = null;
        foreach (var (_, value) in args.Options.Where(o => o.Name == "authenticated"))
            authenticated = value is null || value.Equals("true", StringComparison.OrdinalIgnoreCase) ? true
                : value.Equals("false", StringComparison.OrdinalIgnoreCase) ? false
                : throw new UsageException($"--authenticated is true or false, not \"{value}\".");
        args.Options.RemoveAll(o => o.Name == "authenticated");
        return (roles, authenticated, claims);
    }

    // A policy command's changeset, previewed or written, with the policy's name and the notes.
    int PolicyChanged(AppPolicies.Change change, ProjectInfo project, (bool Json, bool DryRun, bool Diff, bool Overwrite) flags)
    {
        var changes = change.Changeset;
        Expect(changes);
        var write = !flags.DryRun;
        if (flags.Diff && !flags.Json) _data.Write(MaskedDiff(changes, project));
        if (flags.Json)
        {
            var json = ChangesetJson(changes, write);
            json["policy"] = change.Name;
            json["notes"] = new JsonArray([.. change.Notes.Select(n => (JsonNode)n)]);
            Print(json);
        }
        foreach (var warning in changes.Warnings) error.WriteLine($"warning: {warning}");
        if (changes.Creates.Count == 0 && changes.Inserts.Count == 0 && changes.Deletes.Count == 0 && changes.Packages.Count == 0)
        {
            if (!flags.Json) output.WriteLine($"Nothing to change: {change.Name} is like that already.");
            return 0;
        }
        if (!write)
        {
            if (!flags.Json && !flags.Diff) Summary(changes, "Would create", "Would change", "Would add package");
            return 0;
        }
        ChangesetWriter.Apply(changes, project.Directory!);
        if (flags.Json) return 0;
        Summary(changes, "Created", "Changed", "Added package");
        foreach (var note in change.Notes) output.WriteLine(note);
        return 0;
    }

    static JsonNode UseJson(AppPolicies.Use u) => new JsonObject
    {
        ["path"] = u.Path, ["line"] = u.Line, ["column"] = u.Column, ["kind"] = u.Kind, ["route"] = u.Route, ["text"] = u.Text,
    };

    /// <summary>A policy as policy --json and auth --json give it: its rule, where it's declared and where it's used.</summary>
    static JsonObject PolicyJson(AppPolicies.State state, AppPolicies.Policy p, IReadOnlyList<AppPolicies.Use> uses) => new()
    {
        ["name"] = p.Name, ["value"] = p.Value, ["summary"] = p.Summary,
        ["roles"] = new JsonArray([.. p.Roles.Select(r => (JsonNode)r)]),
        ["authenticated"] = p.Authenticated,
        ["claims"] = new JsonArray([.. p.Claims.Select(c => (JsonNode)new JsonObject { ["type"] = c.Type, ["values"] = new JsonArray([.. c.Values.Select(v => (JsonNode)v)]) })]),
        ["rule"] = AppPolicies.Describe(p),
        // A permission (the Roles page's): roles are given it there, not by a rule.
        ["permission"] = state.Permissions,
        ["path"] = state.Path, ["line"] = p.Line,
        ["uses"] = new JsonArray([.. uses.Select(UseJson)]),
    };

    /// <summary>The roles user set --role takes, for policy --json and auth --json.</summary>
    static JsonArray RolesJson(AppPolicies.State state) =>
        [.. AppPolicies.KnownRoles(state).Select(r => (JsonNode)new JsonObject { ["name"] = r.Name, ["source"] = r.Source, ["path"] = r.Path })];

    /// <summary>policy add's settings (policy set's with <paramref name="set"/>) as JSON Schema, for a form: Role and Claim once per value.</summary>
    static JsonObject PolicySchema(AppPolicies.State state, bool set)
    {
        JsonObject Setting(string option, string title, string type, string description)
        {
            var o = new JsonObject { ["type"] = type, ["x-option"] = option, ["title"] = title, ["description"] = description };
            return o;
        }
        var name = Setting("", "Name", "string", set
            ? "The policy to change."
            : "A C# name, such as Admin or EditOrders: Policies.<Name>, which pages and nav links name. Not Everyone, Authenticated or one of the app's policies.");
        name["x-positional"] = true;
        name["x-priority"] = "important";
        if (set) name["enum"] = new JsonArray([.. state.Policies.Where(p => !p.Name.Contains('.')).Select(p => (JsonNode)p.Name)]);
        else name["pattern"] = "^[A-Z][A-Za-z0-9_]*$";
        var role = Setting("role", "Roles", "array", "Roles that have it; any of them will do. " + (state.RoleList ? "The app's roles (Security.Roles)." : "A new one is added to the app's roles."));
        role["items"] = new JsonObject { ["type"] = "string", ["x-suggestions"] = new JsonArray([.. AppPolicies.KnownRoles(state).Select(r => (JsonNode)r.Name)]) };
        var authenticated = Setting("authenticated", "Anyone logged in", "boolean", "Lets in anyone logged in. --authenticated alone is true.");
        authenticated["default"] = false;
        var claim = Setting("claim", "Claims", "array", "Claims it asks for, each <type> (any value) or <type>=<value>, such as department=Sales; the values of one type are any of them.");
        claim["items"] = new JsonObject { ["type"] = "string", ["pattern"] = "^[^=\"\\\\]+(=[^\"\\\\]*)?$" };
        var description = Setting("description", "Description", "string", "What it lets people do, in a sentence: the constant's summary. Empty: izzy writes one from the rule.");
        var properties = new JsonObject { ["Name"] = name };
        // The CRM kit's policies are lists of roles; permissions are given on the Roles page.
        if (!state.Permissions)
        {
            properties["Role"] = role;
            if (!state.RoleList)
            {
                properties["Authenticated"] = authenticated;
                properties["Claim"] = claim;
            }
        }
        properties["Description"] = description;
        // At least one of each list: who has it. Left out by policy set, the rule stays.
        string[] who = [.. new[] { "Role", "Authenticated", "Claim" }.Where(properties.ContainsKey)];
        var schema = new JsonObject
        {
            ["$schema"] = "https://json-schema.org/draft/2020-12/schema",
            ["type"] = "object",
            ["required"] = new JsonArray("Name"),
            ["properties"] = properties,
            ["x-rule"] = set ? "Role, Authenticated and Claim given together are the whole new rule; left out, the rule stays." : "Give Role, Authenticated or Claim: who has it.",
        };
        if (!set && who.Length > 0) schema["x-one-of"] = new JsonArray(new JsonArray([.. who.Select(w => (JsonNode)w)]));
        return schema;
    }

    // izzy policy: the app's policies, each with who has it and where it's used, the roles, and policy add's settings.
    int ListPolicies(Args args)
    {
        Words(args, 2, "izzy policy [list] [--project <path>] [--json]");
        var json = args.Switch("json");
        _projectFolder = args.Take("project");
        NoSettings(args);
        var project = AppProject();
        var policies = AppPolicies.Read(project);
        var uses = AppPolicies.Uses(policies, policies.Policies);
        if (json)
        {
            Print(new JsonObject
            {
                ["version"] = Generator.IzzyBlazorVersion,
                ["project"] = new JsonObject { ["name"] = project.Name, ["folder"] = project.Directory, ["server"] = project.Host },
                ["path"] = policies.Text is not null ? policies.Path : null,
                ["permissions"] = policies.Permissions,
                ["policies"] = new JsonArray([.. policies.Policies.Select(p => (JsonNode)PolicyJson(policies, p, uses[p.Name]))]),
                ["roles"] = RolesJson(policies),
                ["settings"] = PolicySchema(policies, set: false),
            });
            return 0;
        }
        if (policies.Policies.Count == 0)
        {
            output.WriteLine($"{project.Name} has no policies. izzy policy add <Name> --role <Role> adds one.");
            return 0;
        }
        foreach (var p in policies.Policies)
        {
            var pages = uses[p.Name].Count(u => u.Kind == "page");
            var parts = uses[p.Name].Count - pages;
            output.WriteLine($"  {p.Name,-20}{AppPolicies.Describe(p)}" + (pages + parts == 0 ? ", not used" : $", {Count(pages, "page")}{(parts > 0 ? $" and {Count(parts, "other place")}" : "")}"));
        }
        output.WriteLine();
        output.WriteLine($"In {policies.Path}. izzy policy add <Name> adds one, policy set changes its rule; izzy set <page> --access <Policy> puts a page behind it.");
        return 0;

        static string Count(int n, string what) => $"{n} {what}{(n == 1 ? "" : "s")}";
    }

    // izzy policy add|set --help --json: the settings, as color add's, so a form follows izzy.
    int DescribePolicy(Args args, bool set)
    {
        var json = args.Switch("json");
        args.Switch("help");
        _projectFolder = args.Take("project");
        NoSettings(args);
        var policies = AppPolicies.Read(AppProject());
        var schema = PolicySchema(policies, set);
        if (!json)
        {
            output.WriteLine(Commands.HelpFor(set ? "policy set" : "policy add") ?? "");
            return 0;
        }
        Print(new JsonObject
        {
            ["id"] = "policy", ["name"] = "Policy", ["kind"] = "policy", ["tier"] = "free",
            ["summary"] = set ? "Changes a policy's rule or description." : "An authorization policy: a name pages and nav links ask for, and who has it.",
            ["parameters"] = schema,
        });
        return 0;
    }

    // izzy set Components/Pages/Reports.razor --access Admin
    int SetPage(Args args)
    {
        const string usage = "izzy set <file> --access Everyone|Authenticated|<Policy> [--project <path>] [--dry-run] [--diff] [--json]";
        Words(args, 3, usage);
        _projectFolder = args.Take("project");
        var given = args.Take("access") ?? throw new UsageException($"Say who may open the page. Usage: {usage}");
        var flags = Flags(args);
        NoSettings(args);
        var project = AppProject();
        var path = PagePath(project, args.Words[2]);
        var page = project.ReadFile(path) ?? throw new UsageException($"{path} isn't in the project. Give its path from the project's folder, such as Components/Pages/Home.razor.");
        var state = AppPolicies.Read(project);
        var access = AppPolicies.Parse(given, state, Crud.SignsIn(project.ReadFile(project.Host + "Program.cs") ?? ""));
        var changes = AppPolicies.SetPage(path, page, access, state, AppPolicies.HasFallback(project), []);
        if (changes.Inserts.Count == 0)
        {
            Expect(changes);
            if (flags.Json) Print(ChangesetJson(changes, !flags.DryRun));
            else output.WriteLine($"Nothing to change: {path} is open to {(access.Kind == "Policy" ? "people with " + access.Shown : access.Kind == "Everyone" ? "everyone" : "anyone logged in")} already.");
            return 0;
        }
        return Edited(changes, project, flags, stdin: false);
    }

    // A page's file as given: from the app's folder, the server project's, or the .Client project's.
    static string PagePath(ProjectInfo project, string given)
    {
        var path = given.Replace('\\', '/').TrimStart('.', '/');
        if (Path.IsPathRooted(given)) path = Path.GetRelativePath(project.Directory!, Path.GetFullPath(given)).Replace('\\', '/');
        if (!path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase)) throw new UsageException($"--access and --route are a page's: give its .razor file, such as Components/Pages/Reports.razor, not \"{given}\".");
        foreach (var candidate in new[] { path, project.Host + path, project.Client is { } c ? c + path : null }.OfType<string>())
            if (project.ReadFile(candidate) is not null) return candidate;
        throw new UsageException($"{given} isn't in the project. Give its path from the project's folder, such as Components/Pages/Home.razor.");
    }
}
