using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

/// <summary>
/// izzy add page contact-form (Pro): a contact form that emails people a link before their message is sent. The
/// catalog's contact-form item is the pages (Components/ContactUs/) and the messages (ContactMessages/); this writes
/// what depends on the app: the two DbSets in its main context, Program.cs's lines, the ContactForm section of
/// appsettings.json (where messages go, whether people confirm, the topics) and the nav link. With --sample the
/// messages are in memory, with no database or email needed. A run again keeps its settings, brings files the
/// developer hasn't changed up to date, and leaves the others.
/// </summary>
static class AppContactForm
{
    /// <summary>The form's page, from the server project's folder.</summary>
    public const string Page = "Components/ContactUs/ContactPage.razor";

    const string Model = "ContactMessages/ContactMessage.cs";

    /// <summary>What add page contact-form does: the changeset (with the settings used), what to tell the person, the item's own files, and the context (null in memory).</summary>
    public sealed record Change(Changeset Changeset, List<string> Notes, List<string> ItemFiles, string? Context, string Route);

    /// <summary>Whether the app has the contact form: its page and its messages' file are there.</summary>
    public static bool In(ProjectInfo project) => project.ReadFile(project.Host + Page) is not null && project.ReadFile(project.Host + Model) is not null;

    public static Change Add(ProjectInfo project, Auth.State auth, ItemDefinition item, IReadOnlyDictionary<string, string> given)
    {
        var exists = project.ReadFile(project.Host + Model) is not null && project.ReadFile(project.Host + "ContactMessages/IContactStore.cs") is not null;
        var recorded = exists ? Recorded(project) : null;
        if (exists && recorded is null)
            throw new UsageException($"{project.Name} has a contact form, but .izzy/items.json doesn't say which settings it was made with, so izzy can't change it safely. Restore that file from source control, or change the contact form's files yourself.");

        var programCs = project.Host + "Program.cs";
        var settingsPath = project.Host + "appsettings.json";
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

        // What was asked, else what appsettings.json has now (To, Confirm, Topics), else what the last run used, else the defaults.
        var json = Text(settingsPath);
        string Setting(string name) => given.GetValueOrDefault(name)
            ?? (name is "To" or "Confirm" or "Topics" && json is not null ? AppEmail.Get(json, "ContactForm:" + name) : null)
            ?? recorded?.GetValueOrDefault(name) ?? item.Manifest.Parameters.First(p => p.Name == name).Default;
        var settings = Normalized(Setting);
        var route = settings["Route"];
        var sample = settings["Sample"] == "true";
        warnings.AddRange(Generator.NeedWarnings(item.Manifest, settings.ToDictionary(s => s.Key, s => (object)s.Value), new Dictionary<string, string>(), project));
        var senderPath = project.Host + "Email/EmailSender.cs";
        var sender = project.ReadFile(senderPath);
        var email = sender is not null;
        // A sender from an izzy before these two, or the developer's own: the form's emails wouldn't build with it.
        if (sender is not null && !(Regex.IsMatch(sender, @"\bstring\?\s+ReplyTo\b") && Regex.IsMatch(sender, @"\bbool\s+Automatic\b")))
            throw new UsageException($"{senderPath}'s EmailMessage has no ReplyTo and Automatic, which the contact form's emails use. Add string? ReplyTo = null and bool Automatic = false to it, and in SendAsync: if (message.ReplyTo is not null) mail.ReplyTo.Add(MailboxAddress.Parse(message.ReplyTo)); if (message.Automatic) mail.Headers.Add(\"Auto-Submitted\", \"auto-generated\"); then run izzy again.");

        if (!email && !sample && (settings["Confirm"] == "true" || settings["To"].Length > 0))
            throw new UsageException($"{project.Name} doesn't send email, which the contact form needs{(settings["Confirm"] == "true" ? " for the link that sends a message" : " to tell your team of a message")}. izzy email add smtp sets up sending first (in Development, with no server, emails go to the log), or izzy add page contact-form --sample tries the form without it.");

        var program = Text(programCs) ?? throw new UsageException($"{programCs} isn't there, so izzy can't add the contact form.");
        var sources = Crud.SourceFiles(project);
        var registered = Regex.Match(program, @"builder\.Services\.Add\w+<\s*(?:[\w.]+\.)?IContactStore\s*,\s*(?:[\w.]+\.)?(?<c>\w+)\s*>\(\);");
        var store = registered.Success ? registered.Groups["c"].Value : null;
        // A store of the developer's own, however it's registered: izzy leaves where the messages are kept to them.
        var ownStore = store is not (null or "EfContactStore" or "MemoryContactStore")
            || (store is null && sources.Select(f => f.Text).Append(program).Any(t => Regex.IsMatch(t, @"\bAdd\w+(?:<\s*(?:[\w.]+\.)?IContactStore\s*[,>]|\(\s*typeof\(\s*(?:[\w.]+\.)?IContactStore\s*\))")));
        if (sample && store == "EfContactStore")
            throw new UsageException($"{project.Name}'s contact form keeps its messages in the database already. --sample is for trying it with none.");

        // A class of the app's own by the same name would be ambiguous in the context's file.
        if (sources.Where(f => !exists || !f.Path.StartsWith(project.Host + "ContactMessages/", StringComparison.Ordinal))
                .Select(f => (f.Path, Name: Regex.Match(f.Text, @"^[^\S\n]*(?:\w+[^\S\n]+)*(?:class|record|struct)[^\S\n]+(?<name>ContactMessage|PendingContactMessage)\b", RegexOptions.Multiline).Groups["name"].Value))
                .FirstOrDefault(f => f.Name.Length > 0) is { Path: not null } own)
            throw new UsageException($"{project.Name} has a {own.Name} already ({own.Path}), and the contact form brings its own. Rename yours first.");

        var ours = new HashSet<string>(item.Files.Keys.Select(f => project.Host + f), StringComparer.Ordinal);
        foreach (var address in new[] { route, route + "/confirm" })
            if (Pages.RouteOf(project, address, ours) is { } taken)
                throw new UsageException($"{taken} has the address /{address} already. Give the contact form another with --route, such as --route contact-us, or delete that page first.");

        // Where the messages are kept: tables in the app's main context (Identity's, else the first Program.cs registers).
        string? main = null, contextNamespace = null;
        if (!sample && !ownStore)
        {
            var contexts = Regex.Matches(program, @"\bAddDbContext(?:Factory|Pool|PooledFactory)?<\s*(?:[\w.]+\.)?(?<c>\w+)\s*>").Select(m => m.Groups["c"].Value).Distinct().ToList();
            if (contexts.Count == 0)
                throw new UsageException($"{project.Name} has no database to keep the messages in: izzy database add sets one up. To try the contact form first, izzy add page contact-form --sample keeps them in memory.");
            main = IdentityModel.ContextOf(program) is { } identity && contexts.Contains(identity) ? identity : contexts[0];
            (var contextFile, contextNamespace) = AppAuditLog.ContextFile(sources, main)
                ?? throw new UsageException($"izzy couldn't find the class {main} (the DbContext Program.cs registers) in {project.Name}'s files.");
            var contextText = Text(contextFile)!;
            if (!Regex.IsMatch(contextText, @"DbSet<\s*(?:[\w.]+\.)?PendingContactMessage\s*>"))
            {
                if (Regex.IsMatch(contextText, @"DbSet<[^>]+>\s+ContactMessages\b"))
                    throw new UsageException($"{contextFile} has a DbSet named ContactMessages already, which the contact form's own needs. Rename yours first.");
                Write(contextFile, AppAuditLog.WithMembers(contextText, main,
                    [
                        ("The contact form's messages (ContactMessages/ContactMessage.cs).", "public DbSet<ContactMessage> ContactMessages => Set<ContactMessage>();"),
                        ("Those whose sender hasn't opened the emailed link yet.", "public DbSet<PendingContactMessage> PendingContactMessages => Set<PendingContactMessage>();"),
                    ], project.RootNamespace + ".ContactMessages")
                    ?? throw new UsageException($"izzy couldn't add the messages' tables to {contextFile}: add DbSets of ContactMessage and PendingContactMessage, named ContactMessages and PendingContactMessages, to {main} (using {project.RootNamespace}.ContactMessages;), then run izzy again."));
            }
        }

        // Program.cs: the settings, the store and the form's services. A store of the developer's own stays.
        var before = program;
        var line = sample ? "builder.Services.AddSingleton<IContactStore, MemoryContactStore>();" : "builder.Services.AddScoped<IContactStore, EfContactStore>();";
        if (!Regex.IsMatch(program, @"\bAdd\w+<\s*(?:[\w.]+\.)?ContactInbox\s*>"))
            program = Auth.Code.BeforeBuild(program,
            [
                "// The contact form (ContactMessages/, izzy add page contact-form): the ContactForm section of appsettings.json, and where its messages are kept.",
                "builder.Services.Configure<ContactOptions>(builder.Configuration.GetSection(ContactOptions.Section));",
                .. ownStore ? Array.Empty<string>() : [line],
                "builder.Services.AddScoped<ContactMail>();",
                "builder.Services.AddScoped<ContactInbox>();",
            ], programCs);
        else if (store == "MemoryContactStore" && !sample)
        {
            program = program.Replace(registered.Value, line, StringComparison.Ordinal);
            notes.Add("New messages are kept in the database now. Delete ContactMessages/MemoryContactStore.cs when you're done with it.");
        }
        if (program != before) Write(programCs, Auth.Code.Usings(program, [project.RootNamespace + ".ContactMessages"]));

        // appsettings.json: each setting that's new or changed.
        if (json is not null)
        {
            var text = json;
            foreach (var name in new[] { "To", "Confirm", "Topics" })
            {
                if (AppEmail.Get(text, "ContactForm:" + name) is { } now && now.Equals(settings[name], name == "Confirm" ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) continue;
                text = Auth.Settings.Set(text, "ContactForm:" + name, settings[name]) ?? throw new UsageException($"{settingsPath} isn't JSON izzy can read, so izzy can't write the ContactForm section there.");
                // True and false as JSON has them.
                if (name == "Confirm") text = Regex.Replace(text, $@"(""Confirm""\s*:\s*)""{settings[name]}""", "$1" + settings[name]);
            }
            if (text != json) Write(settingsPath, text);
        }
        else warnings.Add($"{settingsPath} isn't there, so set the ContactForm section with environment variables: ContactForm__To, ContactForm__Confirm and ContactForm__Topics.");

        var past = recorded is null ? null : Normalized(n => recorded.GetValueOrDefault(n) ?? Setting(n));
        Link(route, past?["Route"]);
        if (past is not null && past["Route"] != route)
            notes.Add($"The contact form moved from /{past["Route"]} to /{route}. Links to its old address outside the menu need changing, and links already emailed stop working.");

        // The item's files with the app's names. A file still as izzy wrote it moves on with the app (its first login, a
        // database, email), and one the developer changed is theirs. What the app was like at the last run isn't
        // recorded, so a file is izzy's when it's what any such app would have been given.
        var userType = "IdentityUser";
        var userNamespace = "";
        if (auth.Individual)
        {
            userType = IdentityModel.Read(project, program, IdentityModel.ContextOf(program)).UserType;
            if (userType != "IdentityUser") userNamespace = AppUsers.Namespace(project, userType) ?? project.RootNamespace + ".Data";
        }
        var fallback = AppPolicies.HasFallback(project) || AppRoutes.AuthorizingImports(project, project.Host + Page) is not null;
        var both = new[] { true, false };
        var pasts = past is null ? [] : (from f in both from e in both from a in both select Files(past, f, e, a)).ToList();
        bool Changed(string path) => project.ReadFile(path) is { } there && !pasts.Any(was => was.TryGetValue(path, out var text) && Lines(text) == Lines(there));

        // The two pages link to each other by address: with one of them the developer's, moving the rest would break every emailed link.
        if (past is not null && past["Route"] != route
            && new[] { Page, "Components/ContactUs/ConfirmMessage.razor" }.Select(f => project.Host + f).Where(Changed).ToList() is { Count: > 0 } edited)
            throw new UsageException($"--route changes {string.Join(" and ", edited)}, which you've changed, and the contact form's two pages have to match. izzy wrote nothing: change the address in both by hand.");

        var made = Files(settings, fallback, email, auth.Individual);
        var creates = new List<FileCreate>();
        var inserts = new List<TextInsert>();
        foreach (var (path, text) in made)
        {
            // With a store of their own, izzy's stores are theirs to keep or delete.
            if (ownStore && Path.GetFileName(path) is ("EfContactStore.cs" or "MemoryContactStore.cs")) continue;
            if (project.ReadFile(path) is not { } there) creates.Add(new FileCreate(path, text, null));
            else if (Lines(there) == Lines(text)) { }
            else if (!Changed(path))
                inserts.Add(AppSettings.Replace(path, there, text.ReplaceLineEndings(there.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n")));
            else notes.Add($"{path} isn't as izzy last wrote it, so izzy kept it.");
        }
        foreach (var (path, text) in texts.OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            if (originals[path] is not { } original) creates.Add(new FileCreate(path, text, null));
            else if (original != text) inserts.Add(AppSettings.Replace(path, original, text));
        }

        if (main is not null && !(recorded is not null && store == "EfContactStore"))
            notes.Add($"The messages are new tables in {main}'s database: make them with {Database.Ef(project, "migrations add ContactForm", main)}, then {Database.Update(project, main)}.");
        if (recorded is null)
        {
            notes.Add($"The contact form is at /{route}, open to everyone. Its settings are the ContactForm section of {settingsPath}.");
            if (settings["To"].Length == 0)
                notes.Add($"Your team isn't emailed about messages: izzy add page contact-form --to support@example.com emails each one to them{(email ? "" : ", after izzy email add smtp")}.");
            if (sample)
                notes.Add($"Messages are in memory, and last until the app stops.{(email ? "" : " With no email sender, the page shows the link itself in Development.")} To keep them in {project.Name}'s database, run izzy add page contact-form --sample false.");
        }
        // Said when it starts to keep real messages: at once, or on the move from --sample.
        if (!sample && (recorded is null || past?["Sample"] == "true"))
        {
            if (main is not null)
                notes.Add($"To read the messages in the app, {(auth.Individual || auth.Entra || auth.Oidc ? "" : "add login first (izzy auth add individual), then ")}make pages for them that only your admins can open: izzy policy add ReadMessages --role Admin, then izzy add crud ContactMessage --mode pages --actions view,delete --access ReadMessages.");
            if (email && settings["Confirm"] == "true" && (json is null || string.IsNullOrWhiteSpace(AppEmail.Get(json, "Email:AppUrl"))))
                notes.Add("In production, set Email:AppUrl to the app's address (https://www.example.com), which the emailed link starts with. Without it, the link starts with the address each request came to, which a request can fake.");
        }
        return new Change(new Changeset
        {
            Creates = [.. creates.OrderBy(c => c.Path, StringComparer.Ordinal)], Inserts = inserts, Packages = [], Conflicts = [], Warnings = warnings, Settings = settings,
        }, notes, [.. made.Keys.OrderBy(k => k != project.Host + Page).ThenBy(k => k, StringComparer.Ordinal)], main, route);

        // A link in the app's menu, unless it has one there, before the Admin links.
        void Link(string to, string? from)
        {
            var menu = Pages.Nav(project);
            if (menu.Text is not { } nav)
            {
                notes.Add(Pages.NoMenuNote(project, menu.File, to, null));
                return;
            }
            if (Regex.IsMatch(nav, $@"<NavItem\b[^>]*\bHref=""/?{Regex.Escape(to)}""", RegexOptions.IgnoreCase)) return;
            // The address changed: the link it had moves with it.
            if (from is { Length: > 0 } && Regex.Match(nav, $@"(<NavItem\b[^>]*\bHref=""/?){Regex.Escape(from)}(?="")", RegexOptions.IgnoreCase) is { Success: true } link)
            {
                Write(menu.File, nav[..link.Index] + link.Groups[1].Value + to + nav[(link.Index + link.Length)..]);
                return;
            }
            var admin = Regex.Match(nav, @"^[ \t]*<NavLabel>Admin</NavLabel>", RegexOptions.Multiline);
            var linked = admin.Success
                ? AppUsers.NavLink(nav[..admin.Index], menu.Anchor, to, "Lucide.Mail", "Contact us", "") is { } head ? head + nav[admin.Index..] : null
                : AppUsers.NavLink(nav, menu.Anchor, to, "Lucide.Mail", "Contact us", "");
            if (linked is not null) Write(menu.File, linked);
            else notes.Add($"izzy couldn't find where {menu.File}'s links end, so no link was added: link to /{to}.");
        }

        Dictionary<string, string> Files(Dictionary<string, string> with, bool hasFallback, bool hasEmail, bool hasAccounts)
        {
            var tokens = new Dictionary<string, string>(project.Tokens)
            {
                ["ContextType"] = main ?? "",
                ["ContextNamespace"] = contextNamespace ?? "",
                ["UserType"] = userType,
                ["UserNamespace"] = userNamespace,
            };
            var facts = new Dictionary<string, object>(project.Facts)
            {
                ["InDatabase"] = with["Sample"] != "true" && (!ownStore || Regex.IsMatch(program, @"\bAddDbContext(?:Factory|Pool|PooledFactory)?<")),
                ["ContextImported"] = contextNamespace is { Length: > 0 },
                ["Fallback"] = hasFallback,
                ["HasEmail"] = hasEmail,
                ["HasAccounts"] = hasAccounts,
                ["UserImported"] = userNamespace.Length > 0,
            };
            // Nothing there: what's in the way is settled above, file by file.
            return Generator.Generate(item, with, project with { Tokens = tokens, Facts = facts, ReadFile = _ => null }).Creates
                .Where(c => c.Text is not null).ToDictionary(c => c.Path, c => c.Text!, StringComparer.Ordinal);
        }
    }

    static string Lines(string text) => text.ReplaceLineEndings("\n");

    // The settings as the app takes them: the address with no slash at either end, one email address, the topics each once.
    static Dictionary<string, string> Normalized(Func<string, string> setting)
    {
        var route = setting("Route").Trim().Trim('/');
        if (!Regex.IsMatch(route, @"^[A-Za-z0-9._~-]+(?:/[A-Za-z0-9._~-]+)*$"))
            throw new UsageException($"--route is an address in the app, such as contact or support/contact, not \"{route}\".");
        var to = setting("To").Trim();
        if (!Regex.IsMatch(to, AppEmail.AddressPattern))
            throw new UsageException($"--to is your team's email address, such as support@example.com, not \"{to}\".");
        var topics = setting("Topics").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToList();
        if (topics.FirstOrDefault(t => t.Length > 100) is { } tooLong)
            throw new UsageException($"--topics are 100 characters or fewer each, and \"{tooLong}\" is longer.");
        string Flag(string name) => setting(name).ToLowerInvariant() is "true" or "false" ? setting(name).ToLowerInvariant()
            : throw new UsageException($"--{name.ToLowerInvariant()} is true or false, not \"{setting(name)}\".");
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Route"] = route, ["To"] = to, ["Confirm"] = Flag("Confirm"), ["Topics"] = string.Join(", ", topics), ["Sample"] = Flag("Sample"),
        };
    }

    // The settings the last run recorded (.izzy/items.json); null when it isn't there or can't be read.
    static Dictionary<string, string>? Recorded(ProjectInfo project)
    {
        try
        {
            if (JsonNode.Parse(project.ReadFile(".izzy/items.json") ?? "{}")?["items"] is not JsonArray items
                || items.OfType<JsonObject>().LastOrDefault(i => (string?)i["id"] == "contact-form")?["settings"] is not JsonObject settings) return null;
            return settings.Where(s => s.Value is JsonValue).ToDictionary(s => s.Key, s => s.Value!.ToString(), StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
