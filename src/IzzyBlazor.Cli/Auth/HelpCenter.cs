using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

/// <summary>
/// izzy add page help-center (Pro): a public help center and the pages its team writes it on. The catalog's help-center
/// item is the articles and where they're kept (Articles/), the public pages (Components/HelpCenter/) and the editor
/// (Components/Pages/Admin/Article*.razor); this writes what depends on the app: the articles' DbSets in its main
/// context, the store and clock in Program.cs, the ManageArticles policy and the nav links. With --sample the
/// articles are in memory, so it needs no database, and in an app with no login only the public pages are made. A run
/// again keeps its settings, brings files the developer hasn't changed up to date, and leaves the others.
/// </summary>
static class AppHelpCenter
{
    /// <summary>The policy the editor asks for, unless a kit names one of its own.</summary>
    public const string Policy = "ManageArticles";

    /// <summary>The front page, and the editor's list, from the server project's folder.</summary>
    public const string Page = "Components/HelpCenter/HelpHome.razor", Editor = "Components/Pages/Admin/ArticleList.razor";

    const string Admin = "Admin", Model = "Articles/Article.cs";

    /// <summary>What add page help-center does: the changeset (with the settings used), what to tell the person, the item's own files, and the context (null in memory).</summary>
    public sealed record Change(Changeset Changeset, List<string> Notes, List<string> ItemFiles, string? Context, string Route, string? AdminRoute);

    /// <summary>Whether the app has the help center: its articles' file and its front page are there.</summary>
    public static bool In(ProjectInfo project) => project.ReadFile(project.Host + Page) is not null && project.ReadFile(project.Host + Model) is not null;

    public static Change Add(ProjectInfo project, Auth.State auth, ItemDefinition item, IReadOnlyDictionary<string, string> given)
    {
        // What was asked, else what the last run used, else the defaults.
        var model = project.ReadFile(project.Host + Model);
        var exists = model is not null && project.ReadFile(project.Host + "Articles/IArticleStore.cs") is not null;
        var recorded = exists ? Recorded(project) : null;
        // With no record, the defaults could move its addresses or its articles.
        if (exists && recorded is null)
            throw new UsageException($"{project.Name} has a help center, but .izzy/items.json doesn't say which settings it was made with, so izzy can't change it safely. Restore that file from source control, or change the help center's files yourself.");
        string Setting(string name) => given.GetValueOrDefault(name) ?? recorded?.GetValueOrDefault(name) ?? item.Manifest.Parameters.First(p => p.Name == name).Default;
        var settings = Normalized(Setting);
        var (route, adminRoute, contact) = (settings["Route"], settings["AdminRoute"], settings["Contact"]);
        var sample = settings["Sample"] == "true";
        var policyName = settings["Policy"];
        var editor = auth.Individual || auth.Entra || auth.Oidc;

        if (!editor && !sample)
            throw new UsageException($"{project.Name} doesn't log people in, so no one could be let in to write its articles. izzy auth add individual adds accounts first, or izzy add page help-center --sample makes the public pages with sample articles in memory.");
        var policies = AppPolicies.Read(project);
        if (editor && (policies.RoleList || policies.RoleConstants.Count > 0))
            throw new UsageException($"{policies.Path} keeps the app's roles and who has them (the CRM kit's), so izzy can't add the {policyName} policy to it.");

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

        var program = Text(programCs) ?? throw new UsageException($"{programCs} isn't there, so izzy can't add the help center.");
        var sources = Crud.SourceFiles(project);
        var registered = Regex.Match(program, @"builder\.Services\.Add\w+<\s*(?:[\w.]+\.)?IArticleStore\s*,\s*(?:[\w.]+\.)?(?<c>\w+)\s*>\(\);");
        var store = registered.Success ? registered.Groups["c"].Value : null;
        // A store of the developer's own, however it's registered: izzy leaves where the articles are kept to them.
        var ownStore = store is not (null or "EfArticleStore" or "MemoryArticleStore")
            || (store is null && sources.Select(f => f.Text).Append(program).Any(t => Regex.IsMatch(t, @"\bAdd\w+(?:<\s*(?:[\w.]+\.)?IArticleStore\s*[,>]|\(\s*typeof\(\s*(?:[\w.]+\.)?IArticleStore\s*\))")));
        if (sample && store == "EfArticleStore")
            throw new UsageException($"{project.Name}'s help center keeps its articles in the database already. --sample is for trying it with none.");

        // A class of the app's own by the same name would be ambiguous in the context's file.
        if (sources.Where(f => !exists || !f.Path.StartsWith(project.Host + "Articles/", StringComparison.Ordinal))
                .Select(f => (f.Path, Name: Regex.Match(f.Text, @"^[^\S\n]*(?:\w+[^\S\n]+)*(?:class|record|struct)[^\S\n]+(?<name>Article|ArticleCategory)\b", RegexOptions.Multiline).Groups["name"].Value))
                .FirstOrDefault(f => f.Name.Length > 0) is { Path: not null } own)
            throw new UsageException($"{project.Name} has a {own.Name} already ({own.Path}), and the help center brings its own. Rename yours first.");

        var ours = new HashSet<string>(item.Files.Keys.Select(f => project.Host + f), StringComparer.Ordinal);
        if (editor && (Same(route, adminRoute) || Same(Prefix(route) + "articles", adminRoute)))
            throw new UsageException($"The help center's pages at /{route} and the article editor at /{adminRoute} would have the same addresses. Give the help center another with --route, such as --route support.");
        foreach (var address in new[] { route, Prefix(route) + "topics/{Slug}", Prefix(route) + "articles/{Slug}" }.Concat(editor ? new[] { adminRoute } : []))
            if (Pages.RouteOf(project, address, ours) is { } taken)
                throw new UsageException($"{taken} has the address /{address} already. " + (address == adminRoute
                    ? "izzy writes the article editor there, so give that page another address first."
                    : "Give the help center another with --route, such as --route support."));

        // Where the articles are kept: tables in the app's main context (Identity's, else the first Program.cs registers).
        string? main = null, contextNamespace = null;
        if (!sample && !ownStore)
        {
            var contexts = Regex.Matches(program, @"\bAddDbContext(?:Factory|Pool|PooledFactory)?<\s*(?:[\w.]+\.)?(?<c>\w+)\s*>").Select(m => m.Groups["c"].Value).Distinct().ToList();
            if (contexts.Count == 0)
                throw new UsageException($"{project.Name} has no database to keep the articles in: izzy database add sets one up. To try the help center first, izzy add page help-center --sample keeps sample articles in memory.");
            main = IdentityModel.ContextOf(program) is { } identity && contexts.Contains(identity) ? identity : contexts[0];
            (var contextFile, contextNamespace) = AppAuditLog.ContextFile(sources, main)
                ?? throw new UsageException($"izzy couldn't find the class {main} (the DbContext Program.cs registers) in {project.Name}'s files.");
            var contextText = Text(contextFile)!;
            if (!Regex.IsMatch(contextText, @"DbSet<\s*(?:[\w.]+\.)?ArticleCategory\s*>"))
            {
                if (Regex.IsMatch(contextText, @"DbSet<[^>]+>\s+Articles\b"))
                    throw new UsageException($"{contextFile} has a DbSet named Articles already, which the help center's own needs. Rename yours first.");
                Write(contextFile, AppAuditLog.WithMembers(contextText, main,
                    [("The help center's articles (Articles/Article.cs).", "public DbSet<Article> Articles => Set<Article>();"), ("Its topics.", "public DbSet<ArticleCategory> ArticleCategories => Set<ArticleCategory>();")],
                    project.RootNamespace + ".Articles")
                    ?? throw new UsageException($"izzy couldn't add the articles' tables to {contextFile}: add public DbSet<Article> Articles => Set<Article>(); and public DbSet<ArticleCategory> ArticleCategories => Set<ArticleCategory>(); to {main} (using {project.RootNamespace}.Articles;), then run izzy again."));
            }
        }

        // The policy the editor asks for: the Admin role. One the app has already is kept as it is.
        if (editor)
        {
            if (policies.Find(policyName) is null)
            {
                var change = AppPolicies.Add(policies, auth, policyName, [Admin], false, [], "Write help center articles.");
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
        }

        // Program.cs: the store and the clock. A store of the developer's own stays.
        program = Text(programCs)!;
        var before = program;
        if (auth.Individual) program = AppPolicies.AddIdentityRoles(project, program, programCs, warnings);
        var line = sample ? "builder.Services.AddSingleton<IArticleStore, MemoryArticleStore>();" : "builder.Services.AddScoped<IArticleStore, EfArticleStore>();";
        if (ownStore) { }
        else if (store is null)
            program = Auth.Code.BeforeBuild(program,
                ["// The help center (Articles/, izzy add page help-center): where its articles are kept, and the time zone it shows.", line, "builder.Services.AddScoped<ArticleClock>();"], programCs);
        else if (store == "MemoryArticleStore" && !sample)
        {
            program = program.Replace(registered.Value, line, StringComparison.Ordinal);
            notes.Add("The articles are in the database now, which starts empty: the sample ones aren't copied. Delete Articles/MemoryArticleStore.cs and Articles/ArticleSamples.cs when you're done with them.");
        }
        if (program != before) Write(programCs, Auth.Code.Usings(program, [project.RootNamespace + ".Articles"]));

        var past = recorded is null ? null : Normalized(n => recorded.GetValueOrDefault(n) ?? Setting(n));
        Link(route, past?["Route"], "Lucide.LifeBuoy", "Help", null);
        if (editor) Link(adminRoute, past?["AdminRoute"], "Lucide.BookOpen", "Articles", policyName);
        if (past is not null && past["Route"] != route)
            notes.Add($"The help center moved from /{past["Route"]} to /{route}. Links to its old address outside the menu need changing.");

        // The item's files with the app's names. A file still as izzy wrote it moves on with the app (its first login, a
        // database, the audit log), and one the developer changed is theirs. What the app was like at the last run isn't
        // recorded, so a file is izzy's when it's what any such app would have been given.
        var fallback = AppPolicies.HasFallback(project) || AppRoutes.AuthorizingImports(project, project.Host + Page) is not null;
        var crumbs = AppUsers.HeaderCrumbs(overlay);
        var hadSubject = project.ReadFile(project.Host + "Components/HelpCenter/HelpCenterContact.razor")?.Contains("string Link(", StringComparison.Ordinal) == true;
        var hadEditor = project.ReadFile(project.Host + Editor) is not null;
        var wasAudited = model?.Contains("[Audited(", StringComparison.Ordinal) == true;
        var pasts = past is null ? [] : (from f in new[] { fallback, !fallback } from c in new[] { crumbs, !crumbs } select Files(past, hadEditor, wasAudited, hadSubject, f, c)).ToList();
        bool Changed(string path) => project.ReadFile(path) is { } there && !pasts.Any(was => was.TryGetValue(path, out var text) && Lines(text) == Lines(there));

        var subject = TakesSubject(project, contact);
        var audited = !sample && AppAuditLog.In(project);
        var made = Files(settings, editor, audited, subject, fallback, crumbs);
        if (past is not null)
        {
            // Votes and the contact address are in several files that have to agree: with one of them changed by the
            // developer, updating the rest would leave an app that doesn't build.
            List<string> Blocking(Dictionary<string, string> with, bool withSubject)
            {
                var old = Files(with, editor, audited, withSubject, fallback, crumbs);
                return [.. made.Keys.Union(old.Keys).Where(f => made.GetValueOrDefault(f) != old.GetValueOrDefault(f) && Changed(f)).Order(StringComparer.Ordinal)];
            }
            if (past["Contact"] == contact && subject != hadSubject && Blocking(settings, hadSubject).Count > 0)
                made = Files(settings, editor, audited, subject = hadSubject, fallback, crumbs);
            foreach (var name in new[] { "Votes", "Contact" })
                if (past[name] != settings[name]
                    && Blocking(new(settings) { [name] = past[name] }, name == "Contact" ? hadSubject : subject) is { Count: > 0 } blocking)
                    throw new UsageException($"--{name.ToLowerInvariant()} changes {string.Join(" and ", blocking)}, which you've changed, and the rest of the help center has to match. izzy wrote nothing: make this change by hand.");
        }
        var itemFiles = made.Keys.ToList();
        // The samples left from before the database still have to build.
        if (past is not null && !sample)
            foreach (var (path, text) in Files(new(settings) { ["Sample"] = "true" }, editor, audited, subject, fallback, crumbs))
                if (!made.ContainsKey(path) && project.ReadFile(path) is not null)
                {
                    foreach (var was in pasts) was.TryAdd(path, Files(new(past) { ["Sample"] = "true" }, hadEditor, wasAudited, hadSubject, fallback, crumbs)[path]);
                    if (past["Votes"] != settings["Votes"] && Changed(path))
                        throw new UsageException($"--votes changes {path}, which you've changed. izzy wrote nothing: delete that file if you're done with the samples, then run izzy again.");
                    made[path] = text;
                }
        var creates = new List<FileCreate>();
        var inserts = new List<TextInsert>();
        foreach (var (path, text) in made)
        {
            // With a store of their own, izzy's stores are theirs to keep or delete.
            if (ownStore && Path.GetFileName(path) is ("EfArticleStore.cs" or "MemoryArticleStore.cs" or "ArticleSamples.cs")) continue;
            if (project.ReadFile(path) is not { } there) creates.Add(new FileCreate(path, text, null));
            else if (Lines(there) == Lines(text)) { }
            else if (!Changed(path))
                inserts.Add(AppSettings.Replace(path, there, text.ReplaceLineEndings(there.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n")));
            else if (itemFiles.Contains(path)) notes.Add($"{path} isn't as izzy last wrote it, so izzy kept it.");
        }
        foreach (var (path, text) in texts.OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            if (originals[path] is not { } original) creates.Add(new FileCreate(path, text, null));
            else if (original != text) inserts.Add(AppSettings.Replace(path, original, text));
        }

        if (main is not null && !(recorded is not null && store == "EfArticleStore"))
            notes.Add($"The articles are new tables in {main}'s database: make them with {Database.Ef(project, "migrations add HelpCenter", main)}, then {Database.Update(project, main)}.");
        else if (past is not null && past["Votes"] != settings["Votes"])
            notes.Add(main is null ? $"Your article store has to match IArticleStore, whose votes changed with --votes {settings["Votes"]}."
                : $"The articles' table changed (Yes and No, the votes): {Database.Ef(project, "migrations add HelpCenterVotes", main)}, then {Database.Update(project, main)}.");
        if (recorded is null)
        {
            notes.Add(editor
                ? $"The help center is at /{route}, open to everyone, and its articles are written at /{adminRoute}, for the Admin role (Policies.{policyName})."
                : $"The help center is at /{route}. {project.Name} doesn't log people in, so izzy made no pages to write articles on: after izzy auth add individual, run izzy add page help-center again to add them.");
            if (sample)
                notes.Add($"Its articles are samples in memory (Articles/ArticleSamples.cs), and changes last until the app stops. To keep them in {project.Name}'s database, run izzy add page help-center --sample false.");
        }
        return new Change(new Changeset
        {
            Creates = [.. creates.OrderBy(c => c.Path, StringComparer.Ordinal)], Inserts = inserts, Packages = [], Conflicts = [], Warnings = warnings, Settings = settings,
        }, notes, [.. itemFiles.OrderBy(k => k != project.Host + Page).ThenBy(k => k, StringComparer.Ordinal)], main, route, editor ? adminRoute : null);

        // A link in the app's menu, unless it has one there: the public one before the Admin links.
        void Link(string to, string? from, string icon, string label, string? policy)
        {
            if (to.Length == 0) return;
            var menu = Pages.Nav(overlay);
            if (menu.Text is not { } nav)
            {
                notes.Add(Pages.NoMenuNote(project, menu.File, to, policy));
                return;
            }
            if (Regex.IsMatch(nav, $@"<NavItem\b[^>]*\bHref=""/?{Regex.Escape(to)}""", RegexOptions.IgnoreCase)) return;
            // The address changed: the link it had moves with it.
            if (from is { Length: > 0 } && Regex.Match(nav, $@"(<NavItem\b[^>]*\bHref=""/?){Regex.Escape(from)}(?="")", RegexOptions.IgnoreCase) is { Success: true } link)
            {
                Write(menu.File, nav[..link.Index] + link.Groups[1].Value + to + nav[(link.Index + link.Length)..]);
                return;
            }
            var attribute = "";
            if (policy is not null)
            {
                attribute = AppPolicies.NavAttribute(new AppPolicies.Access("Policy", policies.Find(policy)!), policies, menu.File);
                if (AppPolicies.WithoutNavPolicy(project) is { } old)
                {
                    attribute = "";
                    warnings.Add(AppPolicies.NavPolicyLeftOff(old, policy, to));
                }
            }
            var admin = policy is null ? Regex.Match(nav, @"^[ \t]*<NavLabel>Admin</NavLabel>", RegexOptions.Multiline) : Match.Empty;
            var linked = admin.Success
                ? AppUsers.NavLink(nav[..admin.Index], menu.Anchor, to, icon, label, attribute) is { } head ? head + nav[admin.Index..] : null
                : AppUsers.NavLink(nav, menu.Anchor, to, icon, label, attribute);
            if (linked is not null) Write(menu.File, linked);
            else notes.Add($"izzy couldn't find where {menu.File}'s links end, so no link was added: link to /{to}{(policy is null ? "" : $" with Policy=\"@Policies.{policy}\"")}.");
        }

        Dictionary<string, string> Files(Dictionary<string, string> with, bool hasEditor, bool isAudited, bool takesSubject, bool hasFallback, bool headerCrumbs)
        {
            var tokens = new Dictionary<string, string>(project.Tokens)
            {
                ["Prefix"] = Prefix(with["Route"]),
                ["ContextType"] = main ?? "",
                ["ContextNamespace"] = contextNamespace ?? "",
                ["SecurityNamespace"] = policies.Namespace,
            };
            var facts = new Dictionary<string, object>(project.Facts)
            {
                ["HasEditor"] = hasEditor,
                ["HasAudit"] = isAudited,
                ["InDatabase"] = with["Sample"] != "true",
                ["ContextImported"] = contextNamespace is { Length: > 0 },
                ["HasContact"] = with["Contact"].Length > 0,
                ["ContactSubject"] = takesSubject,
                ["Fallback"] = hasFallback,
                ["HeaderCrumbs"] = headerCrumbs,
            };
            // Nothing there: what's in the way is settled above, file by file.
            return Generator.Generate(item, with, project with { Tokens = tokens, Facts = facts, ReadFile = _ => null }).Creates
                .Where(c => c.Text is not null).ToDictionary(c => c.Path, c => c.Text!, StringComparer.Ordinal);
        }
    }

    static string Lines(string text) => text.ReplaceLineEndings("\n");

    static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    static string Prefix(string route) => route.Length == 0 ? "" : route + "/";

    // The settings as the files take them: addresses with no slash at either end, an email address as a mailto link.
    static Dictionary<string, string> Normalized(Func<string, string> setting)
    {
        string Address(string name, string option)
        {
            var address = setting(name).Trim().Trim('/');
            if (address.Length > 0 && !Regex.IsMatch(address, @"^[A-Za-z0-9._~-]+(?:/[A-Za-z0-9._~-]+)*$"))
                throw new UsageException($"--{option} is an address in the app, such as help or support/articles, not \"{address}\".");
            return address;
        }
        var route = Address("Route", "route");
        var adminRoute = Address("AdminRoute", "admin-route");
        if (adminRoute.Length == 0) throw new UsageException("--admin-route is an address in the app, such as admin/articles.");
        var contact = setting("Contact").Trim();
        if (contact == "/" || Regex.IsMatch(contact, @"[\s""'<>{}\\]") || (Regex.IsMatch(contact, @"^[A-Za-z][A-Za-z0-9+.-]*:") && !Regex.IsMatch(contact, @"^(?:https?|mailto|tel):", RegexOptions.IgnoreCase)))
            throw new UsageException($"--contact is a page's address, a URL or an email address, such as contact or support@example.com, not \"{contact}\".");
        if (Regex.IsMatch(contact, @"^[^/:?]+@[^/:?]+(?:\?.*)?$")) contact = "mailto:" + contact;
        else if (contact.StartsWith('/') && !contact.StartsWith("//", StringComparison.Ordinal)) contact = contact.TrimStart('/');
        string Flag(string name) => setting(name).ToLowerInvariant() is "true" or "false" ? setting(name).ToLowerInvariant()
            : throw new UsageException($"--{name.ToLowerInvariant()} is true or false, not \"{setting(name)}\".");
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Route"] = route, ["Contact"] = contact, ["Votes"] = Flag("Votes"), ["Sample"] = Flag("Sample"), ["AdminRoute"] = adminRoute, ["Policy"] = setting("Policy"),
        };
    }

    // Whether the contact address takes a subject: an email does, and a page of the app's that reads ?subject=.
    static bool TakesSubject(ProjectInfo project, string contact)
    {
        if (contact.Length == 0 || contact.Contains('?')) return false;
        if (contact.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) return true;
        return Pages.RazorFiles(project).Any(f => project.ReadFile(f) is { } text
            && Regex.IsMatch(text, $@"^\s*@page\s+""/{Regex.Escape(contact)}""", RegexOptions.Multiline | RegexOptions.IgnoreCase)
            && Regex.IsMatch(text, @"\[SupplyParameterFromQuery(?:\(\s*Name\s*=\s*""subject""\s*\)\]|\][^;{]*\bSubject\b)", RegexOptions.IgnoreCase));
    }

    // The settings the last run recorded (.izzy/items.json); null when it isn't there or can't be read.
    static Dictionary<string, string>? Recorded(ProjectInfo project)
    {
        try
        {
            if (JsonNode.Parse(project.ReadFile(".izzy/items.json") ?? "{}")?["items"] is not JsonArray items
                || items.OfType<JsonObject>().LastOrDefault(i => (string?)i["id"] == "help-center")?["settings"] is not JsonObject settings) return null;
            return settings.Where(s => s.Value is JsonValue).ToDictionary(s => s.Key, s => s.Value!.ToString(), StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
