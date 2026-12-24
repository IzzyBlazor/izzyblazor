using System.Text.RegularExpressions;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

/// <summary>
/// izzy add page roles (Pro): roles and their permissions, edited in the app. The catalog's roles item is the pages
/// (K4, K4b), RoleAdmin and the one-time seed; this writes what depends on the app: Policies.cs as permissions
/// (<see cref="AppPolicies.ToPermissions"/>: its role lists become the seed), the ManageUsers permission the pages
/// ask for, Security/Roles.cs (Admin), Program.cs's lines (Identity's roles, RoleAdmin, the permissions added on
/// each request, the seed after Build) and the nav link.
/// </summary>
static class AppRoles
{
    /// <summary>The permission the pages ask for, the Users page's too.</summary>
    public const string Policy = "ManageUsers";

    /// <summary>Where the roles are, from the server project's folder, and their address.</summary>
    public const string Page = "Components/Pages/Admin/RoleList.razor", Route = "admin/roles";

    const string Admin = "Admin";

    /// <summary>What add page roles does: the changeset, what to tell the person, and the item's own files (for .izzy/items.json).</summary>
    public sealed record Change(Changeset Changeset, List<string> Notes, List<string> ItemFiles);

    public static Change Add(ProjectInfo project, Auth.State auth, ItemDefinition item)
    {
        if (!auth.Individual)
            throw new UsageException(auth.Entra || auth.Oidc
                ? $"{project.Name} logs people in with {(auth.Entra ? "Microsoft Entra ID" : "OpenID Connect")}, whose roles are the provider's: give them there, and izzy policy add --role makes pages ask for them. The Roles page is for Individual accounts."
                : $"{project.Name} doesn't log people in, so there are no roles to give. izzy auth add individual adds accounts first.");
        var policies = AppPolicies.Read(project);
        if (policies.RoleList || policies.RoleConstants.Count > 0)
            throw new UsageException($"{policies.Path} keeps the app's roles and who has them (the CRM kit's), and the app has its own screen for them. izzy add page roles is for an app whose policies izzy keeps.");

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

        // The permission the pages ask for: Admin. One the app has already, as a rule of roles, becomes a permission
        // with the rest; one with another rule couldn't be given on the page.
        if (policies.Find(Policy) is { } existing)
        {
            if (!policies.Permissions && (existing.Authenticated || existing.Claims.Count > 0 || !existing.Roles.Contains(Admin)))
                throw new UsageException($"{policies.Path} has {existing.Name} already, as {AppPolicies.Describe(existing)}. The Roles page asks for it, and whoever has it can change any role: make it the Admin role (policy.RequireRole(\"Admin\")), then run izzy add page roles again.");
        }
        else Apply(AppPolicies.Add(policies, auth, Policy, [Admin], false, [], "Manage users and their roles."));
        policies = AppPolicies.Read(overlay);

        // Policies.cs as permissions; its role lists, given once.
        List<(string Role, string Permission)> seed = [];
        if (AppPolicies.ToPermissions(policies) is var (converted, given, kept))
        {
            Write(policies.Path, converted);
            seed = given;
            if (kept.Count > 0)
                notes.Add($"{string.Join(", ", kept)} {(kept.Count == 1 ? "asks" : "ask")} for more than roles (logged in, or a claim), so {(kept.Count == 1 ? "it keeps its rule" : "they keep their rules")} in {policies.Path} and {(kept.Count == 1 ? "isn't" : "aren't")} on the Roles page.");
            policies = AppPolicies.Read(overlay);
        }

        // Pages izzy add crud made before: their model's permissions, for the Roles page's Records table, and the
        // lines that put the pages behind View. Generators run once, so their add, edit and delete stay as they are.
        foreach (var (prefix, record, actions, pages) in Crud.Unchecked(overlay))
        {
            var added = new List<string>();
            Write(policies.Path, AppPolicies.WithRecordPermissions(policies, prefix, record, actions, added));
            policies = AppPolicies.Read(overlay);
            if (added.Count == 0) continue;
            var lines = pages.Select(p => $"  izzy set {p} --access {prefix}.View").ToList();
            notes.Add($"The pages for {record.ToLowerInvariant()} were made before the Roles page, so they ask for none of its permissions. {Words(added)} {(added.Count == 1 ? "is" : "are")} in {policies.Path} now, for Admin and the roles you give {(added.Count == 1 ? "it" : "them")}."
                + (lines.Count > 0 ? $" To put the pages behind {prefix}.View:\n{string.Join("\n", lines)}" : "")
                + (actions.Count > 1 ? $"\nTheir {Words(actions.Skip(1))} {(actions.Count == 2 ? "button shows" : "buttons show")} to anyone who can open them: check {Words(actions.Skip(1).Select(a => $"{prefix}.{a}"))} there by hand, as pages izzy add crud makes now do." : ""));
        }

        // The roles file, with Admin: the pages name Roles.Admin.
        var rolesPath = AppUsers.RolesPath(policies.Path);
        var wanted = new[] { Admin }.Concat(seed.Select(g => g.Role)).Distinct(StringComparer.Ordinal).ToList();
        Write(rolesPath, Text(rolesPath) is { } roles
            ? AppUsers.WithRoles(roles, [Admin]) ?? throw new UsageException(AppUsers.Unreadable(rolesPath))
            : AppUsers.RolesFile(policies.Namespace, wanted));

        // Program.cs: Identity's roles, the login made again on each request, the pages' service and the seed.
        var programCs = project.Host + "Program.cs";
        var program = Text(programCs)!;
        var before = program;
        program = AppPolicies.AddIdentityRoles(project, program, programCs, warnings);
        var model = IdentityModel.Read(project, program, IdentityModel.ContextOf(program));
        if (!Regex.IsMatch(program, @"AddScoped<\s*([\w.]+\.)?RoleAdmin\s*>"))
            program = Auth.Code.BeforeBuild(program,
            [
                "// The Roles pages' service, and each person's permissions added on every request from their roles, kept",
                "// out of the login cookie (Admin/RoleAdmin.cs, Admin/PermissionClaims.cs; izzy add page roles).",
                "builder.Services.AddScoped<RoleAdmin>();",
                "builder.Services.AddPermissionClaims();",
                // A member's login names their roles: renamed, it's made again from the next request, so the old
                // name can't pick up the grants of a new role given it.
                .. program.Contains("SecurityStampValidatorOptions", StringComparison.Ordinal) ? [] : AppUsers.EveryRequest,
            ], programCs);
        if (!program.Contains("PermissionSeed.ApplyAsync", StringComparison.Ordinal))
            program = Auth.Code.AfterBuild(program, "await PermissionSeed.ApplyAsync(app.Services); // who had each permission before the Roles page, once");
        if (program != before) Write(programCs, Auth.Code.Usings(program, [project.RootNamespace + ".Admin"]));

        // The nav link, for those with the permission.
        var menu = Pages.Nav(project);
        var (navFile, nav) = menu;
        nav = nav is null ? null : Text(navFile);
        if (nav is null)
            notes.Add(Pages.NoMenuNote(project, navFile, Route, Policy));
        else if (!Regex.IsMatch(nav, $@"<NavItem\b[^>]*\bHref=""/?{Regex.Escape(Route)}""", RegexOptions.IgnoreCase))
        {
            var policy = policies.Find(Policy)!;
            var attribute = AppPolicies.NavAttribute(new AppPolicies.Access("Policy", policy), policies, navFile);
            if (AppPolicies.WithoutNavPolicy(project) is { } old)
            {
                attribute = "";
                warnings.Add(AppPolicies.NavPolicyLeftOff(old, Policy, Route));
            }
            if (AppUsers.NavLink(nav, menu.Anchor, Route, "Lucide.Shield", "Roles", attribute) is { } linked) Write(navFile, linked);
            else notes.Add($"izzy couldn't find where {navFile}'s links end, so no link was added: link to /{Route} with Policy=\"@Policies.{Policy}\".");
        }

        // The item's own files, with the app's names.
        var userType = model.UserType;
        var userNamespace = userType == "IdentityUser" ? "Microsoft.AspNetCore.Identity" : AppUsers.Namespace(project, userType) ?? project.RootNamespace + ".Data";
        var tokens = new Dictionary<string, string>(project.Tokens)
        {
            ["UserType"] = userType,
            ["UserNamespace"] = userNamespace,
            ["RoleType"] = model.RoleTypeFor($"using {userNamespace};"),
            ["SecurityNamespace"] = policies.Namespace,
            ["SeedGrants"] = string.Join("\n", seed.Select(g => $"        ({Quoted(g.Role)}, {Quoted(g.Permission)}),")),
        };
        var facts = new Dictionary<string, object>(project.Facts) { ["HeaderCrumbs"] = AppUsers.HeaderCrumbs(overlay) };
        var generated = Generator.Generate(item, new Dictionary<string, string> { ["AuditLog"] = AppAuditLog.In(overlay) ? "true" : "false" }, project with { Tokens = tokens, Facts = facts });

        foreach (var mine in generated.Conflicts) notes.Add($"{mine} is there already, with your changes: izzy kept it.");
        var creates = generated.Creates.Where(c => project.ReadFile(c.Path) is null).ToList();
        var inserts = new List<TextInsert>(generated.Inserts);
        foreach (var (path, text) in texts.OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            if (originals[path] is not { } original) creates.Add(new FileCreate(path, text, null));
            else if (original != text) inserts.Add(AppSettings.Replace(path, original, text));
        }

        if (seed.Count > 0)
            notes.Add($"{policies.Path}'s policies are permissions now. Who had each ({string.Join(", ", seed.Select(g => g.Role).Distinct())}) is given it once, at the app's next start (Admin/PermissionSeed.cs); after that, change it at /{Route}.");
        notes.Add($"The roles are at /{Route}, for the Admin role (Policies.{Policy}). Admin has every permission; izzy policy add adds one, which you tick there for the other roles.");
        return new Change(new Changeset
        {
            Creates = [.. creates.OrderBy(c => c.Path, StringComparer.Ordinal)], Inserts = inserts, Packages = generated.Packages, Conflicts = [],
            Warnings = [.. warnings, .. generated.Warnings],
        }, notes, [.. generated.Creates.Select(c => c.Path).Concat(generated.Conflicts).Distinct().Order(StringComparer.Ordinal)]);

        void Apply(AppPolicies.Change change)
        {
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
    }

    // "Add, Edit and Delete".
    static string Words(IEnumerable<string> actions) => actions.ToList() is var list && list.Count > 1 ? string.Join(", ", list[..^1]) + " and " + list[^1] : string.Join("", list);

    static string Quoted(string text) => "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
