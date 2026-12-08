using System.Text.RegularExpressions;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

/// <summary>
/// izzy add page notifications (Pro): notifications in the app and by email. The catalog's notifications item is the
/// model and service (Notifications/), the pages and the header's bell; this writes what depends on the app: the
/// three tables' DbSets in the accounts' context, Program.cs's lines (the service, the bell's count, the hourly
/// worker, and with the layout in the browser the count's address), and the bell before the header's account menu.
/// </summary>
static class AppNotifications
{
    /// <summary>Where the list is, from the server project's folder, and its address.</summary>
    public const string Page = "Components/Pages/Notifications/NotificationList.razor", Route = "notifications";

    /// <summary>What add page notifications does: the changeset, what to tell the person, and the item's own files (for .izzy/items.json).</summary>
    public sealed record Change(Changeset Changeset, List<string> Notes, List<string> ItemFiles, string Context);

    public static Change Add(ProjectInfo project, Auth.State auth, ItemDefinition item)
    {
        if (!auth.Individual)
            throw new UsageException(auth.Entra || auth.Oidc
                ? $"{project.Name} logs people in with {(auth.Entra ? "Microsoft Entra ID" : "OpenID Connect")}, so it keeps no accounts to send notifications to. Notifications are for Individual accounts."
                : $"{project.Name} doesn't log people in, so there's no one to notify. izzy auth add individual adds accounts first.");
        if (project.ReadFile(project.Host + "Email/EmailSender.cs") is null)
            throw new UsageException($"{project.Name} doesn't send email, and notifications are emailed too. izzy email add smtp sets up sending first (in Development, with no server, emails go to the log).");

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

        var program = Text(programCs) ?? throw new UsageException($"{programCs} isn't there, so izzy can't add notifications.");
        // The accounts' context: the notifications are kept beside the people they're for.
        var main = IdentityModel.ContextOf(program);
        if (main is null || !Regex.IsMatch(program, $@"\bAddEntityFrameworkStores<\s*(?:[\w.]+\.)?{Regex.Escape(main)}\s*>"))
            throw new UsageException($"{project.Name}'s accounts aren't in an Entity Framework Core database (AddEntityFrameworkStores in {programCs}), where the notifications are kept beside them.");
        var sources = Crud.SourceFiles(project);
        var (contextFile, contextNamespace) = AppAuditLog.ContextFile(sources, main)
            ?? throw new UsageException($"izzy couldn't find the class {main} (the accounts' DbContext) in {project.Name}'s files.");
        var contextText = Text(contextFile)!;
        if (!Regex.IsMatch(contextText, @"DbSet<\s*(?:[\w.]+\.)?Notification\s*>"))
            Write(contextFile, AppAuditLog.WithMembers(contextText, main,
                [
                    ("Notifications, for each person (Notifications/Notification.cs).", "public DbSet<Notification> Notifications => Set<Notification>();"),
                    ("What each person chose to hear about, and where.", "public DbSet<NotificationPreference> NotificationPreferences => Set<NotificationPreference>();"),
                    ("How often each person's summary email goes.", "public DbSet<NotificationSummary> NotificationSummaries => Set<NotificationSummary>();"),
                ], project.RootNamespace + ".Notifications")
                ?? throw new UsageException($"izzy couldn't add the notifications' tables to {contextFile}: add DbSets of Notification, NotificationPreference and NotificationSummary to {main} (using {project.RootNamespace}.Notifications;), then run izzy again."));

        // Program.cs: the service, the bell's count on the server, the hourly worker, and the count's address for a bell in the browser.
        var before = program;
        if (!program.Contains("AddScoped<INotificationService", StringComparison.Ordinal))
        {
            List<string> lines =
            [
                "// Notifications (Notifications/, izzy add page notifications): INotificationService sends them, in the app and by email.",
                "builder.Services.AddScoped<INotificationService, NotificationService>();",
                "builder.Services.AddScoped<IUnreadNotifications, UnreadNotifications>();",
                "builder.Services.AddHostedService<NotificationWorker>();",
            ];
            program = Auth.Code.BeforeBuild(program, lines, programCs);
        }
        if (project.LayoutInBrowser && !program.Contains("MapUnreadNotifications", StringComparison.Ordinal))
            program = Auth.Code.BeforeRun(program, ["// The header bell's unread count, for the bell in the browser.", "app.MapUnreadNotifications();"], programCs);
        List<string> usings = [project.RootNamespace + ".Notifications"];
        if (project.LayoutInBrowser) usings.Add(UnreadNamespace(project));
        if (program != before) Write(programCs, Auth.Code.Usings(program, usings));

        // The bell, before the account menu in the layout's header: on a line of its own when the menu starts its line,
        // else just before the menu's tag.
        var placed = false;
        if (Pages.LayoutWith(project, @"<AccountMenu\b") is { } layoutFile)
        {
            var layout = Text(layoutFile)!;
            placed = true;
            if (!layout.Contains("<NotificationBell", StringComparison.Ordinal))
            {
                var line = Regex.Match(layout, @"^(?<indent>[ \t]*)<AccountMenu\b", RegexOptions.Multiline);
                var nl = layout.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
                var tag = layout.IndexOf("<AccountMenu", StringComparison.Ordinal);
                Write(layoutFile, line.Success
                    ? layout.Insert(line.Index, line.Groups["indent"].Value + "<NotificationBell />" + nl)
                    : layout.Insert(tag, "<NotificationBell /> "));
            }
        }
        if (!placed)
            notes.Add("izzy couldn't find the account menu (<AccountMenu />) in a layout, so the bell isn't in the header: put <NotificationBell /> in yours, before the account menu.");

        // The item's own files, with the app's names.
        var tokens = new Dictionary<string, string>(project.Tokens)
        {
            ["ContextType"] = main,
            ["ContextNamespace"] = contextNamespace,
            ["UnreadNamespace"] = UnreadNamespace(project),
        };
        var clientProgram = project.LayoutInBrowser ? project.ReadFile(project.Client + "Program.cs") ?? "" : "";
        var facts = new Dictionary<string, object>(project.Facts)
        {
            ["HasHttpClient"] = Regex.IsMatch(clientProgram, @"new\s+HttpClient\b|<\s*HttpClient\s*>"),
        };
        var generated = Generator.Generate(item, new Dictionary<string, string>(), project with { Tokens = tokens, Facts = facts });

        foreach (var kept in generated.Conflicts) notes.Add($"{kept} is there already, with your changes: izzy kept it.");
        var creates = generated.Creates.Where(c => project.ReadFile(c.Path) is null).ToList();
        // The item's inserts are the .Client project's lines: once, so not on a second run, which finds them there.
        var inserts = clientProgram.Contains("HttpUnreadNotifications", StringComparison.Ordinal) ? [] : new List<TextInsert>(generated.Inserts);
        foreach (var (path, text) in texts.OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            if (originals[path] is not { } original) creates.Add(new FileCreate(path, text, null));
            else if (original != text) inserts.Add(AppSettings.Replace(path, original, text));
        }

        notes.Add($"The notifications are new tables in {main}'s database: make them with {Database.Ef(project, "migrations add Notifications", main)}, then {Database.Update(project, main)}. They're at /{Route}, and the bell in the header counts the unread.");
        notes.Add("Links in notification emails start with Email:AppUrl, the app's address (https://app.example.com): set it, or the emails go without links.");
        notes.Add("Nothing sends one yet: inject INotificationService and call NotifyAsync([userId], NotificationTypes.InvoicePaid, new(\"Invoice INV-0041 was paid\") { Summary = \"Daniel Okafor · $1,140.00\", Link = \"invoices/41\" }) where something happens: the Summary is the line in the list; a Body and Facts are the whole message, on its own page and in its email. The kinds, and what people get until they choose, are in Notifications/NotificationTypes.cs.");
        // Notes made before notifications tell no one of a mention: their hook says what to send.
        if (AppNotes.In(project))
            notes.Add("Notes were added before notifications, so mentions tell no one yet: in Notes/NoteMentions.cs, inject INotificationService and send one (the file says how), and add a Mentioned kind to Notifications/NotificationTypes.cs.");
        return new Change(new Changeset
        {
            Creates = [.. creates.OrderBy(c => c.Path, StringComparer.Ordinal)], Inserts = inserts, Packages = generated.Packages, Conflicts = [],
            Warnings = [.. warnings, .. generated.Warnings],
        }, notes, [.. generated.Creates.Select(c => c.Path).Concat(generated.Conflicts).Distinct().Order(StringComparer.Ordinal)], main);
    }

    /// <summary>Whether the app has notifications (izzy add page notifications): their model's file is there.</summary>
    public static bool In(ProjectInfo project) => project.ReadFile(project.Host + "Notifications/Notification.cs") is not null;

    // The namespace of the bell's count: the .Client project's when the layout is there.
    static string UnreadNamespace(ProjectInfo project) =>
        (project.LayoutInBrowser && project.ClientNamespace is { } client ? client : project.RootNamespace) + ".Notifications";
}
