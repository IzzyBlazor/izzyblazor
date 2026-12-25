namespace IzzyBlazor.Site.Services;

/// <summary>
/// The hand-written articles, by section, in reading order. The docs sidebar, the section index
/// pages and each article's previous and next links read this list; an article's page is a Razor
/// page at its <see cref="Article.Href"/>.
/// </summary>
public static class Articles
{
    // The audit's pages are one group in the Accessibility section's sidebar.
    private const string Audit = "izzy audit";

    public static IReadOnlyList<ArticleSection> Sections { get; } =
    [
        new("get-started", "Get started", "Rocket",
        [
            new("create-app", "Create an app", "Rocket",
                "Start from IzzyBlazor's starter: Microsoft's Blazor Web App, with IzzyBlazor's components and theme."),
            new("existing-app", "Add to an existing app", "PackagePlus",
                "Set up IzzyBlazor with izzy init in a Blazor Web App, or beside an MVC or Razor Pages app."),
            new("by-hand", "Set up by hand", "Wrench",
                "Set up IzzyBlazor yourself, in the server project and a .Client one."),
            new("from-radzen", "Migrating from Radzen", "ArrowRightLeft",
                "Find the IzzyBlazor counterpart of each Radzen component, which members are renamed, and what behaves differently."),
            new("from-mudblazor", "Migrating from MudBlazor", "ArrowRightLeft",
                "Find the IzzyBlazor counterpart of each MudBlazor component, which members are renamed, and what behaves differently."),
        ]) { OpensAt = "create-app" },
        // The Tools section, at tools/ with a sidebar of its own (DocsArea.Tools; since Dec 3, 2026, before that
        // "Developer Tools" at docs/tools, redirected in SiteApp). The tool-wide pages first, then each tool's
        // manual, by Article.Tool: its pages are at tools/{tool}/{slug}, and its landing page (tools/{tool}) is a
        // page of its own, listed in ToolCatalog. The VS Code extension's pages are held back until it is published
        // (Docs/Drafts/VsCode): then they come back here with Tool = "vscode".
        new("tools", "Tools", "Wrench",
        [
            new("account", "Your account", "KeyRound",
                "Log in with izzy login for app starters, blocks, pages and the CRM kit, and use a key on build servers."),
            new("license", "License", "Scale",
                "What you can do with the code izzy creates, and which parts are MIT licensed."),
            new("install", "Install and update", "Download",
                "Install izzy in an app or on your machine, check your setup, and move an app to a new release.") { Tool = "cli" },
            new("commands", "Commands", "SquareTerminal",
                "Find every izzy command, what it does and the page that covers it.") { Tool = "cli" },
            new("templates", "Starters and kits", "AppWindow",
                "Create an app from a starter or an app kit, with its name, folder and options.") { Tool = "cli" },
            new("blocks", "Blocks", "LayoutTemplate",
                "Add a hero, pricing or a sign-up form, and place it on a page or at a line.") { Tool = "cli" },
            new("pages", "Pages and components", "FilePlus",
                "Add a new page with its route and nav link, or a component with no route, to your app.") { Tool = "cli" },
            new("components", "Components", "Component",
                "Put a component's tag on a page, and list every component's options.") { Tool = "cli" },
            new("markup", "Wrap, unwrap and extract", "Group",
                "Put a component around markup you have, take one away, or move part of a page to its own component.") { Tool = "cli" },
            new("crud-datagrid", "CRUD DataGrid", "Table2",
                "Create a grid page to view, add, edit and delete a model's records in a dialog.") { Tool = "cli" },
            new("crud-pages", "CRUD Pages", "PanelsTopLeft",
                "Create a list, a page for each record and a form page for a model's records, with Pro.") { Tool = "cli", Pro = true },
            new("database", "Databases", "Database",
                "Choose SQLite, SQL Server or PostgreSQL, connect it, and keep its password out of your code.") { Tool = "cli" },
            new("database-first", "Database-first", "DatabaseArrowDown",
                "Pull models and pages from a database you already have, and keep them in step with it.") { Tool = "cli", Pro = true },
            new("email", "Email", "Mail",
                "Send the app's email through your provider's SMTP server, with Identity's emails when it has accounts.") { Tool = "cli" },
            new("notifications", "Notifications", "Bell",
                "Tell people in the app and by email when something happens, with a bell and their own choices.") { Tool = "cli", Pro = true },
            new("notes", "Notes", "StickyNote",
                "Let your team leave notes on any record, and @mention the people who need to know.") { Tool = "cli", Pro = true },
            new("help-center", "Help center", "LifeBuoy",
                "Answer common questions on a public help center your team writes in the app.") { Tool = "cli", Pro = true },
            new("contact-form", "Contact form", "Mails",
                "Take messages from people who confirm their email first, and send each one to your team.") { Tool = "cli", Pro = true },
            new("reports", "Reports", "ChartColumn",
                "Add a page of figures and charts on your orders, or any records with a date.") { Tool = "cli", Pro = true },
            new("sign-in", "Login", "LogIn",
                "Add accounts with passkeys, Google, Microsoft or GitHub logins, Entra ID or OpenID Connect.") { Tool = "cli" },
            new("permissions", "Permissions", "ShieldCheck",
                "Put pages behind a policy, and hide their links from users it doesn't allow.") { Tool = "cli" },
            new("preview", "Preview as a role", "VenetianMask",
                "Run the app as a role, a policy's holder or signed out while you develop, and audit pages that way.") { Tool = "cli" },
            new("changes", "Previewing changes", "FileDiff",
                "See a change first as a diff or JSON, keep the files you've changed, and read the exit codes.") { Tool = "cli" },
            new("ai-assistants", "Coding agents", "Bot",
                "Connect Claude, Copilot or Cursor to the docs MCP server for components, parameters and examples.") { Tool = "mcp" },
        ]) { Href = "tools" },
        new("theming", "Theming", "Palette",
        [
            new("themes", "Themes and presets", "Palette",
                "Set a preset, your brand color, grays, radius, density and fonts once in IzzyTheme."),
            new("color-scheme", "Light and dark", "SunMoon",
                "Set the default color scheme, add a switch so users can change it, and give part of a page its own scheme."),
            new("tokens", "Tokens and customizing", "SlidersHorizontal",
                "Set exact values with CSS variables, use the page and surface colors, and theme part of a page."),
            new("chart-colors", "Chart colors", "ChartPie",
                "Choose a chart palette for the app, part of a page or one chart, and pick out one series."),
        ]),
        new("common", "Common features", "Blocks",
        [
            new("style-props", "Style props", "Ruler",
                "Spacing, sizes, borders and colors as parameters, and which components take which."),
            new("responsive", "Responsive values", "MonitorSmartphone",
                "Set a value per breakpoint, hide components by screen size, and make text fluid."),
            new("render-modes", "Render modes", "Layers",
                "Compare what components do on static pages, with IzzyBlazor's script, and on interactive pages."),
            new("session-recovery", "Session recovery", "RotateCcw",
                "Free the server's memory for idle tabs, and bring back what the user was doing after a pause, a lost connection or a restart."),
            new("forms", "Forms and validation", "ClipboardCheck",
                "Post forms on static pages, check rules from your model, lay out fields in columns, and show errors."),
            new("data", "Data and filters", "Database",
                "Load a Table or DataGrid's rows from a provider or EF Core, and build filters in code with the operators each type allows."),
            new("data-api", "Data from an API", "Server",
                "Send a provider's request from the browser to your own API or an OData endpoint, and limit what the server applies."),
            new("downloads", "Downloads", "Download",
                "Export a grid's rows as Excel, CSV or PDF, save a chart as a PNG, and put a chart in a PDF your server builds."),
            new("helper-methods", "Helper methods", "Wrench",
                "Call the library's own methods from your code, such as for an enum's text, safe HTML or a date range."),
            new("text", "Text and other languages", "Languages",
                "Change the words components use, app-wide or per component, in one language or several."),
            new("component-defaults", "Component defaults", "SlidersVertical",
                "Change a parameter's default across the app, such as how buttons and dialogs look on a phone."),
        ]),
        new("architecture", "Architecture", "Network",
        [
            new("what-each-render-mode-adds", "What each render mode adds", "Scale",
                "Compares one page in each render mode: what you write, how many projects it needs, and what runs while it's open."),
            new("interactive-parts", "Interactive parts on static pages", "Puzzle",
                "Keep a page static and give a render mode to the one component that needs C# between requests."),
            new("data-access", "Data access by render mode", "Database",
                "Load data through an interface: a store over EF Core for pages on the server, and one that calls your API for pages in the browser."),
            new("data-access-server", "Data access on the server", "Server",
                "Static and Interactive Server pages ask one store over EF Core, which creates a context for each call."),
            new("data-access-browser", "Data access in the browser", "AppWindow",
                "WebAssembly and Auto pages call your API through a client store, and the endpoint repeats the page's checks."),
            new("sign-in", "Login across render modes", "LogIn",
                "Login pages stay static to set the cookie, and each render mode learns who the user is in its own way."),
        ]),
        new("accessibility", "Accessibility", "Accessibility",
        [
            new("overview", "Accessibility overview", "Accessibility",
                "IzzyBlazor targets WCAG 2.2 AA and builds on native elements. See how it's checked, the known gaps and your app's share."),
            new("keyboard-and-focus", "Keyboard and focus", "Keyboard",
                "Focus shows on every control and lands somewhere sensible after each change. Every component with keys of its own lists them."),
            new("names-and-announcements", "Names and announcements", "MessageSquareText",
                "Every control has a name screen readers read, and changes made without a full reload are announced."),
            new("color-and-motion", "Color, contrast and motion", "Contrast",
                "Text keeps 4.5:1 contrast with your own colors too, components adapt to high-contrast mode, and motion stops when the user asks."),
            new("pointer-and-touch", "Pointer and touch", "Pointer",
                "Targets are at least 24 pixels, and every drag has a click-only way to the same result."),
            new("testing", "Testing your app", "ListChecks",
                "Check your own pages with a keyboard, a screen reader, zoom and automated tools."),
            new("automated-and-manual", "Automated and manual checks", "ScanSearch",
                "Separates what a tool decides, what it flags for a person to decide, and what only a person can check."),
            new("component-status", "Component status", "ClipboardList",
                "Shows what has been checked on each component: by keyboard, by the automated audit and by screen reader."),
            new("audit", "Audit a page", "Accessibility",
                "Check a page with axe-core and izzy's own checks in your own browser, or a whole site in one run.") { Area = Audit },
            new("audit-verdicts", "Verdicts", "Gavel",
                "What each finding's verdict means, and how to accept a finding with a reason.") { Area = Audit },
            new("audit-reports", "Reports", "FileText",
                "Read an audit as a report, as data, as a task list, or as one file to hand to a client.") { Area = Audit },
            new("audit-fixes", "Find and check a fix", "LocateFixed",
                "See which component rendered a finding's element and where it is in your code, then recheck it after a fix.") { Area = Audit },
            new("audit-builds", "Audit in a build", "Workflow",
                "Fail a build on findings, on real ones, or only on new ones, and send the results to code scanning.") { Area = Audit },
            new("audit-checks", "What the audit checks", "ListTodo",
                "See the checks izzy adds to axe-core, how each one measures, and what no run checks.") { Area = Audit },
        ]),
        new("troubleshooting", "Troubleshooting", "LifeBuoy",
        [
            new("empty-selection", "An empty selection comes back with its defaults", "ListChecks",
                "Unchecked boxes post nothing, so after a form post on static pages the model gets its defaults back, or null.")
                { Area = "Forms and posts", Components = ["CheckboxGroup", "MultiSelect", "Form"], Modes = ["static"] },
            new("form-name", "A form's post fails or arrives empty", "ClipboardX",
                "A form post on static pages finds its form and model by name: FormName on the form, the same name on the model.")
                { Area = "Forms and posts", Components = ["Form"], Modes = ["static"] },
            new("onclick", "OnClick does nothing on a static page", "MousePointerClick",
                "A static page has no connection to run C# on a click: post a form or follow a link instead.")
                { Area = "Static pages", Components = ["Button", "IconButton", "Menu", "Tag"], Modes = ["static"] },
            new("state-between-requests", "A value resets on the next request", "RotateCcw",
                "A static page starts over on every request: keep what it needs in the URL, or post it.")
                { Area = "Static pages", Modes = ["static"] },
            new("password-after-post", "The password is empty after a failed post", "KeyRound",
                "A static page doesn't write a password back into its HTML, so the user types it again.")
                { Area = "Forms and posts", Components = ["PasswordField"], Modes = ["static"] },
            new("redirect-after-post", "Code runs after NavigateTo, or the post doesn't redirect", "CornerDownRight",
                "NavigateTo doesn't always stop your code: make it the last line or return after it, and keep it out of try/catch.")
                { Area = "Forms and posts", Components = ["Form"], Modes = ["static", "interactive"] },
            new("control-named-action", "A form posts to [object RadioNodeList]", "TriangleAlert",
                "A control named action, method or enctype hides the form's own property from Blazor's script.")
                { Area = "Forms and posts", Components = ["Button", "Form"], Modes = ["static"] },
            new("interactive-stops-responding", "Interactive parts stop responding in production", "Unplug",
                "An interactive page's circuit lives on one server: behind a load balancer, turn on sticky sessions, or run one server.")
                { Area = "Interactive and hosting", Modes = ["interactive"] },
            new("izzy-not-found", "izzy: command not found", "SquareTerminal",
                "The folder .NET installs tools in isn't on your PATH: add it, or run the app's own copy with dotnet izzy.")
                { Area = "The izzy CLI" },
        ]) { IndexOnly = true },
    ];

    /// <summary>The troubleshooting articles about a component, for its Overview's See also.</summary>
    public static IEnumerable<(ArticleSection Section, Article Article)> About(string component) =>
        Sections.SelectMany(s => s.Articles.Where(a => a.Components.Contains(component)).Select(a => (s, a)));

    public static ArticleSection? Section(string slug) => Sections.FirstOrDefault(s => s.Slug == slug);

    /// <summary>The section and article at <c>docs/{section}/{slug}</c>, if there is one.</summary>
    public static (ArticleSection Section, Article Article)? Find(string section, string slug) =>
        Section(section) is { } found && found.Articles.FirstOrDefault(a => a.Slug == slug) is { } article ? (found, article) : null;

    /// <summary>The article at a path such as <c>docs/theming/themes</c> or <c>tools/cli/blocks</c>, if there is one.</summary>
    public static (ArticleSection Section, Article Article)? AtPath(string path) =>
        Sections.SelectMany(s => s.Articles.Select(a => (Section: s, Article: a)))
            .Cast<(ArticleSection Section, Article Article)?>()
            .FirstOrDefault(found => found!.Value.Section.HrefOf(found.Value.Article) == path.Trim('/'));

    /// <summary>The articles before and after this one in its section.</summary>
    public static (Article? Previous, Article? Next) Around(ArticleSection section, Article article)
    {
        // In the Tools section, within one tool's manual (or the tool-wide pages): each is a manual of its own.
        var list = section.Articles.Where(a => section.InDocs || a.Tool == article.Tool).ToList();
        var index = list.IndexOf(article);
        return (index > 0 ? list[index - 1] : null, index < list.Count - 1 ? list[index + 1] : null);
    }
}

/// <summary>A docs section of articles, at <c>docs/{Slug}</c>.</summary>
public sealed record ArticleSection(string Slug, string Title, string Icon, IReadOnlyList<Article> Articles)
{
    /// <summary>
    /// Lists the section in the sidebar as one link to its index, which groups its articles by
    /// <see cref="Article.Area"/> under a filter: for a section that keeps growing, such as
    /// Troubleshooting, whose titles are whole symptoms.
    /// </summary>
    public bool IndexOnly { get; init; }

    /// <summary>
    /// An article that the section's address opens in place of its index (a redirect, SiteApp): for Get started,
    /// whose first article is where a new reader begins. Its articles' breadcrumbs then stop at Docs, and the
    /// sitemap leaves the address out.
    /// </summary>
    public string? OpensAt { get; init; }

    /// <summary>The section's address: <c>docs/{Slug}</c>, or <c>tools</c> for the Tools section, which is a part of the site of its own.</summary>
    public string Href { get; init; } = $"docs/{Slug}";

    /// <summary>Under the docs (<c>docs/...</c>), not a part of its own such as Tools.</summary>
    public bool InDocs => Href.StartsWith("docs/", StringComparison.Ordinal);

    public string HrefOf(Article article) => article.Tool is { } tool ? $"{Href}/{tool}/{article.Slug}" : $"{Href}/{article.Slug}";
}

/// <summary>An article: its URL segment, title, pictogram (a Lucide name) and one-line summary.</summary>
public sealed record Article(string Slug, string Title, string Icon, string Summary)
{
    /// <summary>
    /// The components a troubleshooting article is about, by type name: shown as tags under its
    /// title, and the article is listed in their Overviews' See also.
    /// </summary>
    public IReadOnlyList<string> Components { get; init; } = [];

    /// <summary>
    /// The group an article is listed under: on an <see cref="ArticleSection.IndexOnly"/> section's index, such as
    /// "Forms and posts"; in the sidebar of any other section, where the group's articles open under its name.
    /// </summary>
    public string? Area { get; init; }

    /// <summary>
    /// In the Tools section, the tool whose manual the article is in (<see cref="ToolCatalog"/>'s id, such as <c>cli</c>):
    /// it's at <c>tools/{Tool}/{Slug}</c> and listed under the tool's name in the sidebar. Null for the tool-wide pages.
    /// </summary>
    public string? Tool { get; init; }

    /// <summary>A page about a Pro feature: a Pro badge beside its title.</summary>
    public bool Pro { get; init; }

    /// <summary>The modes the problem happens in (<c>off</c>, <c>static</c>, <c>live</c>), shown under its title.</summary>
    public IReadOnlyList<string> Modes { get; init; } = [];
}
