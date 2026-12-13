using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IzzyBlazor.Cli;

// izzy auth remove: a way to log in taken out, the reverse of auth add.
static partial class Auth
{
    /// <summary>What auth remove does: the changeset, what to tell the person and the starter's settings to record after it.</summary>
    public sealed record Removal(Changeset Changeset, Provider Provider, List<string> Notes, Dictionary<string, string> Recorded);

    /// <summary>
    /// The changes that take a way to log in out of the app. A Google, Microsoft or GitHub login: its call in
    /// Program.cs, its package and its settings. Individual accounts, Entra ID or OpenID Connect, the app's login:
    /// the starter's files for it (the account pages, the menu, the login endpoints), its lines in Program.cs and
    /// the shared files as the starter has them without login; for Individual accounts the accounts' context, its
    /// migrations and the database stay, with the people in it. Refused while something needs the way: a login on
    /// top of Individual accounts, the Users or Roles pages, the audit log, the CRM kit.
    /// </summary>
    public static Removal Remove(State state, Provider p, Starter? starter, AppPolicies.State policies)
    {
        var project = state.Project;
        var host = project.Host;
        if (!state.Active.Contains(p.Id))
            throw new UsageException($"{project.Name} doesn't log people in with {p.Title}, so there's nothing to take out. izzy auth shows its login.");
        if (p.Kind == "individual")
        {
            if (state.External.Count > 0)
                throw new UsageException($"{string.Join(" and ", state.External.Select(e => Find(e).Title))} {(state.External.Count == 1 ? "logs" : "log")} people in on top of Individual accounts: take {(state.External.Count == 1 ? "it" : "them")} out first (izzy auth remove {state.External[0]}).");
            // The CRM kit is built on the accounts throughout: there's nothing to take out first.
            if (policies.RoleList)
                throw new UsageException($"The CRM kit's team, roles and invites ({policies.Path}) are written for Individual accounts, and izzy can't take them out, so {project.Name} keeps its Individual accounts.");
            // Each with what taking it out means: its files (as .izzy/items.json records them) and its lines in Program.cs.
            var needs = new List<(string What, bool Plural, string? TakeOut)>();
            if (AppUsers.PageOf(project) is { } users)
                needs.Add(("the Users pages", true, TakeOut(state, "users", [users], ["UserAdmin", "UserEmails", "SignInTimes", "InviteTokenProvider", "ConfiguredAdminsClaimsPrincipalFactory"], project.RootNamespace + ".Admin")));
            if (project.ReadFile(host + AppRoles.Page) is not null)
                needs.Add(("the Roles pages", true, TakeOut(state, "roles", [host + AppRoles.Page], ["RoleAdmin", "AddPermissionClaims", "PermissionSeed"], project.RootNamespace + ".Admin")));
            if (state.Program.Contains("AuditingSignInManager", StringComparison.Ordinal))
            {
                // The log's table, in the context izzy added it to.
                var table = Database.ServerSources(project).FirstOrDefault(s => s.Text.Contains("DbSet<AuditEvent>", StringComparison.Ordinal)).Path is { } context
                    ? $", the AuditEvents DbSet in {context} with its using {project.RootNamespace}.Auditing" : "";
                needs.Add(("the audit log", false, TakeOut(state, "audit-log", [], ["AuditInterceptor", "Audit", "AuditingSignInManager"], project.RootNamespace + ".Auditing") is { Length: > 0 } audit ? audit + table + "; then take [Audited] off the models" : null));
            }
            if (needs.Count > 0)
            {
                var what = needs.Count == 1 ? needs[0].What : string.Join(", ", needs.SkipLast(1).Select(n => n.What)) + " and " + needs[^1].What;
                var plural = needs.Count > 1 || needs[0].Plural;
                throw new UsageException($"{char.ToUpperInvariant(what[0])}{what[1..]} {(plural ? "are" : "is")} written for Individual accounts, so izzy doesn't take the accounts out from under {(plural ? "them" : "it")}. "
                    + $"Take {(plural ? "them" : "it")} out first, then run izzy auth remove individual again."
                    + string.Concat(needs.Where(n => n.TakeOut is { Length: > 0 }).Select(n => $" {char.ToUpperInvariant(n.What[0])}{n.What[1..]}: {n.TakeOut}.")));
            }
        }

        var warnings = new List<string>();
        var notes = new List<string>();
        var deletes = new SortedSet<string>(StringComparer.Ordinal);
        var texts = new Dictionary<string, (string Original, string Text)>(StringComparer.Ordinal);
        string? Text(string path)
        {
            if (texts.TryGetValue(path, out var t)) return t.Text;
            if (project.ReadFile(path) is not { } read) return null;
            texts[path] = (read, read);
            return read;
        }
        void Write(string path, string text) => texts[path] = (texts[path].Original, text);
        var recorded = new Dictionary<string, string>(StringComparer.Ordinal);
        var login = p.Kind is "individual" or "entra" or "oidc";

        // The starter's files for the login, against its files with none: what's the login's own goes, a shared file
        // goes back to the starter's without login (or loses login's lines, when it's the app's own now).
        if (login && starter is not null)
        {
            var settings = new Dictionary<string, string>(starter.Settings, StringComparer.Ordinal) { ["UseLocalDB"] = "false" };
            settings["Auth"] = p.Kind switch { "individual" => "Individual", "entra" => "Entra", _ => "Oidc" };
            if (p.Kind == "individual")
            {
                settings["Passwords"] = state.EmailLogin ? "false" : "true";
                settings["Registration"] = state.Registration ? "true" : "false";
                settings["TwoFactor"] = state.TwoFactor ? "true" : "false";
                if (state.ConfirmEmail is { } confirm) settings["ConfirmEmail"] = confirm ? "true" : "false";
            }
            var with = starter.Render(settings);
            settings["Auth"] = "None";
            var without = starter.Render(settings);
            var changed = new List<string>();
            foreach (var (path, file) in with.OrderBy(w => w.Key, StringComparer.Ordinal))
            {
                // _Imports.razor keeps its usings: pages made since may use AuthorizeView.
                if (Skipped(path, project) || path.EndsWith("_Imports.razor", StringComparison.Ordinal)) continue;
                // The accounts' context, its migrations and the database: the people in it stay.
                if (p.Kind == "individual" && path.StartsWith(host + "Data/", StringComparison.Ordinal)) continue;
                var mine = project.ReadFile(path);
                if (!without.TryGetValue(path, out var bare))
                {
                    if (mine is null && !(file.Bytes is not null && File.Exists(Path.Combine(project.Directory!, path)))) continue;
                    var same = mine is not null && file.Text is not null && Same(mine, file.Text);
                    // The page the starter shows login with: a page of the person's own once they've changed it.
                    if (path.EndsWith("/Pages/Auth.razor", StringComparison.Ordinal) && !same)
                    {
                        warnings.Add($"{path} isn't the starter's as it made it, so izzy left it: it asks for login ([Authorize]).");
                        continue;
                    }
                    if (!same && mine is not null) changed.Add(path);
                    deletes.Add(path);
                    continue;
                }
                if (mine is null || bare.Text is null || file.Text is null || Same(file.Text, bare.Text)) continue;
                Text(path);
                if (Same(mine, file.Text)) Write(path, mine.Contains("\r\n", StringComparison.Ordinal) ? bare.Text.ReplaceLineEndings("\r\n") : bare.Text.ReplaceLineEndings("\n"));
                else if (Unmarkup(path, mine, project) is { } edited && edited != mine) Write(path, edited);
            }
            // Whoever made them: a stock app's account pages aren't the starter's either.
            if (changed.Count > 0)
                notes.Add($"{changed.Count} of the login's files {(changed.Count == 1 ? "differs" : "differ")} from izzy's starter, and {(changed.Count == 1 ? "is" : "are")} deleted with the login, changes and all: {string.Join(", ", changed.Take(8))}{(changed.Count > 8 ? $" and {changed.Count - 8} more" : "")}.");
        }
        else if (login) throw new UsageException($"izzy needs the blazor starter's files to take {p.Title} out, and this izzy has none.");
        // Every account page and the account code beside them, the starter's or added since (the email sender's).
        if (p.Kind == "individual" && project.Directory is { } root && Directory.Exists(Path.Combine(root, host, "Components", "Account")))
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root, host, "Components", "Account"), "*", SearchOption.AllDirectories))
                deletes.Add(Path.GetRelativePath(root, file).Replace('\\', '/'));
        // A menu of the app's own (a stock app's NavMenu.razor): its links to the account pages go with them.
        if (p.Kind == "individual" && project.Directory is { } appRoot)
            foreach (var file in ReleaseChanges.Files(appRoot).Where(f => f.StartsWith(host + "Components/Layout/", StringComparison.Ordinal)
                && f.EndsWith(".razor", StringComparison.Ordinal) && !f.EndsWith("/MainLayout.razor", StringComparison.Ordinal) && !deletes.Contains(f)))
                if (Text(file) is { } menu && AccountLinks().Replace(menu, "") is var edited && edited != menu) Write(file, edited);

        // Program.cs: the way's lines, and its usings.
        var program = Text(state.ProgramCs)!;
        var ns = project.RootNamespace;
        if (p.Kind == "external")
        {
            program = WithoutChained(program, p.Method) ?? throw new UsageException($"{state.ProgramCs} calls .{p.Method}( where izzy can't take it out: remove it there.");
        }
        else
        {
            string[] calls = p.Kind switch
            {
                "individual" => ["IdentityRedirectManager", "IdentityRevalidatingAuthenticationStateProvider", ".AddIdentityCookies(", "AddIdentityCore<", "AddDefaultIdentity<", "AddIdentity<",
                    "IEmailSender<", "ISignInEmailSender", "AddScoped<SignInLinks>", "AddSingleton<SignInGuard>", "SignInLinks.RateLimit", "MapAdditionalIdentityEndpoints"],
                "entra" => ["AddMicrosoftIdentityWebApp", "Configure<OpenIdConnectOptions>", "Configure<CookieAuthenticationOptions>", "MapLoginAndLogout"],
                _ => ["AddOpenIdConnect", "ConfigureCookieOidc", "MapLoginAndLogout"],
            };
            program = WithoutStatements(program, s => calls.Any(c => s.Contains(c, StringComparison.Ordinal)));
            // What the removed lines needed, once nothing else does.
            if (!program.Contains("AddRateLimiter(", StringComparison.Ordinal)) program = WithoutStatements(program, s => s.Contains("UseRateLimiter(", StringComparison.Ordinal));
            if (!program.Contains("AddAuthentication(", StringComparison.Ordinal)) program = WithoutStatements(program, s => s.Contains("UseAuthentication(", StringComparison.Ordinal));
            // The login's own comment above what stays (the cascading auth state, which a login added later needs too).
            program = Regex.Replace(program, @"^[ \t]*// Login:[^\r\n]*\r?\n(?:[ \t]*//[^\r\n]*\r?\n)*", "", RegexOptions.Multiline);
            string[] usings = p.Kind switch
            {
                "individual" => [ns + ".Components.Account", ns + ".Components.Account.Shared"],
                "entra" => ["Microsoft.Identity.Web", "Microsoft.Identity.Web.UI", "Microsoft.AspNetCore.Authentication.OpenIdConnect"],
                _ => ["Microsoft.AspNetCore.Authentication.OpenIdConnect", "Microsoft.IdentityModel.Protocols.OpenIdConnect"],
            };
            foreach (var u in usings) program = Regex.Replace(program, $@"^[ \t]*using\s+{Regex.Escape(u)}\s*;[ \t]*\r?\n", "", RegexOptions.Multiline);
            // Authentication/: OpenID Connect's helpers, named in its usings.
            if (p.Kind == "oidc") program = Regex.Replace(program, $@"^[ \t]*using\s+{Regex.Escape(ns)}\.Authentication\s*;[ \t]*\r?\n", "", RegexOptions.Multiline);
            // Preview as a role: with no login left there's no one to preview as; with another login, no Identity user to map to.
            program = AppPreview.WithoutLogin(program, identity: p.Kind != "individual");
        }
        program = Regex.Replace(program, @"(\r?\n)([ \t]*\r?\n){2,}", "$1$1");
        if (program != texts[state.ProgramCs].Original) Write(state.ProgramCs, program);

        // The project file: the way's package. Individual accounts keep Identity's, which the accounts' context needs.
        if (p.Kind != "individual" && p.Package is { } package && Text(state.Csproj) is { } csproj)
        {
            var without = Regex.Replace(csproj, $@"^[ \t]*<PackageReference\b[^>]*\bInclude=""{Regex.Escape(package)}""[^>]*?(?:/>|>[\s\S]*?</PackageReference>)[ \t]*\r?\n", "", RegexOptions.Multiline | RegexOptions.IgnoreCase);
            if (without != csproj) Write(state.Csproj, without);
        }

        // appsettings.json: the way's settings, never a connection string.
        var settingsPath = host + "appsettings.json";
        if (p.Section is { } section && Text(settingsPath) is { } json)
        {
            var edited = Settings.Remove(json, section) ?? throw new UsageException($"{settingsPath} isn't JSON izzy can change. Take {section} out there by hand.");
            if (edited != json) Write(settingsPath, edited);
        }

        // The client secret stays in user secrets, which aren't the project's: say how to take it out.
        if (Fields.FirstOrDefault(f => f.Provider == p.Id && f.Secret) is { } secret && state.SecretsSet.Contains(secret.Key!))
            notes.Add($"Its client secret stays in this machine's user secrets: dotnet user-secrets remove \"{secret.Key}\" takes it out.");
        if (p.Kind == "external") notes.Add($"Accounts that logged in with {p.Title} keep their link to it in the database; people without a password can't log in until they set one (Forgot password).");
        if (p.Kind == "individual")
        {
            notes.Add($"The accounts' tables and the people in them stay in the database, with {IdentityModel.ContextOf(state.Program) ?? "the accounts' context"} and its migrations in {host}Data/: delete them once the people log in another way.");
            notes.Add("izzy auth add entra (or oidc) gives the app its new login.");
        }
        if (login)
        {
            recorded["Auth"] = "None";
            // Pages that ask for login fail until the app logs people in again.
            var pages = new List<string>();
            if (project.Directory is { } dir)
                foreach (var file in ReleaseChanges.Files(dir).Where(f => f.EndsWith(".razor", StringComparison.OrdinalIgnoreCase) && !deletes.Contains(f)))
                    if (Regex.IsMatch(project.ReadFile(file) ?? "", @"^[ \t]*@attribute\s+\[\s*Authorize\b", RegexOptions.Multiline)) pages.Add(file);
            if (pages.Count > 0)
                warnings.Add($"{pages.Count} {(pages.Count == 1 ? "page asks" : "pages ask")} for login ({string.Join(", ", pages.Take(5))}{(pages.Count > 5 ? ", …" : "")}): opening {(pages.Count == 1 ? "it" : "them")} fails until the app logs people in again (izzy auth add).");
            if (policies.Policies.Count > 0)
                notes.Add($"The policies stay in {policies.Path}. Entra ID and OpenID Connect give roles in the token's roles claim.");
        }

        var inserts = texts.OrderBy(t => t.Key, StringComparer.Ordinal).Where(t => t.Value.Text != t.Value.Original)
            .Select(t => AppSettings.Replace(t.Key, t.Value.Original, t.Value.Text)).ToList();
        return new Removal(new Changeset
        {
            Creates = [], Inserts = inserts, Deletes = [.. deletes], Packages = [], Conflicts = [], Warnings = warnings,
            Settings = new Dictionary<string, string>(StringComparer.Ordinal) { ["Provider"] = p.Id },
        }, p, notes, recorded);
    }

    // What taking out an item izzy added means: deleting its files that are still there (as .izzy/items.json records
    // them, else the ones given), and Program.cs's lines that name its classes and the using of its namespace.
    static string TakeOut(State state, string id, string[] known, string[] names, string ns)
    {
        var project = state.Project;
        var files = new List<string>();
        try
        {
            if (JsonNode.Parse(project.ReadFile(".izzy/items.json") ?? "{}")?["items"] is JsonArray items)
                foreach (var item in items.Where(i => (string?)i?["id"] == id))
                    if (item?["files"] is JsonArray recorded) files.AddRange(recorded.Select(f => (string?)f).OfType<string>());
        }
        catch (System.Text.Json.JsonException) { }
        files = [.. (files.Count > 0 ? files : [.. known]).Distinct(StringComparer.Ordinal).Where(f => project.ReadFile(f) is not null)];
        var named = names.Where(n => Regex.IsMatch(state.Program, $@"\b{Regex.Escape(n)}\b")).ToList();
        var parts = new List<string>();
        if (files.Count > 0) parts.Add($"delete {string.Join(", ", files)}");
        var usesIt = Regex.IsMatch(state.Program, $@"^[ \t]*using\s+{Regex.Escape(ns)}\s*;", RegexOptions.Multiline);
        if (named.Count > 0) parts.Add($"{(files.Count > 0 ? "and " : "delete ")}the lines in {state.ProgramCs} that name {string.Join(", ", named.Take(named.Count - 1))}{(named.Count > 1 ? " and " : "")}{named[^1]}{(usesIt ? $", and using {ns}" : "")}");
        else if (usesIt) parts.Add($"{(files.Count > 0 ? "and " : "delete ")}using {ns} in {state.ProgramCs}");
        return string.Join(", ", parts);
    }

    // Login's lines in a file of the app's own that the starter changes for it, taken out.
    static string? Unmarkup(string path, string text, ProjectInfo project)
    {
        var name = path[(path.LastIndexOf('/') + 1)..];
        switch (name)
        {
            case "MainLayout.razor":
                text = Regex.Replace(text, @"^[ \t]*<AccountMenu\s*/>[ \t]*\r?\n", "", RegexOptions.Multiline);
                text = Regex.Replace(text, @"^[ \t]*<NavItem\b[^>]*\bHref=""auth""[^>]*>[^<]*</NavItem>[ \t]*\r?\n", "", RegexOptions.Multiline);
                // The phone menu's foot: your account, or Log in and Register.
                return Regex.Replace(text, @"^(?:[ \t]*@\*(?:(?!\*@)[\s\S])*\*@[ \t]*\r?\n)?[ \t]*<SidebarFooter>\s*<AuthorizeView>(?:(?!</AuthorizeView>)[\s\S])*?(?:<SidebarAccount\b|Account/Login|authentication/login|Account/Register)(?:(?!</AuthorizeView>)[\s\S])*</AuthorizeView>\s*</SidebarFooter>[ \t]*\r?\n", "", RegexOptions.Multiline);
            case "Routes.razor":
                text = Regex.Replace(text, @"^@using\s+[\w.]+\.Account\.Shared\s*\r?\n", "", RegexOptions.Multiline);
                return Regex.Replace(text, @"^(?<i>[ \t]*)<AuthorizeRouteView\s+RouteData=""routeData""\s+DefaultLayout=""(?<l>[^""]+)""\s*>\s*<NotAuthorized>\s*<RedirectToLogin\s*/>\s*</NotAuthorized>\s*</AuthorizeRouteView>",
                    m => $"{m.Groups["i"].Value}<RouteView RouteData=\"routeData\" DefaultLayout=\"{m.Groups["l"].Value}\" />", RegexOptions.Multiline);
            case "App.razor":
                return Regex.Replace(text, @"^[ \t]*<script src=""@Assets\[""Components/Account/Shared/PasskeySubmit\.razor\.js""\]""[^>]*></script>[ \t]*\r?\n", "", RegexOptions.Multiline);
            default:
                return text;
        }
    }

    // Program.cs without its top-level statements that <paramref name="remove"/> picks, each with the comment lines just above it.
    static string WithoutStatements(string code, Func<string, bool> remove)
    {
        var root = CSharpSyntaxTree.ParseText(code).GetCompilationUnitRoot();
        var spans = new List<(int Start, int End)>();
        foreach (var statement in root.Members.OfType<GlobalStatementSyntax>().Select(g => g.Statement))
        {
            // An if block (app.Environment.IsDevelopment()) is read inside: its statements one by one.
            IEnumerable<StatementSyntax> each = statement is IfStatementSyntax iff
                ? iff.DescendantNodes().OfType<BlockSyntax>().SelectMany(b => b.Statements)
                : [statement];
            foreach (var s in each.Where(s => remove(s.ToString())))
            {
                var start = code.LastIndexOf('\n', Math.Max(0, s.SpanStart - 1)) + 1;
                // The comment lines just above it, with no blank line between.
                while (start > 0)
                {
                    var prevStart = code.LastIndexOf('\n', Math.Max(0, start - 2)) + 1;
                    if (!code[prevStart..start].TrimStart().StartsWith("//", StringComparison.Ordinal)) break;
                    start = prevStart;
                }
                var end = code.IndexOf('\n', s.Span.End);
                spans.Add((start, end < 0 ? code.Length : end + 1));
            }
        }
        foreach (var (start, end) in spans.OrderByDescending(s => s.Start)) code = code.Remove(start, end - start);
        return code;
    }

    // Program.cs without a login chained on (.AddGoogle(…)): the call alone, or its statement when nothing else is chained on
    // AddAuthentication(); null when the app doesn't call it as izzy writes it.
    static string? WithoutChained(string code, string method)
    {
        var root = CSharpSyntaxTree.ParseText(code).GetCompilationUnitRoot();
        var call = root.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .FirstOrDefault(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: var n } && n == method);
        if (call?.Expression is not MemberAccessExpressionSyntax access) return null;
        var receiver = access.Expression;
        if (call.Parent is ExpressionStatementSyntax && receiver is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "AddAuthentication" }, ArgumentList.Arguments.Count: 0 })
            return WithoutStatements(code, s => s.Contains("." + method + "(", StringComparison.Ordinal) && !s.Contains(".AddIdentityCookies(", StringComparison.Ordinal));
        return code[..receiver.Span.End] + code[call.Span.End..];
    }

    // An AuthorizeView in a menu that links to the account pages (Account/Manage, Logout, Register, Login), with the blank line before it.
    [GeneratedRegex(@"(?:^[ \t]*\r?\n)?^[ \t]*<AuthorizeView>(?:(?!</AuthorizeView>)[\s\S])*?""Account/(?:Login|Logout|Register|Manage)""(?:(?!</AuthorizeView>)[\s\S])*</AuthorizeView>[ \t]*\r?\n", RegexOptions.Multiline)]
    private static partial Regex AccountLinks();
}
