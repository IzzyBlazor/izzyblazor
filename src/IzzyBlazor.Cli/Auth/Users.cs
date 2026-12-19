using System.Text.RegularExpressions;
using IzzyBlazor.Generation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IzzyBlazor.Cli;

/// <summary>
/// izzy add page users (and izzy new … --users), Pro: the Users pages, for Individual accounts, in grid or pages mode.
/// The catalog's users item is the pages, their dialogs and the services behind them; this writes what depends on the app: the roles
/// (Security/Roles.cs, beside the policies file), the ManageUsers policy the page asks for, Program.cs's lines
/// (Identity's roles, the factory that makes the configured Admins Admins, the service), appsettings.json's
/// Users:Admins and the nav link. A role is the app's when it's in Roles.All, so izzy policy add --role puts its
/// roles there too once the file exists.
/// </summary>
static class AppUsers
{
    /// <summary>
    /// Whether the app's layout shows a page's breadcrumbs in its header (the admin kit's and the CRM kit's
    /// Components/Layout/PageCrumbs.razor): the admin pages then put theirs there, as the kit's own pages do,
    /// rather than above their titles.
    /// </summary>
    public static bool HeaderCrumbs(ProjectInfo project) => project.ReadFile(project.Host + "Components/Layout/PageCrumbs.razor") is not null;

    /// <summary>The policy the page asks for.</summary>
    public const string Policy = "ManageUsers";

    /// <summary>Grid mode's page, from the server project's folder (PageOf finds either mode's), and the address.</summary>
    public const string Page = "Components/Pages/Admin/Users.razor", Route = "admin/users";

    const string Admin = "Admin";

    /// <summary>What add page users does: the changeset, what to tell the person, and the item's own files (for .izzy/items.json).</summary>
    public sealed record Change(Changeset Changeset, List<string> Notes, List<string> ItemFiles);

    /// <summary>Pages mode's list, whose being there says which mode the app's Users pages are.</summary>
    public const string PagesList = "Components/Pages/Admin/UserList.razor";

    /// <summary>
    /// The mode the app's Users pages were made in: Pages, Grid, or null when it has none. A Pages-mode app has no
    /// Users.razor, a Grid-mode app no UserList.razor.
    /// </summary>
    public static string? ModeOf(ProjectInfo project) =>
        project.ReadFile(project.Host + PagesList) is not null ? "Pages"
        : project.ReadFile(project.Host + Page) is not null ? "Grid"
        : null;

    /// <summary>The app's Users list page from the solution's folder (Users.razor in Grid mode, UserList.razor in Pages), or null when it has none.</summary>
    public static string? PageOf(ProjectInfo project) => ModeOf(project) switch
    {
        "Pages" => project.Host + PagesList,
        "Grid" => project.Host + Page,
        _ => null,
    };

    /// <summary>
    /// Program.cs's lines that check a login against the database on every request, not every half hour: a role
    /// given or taken, or renamed on the Roles page, counts from the person's next page.
    /// </summary>
    internal static readonly string[] EveryRequest =
    [
        "// A login is checked against the database on every request, so a role given, taken or renamed counts at once.",
        "builder.Services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.Zero);",
    ];

    /// <summary>
    /// What to tell someone adding <paramref name="feature"/> ("the audit log" or "email") to an app whose Users pages
    /// were made without it, or null. The pages take it in only when they're made (generators run once).
    /// </summary>
    public static string? MadeWithout(ProjectInfo project, string feature)
    {
        // The Users pages' own: the CRM kit has a UserAdmin.cs of its own, but no UserEmails.cs.
        if (project.ReadFile(project.Host + "Admin/UserEmails.cs") is not { } emails) return null;
        if (feature == "email")
            return emails.Contains("EmailSender sender", StringComparison.Ordinal) ? null
                : "The Users pages were made before email, so they still show invite and reset links to hand over. To email them, delete Admin/UserEmails.cs and run izzy add page users again: it's made again to send through Email/EmailSender.cs, and your other files stay as they are.";
        var admin = project.ReadFile(project.Host + "Admin/UserAdmin.cs");
        return admin is null || admin.Contains("audit.RecordAsync", StringComparison.Ordinal) ? null
            : "The Users pages were made before the audit log, so their account actions aren't in it and a person has no Recent activity: record each in Admin/UserAdmin.cs with Audit.RecordAsync (Auditing/Audit.cs), or, if you haven't changed the Users pages, delete them and run izzy add page users again.";
    }

    /// <summary>
    /// The page and everything it needs, for an app with Individual accounts. <paramref name="admins"/> are emails
    /// to add to Users:Admins. The item's files the app has already are kept as they are, so a run to name another
    /// Admin leaves a page you've changed alone.
    /// </summary>
    public static Change Add(ProjectInfo project, Auth.State auth, ItemDefinition item, IReadOnlyList<string> admins, string? mode = null)
    {
        // One mode for good: the other's files beside these would answer the same address.
        var had = ModeOf(project);
        if (had is not null && mode is not null && mode != had)
            throw new UsageException($"{project.Name}'s Users pages are {had} mode ({(had == "Pages" ? project.Host + PagesList + " and the pages beside it" : project.Host + Page + " and its dialogs")}), and izzy doesn't switch modes. To change it, delete the Users pages, then run izzy add page users --mode {mode.ToLowerInvariant()}.");
        mode ??= had ?? "Grid";
        if (!auth.Individual)
            throw new UsageException(auth.Entra || auth.Oidc
                ? $"{project.Name} logs people in with {(auth.Entra ? "Microsoft Entra ID" : "OpenID Connect")}, whose people and roles are the provider's: give roles there ({(auth.Entra ? "the app registration's App roles" : "the provider's roles claim")}), and izzy policy add --role makes pages ask for them. The Users page is for Individual accounts."
                : $"{project.Name} doesn't log people in, so there are no users to list. izzy auth add individual adds accounts first.");
        foreach (var admin in admins)
            if (!Regex.IsMatch(admin.Trim(), @"^[^@\s,;""]+@[^@\s,;""]+$"))
                throw new UsageException($"--admin is an email address, such as you@example.com, not \"{admin}\". Give it once per Admin.");
        var policies = AppPolicies.Read(project);
        if (policies.RoleList || policies.RoleConstants.Count > 0)
            throw new UsageException($"{policies.Path} keeps the app's roles and who has them (the CRM kit's), and the app has its own screen for them. izzy add page users is for an app whose roles izzy keeps in Security/Roles.cs.");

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

        // The policy the page asks for: the Admin role. One the app has already is kept as it is when it names roles
        // with Admin among them (Admin, Support: a help desk that manages everyone but Admins, as the pages allow).
        // With permissions (izzy add page roles), Admin has it, and the Roles page says who else does.
        var existing = policies.Find(Policy);
        if (existing is not null && !policies.Permissions)
        {
            // A claim's or any logged-in person's: the page can't show who passes it, or everyone manages everyone.
            if (existing.Claims.Count > 0 || existing.Roles.Count == 0)
                throw new UsageException($"{policies.Path} has {existing.Name} already, as {AppPolicies.Describe(existing)}. The Users pages ask for it, so make it roles, Admin among them (policy.RequireRole(\"Admin\"), or with others such as \"Admin\", \"Support\"), then run izzy add page users again.");
            // Without Admin, nobody could open the pages and act on an Admin's account, which only an Admin may.
            if (!existing.Roles.Contains(Admin, StringComparer.Ordinal))
                throw new UsageException($"{policies.Path} has {existing.Name} already, as {AppPolicies.Describe(existing)}. Only an Admin acts on an Admin's account on the Users pages, so add the Admin role to it (policy.RequireRole(\"Admin\", {string.Join(", ", existing.Roles.Select(r => $"\"{r}\""))})), then run izzy add page users again.");
        }
        else if (existing is null)
        {
            var change = AppPolicies.Add(policies, auth, Policy, [Admin], false, [], "Manage users and their roles.");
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

        // The roles: Admin and every role a policy asks for, beside the policies file.
        var rolesPath = RolesPath(policies.Path);
        var wanted = new[] { Admin }.Concat(policies.Policies.SelectMany(p => p.Roles)).Distinct(StringComparer.Ordinal).ToList();
        Write(rolesPath, Text(rolesPath) is { } roles
            ? WithRoles(roles, wanted) ?? throw new UsageException(Unreadable(rolesPath))
            : RolesFile(policies.Namespace, wanted));

        // Program.cs: the configured Admins' factory after Identity's roles, the page's service and its CSV export.
        var programCs = project.Host + "Program.cs";
        var program = Text(programCs)!;
        var before = program;
        // Identity's roles, which the page and the factory need, whatever made the policy.
        program = AppPolicies.AddIdentityRoles(project, program, programCs, warnings);
        var model = IdentityModel.Read(project, program, IdentityModel.ContextOf(program));
        var factory = Regex.Match(program, @"\.AddClaimsPrincipalFactory<\s*(?<t>[\w.]+)\s*>");
        if (!factory.Success)
        {
            // Last in the chain that has the stores, so after AddRoles, which would replace it.
            if (Auth.Code.Chain(program, "AddEntityFrameworkStores", [".AddClaimsPrincipalFactory<ConfiguredAdminsClaimsPrincipalFactory>()"]) is { } chained)
            {
                program = chained;
                var addRoles = Regex.Match(program, @"\.AddRoles<");
                if (!addRoles.Success || addRoles.Index > program.IndexOf(".AddClaimsPrincipalFactory<", StringComparison.Ordinal))
                    warnings.Add($"{programCs}'s .AddRoles<{model.RoleType}>() isn't before .AddClaimsPrincipalFactory<ConfiguredAdminsClaimsPrincipalFactory>() in Identity's chain, so it replaces the factory and nobody Users:Admins names becomes an Admin: move it up.");
            }
            else warnings.Add($"{programCs} has no .AddEntityFrameworkStores<…>() for izzy to add .AddClaimsPrincipalFactory<ConfiguredAdminsClaimsPrincipalFactory>() to: add it to Identity's chain after .AddRoles<{model.RoleType}>(), or nobody Users:Admins names becomes an Admin.");
        }
        // The starter's own factory only adds the name claim, which the configured Admins' one adds too: swapped.
        else if (factory.Groups["t"].Value.Split('.')[^1] == "NameClaimsPrincipalFactory")
            program = program.Remove(factory.Index, factory.Length).Insert(factory.Index, ".AddClaimsPrincipalFactory<ConfiguredAdminsClaimsPrincipalFactory>");
        else if (factory.Groups["t"].Value.Split('.')[^1] != "ConfiguredAdminsClaimsPrincipalFactory")
            warnings.Add($"{programCs} has its own claims factory ({factory.Groups["t"].Value}), so izzy left it: make it give the Admin role to the people Users:Admins names, as Admin/ConfiguredAdmins.cs does, or nobody becomes an Admin.");
        // Invite links, which last 7 days (Admin/InviteTokens.cs), last in Identity's chain.
        if (!Regex.IsMatch(program, @"\.AddTokenProvider<\s*([\w.]+\.)?InviteTokenProvider\s*>"))
        {
            if (Auth.Code.Chain(program, "AddEntityFrameworkStores", [".AddTokenProvider<InviteTokenProvider>(InviteTokenProvider.Name)"]) is { } chained) program = chained;
            else warnings.Add($"{programCs} has no .AddEntityFrameworkStores<…>() for izzy to add .AddTokenProvider<InviteTokenProvider>(InviteTokenProvider.Name) to: add it to Identity's chain, or invites can't be sent.");
        }
        if (!Regex.IsMatch(program, @"AddScoped<\s*([\w.]+\.)?UserEmails\s*>"))
            program = Auth.Code.BeforeBuild(program,
            [
                "// The Users pages' emails (Admin/UserEmails.cs), and each person's last login (Admin/SignInTimes.cs).",
                "builder.Services.AddScoped<UserEmails>();",
                "builder.Services.ConfigureApplicationCookie(SignInTimes.Record);",
            ], programCs);
        if (!Regex.IsMatch(program, @"AddScoped<\s*([\w.]+\.)?UserAdmin\s*>"))
        {
            List<string> lines = ["// The Users pages' service: people, their roles and their accounts (Admin/UserAdmin.cs, izzy add page users).", "builder.Services.AddScoped<UserAdmin>();"];
            // Roles count from the next request, and a role taken away ends access at once: the login is checked
            // against the database every time, not every half hour.
            if (!program.Contains("SecurityStampValidatorOptions", StringComparison.Ordinal)) lines.AddRange(EveryRequest);
            program = Auth.Code.BeforeBuild(program, lines, programCs);
        }
        if (!program.Contains("MapUserExport", StringComparison.Ordinal))
            program = Auth.Code.BeforeRun(program, ["// The Users list as a CSV file, for its Export CSV (Admin/UserExport.cs).", "app.MapUserExport();"], programCs);
        if (program != before) Write(programCs, Auth.Code.Usings(program, [project.RootNamespace + ".Admin"]));

        // Whether Identity's emails are sent: the factory gives a configured Admin the role outside Development only then.
        var sendsEmail = !Regex.IsMatch(program, @"\bIdentityNoOpEmailSender\b");
        // Users:Admins in appsettings.json: the email given, or what's there.
        var settingsPath = project.Host + "appsettings.json";
        if (Text(settingsPath) is { } settings)
        {
            var current = Auth.Settings.Get(settings, "Users:Admins");
            var named = (current ?? "").Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Concat(admins.Select(a => a.Trim())).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var value = string.Join(", ", named);
            if ((current ?? "") != value || current is null)
            {
                if (Auth.Settings.Set(settings, "Users:Admins", value) is { } set) Write(settingsPath, set);
                else warnings.Add($"{settingsPath} isn't JSON izzy can read, so set Users:Admins there yourself: \"Users\": {{ \"Admins\": \"{value}\" }}.");
            }
            // An app that sends no email gives Admin this way in Development only; an invite-only app has no Register page.
            const string noSender = "an app that sends none gives no one Admin this way outside Development, and izzy user set <email> --role Admin gives it in the database";
            if (named.Count == 0 && !auth.Registration)
                notes.Add($"The app has no Register page: izzy user add you@example.com --role Admin makes the first Admin, who gives everyone else theirs at /{Route}.");
            else if (named.Count == 0)
                notes.Add($"Name the first Admin in {settingsPath}: \"Users\": {{ \"Admins\": \"you@example.com\" }}. They get the role when they log in, once their email is confirmed, and give everyone else theirs at /{Route}."                    + (sendsEmail ? "" : $" In production, send email (izzy email add smtp): {noSender}."));
            else
                notes.Add($"{value} {(named.Count > 1 ? "get" : "gets")} the Admin role at login, once {(named.Count > 1 ? "their" : "the")} email is confirmed: "
                    + (auth.Registration ? $"register {(named.Count > 1 ? "them" : "it")}" : named.Count > 1 ? "make each account with izzy user add <email>" : $"make the account with izzy user add {named[0]}")
                    + $", log in and open /{Route}. In production, set Users__Admins{(sendsEmail ? "" : $", and send email (izzy email add smtp): {noSender}")}.");
        }
        else warnings.Add($"{settingsPath} isn't there, so name the first Admin with the Users__Admins environment variable (an email address).");
        if (auth.ConfirmEmail is false)
            warnings.Add($"{project.Name} doesn't ask people to confirm their email, and an Admin named in Users:Admins needs a confirmed one, so nobody takes the role by registering with the address first. Once they've registered, confirm it with izzy user set you@example.com --confirm-email.");

        // The nav link, for those with the policy.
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
            if (NavLink(nav, menu.Anchor, Route, "Lucide.Users", "Users", attribute) is { } linked) Write(navFile, linked);
            else notes.Add($"izzy couldn't find where {navFile}'s links end, so no link was added: link to /{Route} with Policy=\"@Policies.{Policy}\".");
        }

        // The user class: a name, when the account was made and the last login, which the pages show.
        var userType = model.UserType;
        if (userType.Split('<')[0].Split('.')[^1] == "IdentityUser")
            throw new UsageException($"{project.Name}'s accounts are Identity's own IdentityUser, and the Users pages keep a name, when the account was made and the last login on the app's user class. Make one (public class ApplicationUser : IdentityUser), use it in Program.cs and the DbContext, then run izzy add page users again.");
        var (userFile, userText) = ClassFile(project, Text, userType, project.Host + "Data/" + userType + ".cs")
            ?? throw new UsageException($"izzy couldn't find the class {userType} (the app's user) in {project.Name}'s files.");
        if (WithUserFields(userText, userType) is { } withFields)
        {
            if (withFields != userText)
            {
                Write(userFile, withFields);
                notes.Add($"{userFile} has Name, Created and LastSignIn now, new columns in the accounts' table: make them with {Database.Ef(project, "migrations add Users", IdentityModel.ContextOf(program))}, then {Database.Update(project, IdentityModel.ContextOf(program))}.");
            }
        }
        else throw new UsageException($"izzy couldn't add Name, Created and LastSignIn to {userFile}'s {userType}: add public string? Name {{ get; set; }}, public DateTime? Created {{ get; set; }} and public DateTime? LastSignIn {{ get; set; }}, then run izzy again.");
        var contextType = IdentityModel.ContextOf(Text(programCs)!) ?? throw new UsageException($"{programCs} has no .AddEntityFrameworkStores<…>() naming the accounts' DbContext, which the Users pages read.");
        var (contextFile, _) = ClassFile(project, Text, contextType, project.Host + "Data/" + contextType + ".cs")
            ?? throw new UsageException($"izzy couldn't find the class {contextType} (the accounts' DbContext) in {project.Name}'s files.");
        var contextNamespace = Regex.Match(Text(contextFile)!, @"^\s*namespace\s+(?<n>[\w.]+)", RegexOptions.Multiline).Groups["n"].Value;

        // The item's own files, with the app's names.
        var userNamespace = userType == "IdentityUser" ? "Microsoft.AspNetCore.Identity" : Namespace(project, userType) ?? project.RootNamespace + ".Data";
        var tokens = new Dictionary<string, string>(project.Tokens)
        {
            ["UserType"] = userType,
            ["UserNamespace"] = userNamespace,
            // IdentityRole, IdentityRole<Guid> or the app's own: the files import Identity's namespace and the user's.
            ["RoleType"] = model.RoleTypeFor($"using {userNamespace};"),
            ["SecurityNamespace"] = policies.Namespace,
            ["ContextType"] = contextType,
            ["ContextNamespace"] = contextNamespace,
        };
        var itemSettings = new Dictionary<string, string>
        {
            ["Mode"] = mode,
            ["AuditLog"] = AppAuditLog.In(overlay) ? "true" : "false",
            ["Email"] = overlay.ReadFile(project.Host + "Email/EmailSender.cs") is not null ? "true" : "false",
            ["Passwords"] = auth.EmailLogin ? "false" : "true",
        };
        var facts = new Dictionary<string, object>(project.Facts) { ["HeaderCrumbs"] = HeaderCrumbs(overlay) };
        var generated = Generator.Generate(item, itemSettings, project with { Tokens = tokens, Facts = facts });

        // The item's files the app has are its own now: kept, so a second run only names Admins and adds roles.
        foreach (var kept in generated.Conflicts) notes.Add($"{kept} is there already, with your changes: izzy kept it.");
        var creates = generated.Creates.Where(c => project.ReadFile(c.Path) is null).ToList();
        var inserts = new List<TextInsert>(generated.Inserts);
        foreach (var (path, text) in texts.OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            if (originals[path] is not { } original) creates.Add(new FileCreate(path, text, null));
            else if (original != text) inserts.Add(AppSettings.Replace(path, original, text));
        }
        return new Change(new Changeset
        {
            Creates = [.. creates.OrderBy(c => c.Path, StringComparer.Ordinal)], Inserts = inserts, Packages = generated.Packages, Conflicts = [],
            Warnings = [.. warnings, .. generated.Warnings],
        }, notes, [.. generated.Creates.Select(c => c.Path).Concat(generated.Conflicts).Distinct().Order(StringComparer.Ordinal)]);
    }

    // The file a class is in and its text: at the path the starters use, else wherever the app's sources have it.
    static (string Path, string Text)? ClassFile(ProjectInfo project, Func<string, string?> read, string type, string guess)
    {
        var name = type.Split('<')[0].Split('.')[^1];
        bool Declares(string text) => Regex.IsMatch(text, $@"\bclass\s+{Regex.Escape(name)}\b");
        if (read(guess) is { } guessed && Declares(guessed)) return (guess, guessed);
        foreach (var (path, _) in Crud.SourceFiles(project))
            if (read(path) is { } text && Declares(text)) return (path, text);
        return null;
    }

    // The user class with Name, Created and LastSignIn (those it hasn't), after its last member; null when izzy can't find where.
    internal static string? WithUserFields(string text, string type)
    {
        var name = type.Split('<')[0].Split('.')[^1];
        var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        if (root.DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault(c => c.Identifier.Text == name) is not { OpenBraceToken.IsMissing: false } cls) return null;
        var have = cls.Members.OfType<PropertyDeclarationSyntax>().Select(p => p.Identifier.Text).ToHashSet(StringComparer.Ordinal);
        var nl = Newline(text);
        var indent = Indent(text, cls.SpanStart) + "    ";
        var members = new List<string>();
        if (!have.Contains("Name")) members.Add($"/// <summary>The name the app shows; the email when there's none.</summary>{nl}{indent}[System.ComponentModel.DataAnnotations.StringLength(100)]{nl}{indent}public string? Name {{ get; set; }}");
        if (!have.Contains("Created")) members.Add($"/// <summary>When the account was made, or the invite sent, in UTC; null for one made before the Users pages.</summary>{nl}{indent}public DateTime? Created {{ get; set; }}");
        if (!have.Contains("LastSignIn")) members.Add($"/// <summary>The last time they logged in, in UTC; null if they never have.</summary>{nl}{indent}public DateTime? LastSignIn {{ get; set; }}");
        if (members.Count == 0) return text;
        var block = string.Join(nl + nl, members.Select(m => indent + m)) + nl;
        var close = cls.CloseBraceToken.SpanStart;
        var closeLine = text.LastIndexOf('\n', Math.Max(0, close - 1)) + 1;
        // A class closed on its own line: the members go on the lines before it, after a blank line when it has members
        // (a comment counts); { } on one line opens up.
        if (text[closeLine..close].Trim().Length == 0)
        {
            var body = text[(cls.OpenBraceToken.Span.End)..closeLine];
            return text.Insert(closeLine, (body.Trim().Length > 0 ? nl : "") + block);
        }
        return text.Insert(close, nl + block + indent[..^4]);
    }

    /// <summary>The roles file beside the policies file.</summary>
    public static string RolesPath(string policiesPath) =>
        (policiesPath.LastIndexOf('/') is var slash and >= 0 ? policiesPath[..(slash + 1)] : "") + "Roles.cs";

    // The namespace of the app's class named <paramref name="type"/>, from its source; null when izzy can't find it.
    internal static string? Namespace(ProjectInfo project, string type)
    {
        // An app izzy new is making in memory (a kit's steps): its files.
        if (project.ListFiles is not null)
            return Crud.SourceFiles(project)
                .Where(f => f.Path.StartsWith(project.Host, StringComparison.Ordinal) && Regex.IsMatch(f.Text, $@"\bclass\s+{Regex.Escape(type)}\b"))
                .Select(f => Regex.Match(f.Text, @"^\s*namespace\s+(?<n>[\w.]+)", RegexOptions.Multiline))
                .FirstOrDefault(m => m.Success)?.Groups["n"].Value;
        // An app izzy new is making has the starter's ApplicationUser, in Data.
        if (project.Directory is not { } root || !File.Exists(Path.Combine(root, project.Host, project.Name + ".csproj"))) return null;
        var host = Path.Combine(root, project.Host);
        foreach (var file in Pages.AppFiles(host, ".cs"))
        {
            var text = File.ReadAllText(Path.Combine(host, file));
            if (!Regex.IsMatch(text, $@"\bclass\s+{Regex.Escape(type)}\b")) continue;
            if (Regex.Match(text, @"^\s*namespace\s+(?<n>[\w.]+)", RegexOptions.Multiline) is { Success: true } ns) return ns.Groups["n"].Value;
        }
        return null;
    }

    // The admin pages' routes, in the order their links go under the Admin label.
    static readonly string[] AdminRoutes = [Route, AppRoles.Route, AppAuditLog.Route];

    /// <summary>
    /// A link to <paramref name="route"/> after the last one of the menu whose line <paramref name="anchor"/> matches
    /// (<see cref="Pages.Menu.Anchor"/>); null when there's none.
    /// </summary>
    internal static string? NavLink(string nav, string anchor, string route, string icon, string text, string attribute)
    {
        var home = Regex.Match(nav, anchor + @"[^\r\n]*", RegexOptions.Multiline);
        if (!home.Success) return null;
        var icons = home.Value.Contains("Icon=", StringComparison.Ordinal);
        var homeStart = nav.LastIndexOf('\n', Math.Max(0, home.Index - 1)) + 1;
        var indent = Regex.Match(nav[homeStart..], @"^[ \t]*").Value;
        var end = Regex.Match(nav[home.Index..], @"</NavMenu>|</SiteNav>|<SiteNavFooter\b|</NavGroup>");
        var scope = end.Success ? home.Index + end.Index : nav.Length;
        // The menu's own links, as indented as the anchor's: not those in a loop or a group below it.
        var items = Regex.Matches(nav[..scope], @"^[ \t]*<NavItem\b[^\r\n]*</NavItem>[^\r\n]*(\r?\n)", RegexOptions.Multiline)
            .Where(m => m.Index >= homeStart && m.Value.StartsWith(indent + "<", StringComparison.Ordinal)).ToList();
        var last = items.LastOrDefault();
        if (last is null) return null;
        var link = $"{indent}<NavItem Href=\"{route}\"{(icons ? $" Icon=\"{icon}\"" : "")}{attribute}>{text}</NavItem>{Newline(nav)}";
        // The admin pages' links go together under an Admin label, Users, Roles, then Audit log, whichever is added
        // first (the audit log is, so the others record to it).
        var rank = Array.IndexOf(AdminRoutes, route);
        if (rank < 0) return nav.Insert(last.Index + last.Length, link);
        var admin = items.Select(m => (Match: m, Rank: Array.IndexOf(AdminRoutes, Regex.Match(m.Value, @"Href=""/?([^""]*)""").Groups[1].Value))).Where(a => a.Rank >= 0).ToList();
        if (admin.Count == 0) return nav.Insert(last.Index + last.Length, $"{indent}<NavLabel>Admin</NavLabel>{Newline(nav)}" + link);
        if (admin.FirstOrDefault(a => a.Rank > rank).Match is { } later)
            return nav.Insert(nav.LastIndexOf('\n', Math.Max(0, later.Index - 1)) + 1, link);
        var after = admin[^1].Match;
        return nav.Insert(after.Index + after.Length, link);
    }

    internal static string RolesFile(string ns, List<string> roles)
    {
        var (constants, all) = RoleMembers(roles, []);
        return $$"""
            namespace {{ns}};

            /// <summary>
            /// The app's roles, set here in code. The Users page (/{{Route}}) gives people any of <see cref="All"/>,
            /// and the policies in Policies.cs ask for them by name. izzy policy add --role adds a role here; one
            /// added by hand is a constant and an entry in All. A role is made in the database the first time
            /// someone is given it.
            /// </summary>
            public static class Roles
            {
            {{string.Concat(constants.Select(c => "    " + c + "\n"))}}
                /// <summary>Every role, in the order the Users page shows them.</summary>
                public static IReadOnlyList<string> All { get; } = [{{string.Join(", ", all)}}];
            }

            """;
    }

    // Each new role's constant (when its name can be one) and its entry in All.
    static (List<string> Constants, List<string> Entries) RoleMembers(IEnumerable<string> roles, ICollection<string> taken)
    {
        var constants = new List<string>();
        var entries = new List<string>();
        foreach (var role in roles)
        {
            var name = Regex.Replace(role, @"[^A-Za-z0-9_]", "");
            if (name.Length > 0) name = char.ToUpperInvariant(name[0]) + name[1..];
            var literal = Quoted(role);
            // Not the class's own name, its list's, a keyword or a constant it has.
            if (name.Length == 0 || !char.IsLetter(name[0]) || name is "All" or "Roles" || taken.Contains(name) || SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None)
            {
                entries.Add(literal);
                continue;
            }
            taken.Add(name);
            constants.Add(role == Admin ? $"/// <summary>Manages users and their roles (Policies.{Policy}).</summary>\n    public const string {name} = {literal};" : $"public const string {name} = {literal};");
            entries.Add(name);
        }
        return (constants, entries);
    }

    static string Quoted(string text) => "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    /// <summary>What to say when the roles file isn't one izzy can add to.</summary>
    public static string Unreadable(string path) =>
        $"{path} has no class Roles with a list izzy can add to: public static IReadOnlyList<string> All {{ get; }} = [Admin, …]; with each role's constant. The Users page offers the roles in All: add it, then run izzy again.";

    /// <summary>The Roles class's string constants, by name: "Admin", or nameof(Admin).</summary>
    public static Dictionary<string, string> RoleConstants(string? text)
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        if (text is null) return found;
        var type = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault(k => k.Identifier.Text == "Roles");
        foreach (var v in type?.Members.OfType<FieldDeclarationSyntax>().Where(f => f.Modifiers.Any(SyntaxKind.ConstKeyword)).SelectMany(f => f.Declaration.Variables) ?? [])
            if (v.Initializer?.Value switch
                {
                    LiteralExpressionSyntax l => l.Token.ValueText,
                    InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "nameof" } } n => n.ArgumentList.Arguments[0].ToString().Split('.')[^1],
                    _ => null,
                } is { } value)
                found[v.Identifier.Text] = value;
        return found;
    }

    /// <summary>
    /// The roles file with the roles it hasn't yet (in any case): a constant after its last one and an entry in
    /// All. The file as it is when it has them all; null when it has no class Roles with an All list izzy can add to.
    /// </summary>
    public static string? WithRoles(string text, IEnumerable<string> roles)
    {
        var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        if (root.DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault(k => k.Identifier.Text == "Roles") is not { } type) return null;
        if (type.Members.OfType<PropertyDeclarationSyntax>().FirstOrDefault(p => p.Identifier.Text == "All")?.Initializer?.Value is not CollectionExpressionSyntax list) return null;
        var consts = type.Members.OfType<FieldDeclarationSyntax>().Where(f => f.Modifiers.Any(SyntaxKind.ConstKeyword)).ToList();
        var values = RoleConstants(text);
        var listed = list.Elements.OfType<ExpressionElementSyntax>().Select(e => e.Expression)
            .Select(e => e is LiteralExpressionSyntax l ? l.Token.ValueText : values.GetValueOrDefault(e.ToString().Split('.')[^1]))
            .OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Identity's role names don't depend on case: Admin and admin are one role.
        var missing = roles.Where(r => !listed.Contains(r)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (missing.Count == 0) return text;
        // A role with a constant already only needs its entry.
        var known = missing.Where(r => values.ContainsValue(r)).ToDictionary(r => r, r => values.First(v => v.Value == r).Key);
        var (constants, entries) = RoleMembers(missing.Where(r => !known.ContainsKey(r)), values.Keys.ToList());
        entries.InsertRange(0, missing.Where(known.ContainsKey).Select(r => known[r]));
        var nl = Newline(text);
        // Both places from the text as it was, the later one first.
        var edits = new List<(int At, string Text)> { (list.CloseBracketToken.SpanStart, (list.Elements.Count > 0 ? ", " : "") + string.Join(", ", entries)) };
        if (constants.Count > 0)
        {
            var anchor = consts.LastOrDefault();
            var indent = anchor is not null ? Indent(text, anchor.SpanStart) : Indent(text, type.SpanStart) + "    ";
            var at = anchor is not null ? LineEnd(text, anchor.Span.End) : LineEnd(text, type.OpenBraceToken.Span.End);
            edits.Add((at, string.Concat(constants.Select(c => indent + c.Replace("\n    ", nl + indent, StringComparison.Ordinal) + nl))));
        }
        foreach (var (at, insert) in edits.OrderByDescending(e => e.At)) text = text.Insert(at, insert);
        return text;
    }

    static string Indent(string text, int position)
    {
        var lineStart = text.LastIndexOf('\n', Math.Max(0, position - 1)) + 1;
        return Regex.Match(text[lineStart..], @"^[ \t]*").Value;
    }

    static int LineEnd(string text, int position)
    {
        var end = text.IndexOf('\n', Math.Min(position, text.Length));
        return end < 0 ? text.Length : end + 1;
    }

    static string Newline(string text) => text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
}
