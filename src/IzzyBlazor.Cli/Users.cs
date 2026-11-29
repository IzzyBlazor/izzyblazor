using System.Text.RegularExpressions;
using IzzyBlazor.Generation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IzzyBlazor.Cli;

/// <summary>
/// izzy add users (and izzy new … --users): the free Users page, for Individual accounts. The catalog's users item
/// is the page, its roles dialog and the service behind them; this writes what depends on the app: the roles
/// (Security/Roles.cs, beside the policies file), the ManageUsers policy the page asks for, Program.cs's lines
/// (Identity's roles, the factory that makes the configured Admins Admins, the service), appsettings.json's
/// Users:Admins and the nav link. A role is the app's when it's in Roles.All, so izzy add policy --role puts its
/// roles there too once the file exists.
/// </summary>
static class AppUsers
{
    /// <summary>The policy the page asks for.</summary>
    public const string Policy = "ManageUsers";

    /// <summary>Where the page is, from the server project's folder, and its address.</summary>
    public const string Page = "Components/Pages/Admin/Users.razor", Route = "admin/users";

    const string Admin = "Admin";

    /// <summary>What add users does: the changeset, and what to tell the person.</summary>
    public sealed record Change(Changeset Changeset, List<string> Notes);

    /// <summary>
    /// The page and everything it needs, for an app with Individual accounts. <paramref name="admin"/> is an email
    /// for Users:Admins, or null to keep what's there.
    /// </summary>
    public static Change Add(ProjectInfo project, Auth.State auth, ItemDefinition item, string? admin)
    {
        if (!auth.Individual)
            throw new UsageException(auth.Entra || auth.Oidc
                ? $"{project.Name} signs in with {(auth.Entra ? "Microsoft Entra ID" : "OpenID Connect")}, whose people and roles are the provider's: give roles there ({(auth.Entra ? "the app registration's App roles" : "the provider's roles claim")}), and izzy add policy --role makes pages ask for them. The Users page is for Individual accounts."
                : $"{project.Name} doesn't sign people in, so there are no users to list. izzy add auth individual adds accounts first.");
        if (admin is not null && !Regex.IsMatch(admin.Trim(), @"^[^@\s,;""]+@[^@\s,;""]+$"))
            throw new UsageException($"--admin is an email address, such as you@example.com, not \"{admin}\". Give it once per Admin.");
        var policies = AppPolicies.Read(project);
        if (policies.RoleList || policies.RoleConstants.Count > 0)
            throw new UsageException($"{policies.Path} keeps the app's roles and who has them (the CRM kit's), and the app has its own screen for them. izzy add users is for an app whose roles izzy keeps in Security/Roles.cs.");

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

        // The policy the page asks for: the Admin role. One the app has already is kept as it is.
        var created = new List<FileCreate>();
        if (policies.Find(Policy) is { } existing)
        {
            if (!existing.Roles.Contains(Admin, StringComparer.Ordinal))
                warnings.Add($"{policies.Path} has {existing.Name} already, as {AppPolicies.Describe(existing)}: the Users page asks for it, so those people manage users. Give it the Admin role (RequireRole(\"Admin\")) for the Admins Users:Admins names.");
        }
        else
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
        Write(rolesPath, Text(rolesPath) is { } roles ? WithRoles(roles, rolesPath, wanted) : RolesFile(policies.Namespace, wanted));

        // Program.cs: the configured Admins' factory after Identity's roles, and the page's service.
        var programCs = project.Host + "Program.cs";
        var program = Text(programCs)!;
        var before = program;
        var factory = Regex.Match(program, @"\.AddClaimsPrincipalFactory<\s*(?<t>[\w.]+)\s*>");
        if (!factory.Success)
        {
            var signIn = Regex.Match(program, @"^(?<i>[ \t]*)\.AddSignInManager\b", RegexOptions.Multiline);
            var stores = Regex.Match(program, @"^(?<i>[ \t]*)\.AddEntityFrameworkStores<[^\r\n]*\r?\n", RegexOptions.Multiline);
            var line = "{0}.AddClaimsPrincipalFactory<ConfiguredAdminsClaimsPrincipalFactory>()" + Newline(program);
            if (signIn.Success) program = program.Insert(signIn.Index, string.Format(System.Globalization.CultureInfo.InvariantCulture, line, signIn.Groups["i"].Value));
            else if (stores.Success) program = program.Insert(stores.Index + stores.Length, string.Format(System.Globalization.CultureInfo.InvariantCulture, line, stores.Groups["i"].Value));
            else warnings.Add($"{programCs} has no .AddSignInManager() or .AddEntityFrameworkStores<…>() for izzy to add .AddClaimsPrincipalFactory<ConfiguredAdminsClaimsPrincipalFactory>() to: add it to AddIdentityCore's chain after .AddRoles<IdentityRole>(), or nobody Users:Admins names becomes an Admin.");
        }
        else if (factory.Groups["t"].Value.Split('.')[^1] != "ConfiguredAdminsClaimsPrincipalFactory")
            warnings.Add($"{programCs} has its own claims factory ({factory.Groups["t"].Value}), so izzy left it: make it give the Admin role to the people Users:Admins names, as Admin/ConfiguredAdmins.cs does, or nobody becomes an Admin.");
        if (!Regex.IsMatch(program, @"AddScoped<\s*([\w.]+\.)?UserAdmin\s*>"))
            program = Auth.Code.BeforeBuild(program, ["// The Users page's service: people and their roles (Admin/UserAdmin.cs, izzy add users).", "builder.Services.AddScoped<UserAdmin>();"], programCs);
        if (program != before) Write(programCs, Auth.Code.Usings(program, [project.RootNamespace + ".Admin"]));

        // Users:Admins in appsettings.json: the email given, or what's there.
        var settingsPath = project.Host + "appsettings.json";
        if (Text(settingsPath) is { } settings)
        {
            var current = Auth.Settings.Get(settings, "Users:Admins");
            var admins = admin is null ? current ?? ""
                : string.Join(", ", (current ?? "").Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                    .Append(admin.Trim()).Distinct(StringComparer.OrdinalIgnoreCase));
            if (current != admins)
            {
                if (Auth.Settings.Set(settings, "Users:Admins", admins) is { } set) Write(settingsPath, set);
                else warnings.Add($"{settingsPath} isn't JSON izzy can read, so set Users:Admins there yourself: \"Users\": {{ \"Admins\": \"{admins}\" }}.");
            }
            if (admins.Length == 0)
                notes.Add($"Name the first Admin in {settingsPath}: \"Users\": {{ \"Admins\": \"you@example.com\" }} (or izzy add users --admin you@example.com). They get the role when they sign in, once their email is confirmed, and give everyone else theirs at /{Route}.");
            else
                notes.Add($"{admins} {(admins.Contains(',', StringComparison.Ordinal) ? "get" : "gets")} the Admin role at sign-in, once {(admins.Contains(',', StringComparison.Ordinal) ? "their" : "the")} email is confirmed: sign in and open /{Route}. In production, set Users__Admins.");
        }
        else warnings.Add($"{settingsPath} isn't there, so name the first Admin with the Users__Admins environment variable (an email address).");
        if (auth.ConfirmEmail is false)
            warnings.Add($"{project.Name} doesn't ask people to confirm their email, and an Admin named in Users:Admins needs a confirmed one (so nobody takes the role by registering with the address first): confirm it from Manage account, Email, or set EmailConfirmed in the database.");

        // The nav link, for those with the policy.
        var (navFile, nav) = Pages.Nav(project);
        nav = nav is null ? null : Text(navFile);
        if (nav is null)
            notes.Add($"No nav was found in {navFile}, so no link was added: link to /{Route} from your app's nav, with Policy=\"@Policies.{Policy}\".");
        else if (!Regex.IsMatch(nav, $@"<NavItem\b[^>]*\bHref=""/?{Regex.Escape(Route)}""", RegexOptions.IgnoreCase))
        {
            var policy = policies.Find(Policy)!;
            var attribute = AppPolicies.NavAttribute(new AppPolicies.Access("Policy", policy), policies, navFile);
            if (AppPolicies.WithoutNavPolicy(project) is { } old)
            {
                attribute = "";
                notes.Add(AppPolicies.NavPolicyLeftOff(old, Policy, Route));
            }
            if (NavLink(nav, attribute) is { } linked) Write(navFile, linked);
            else notes.Add($"izzy couldn't find where {navFile}'s links end, so no link was added: link to /{Route} with Policy=\"@Policies.{Policy}\".");
        }

        // The item's own files, with the app's names.
        var userType = Regex.Match(program, @"\bAdd(?:IdentityCore|DefaultIdentity|Identity)<\s*(?<t>[\w.]+)").Groups["t"].Value is { Length: > 0 } t ? t.Split('.')[^1] : "ApplicationUser";
        var tokens = new Dictionary<string, string>(project.Tokens)
        {
            ["UserType"] = userType,
            ["UserNamespace"] = Namespace(project, userType) ?? project.RootNamespace + ".Data",
            ["SecurityNamespace"] = policies.Namespace,
        };
        var generated = Generator.Generate(item, new Dictionary<string, string>(), project with { Tokens = tokens });

        var creates = new List<FileCreate>(generated.Creates);
        var inserts = new List<TextInsert>(generated.Inserts);
        foreach (var (path, text) in texts.OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            if (originals[path] is not { } original) creates.Add(new FileCreate(path, text, null));
            else if (original != text) inserts.Add(AppSettings.Replace(path, original, text));
        }
        var recorded = new Dictionary<string, string>(StringComparer.Ordinal);
        if (admin is not null) recorded["Admin"] = admin.Trim();
        return new Change(new Changeset
        {
            Creates = [.. creates.OrderBy(c => c.Path, StringComparer.Ordinal)], Inserts = inserts, Packages = generated.Packages, Conflicts = generated.Conflicts,
            Warnings = [.. warnings, .. generated.Warnings], Settings = recorded,
        }, notes);
    }

    /// <summary>The roles file beside the policies file.</summary>
    public static string RolesPath(string policiesPath) =>
        (policiesPath.LastIndexOf('/') is var slash and >= 0 ? policiesPath[..(slash + 1)] : "") + "Roles.cs";

    // The namespace of the app's class named <paramref name="type"/>, from its source; null when izzy can't find it.
    static string? Namespace(ProjectInfo project, string type)
    {
        if (project.Directory is not { } root || !Directory.Exists(root)) return null;
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, project.Host), "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (Regex.IsMatch(relative, @"(^|/)(bin|obj|\.izzy|node_modules|\.git)/")) continue;
            var text = File.ReadAllText(file);
            if (!Regex.IsMatch(text, $@"\bclass\s+{Regex.Escape(type)}\b")) continue;
            if (Regex.Match(text, @"^\s*namespace\s+(?<n>[\w.]+)", RegexOptions.Multiline) is { Success: true } ns) return ns.Groups["n"].Value;
        }
        return null;
    }

    // A link to the page after the last one in the nav that has the home page's (the starters' menus).
    static string? NavLink(string nav, string attribute)
    {
        var home = Regex.Match(nav, @"<NavItem Href="""" Match=""NavLinkMatch\.All""[^\r\n]*");
        if (!home.Success) return null;
        var icons = home.Value.Contains("Icon=", StringComparison.Ordinal);
        var end = Regex.Match(nav[home.Index..], @"</NavMenu>|</SiteNav>|<SiteNavFooter\b|</NavGroup>");
        var scope = end.Success ? home.Index + end.Index : nav.Length;
        var last = Regex.Matches(nav[..scope], @"<NavItem\b[^\r\n]*</NavItem>[^\r\n]*(\r?\n)").LastOrDefault(m => m.Index >= home.Index);
        if (last is null) return null;
        var lineStart = nav.LastIndexOf('\n', Math.Max(0, last.Index - 1)) + 1;
        var indent = Regex.Match(nav[lineStart..], @"^[ \t]*").Value;
        return nav.Insert(last.Index + last.Length, $"{indent}<NavItem Href=\"{Route}\"{(icons ? " Icon=\"Lucide.Users\"" : "")}{attribute}>Users</NavItem>{Newline(nav)}");
    }

    static string RolesFile(string ns, List<string> roles)
    {
        var (constants, all) = RoleMembers(roles, []);
        return $$"""
            namespace {{ns}};

            /// <summary>
            /// The app's roles, set here in code. The Users page (/{{Route}}) gives people any of <see cref="All"/>,
            /// and the policies in Policies.cs ask for them by name. izzy add policy --role adds a role here; one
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
            var literal = SymbolDisplay(role);
            if (name.Length == 0 || !char.IsLetter(name[0]) || name == "All" || taken.Contains(name) || SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None)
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

    static string SymbolDisplay(string text) => "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    /// <summary>
    /// The roles file with the roles it hasn't yet: a constant after its last one and an entry in All. The file as
    /// it is when it has them all, or when it has no All izzy can add to (with nothing changed).
    /// </summary>
    public static string WithRoles(string text, string path, IEnumerable<string> roles)
    {
        var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        if (root.DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault(k => k.Identifier.Text == "Roles") is not { } type) return text;
        var consts = type.Members.OfType<FieldDeclarationSyntax>().Where(f => f.Modifiers.Any(SyntaxKind.ConstKeyword)).ToList();
        var values = consts.SelectMany(f => f.Declaration.Variables)
            .Select(v => (Name: v.Identifier.Text, Value: v.Initializer?.Value is LiteralExpressionSyntax l ? l.Token.ValueText : null)).ToList();
        if (type.Members.OfType<PropertyDeclarationSyntax>().FirstOrDefault(p => p.Identifier.Text == "All")?.Initializer?.Value is not CollectionExpressionSyntax list) return text;
        var listed = list.Elements.OfType<ExpressionElementSyntax>().Select(e => e.Expression)
            .Select(e => e is LiteralExpressionSyntax l ? l.Token.ValueText : values.FirstOrDefault(v => v.Name == e.ToString().Split('.')[^1]).Value).ToHashSet(StringComparer.Ordinal);
        var missing = roles.Where(r => !listed.Contains(r)).Distinct(StringComparer.Ordinal).ToList();
        if (missing.Count == 0) return text;
        // A role with a constant already only needs its entry.
        var known = missing.Where(r => values.Any(v => v.Value == r)).ToDictionary(r => r, r => values.First(v => v.Value == r).Name);
        var (constants, entries) = RoleMembers(missing.Where(r => !known.ContainsKey(r)), values.Select(v => v.Name).ToList());
        entries.InsertRange(0, missing.Where(known.ContainsKey).Select(r => known[r]));
        var nl = Newline(text);
        // Back to front, so the earlier position holds.
        var close = list.CloseBracketToken.SpanStart;
        text = text.Insert(close, (list.Elements.Count > 0 ? ", " : "") + string.Join(", ", entries));
        if (constants.Count > 0)
        {
            var anchor = consts.LastOrDefault();
            var indent = anchor is not null ? Indent(text, anchor.SpanStart) : Indent(text, type.SpanStart) + "    ";
            var at = anchor is not null ? LineEnd(text, anchor.Span.End) : LineEnd(text, type.OpenBraceToken.Span.End);
            text = text.Insert(at, string.Concat(constants.Select(c => indent + c.Replace("\n    ", nl + indent, StringComparison.Ordinal) + nl)));
        }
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
