using System.ComponentModel;
using System.Reflection;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IzzyBlazor.Cli;

/// <summary>
/// The tools of <c>izzy mcp</c>: each runs an izzy command in the project, as a person would type it, and
/// answers with what the command printed. Nothing here generates on its own, so an agent and a person get the
/// same result. The tools come with a free account; a Pro item answers as its command does.
/// </summary>
/// <param name="izzy">Runs an izzy command line.</param>
/// <param name="signedIn">Whether this machine has an account's login.</param>
sealed class BuildTools(Func<string[], (int Exit, string Out, string Error)> izzy, Func<bool> signedIn)
{
    public const string Instructions = """
        izzy builds with IzzyBlazor's catalog in this project: starters, app kits, pages and blocks made of
        IzzyBlazor components, accessible and working in every render mode. Before you write a page or section
        by hand, call list_items, then show_item for the one that fits and add_item with dryRun to see the
        changes. These tools write files in the project; they never replace a file with other content unless
        overwrite is set, so ask the user first. For component APIs and examples use the izzyblazor docs server
        (https://izzyblazor.com/mcp). To change markup already on a page, inspect_component reads a tag and
        set_options, wrap_element, unwrap_element and extract_component edit it; find_icons gives an icon's name; show_app and set_app read and change the app's name, icons and description; show_database, check_database, add_database and set_database its database (a password only ever through the user's own terminal), list_tables and pull_models models of a database it has already (add_crud then makes pages for them); show_auth, add_auth and remove_auth its login (a client secret only ever through the user's own terminal); add_policy, set_policy, rename_policy, remove_policy, add_page's access and set_page_access who may open a page, add_users_page (Pro) pages where admins invite people, give them roles and manage their accounts, add_item with kind page and item roles (Pro) pages where admins add roles and tick their permissions, list_users the accounts, add_user a new one (with a link to choose its password) and set_user an account's confirmed email and roles; show_preview, add_preview, add_preview_persona and remove_preview_persona who the app can run as in Development (a role, a policy's holder, a persona or signed out); show_email, add_email, set_email and check_email the email it sends (a password only ever through the user's own terminal). After you add or change a page, audit_page checks its accessibility and
        recheck_finding says whether a finding you fixed is gone: they report and change no code, and a report
        with no findings is not a statement of conformance. The tools come with a free IzzyBlazor account: if
        one answers that the user must run izzy login, tell them.
        """;

    readonly Lock _one = new();

    /// <summary>Waits for a command that is running to finish, before the server's process ends.</summary>
    public void Finish()
    {
        lock (_one) { }
    }

    /// <summary>A server over <paramref name="transport"/> with these tools.</summary>
    public McpServer Server(ITransport transport, string version)
    {
        var options = new McpServerOptions
        {
            ServerInfo = new() { Name = "izzy", Title = "IzzyBlazor CLI", Version = version },
            ServerInstructions = Instructions.ReplaceLineEndings(" "),
            ToolCollection = [],
        };
        foreach (var method in typeof(BuildTools).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                     .Where(m => m.GetCustomAttribute<McpServerToolAttribute>() is not null))
            options.ToolCollection.Add(McpServerTool.Create(method, this));
        return McpServer.Create(transport, options);
    }

    [McpServerTool(Name = "list_items", Title = "List IzzyBlazor catalog items", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The catalog as JSON: each item's id, kind (starter, kit, page, layout, block, component), tags (what it's for, such as Marketing), summary and tier (free, account for a free account, pro), and any setting choices that are Pro. Call it before writing a page or section by hand. The components are the library's own: show_item gives one's options.")]
    public string ListItems(
        [Description("Only this kind: starter, kit, page, layout, block or component. Leave out for all.")] string? kind = null) =>
        Run(["list", .. Word(kind), "--json"], data: true);

    [McpServerTool(Name = "show_item", Title = "Show an IzzyBlazor catalog item", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("An item as JSON: its summary, the components it uses, render mode support, accessibility notes and its settings as a JSON schema (each with its choices, default and description). The settings' names are what add_item, new_app and init_app take. For a component (kind component, by its name): its options as a JSON schema, its content, events, parts and examples.")]
    public string DescribeItem(
        [Description("The item's id, from list_items.")] string item,
        [Description("The item's kind, from list_items: starter, kit, page (a page template such as legal), layout (an arranged page to build in, such as dashboard-focus or list-and-detail), block or component. Leave out only for crud, page, razor and init.")] string? kind = null,
        [Description("For crud, page, razor and init: the app's folder or .csproj file, when it isn't where the server runs. With it, crud lists the app's models (each with routeTaken) and init says what app it found (app).")] string? project = null) =>
        // crud, page, razor and init are commands of their own: their settings are the command's --help --json.
        kind is null && item.ToLowerInvariant() is "crud" or "page" or "razor" ? Run(["add", item.ToLowerInvariant(), "--help", "--json", .. Option("project", project)], data: true)
            : kind is null && item.Equals("init", StringComparison.OrdinalIgnoreCase) ? Run(["init", "--help", "--json", .. Option("project", project)], data: true)
            : Run(["show", .. Word(kind), item, "--json"], data: true);

    [McpServerTool(Name = "add_item", Title = "Add a catalog item to the app", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Adds a block, a page template (kind page, such as legal: a finished page) or a page layout (kind layout, such as dashboard-focus or list-and-detail: a new page already arranged to build in, whose settings are add_page's, Name required) to the app. For a block it creates its files, places it on a page and adds the packages it needs. Answers with the files created and changed and any warnings. With dryRun it writes nothing and answers with a diff. Adding the same item again with the same settings changes nothing.")]
    public string AddItem(
        [Description("The item's id, from list_items.")] string item,
        [Description("The item's kind, from list_items: block, page (a page template such as legal, audit-log or roles) or layout (such as dashboard-focus).")] string kind = "block",
        [Description("The item's settings by name, as show_item lists them, such as {\"Layout\": \"Split\"}. Leave out for the defaults.")] Dictionary<string, JsonElement>? settings = null,
        [Description("Where to place it, as <file>:<line>, such as Components/Pages/Home.razor:12. Leave out for the item's own place.")] string? at = null,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Writes nothing and answers with the changes as a diff.")] bool dryRun = false,
        [Description("Replaces files that exist with other content. Ask the user first.")] bool overwrite = false) =>
        Run(["add", .. Word(kind), item, .. Settings(settings), .. Option("at", at), .. Option("project", project), .. Flags(dryRun, overwrite)]);

    [McpServerTool(Name = "add_crud", Title = "Add a page that edits a model's records", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Adds a page whose grid lists, adds, edits and deletes the records of a model class in the app, read from its source (no build needed), with a store for it. With no model or database yet, leave model out and set Sample to true: it writes a Customer class and 25 sample customers kept in memory, which the user replaces with their own data later. show_item crud lists the settings (Name, Route, Folder, Layout, Render, Nav, Icon, Store, Context, Access, Actions, Columns, Display, Search, Filters, FilterStyle, Views, Bulk, Board, BoardAsk, BoardCard, Import and more) and, with project, the app's models and their columns, with how each column filters and which the list searches and filters by default. Search and Filters choose the list's searched columns and filters (Pro), or none; FilterStyle puts the filters in the grid's toolbar, in the columns' headers or both. With Mode Pages, Views puts the list in tabs with counts ([\"Yours=Assignee:me\", \"Open=Status:New+Open\", \"All\"], or [\"Status\"] for a tab each) and Bulk ([\"Status\", \"Assignee\", \"Delete\"]) changes or deletes selected rows (Pro): a work queue. Board ([\"Status\"], or [\"Status:New+Open\"] for some columns) adds a board beside the list, BoardAsk ([\"OnHold:HoldReason\"]) asks for a reason when a card moves there and saves it in that text field, and BoardCard ([\"Total\", \"Due\"]) is what a card shows (Pro). Import ([\"Email\"], the field that finds a record already here; [\"Warehouse+Sku\"] for both together; [\"new\"] to add every row) lets people import a CSV file, in either mode (Pro). In an app with the Roles page (add_item page roles), pages made without Access ask for the model's own permissions (Customers.View, .Add, .Edit, .Delete); ViewPolicy, AddPolicy, EditPolicy and DeletePolicy name others. With page (list, details or form; Pro) it adds only that page of Pages mode, which does only what it's for unless Actions says more (a list to read, a read-only record page, the form to add and edit) and gets a TODO where it links to a page not made yet. With dryRun it writes nothing and answers with a diff.")]
    public string AddCrud(
        [Description("The model class's name, such as Customer. Several, separated by spaces, make pages for each in one run (Pro); Columns, Search, Filters, Views, Bulk, Board and Import then name each model's (Order=OrderDate,Total). Leave it out only with the setting Sample.")] string? model = null,
        [Description("The crud item's settings by name, as show_item crud lists them.")] Dictionary<string, JsonElement>? settings = null,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Writes nothing and answers with the changes as a diff.")] bool dryRun = false,
        [Description("Replaces files that exist with other content. Ask the user first.")] bool overwrite = false,
        [Description("list, details or form: only that page, for one model (Pro). Leave it out for the whole set.")] string? page = null) =>
        Run([.. page is null ? ["add", "crud"] : new[] { "add", "page", Plain(page, "page") }, .. (model ?? "").Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Select(m => Plain(m, "model")), .. Settings(settings), .. Option("project", project), .. Flags(dryRun, overwrite)]);

    [McpServerTool(Name = "add_page", Title = "Add a new page or component", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Adds a new page to the app with its route, title and a container to start in, or with component a component with no route. For a page that lists or edits a model's records, use add_crud; for a dashboard, add_item with kind layout. It stops, naming the file, when the file is there or another page has the route. With dryRun it writes nothing and answers with a diff.")]
    public string AddPage(
        [Description("The component's name and its file, such as Orders. Its words are a page's title.")] string name,
        [Description("True for a component with no route (izzy add razor). Then only name, folder and project apply.")] bool component = false,
        [Description("The page's address, such as orders or orders/{id:int}. Leave out for the name in kebab case.")] string? route = null,
        [Description("The page's title, in its heading, the browser's tab and its nav link. Leave out for the name's words.")] string? title = null,
        [Description("A line under the title that says what the page is for. Leave out for none.")] string? description = null,
        [Description("The folder the file goes in, from the project's folder. Leave out for Components/Pages (a page) or Components (a component).")] string? folder = null,
        [Description("Where the page's C# runs: Static, Server, WebAssembly or Auto. Leave out for Static.")] string? mode = null,
        [Description("The layout component, such as EmptyLayout, when the page doesn't use the app's default.")] string? layout = null,
        [Description("Adds a link to the page in the app's nav.")] bool nav = false,
        [Description("Who may open the page: Everyone, Authenticated (anyone logged in) or one of the app's policies by name, as show_auth lists them. With a policy the nav link shows only to its people. Leave out for Everyone.")] string? access = null,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Writes nothing and answers with the changes as a diff.")] bool dryRun = false) =>
        Run(["add", component ? "razor" : "page", .. Option("name", name), .. Option("folder", folder),
            .. component ? [] : (string[])[.. Option("title", title), .. Option("description", description), .. Option("route", route), .. Option("mode", mode), .. Option("layout", layout), .. nav ? ["--nav"] : Array.Empty<string>(), .. Option("access", access)],
            .. Option("project", project), .. Flags(dryRun, false)]);

    [McpServerTool(Name = "new_app", Title = "Create a new IzzyBlazor app", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Creates a new app from a starter or an app kit in a folder of its own. Answers with the files created. With dryRun it writes nothing and lists them.")]
    public string NewApp(
        [Description("starter or kit: the item's kind, from list_items.")] string kind,
        [Description("The item's id, from list_items.")] string item,
        [Description("The app's name, which is also its namespace, such as Acme.")] string name,
        [Description("The folder to create it in. Leave out for a folder named after the app, where the server runs.")] string? output = null,
        [Description("The item's settings by name, as show_item lists them.")] Dictionary<string, JsonElement>? settings = null,
        [Description("Writes nothing and lists the files it would create.")] bool dryRun = false,
        [Description("Replaces files that exist with other content. Ask the user first.")] bool overwrite = false) =>
        Run(["new", kind, item, .. Option("name", name), .. Option("output", output), .. Settings(settings, "name", "output"), .. dryRun ? ["--dry-run"] : Array.Empty<string>(), .. overwrite ? ["--overwrite"] : Array.Empty<string>()]);

    [McpServerTool(Name = "init_app", Title = "Set up IzzyBlazor in the app", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Sets up IzzyBlazor in an app that doesn't have it: a Blazor Web App, or an MVC or Razor Pages app, which gets a Blazor root beside its pages. It adds the package, the stylesheet, the theme and the services, then builds the app and says how to fix a name clash. show_item init lists the settings (Preset, Brand, Interactivity, KeepCss, Mcp). With dryRun it writes nothing and answers with a diff.")]
    public string InitApp(
        [Description("The setup's settings by name, as show_item init lists them.")] Dictionary<string, JsonElement>? settings = null,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Writes nothing and answers with the changes as a diff.")] bool dryRun = false) =>
        Run(["init", .. Settings(settings), .. Option("project", project), .. Flags(dryRun, overwrite: false)]);

    [McpServerTool(Name = "audit_page", Title = "Audit a page's accessibility", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = true)]
    [Description("Checks one page's accessibility in the Chrome or Edge on this machine: axe-core and izzy's own checks (target size, focus under a bar that stays in place, focus and indicators in forced colors), at two widths, in light and dark, and once in forced colors. Give the page's address in the running app, or set run and give a path (/orders): izzy then starts the app in this project for the audit and stops it after. Answers with the findings counted by verdict (real, needs a person, accepted, demo page, false positive) and where report.md is: it has each finding with its id, verdict and reason, the element, the component that drew it, the fix when izzy knows one, and with run or project its file and line (ten elements a group; results.json beside it has them all). tasks.md, beside it, is the list to work through. It changes no code: you or the user make the fix, then recheck_finding. It doesn't open closed dialogs or menus, and doesn't check keyboard order or what a screen reader says, so no findings is not a statement of conformance: say so when you report. One page a call; a whole site is izzy audit --site in a terminal (IzzyBlazor Pro).")]
    public string AuditPage(
        [Description("The page: its address (https://localhost:5001/orders), or with run a path in the app (/orders).")] string page,
        [Description("Starts this project's app for the audit and stops it after. It builds first, which can take a minute. Leave out when the app is already running, and give its address.")] bool run = false,
        [Description("The app's folder or .csproj file, when it isn't where the server runs. Without run, set it when the page is this app's, for each finding's file and line.")] string? project = null,
        [Description("Audits the page as a persona, as show_preview lists them: its as value (role:Sales, policy:ViewRecords, signed-out) or its name. Needs Preview as a role (add_preview). Leave out to audit as the browser is.")] string? @as = null) =>
        Run(["audit", Plain(page, "page"), .. run ? ["--run"] : Array.Empty<string>(), .. Option("project", project), .. Option("as", @as), "--format=md,json,tasks"], findings: true);

    [McpServerTool(Name = "recheck_finding", Title = "Check a finding again after a fix", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = true)]
    [Description("Audits again the page a finding is on, after a fix, and says whether the finding is fixed, still there, or couldn't be checked. \"Still there, accepted\" (or false positive, or demo page) means the element still fails the rule and the finding doesn't count: don't call that fixed. Take the id from report.md of an audit_page run in this project (Id, twelve characters). An edit that moves the element gives its finding a new id: the answer then says how many findings of the same rule the earlier run lacks and names one, so look at that one before you call a finding fixed. Set run as audit_page was called; a running app must have the fix built in.")]
    public string RecheckFinding(
        [Description("The finding's id, from report.md.")] string finding,
        [Description("Starts this project's app for the audit and stops it after, as for audit_page.")] bool run = false,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Audits as this persona (as audit_page takes it). Leave out to audit as the run that found the finding did.")] string? @as = null) =>
        Run(["audit", .. Option("recheck", Plain(finding, "finding")), .. run ? ["--run"] : Array.Empty<string>(), .. Option("project", project), .. Option("as", @as), "--format=md,json,tasks"], findings: true);

    [McpServerTool(Name = "inspect_component", Title = "Read the component at a place in a page", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The IzzyBlazor component or HTML element at a place in a .razor file, as JSON: its name, where its tag starts and ends, and each of its attributes with what it says (the option's type, choices and description, and for Accent and Color the app's own colors beside the library's). Call it before set_options, to see what a tag takes.")]
    public string InspectComponent(
        [Description("The place, as <file>:<line>:<col> (1-based), such as Components/Pages/Home.razor:12:5: anywhere in the tag.")] string at,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null) =>
        Run(["inspect", Plain(at, "place"), .. Option("project", project), "--json"], data: true);

    [McpServerTool(Name = "set_options", Title = "Change a component's options", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Sets or removes options on the component at a place in a .razor file, keeping the rest of the tag as it is. Options are named as inspect_component lists them, such as {\"Variant\": \"ButtonVariant.Outline\"}. With dryRun it writes nothing and answers with a diff.")]
    public string SetOptions(
        [Description("The place, as <file>:<line>:<col>: anywhere in the tag.")] string at,
        [Description("The options to set, by name, such as {\"Size\": \"ControlSize.Sm\"}.")] Dictionary<string, JsonElement>? options = null,
        [Description("Options to remove, by name.")] string[]? unset = null,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Writes nothing and answers with the changes as a diff.")] bool dryRun = false) =>
        Run(["set", Plain(at, "place"), .. Settings(options), .. (unset ?? []).SelectMany(u => Option("unset", u)), .. Option("project", project), .. Flags(dryRun, false)]);

    [McpServerTool(Name = "wrap_element", Title = "Put a component around markup", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Puts a component or an HTML element around the element at a place in a .razor file, or around the elements from it to a second place in the same parent. With suggest it changes nothing and answers with the wrappers that fit there, as JSON. With dryRun it writes nothing and answers with a diff.")]
    public string WrapElement(
        [Description("The place, as <file>:<line>:<col>, or a range <file>:<line>:<col>-<line>:<col> for several elements.")] string at,
        [Description("The component or element to wrap with, such as Card or Stack. Leave out with suggest.")] string? with = null,
        [Description("The wrapper's options by name, such as {\"Gap\": \"4\"}.")] Dictionary<string, JsonElement>? options = null,
        [Description("Lists the wrappers that fit there instead of wrapping.")] bool suggest = false,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Writes nothing and answers with the changes as a diff.")] bool dryRun = false) =>
        suggest ? Run(["wrap", Plain(at, "place"), "--suggest", .. Option("project", project), "--json"], data: true)
            : Run(["wrap", Plain(at, "place"), .. Option("with", with ?? throw new McpException("Give with, the component to wrap with, or set suggest.")), .. Settings(options, "with"), .. Option("project", project), .. Flags(dryRun, false)]);

    [McpServerTool(Name = "unwrap_element", Title = "Take a wrapper away and keep what it holds", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Removes the component or element at a place in a .razor file and keeps its content where it was. With dryRun it writes nothing and answers with a diff.")]
    public string UnwrapElement(
        [Description("The place, as <file>:<line>:<col>: anywhere in the wrapper's opening tag.")] string at,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Writes nothing and answers with the changes as a diff.")] bool dryRun = false) =>
        Run(["unwrap", Plain(at, "place"), .. Option("project", project), .. Flags(dryRun, false)]);

    [McpServerTool(Name = "extract_component", Title = "Move markup to a component of its own", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Moves the element at a place in a .razor file, or the elements of a range, to a new component, leaves a tag for it there, and passes it what it read from the page's @code as parameters. With dryRun it writes nothing and answers with a diff.")]
    public string ExtractComponent(
        [Description("The place, as <file>:<line>:<col>, or a range <file>:<line>:<col>-<line>:<col>.")] string at,
        [Description("The new component's name, such as OrderSummary.")] string name,
        [Description("The folder its file goes in, from the project's folder. Leave out for Components.")] string? folder = null,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Writes nothing and answers with the changes as a diff.")] bool dryRun = false) =>
        Run(["extract", Plain(at, "place"), .. Option("name", name), .. Option("folder", folder), .. Option("project", project), .. Flags(dryRun, false)]);

    [McpServerTool(Name = "find_icons", Title = "Find an IzzyBlazor icon by name or keyword", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The library's icons a word finds by name and keyword, best first, one a line as an icon option takes them, such as Lucide.Pencil (<Icon Name=\"Lucide.Pencil\" />, StartIcon=\"Lucide.Pencil\"). Lucide is the icon set; Brands are logos (Brands.GitHub). Call it before naming an icon, so the name exists.")]
    public string FindIcons(
        [Description("What the icon shows or is for, such as pencil, delete or arrow right.")] string word,
        [Description("Only this set: lucide or brands. Leave out for both.")] string? set = null,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null) =>
        Run(["list", "icons", Plain(word, "word"), .. Option("set", set), .. Option("project", project)]);

    [McpServerTool(Name = "show_app", Title = "Read what the app is", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The app's name, short name, description, language, site icons (with their sizes, read from the files), header icon or image, social image and title, and the project's author, company, copyright, license, repository and version, as JSON: settings is a JSON schema whose defaults are the app's values, and warnings say what's missing or half done, such as no 180px icon or pages still on PageTitle. set_app changes them.")]
    public string DescribeApp(
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null) =>
        Run(["app", "show", .. Option("project", project), "--json"], data: true);

    [McpServerTool(Name = "set_app", Title = "Change the app's name, icons and description", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Sets what the app is, each where it belongs: the name in Program.cs (and the .Client project's), the layouts' AppBrand and the manifest; the description, language, icons and social tags in App.razor's head; the publishing properties in the project file. icons are image files the user has (SVG, PNG, ICO): izzy copies and links them, and never makes or resizes one. Give only what changes; an empty string takes a value out, and an empty icons list every icon. With dryRun it writes nothing and answers with a diff.")]
    public string SetApp(
        [Description("The app's name, as page titles end with it, such as Izzy CRM.")] string? name = null,
        [Description("False keeps the name out of page titles.")] bool? nameInTitle = null,
        [Description("The name under an installed app's icon, 12 characters or fewer.")] string? shortName = null,
        [Description("What the app is, in a sentence, for search results and link previews.")] string? description = null,
        [Description("The pages' language, as a BCP 47 tag such as en or en-US.")] string? language = null,
        [Description("Every site icon, as paths to image files from the app's folder (as show_app gives them) or full paths: an SVG, a 180px PNG for the iPhone, 192 and 512px PNGs, an ICO.")] string[]? icons = null,
        [Description("The icon on each layout's AppBrand, such as Lucide.Handshake (find_icons finds one); empty for none.")] string? brandIcon = null,
        [Description("The app's own logo on each layout's AppBrand, in place of the icon: an SVG or PNG, as a path from the app's folder or a full path; empty for none.")] string? brandImage = null,
        [Description("The logo to show in the dark scheme, when brandImage is hard to see there: an SVG or PNG, as a path from the app's folder or a full path; empty for none.")] string? brandImageDark = null,
        [Description("True shows only the icon or logo in the header, for a logo that already spells the name.")] bool? brandHideName = null,
        [Description("A picture for link previews (1200×630 is usual): a PNG, JPEG, WebP or GIF, as a path from the app's folder or a full path.")] string? socialImage = null,
        [Description("The title link previews show.")] string? socialTitle = null,
        [Description("The project's Authors, and the page's author meta tag.")] string? author = null,
        [Description("The project's Company.")] string? company = null,
        [Description("The project's Copyright.")] string? copyright = null,
        [Description("The project's license, as an SPDX id such as MIT.")] string? license = null,
        [Description("The repository's address, such as https://github.com/acme/crm.")] string? repository = null,
        [Description("The project's Version, such as 1.2.0.")] string? version = null,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Writes nothing and answers with the changes as a diff.")] bool dryRun = false) =>
        Run(["app", "set", .. Value("name", name), .. nameInTitle is { } inTitle ? [$"--name-in-title={(inTitle ? "true" : "false")}"] : Array.Empty<string>(),
            .. Value("short-name", shortName), .. Value("description", description), .. Value("language", language),
            .. icons is null ? Array.Empty<string>() : icons.Length == 0 ? ["--icon="] : [.. icons.SelectMany(i => Option("icon", i))], .. Value("brand-icon", brandIcon),
            .. Value("brand-image", brandImage), .. Value("brand-image-dark", brandImageDark), .. brandHideName is { } hideName ? [$"--brand-hide-name={(hideName ? "true" : "false")}"] : Array.Empty<string>(), .. Value("social-image", socialImage),
            .. Value("social-title", socialTitle), .. Value("author", author), .. Value("company", company), .. Value("copyright", copyright),
            .. Value("license", license), .. Value("repository", repository), .. Value("version", version), .. Option("project", project), .. Flags(dryRun, false)]);

    [McpServerTool(Name = "show_database", Title = "Read the app's database", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The app's database as JSON: provider (sqlite, sqlserver, postgres or null), the DbContext Program.cs registers, the provider's package, the connection string as the app reads it (password masked) and where from, the migrations, settings as a JSON schema whose defaults are the app's values, connections (every connection string the app has, each with its provider and the context that reads it), and warnings, such as a password in appsettings.json. check_database opens the connection; set_database changes it; add_database adds one.")]
    public string ShowDatabase(
        [Description("Another connection of the app's, by its name in ConnectionStrings (such as Legacy): a database to pull models from beside the app's own. Leave it out for the app's database.")] string? connection = null,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null) =>
        Run(["database", "show", .. Option("connection", connection), .. Option("project", project), "--json"]);

    [McpServerTool(Name = "check_database", Title = "Test the app's database connection", ReadOnly = true, Idempotent = true, OpenWorld = true)]
    [Description("Opens the app's database connection as the app would and compares the migrations, answering show_database's JSON with check: check.ok, the server's version, the migrations still to apply and modelChanges (true when the models have changes no migration has; it builds a restored app to tell), or check.error with kind (auth, network, tls, database-missing, other) and field.")]
    public string CheckDatabase(
        [Description("Another connection of the app's, by its name in ConnectionStrings (such as Legacy): a database to pull models from beside the app's own. Leave it out for the app's database.")] string? connection = null,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null) => Checked(["database", "check", .. Option("connection", connection), .. Option("project", project), "--json"]);

    [McpServerTool(Name = "update_database", Title = "Apply the app's migrations", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = true)]
    [Description("Applies the app's pending migrations to its database, as dotnet ef database update does but without the dotnet-ef tool, making the database first when it isn't there (a new app's SQLite file). It builds the app, so it takes a while. Answers with applied (the migration ids), created (the database was made) and notes, or ok false with error (kind auth, network, tls, model-changes or other) and nothing applied. model-changes means the models have changes no migration has: its message has the command that adds one. Call it when check_database says database-missing or lists pending migrations. With dryRun it builds nothing and answers with the migrations it would apply.")]
    public string UpdateDatabase(
        [Description("Another connection of the app's, by its name in ConnectionStrings, whose context has migrations of its own. Leave it out for the app's database.")] string? connection = null,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Applies nothing and answers with the migrations it would apply.")] bool dryRun = false) =>
        Checked(["database", "update", .. Option("connection", connection), .. Option("project", project), .. dryRun ? ["--dry-run"] : Array.Empty<string>(), "--json"]);

    [McpServerTool(Name = "copy_database", Title = "Copy another database's rows into the app's", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = true)]
    [Description("Copies the rows of the database the app used before into the one it uses now, after set_database changed the provider and update_database made the tables. It only reads the old database, and copies everything or nothing. Answers with tables (each with its rows read and written) and notes, or ok false with error (kind migrations-pending, target-rows, cannot-copy, or a connection's; items names them). It refuses tables that already have rows, so call it before the app runs on the new database. Call it with dryRun first. No password goes through this tool: when the old database needs one, ask the user to run `izzy database copy --from <string> --from-provider <provider> --password-stdin` in a terminal.")]
    public string CopyDatabase(
        [Description("The database to copy from: a SQLite file, as a path from the server project's folder, or a connection string without its password.")] string from,
        [Description("What it is: sqlite, sqlserver or postgres.")] string fromProvider,
        [Description("Another connection of the app's to copy into, by its name in ConnectionStrings. Leave it out for the app's database.")] string? connection = null,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Copies nothing: answers with the tables, their rows and what can't be copied.")] bool dryRun = false) =>
        Checked(["database", "copy", .. Option("from", from), .. Option("from-provider", fromProvider), .. Option("connection", connection), .. Option("project", project), .. dryRun ? ["--dry-run"] : Array.Empty<string>(), "--json"]);

    // A failed check is the answer, not an error: its JSON says why.
    string Checked(string[] arguments)
    {
        if (!signedIn()) return Run(arguments);
        (int Exit, string Out, string Error) result;
        lock (_one) result = izzy(arguments);
        return result.Out.Trim().StartsWith('{') ? result.Out.Trim() : throw new McpException(string.Join("\n", new[] { result.Out.Trim(), result.Error.Trim() }.Where(t => t.Length > 0)));
    }

    [McpServerTool(Name = "add_database", Title = "Give the app a database", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Gives an app without a database one: an empty AppDbContext in Data/, registered in Program.cs for SQLite, SQL Server or PostgreSQL, the provider's package and ConnectionStrings:DefaultConnection in appsettings.json. With connection, it adds another connection beside the app's database instead (its string and the provider's package, no context: database pull makes one), a database to pull models from. No password goes through this tool: when the server needs one, ask the user to run `izzy database set --password-stdin` (with --connection <Name> for another connection) in a terminal. With dryRun it writes nothing and answers with a diff.")]
    public string AddDatabase(
        [Description("sqlite (a file beside the app, no server), sqlserver or postgres.")] string provider = "sqlite",
        [Description("A name for another connection (ConnectionStrings:<Name>, such as Legacy), to add a database to pull from beside the app's own.")] string? connection = null,
        [Description("The server's name or address (sqlserver, postgres).")] string? host = null,
        [Description("The server's port, when it isn't the provider's own.")] int? port = null,
        [Description("The database's name on the server.")] string? name = null,
        [Description("The user the app logs in as.")] string? user = null,
        [Description("How the app logs in to SQL Server: sql, windows, entra-default, entra-managed-identity or entra-service-principal.")] string? auth = null,
        [Description("The SQLite file, from the server project's folder, such as Data/app.db.")] string? file = null,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Writes nothing and answers with the changes as a diff.")] bool dryRun = false) =>
        Run(["database", "add", .. Option("connection", connection), .. Option("provider", provider), .. Option("host", host), .. Option("port", port?.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            .. Option("name", name), .. Option("user", user), .. Option("auth", auth), .. Option("file", file), .. Option("project", project), .. Flags(dryRun, false)]);

    [McpServerTool(Name = "set_database", Title = "Change the app's database or its connection", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Changes the app's database provider or connection, each where it belongs: Program.cs's Use… call, the project's package, appsettings.json, and for another provider the starter's Identity migration for it (the data isn't moved; migrations of the app's own are refused without newMigrations). Give only what changes; an empty string takes a field out. No password or connection string goes through this tool: ask the user to run `izzy database set --password-stdin` in a terminal, which keeps the password in user secrets. With dryRun it writes nothing and answers with a diff: show it to the user before switching providers.")]
    public string SetDatabase(
        [Description("sqlite, sqlserver or postgres.")] string? provider = null,
        [Description("Another connection of the app's, by its name in ConnectionStrings (such as Legacy): a database to pull models from beside the app's own. Leave it out for the app's database.")] string? connection = null,
        [Description("The server's name or address.")] string? host = null,
        [Description("The server's port, when it isn't the provider's own.")] int? port = null,
        [Description("The database's name on the server.")] string? name = null,
        [Description("The user the app logs in as.")] string? user = null,
        [Description("How the app logs in to SQL Server: sql, windows, entra-default, entra-managed-identity or entra-service-principal.")] string? auth = null,
        [Description("SQL Server's encryption: true, strict or false.")] string? encrypt = null,
        [Description("Trusts SQL Server's certificate whatever it is: for development only.")] bool? trustServerCertificate = null,
        [Description("PostgreSQL's TLS: disable, allow, prefer, require, verify-ca or verify-full.")] string? sslMode = null,
        [Description("The SQLite file, from the server project's folder.")] string? file = null,
        [Description("Replaces the app's own migrations with one for the new provider, made from its models. It builds the app, so it takes a while, and deletes the old migrations' files: show the user a dryRun first, and the warnings about steps (such as SQL) the new one doesn't have.")] bool newMigrations = false,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Writes nothing and answers with the changes as a diff.")] bool dryRun = false) =>
        Run(["database", "set", .. newMigrations ? ["--new-migrations"] : Array.Empty<string>(), .. Option("connection", connection), .. Option("provider", provider), .. Value("host", host), .. Option("port", port?.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            .. Value("name", name), .. Value("user", user), .. Option("auth", auth), .. Option("encrypt", encrypt),
            .. trustServerCertificate is { } trust ? [$"--trust-server-certificate={(trust ? "true" : "false")}"] : Array.Empty<string>(),
            .. Value("ssl-mode", sslMode), .. Value("file", file), .. Option("project", project), .. Flags(dryRun, false)]);

    [McpServerTool(Name = "list_tables", Title = "List the database's tables", ReadOnly = true, Idempotent = true, OpenWorld = true)]
    [Description("The database's tables and views as JSON, read with EF Core's reverse engineering as pull_models reads them: each one's columns (type in the database and in C#, null, key, default, generated), key, foreign keys with what a delete does, the model's class name, whether it can be pulled and why not (a table the app's migrations make, a view, no primary key), the context it was pulled into, and notes, such as a column type EF Core can't map. A connection that fails answers ok false with error, as check_database's. Call it before pull_models, to choose the tables.")]
    public string ListTables(
        [Description("Another connection of the app's, by its name in ConnectionStrings (such as Legacy). Leave it out for the app's database.")] string? connection = null,
        [Description("Only these schemas, such as dbo or sales. Leave out for every schema.")] string[]? schemas = null,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null) =>
        Checked(["database", "tables", .. Option("connection", connection), .. (schemas ?? []).SelectMany(s => Option("schema", s)), .. Option("project", project), "--json"]);

    [McpServerTool(Name = "pull_models", Title = "Write models of the database's tables", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = true)]
    [Description("Writes models of the tables chosen, and a DbContext for them, into Data/Generated with EF Core's reverse engineering (what dotnet ef dbcontext scaffold --data-annotations writes), and registers the context in Program.cs (IzzyBlazor Pro). Called again with no tables, it brings the tables pulled before up to date with the database and deletes the models of tables removed; it never pulls a new table unasked. The generated files are izzy's: put code in partial classes beside them. Its answer names what the app's crud pages are behind (a column they don't show, a column gone they use, by file and line): change the pages there by hand, as they're the user's once made (a grid's column is one PropertyColumn; a Dapper store's SQL names each column in its select, insert and update). With store dapper the models have no context, for add_crud's Dapper store. With dryRun it writes nothing and answers with a diff.")]
    public string PullModels(
        [Description("Tables to add to the pull, by name as list_tables gives them. Leave out to pull the tables pulled before.")] string[]? tables = null,
        [Description("Pulls every table that can be pulled.")] bool all = false,
        [Description("Tables to take out of the pull; their models are deleted.")] string[]? remove = null,
        [Description("Only these schemas.")] string[]? schemas = null,
        [Description("Another connection of the app's, by its name in ConnectionStrings (such as Legacy). Leave it out for the app's database, or the connection the app's one pull read; with pulls from two connections, give it (or context) to pull one again.")] string? connection = null,
        [Description("The pulled DbContext's name. Leave out for one named after the database, such as NorthwindContext.")] string? context = null,
        [Description("ef (models with a DbContext, the default for a first pull) or dapper (models with no context, for add_crud's Dapper store). A pull again keeps its store.")] string? store = null,
        [Description("With store dapper: true puts the models in the .Client project, false keeps them on the server. Leave out for where they are, or the .Client project when the app's pages run in the browser.")] bool? client = null,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Writes nothing and answers with the changes as a diff.")] bool dryRun = false,
        [Description("Writes over generated files that were edited by hand. Ask the user first: their edit is lost.")] bool overwrite = false) =>
        Run(["database", "pull", .. (tables ?? []).SelectMany(t => Option("table", t)), .. all ? ["--all"] : Array.Empty<string>(), .. (remove ?? []).SelectMany(t => Option("remove", t)),
            .. (schemas ?? []).SelectMany(s => Option("schema", s)), .. Option("connection", connection), .. Option("context", context), .. Option("store", store),
            .. Bool("client", client), .. Option("project", project), .. Flags(dryRun, overwrite)]);

    [McpServerTool(Name = "show_auth", Title = "Read the app's login", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("How the app logs people in, as JSON: providers (individual, google, microsoft, github, entra, oidc) each with its IDs, whether its client secret is in user secrets, its redirect URIs and where to register the app; Individual's switches (registration, confirmEmail, twoFactor, passkeys); settings as a JSON schema whose defaults are the app's values; policies, the names add_page's access takes, each with its roles and claims; and warnings, such as a secret in appsettings.json. add_auth changes it.")]
    public string DescribeAuth(
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null) =>
        Run(["auth", "show", .. Option("project", project), "--json"]);

    [McpServerTool(Name = "add_auth", Title = "Add login to the app", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Adds a way to log in, or changes its settings: individual (ASP.NET Core Identity's account pages, passkeys and the accounts' database), google, microsoft or github (logins on top of individual), entra (Microsoft Entra ID) or oidc (any OpenID Connect provider; entra and oidc replace individual). IDs go to appsettings.json. No client secret goes through this tool: ask the user to run `izzy auth add <provider> --client-secret-stdin` in a terminal, which keeps it in user secrets. The answer names the redirect URI to register at the provider; tell the user. With dryRun it writes nothing and answers with a diff.")]
    public string AddAuth(
        [Description("individual, google, microsoft, github, entra or oidc.")] string provider,
        [Description("The client (application) ID the provider gave the app (google, microsoft, github, entra, oidc).")] string? clientId = null,
        [Description("Entra's directory (tenant) ID, or the tenant's domain.")] string? tenantId = null,
        [Description("The OpenID Connect provider's address, where /.well-known/openid-configuration is (oidc).")] string? authority = null,
        [Description("More OpenID Connect scopes, separated by spaces (oidc).")] string? scope = null,
        [Description("Individual: whether people can make their own accounts. Chosen when the accounts are added.")] bool? registration = null,
        [Description("Individual: whether people confirm their email before they can log in.")] bool? confirmEmail = null,
        [Description("Individual: whether the two-factor pages are linked.")] bool? twoFactor = null,
        [Description("Individual: where the accounts go when the app has no database: sqlite, sqlserver or postgres.")] string? database = null,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Writes nothing and answers with the changes as a diff.")] bool dryRun = false) =>
        Run(["auth", "add", provider, .. Value("client-id", clientId), .. Value("tenant-id", tenantId), .. Value("authority", authority), .. Value("scope", scope),
            .. Bool("registration", registration), .. Bool("confirm-email", confirmEmail), .. Bool("two-factor", twoFactor),
            .. Option("database", database), .. Option("project", project), .. Flags(dryRun, false)]);

    [McpServerTool(Name = "add_policy", Title = "Add an authorization policy", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Adds a named policy to the app's policies file (Security/Policies.cs): a constant pages and nav links name, and its rule, registered on the server and in the browser. Give who has it: roles (any of them will do), authenticated, or claims as type or type=value. It needs login (add_auth) and refuses a name the app has. Then add_page with access, or set_page_access, puts a page behind it. With dryRun it writes nothing and answers with a diff.")]
    public string AddPolicy(
        [Description("The policy's name, a C# name such as Admin or EditOrders.")] string name,
        [Description("Roles that have it; any of them will do.")] string[]? roles = null,
        [Description("Lets in anyone logged in.")] bool authenticated = false,
        [Description("Claims it asks for, each type or type=value, such as department=Sales.")] string[]? claims = null,
        [Description("What it lets people do, in a sentence, for its summary.")] string? description = null,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Writes nothing and answers with the changes as a diff.")] bool dryRun = false) =>
        Run(["policy", "add", Plain(name, "policy name"), .. (roles ?? []).SelectMany(r => Option("role", r)), .. authenticated ? ["--authenticated"] : Array.Empty<string>(),
            .. (claims ?? []).SelectMany(c => Option("claim", c)), .. Option("description", description), .. Option("project", project), .. Flags(dryRun, false)]);

    [McpServerTool(Name = "remove_auth", Title = "Take a way to log in out of the app", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
    [Description("Takes a way to log in out of the app, the reverse of add_auth. google, microsoft or github: its call in Program.cs, its package and its settings. individual, entra or oidc (the app's login): its files (the account pages, the menu, the login endpoints) and its lines in Program.cs; for individual the accounts' tables, context and migrations stay, with the people in them, so the app can move to entra or oidc next. Refused while something needs it: a login on top of individual, the Users or Roles pages, the audit log, the CRM kit. Pages that ask for login fail until a login is added again; the answer says which. With dryRun it writes nothing and answers with a diff.")]
    public string RemoveAuth(
        [Description("individual, google, microsoft, github, entra or oidc.")] string provider,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Writes nothing and answers with the changes as a diff.")] bool dryRun = false) =>
        Run(["auth", "remove", Plain(provider, "provider"), .. Option("project", project), .. Flags(dryRun, false)]);

    [McpServerTool(Name = "set_policy", Title = "Change an authorization policy", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Changes one of the app's policies (show_auth lists them): roles, authenticated and claims given together are its whole new rule (left out, the rule stays); description replaces its summary. A permission (the Roles page's) is refused: roles are given it there. With dryRun it writes nothing and answers with a diff.")]
    public string SetPolicy(
        [Description("The policy's name.")] string name,
        [Description("Roles that have it; any of them will do.")] string[]? roles = null,
        [Description("Whether anyone logged in has it. Leave out to keep it as part of a rule given by roles or claims.")] bool? authenticated = null,
        [Description("Claims it asks for, each type or type=value, such as department=Sales.")] string[]? claims = null,
        [Description("What it lets people do, in a sentence, for its summary.")] string? description = null,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Writes nothing and answers with the changes as a diff.")] bool dryRun = false) =>
        Run(["policy", "set", Plain(name, "policy name"), .. (roles ?? []).SelectMany(r => Option("role", r)), .. Bool("authenticated", authenticated),
            .. (claims ?? []).SelectMany(c => Option("claim", c)), .. Option("description", description), .. Option("project", project), .. Flags(dryRun, false)]);

    [McpServerTool(Name = "rename_policy", Title = "Rename an authorization policy", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Renames one of the app's policies: its constant in the policies file and every Policies.<Name> in the app's pages, nav links and code. A permission (the Roles page's) is refused, since roles keep it by name. With dryRun it writes nothing and answers with a diff.")]
    public string RenamePolicy(
        [Description("The policy's name.")] string name,
        [Description("Its new name, a C# name such as Managers.")] string to,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Writes nothing and answers with the changes as a diff.")] bool dryRun = false) =>
        Run(["policy", "rename", Plain(name, "policy name"), .. Option("to", to), .. Option("project", project), .. Flags(dryRun, false)]);

    [McpServerTool(Name = "remove_policy", Title = "Remove an authorization policy", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
    [Description("Takes one of the app's policies out of its policies file. Refused while a page or a part of the app names it: the answer lists the places (uses, each with path, line and kind page or part); change them first with set_page_access. With dryRun it writes nothing and answers with a diff.")]
    public string RemovePolicy(
        [Description("The policy's name.")] string name,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Writes nothing and answers with the changes as a diff.")] bool dryRun = false) =>
        Run(["policy", "remove", Plain(name, "policy name"), .. Option("project", project), .. Flags(dryRun, false)]);

    [McpServerTool(Name = "list_users", Title = "List the app's accounts", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The Individual accounts in the app's database, as JSON: each with its email, whether its email is confirmed, and its roles; and roles, the ones set_user can give. It reads the database as the app does in Development.")]
    public string ListUsers(
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null) =>
        Run(["user", "list", .. Option("project", project), "--json"]);

    [McpServerTool(Name = "show_preview", Title = "Read the app's Preview as a role", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Whether the app has Preview as a role (installed: AddIzzyPreview and UseIzzyPreview in Program.cs), as JSON: the personas it can run as in Development, each with as (the exact X-Izzy-Preview-As value: me, signed-out, role:<Role>, policy:<Policy> or persona:<Name>), roles, claims, user and source; accounts, whether user:<email> runs it as any account list_users gives; header, tokenHeader, tokenEnv and tokenFile (from the server project's folder), and warnings. To test a page as a persona, send both headers yourself, the token from tokenEnv or tokenFile of the running app, or audit it with audit_page's as.")]
    public string ShowPreview(
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null) =>
        Run(["preview", "show", .. Option("project", project), "--json"], data: true);

    [McpServerTool(Name = "add_preview", Title = "Set up Preview as a role", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Sets up Preview as a role in an app with login: builder.Services.AddIzzyPreview() (AddIzzyPreview<ApplicationUser>() with Identity's accounts) before builder.Build(), app.UseIzzyPreview() right after app.UseAuthentication(), and with Individual accounts the revalidating provider's line that keeps a persona. It runs only in Development. Already set up, it changes nothing; an app without login is refused (add_auth first). With dryRun it writes nothing and answers with a diff.")]
    public string AddPreview(
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Writes nothing and answers with the changes as a diff.")] bool dryRun = false) =>
        Run(["preview", "add", .. Option("project", project), .. Flags(dryRun, false)]);

    [McpServerTool(Name = "add_preview_persona", Title = "Add a persona to preview as", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Adds a persona of the app's own to .izzy/preview.json, beside the ones show_preview derives from roles and policies: its roles, claims (each type=value) and the account it stands for by email (user), so pages that load the current user work. The header value is persona:<name>. A name the file has is refused. With dryRun it writes nothing and answers with a diff.")]
    public string AddPreviewPersona(
        [Description("The persona's name: letters, digits, spaces, - _ and .")] string name,
        [Description("Roles it has.")] string[]? roles = null,
        [Description("Claims it has, each type=value, such as Region=West.")] string[]? claims = null,
        [Description("The email of the account it stands for.")] string? user = null,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Writes nothing and answers with the changes as a diff.")] bool dryRun = false) =>
        Run(["preview", "persona", "add", Plain(name, "persona name"), .. (roles ?? []).SelectMany(r => Option("role", r)), .. (claims ?? []).SelectMany(c => Option("claim", c)),
            .. Option("user", user), .. Option("project", project), .. Flags(dryRun, false)]);

    [McpServerTool(Name = "remove_preview_persona", Title = "Remove a persona", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
    [Description("Takes one of the app's own personas out of .izzy/preview.json (show_preview lists them, source custom). With dryRun it writes nothing and answers with a diff.")]
    public string RemovePreviewPersona(
        [Description("The persona's name.")] string name,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Writes nothing and answers with the changes as a diff.")] bool dryRun = false) =>
        Run(["preview", "persona", "remove", Plain(name, "persona name"), .. Option("project", project), .. Flags(dryRun, false)]);

    [McpServerTool(Name = "add_users_page", Title = "Add the Users page", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Adds the Users pages (/admin/users) to an app with Individual accounts (Pro; without it, set_user gives roles): everyone who can log in, invites by email, their names and roles, and account actions (password reset, unlock, two-factor reset, deactivate, delete). mode grid (the default) is one page with dialogs; pages is a list, a page per person and an invite page. The mode is chosen once: a different one is refused until the Users pages are deleted. Add the audit log and email first: the pages take them in only when they're made. It writes the app's roles (Security/Roles.cs), the ManageUsers policy, Program.cs's lines and a nav link. admin names the first Admin by email (Users:Admins): they get the role when they log in, once their email is confirmed. With dryRun it writes nothing and answers with a diff.")]
    public string AddUsers(
        [Description("grid (one page with dialogs, the default) or pages (a list, a page per person and an invite page). Left out on a run again, it keeps the app's mode.")] string? mode = null,
        [Description("Email addresses of the first Admins, for Users:Admins in appsettings.json.")] string[]? admins = null,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Writes nothing and answers with the changes as a diff.")] bool dryRun = false) =>
        Run(["add", "page", "users", .. Option("mode", mode), .. (admins ?? []).SelectMany(a => Option("admin", a)), .. Option("project", project), .. Flags(dryRun, false)]);

    [McpServerTool(Name = "add_user", Title = "Make an account", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Makes an Individual account in the app's database, its email confirmed, with the roles given: how an app whose people can't register gets its first account. It has no password: in Development the answer has a link to the app's page to choose one, which works once, for a day; give the link to the user. An app without passwords logs the account in by email. No password goes through this tool. An email that has an account is refused (set_user changes it). With dryRun it changes nothing and says what it would do.")]
    public string AddUser(
        [Description("The account's email address, also its user name.")] string email,
        [Description("Roles to give the account, such as Admin.")] string[]? roles = null,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Changes nothing and says what it would do.")] bool dryRun = false) =>
        Run(["user", "add", Plain(email, "email"), .. (roles ?? []).SelectMany(r => Option("role", r)),
            .. Option("project", project), .. dryRun ? ["--dry-run"] : Array.Empty<string>()]);

    [McpServerTool(Name = "set_user", Title = "Confirm an account or change its roles", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Changes an Individual account in the app's database: confirms its email, gives it roles, takes roles away, or several at once. The account must exist. A role it hasn't is noted, not refused; taking Admin from the only account with it is refused. With dryRun it changes nothing and says what it would do.")]
    public string SetUser(
        [Description("The account's email address.")] string email,
        [Description("Confirms the account's email.")] bool confirmEmail = false,
        [Description("Roles to give the account, such as Admin.")] string[]? roles = null,
        [Description("Roles to take away from the account, such as Manager.")] string[]? removeRoles = null,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Changes nothing and says what it would do.")] bool dryRun = false) =>
        Run(["user", "set", Plain(email, "email"), .. confirmEmail ? ["--confirm-email"] : Array.Empty<string>(), .. (roles ?? []).SelectMany(r => Option("role", r)),
            .. (removeRoles ?? []).SelectMany(r => Option("remove-role", r)),
            .. Option("project", project), .. dryRun ? ["--dry-run"] : Array.Empty<string>()]);

    [McpServerTool(Name = "show_email", Title = "Read the email the app sends", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The app's email as JSON: provider (smtp or null), the sender's file, whether Identity's emails go through it, logsOnly (no server set: in Development each email goes to the log), whether the password is set (never the password), and settings as a JSON schema whose defaults are the app's values. add_email adds the sender; set_email changes it; check_email tests the server.")]
    public string ShowEmail(
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null) =>
        Run(["email", "show", .. Option("project", project), "--json"]);

    [McpServerTool(Name = "add_email", Title = "Send the app's email through an SMTP server", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Adds an SMTP sender (MailKit) to the app as code it owns, Email/EmailSender.cs, and with Individual accounts sends Identity's confirmation and reset emails through it. The server's settings go to appsettings.json's Email section. No password goes through this tool: ask the user to run `izzy email set --password-stdin` in a terminal, which keeps it in user secrets. Without a host, in Development each email goes to the log. Refused when the app already sends email (set_email changes it) or already has a type it would write. With dryRun it writes nothing and answers with a diff.")]
    public string AddEmail(
        [Description("The SMTP server's name, such as smtp.example.com.")] string? host = null,
        [Description("The server's port: 587 for STARTTLS, 465 for TLS from the start.")] int? port = null,
        [Description("auto, starttls, ssl or none.")] string? security = null,
        [Description("The account to log in to the server with.")] string? user = null,
        [Description("The address email comes from, such as noreply@example.com: an address, never a name (that's fromName).")] string? from = null,
        [Description("The name shown beside it.")] string? fromName = null,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Writes nothing and answers with the changes as a diff.")] bool dryRun = false) =>
        Run(["email", "add", "smtp", .. EmailOptions(host, port, security, user, from, fromName), .. Option("project", project), .. Flags(dryRun, false)]);

    [McpServerTool(Name = "set_email", Title = "Change the app's SMTP server", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Changes the app's SMTP settings in appsettings.json's Email section. Give only what changes; an empty string takes a value out. No password goes through this tool: ask the user to run `izzy email set --password-stdin` in a terminal. With dryRun it writes nothing and answers with a diff.")]
    public string SetEmail(
        [Description("The SMTP server's name.")] string? host = null,
        [Description("The server's port.")] int? port = null,
        [Description("auto, starttls, ssl or none.")] string? security = null,
        [Description("The account to log in to the server with.")] string? user = null,
        [Description("The address email comes from.")] string? from = null,
        [Description("The name shown beside it.")] string? fromName = null,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Writes nothing and answers with the changes as a diff.")] bool dryRun = false) =>
        Run(["email", "set", .. EmailOptions(host, port, security, user, from, fromName), .. Option("project", project), .. Flags(dryRun, false)]);

    [McpServerTool(Name = "check_email", Title = "Test the app's SMTP server", ReadOnly = true, Idempotent = true, OpenWorld = true)]
    [Description("Connects to the app's SMTP server and logs in as the app would, sending nothing: show_email's JSON with check: check.ok and whether it logged in, or check.error with kind (auth, network, tls, other).")]
    public string CheckEmail(
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null) => Checked(["email", "check", .. Option("project", project), "--json"]);

    static string[] EmailOptions(string? host, int? port, string? security, string? user, string? from, string? fromName) =>
        [.. Value("host", host), .. Option("port", port?.ToString(System.Globalization.CultureInfo.InvariantCulture)), .. Option("security", security), .. Value("user", user), .. Value("from", from), .. Value("from-name", fromName)];

    [McpServerTool(Name = "set_page_access", Title = "Change who may open a page", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Changes who may open a page: its [Authorize] attribute and its nav link's Policy. access is Everyone, Authenticated or one of the app's policies by name (show_auth lists them). With dryRun it writes nothing and answers with a diff.")]
    public string SetPageAccess(
        [Description("The page's .razor file, from the project's folder, such as Components/Pages/Reports.razor.")] string file,
        [Description("Everyone, Authenticated or a policy's name.")] string access,
        [Description("The app's folder or .csproj file, when it isn't where the server runs.")] string? project = null,
        [Description("Writes nothing and answers with the changes as a diff.")] bool dryRun = false) =>
        Run(["set", Plain(file, "file"), .. Option("access", access), .. Option("project", project), .. Flags(dryRun, false)]);

    static string[] Bool(string name, bool? value) => value is { } b ? [$"--{name}={(b ? "true" : "false")}"] : [];

    // A setting given, an empty one too: app set takes "" as taking the value out.
    static string[] Value(string name, string? value) => value is null ? [] : [$"--{name}={value}"];

    // A page or an id, never an option of the command.
    static string Plain(string value, string name) =>
        string.IsNullOrWhiteSpace(value) || value.TrimStart().StartsWith('-') ? throw new McpException($"\"{value}\" isn't a {name}.") : value.Trim();

    // One command at a time: two would write the same project. An error is the agent's to act on, so the
    // command's own message goes back as the tool's error.
    string Run(string[] arguments, bool data = false, bool findings = false)
    {
        if (!signedIn())
            throw new McpException("izzy's tools come with a free IzzyBlazor account, and this machine isn't logged in. Ask the user to run `izzy login` in a terminal, then call the tool again.");
        (int Exit, string Out, string Error) result;
        lock (_one) result = izzy(arguments);
        // JSON goes back as it is: a warning after it would break it.
        var text = data && result.Exit == 0 ? result.Out.Trim()
            : string.Join("\n", new[] { result.Out.Trim(), result.Error.Trim() }.Where(t => t.Length > 0));
        return result.Exit switch
        {
            0 => text.Length > 0 ? text : "Done.",
            // An audit that ends with a finding still there has answered: that is its result, not a failure.
            5 when findings => text,
            2 => throw new McpException(text.Replace("Compare them with --diff, or replace them with --overwrite.", "Compare them with dryRun, or replace them with overwrite after asking the user.", StringComparison.Ordinal)),
            _ => throw new McpException(text),
        };
    }

    // A kind, as the word a command takes before the id; crud and init are named alone.
    static string[] Word(string? kind) =>
        string.IsNullOrWhiteSpace(kind) ? [] : kind.Trim().All(char.IsLetter) ? [kind.Trim().ToLowerInvariant()] : throw new McpException($"\"{kind}\" isn't a kind of item.");

    static string[] Option(string name, string? value) => string.IsNullOrWhiteSpace(value) ? [] : [$"--{name}={value}"];

    static string[] Flags(bool dryRun, bool overwrite) =>
        [.. dryRun ? ["--dry-run", "--diff"] : Array.Empty<string>(), .. overwrite ? ["--overwrite"] : Array.Empty<string>()];

    static IEnumerable<string> Settings(Dictionary<string, JsonElement>? settings, params string[] own)
    {
        foreach (var (key, value) in settings ?? [])
        {
            var name = key.TrimStart('-');
            if (name.Length == 0 || name.Any(c => c == '=' || char.IsWhiteSpace(c))) throw new McpException($"\"{key}\" isn't a setting's name.");
            // The CLI's own options are the tool's own arguments, never settings.
            if (Args.Reserved(name.ToLowerInvariant()) || own.Contains(name, StringComparer.OrdinalIgnoreCase)) throw new McpException($"{key} isn't a setting: it is one of the tool's own arguments, where the tool has it.");
            // A setting given once per value (Columns, add razor's Parameter): each value as its own option.
            if (value.ValueKind == JsonValueKind.Array)
            {
                foreach (var one in value.EnumerateArray())
                    yield return $"--{name}=" + (one.ValueKind == JsonValueKind.String ? one.GetString() : throw new McpException($"The setting {key} takes a list of text."));
                continue;
            }
            yield return $"--{name}=" + value.ValueKind switch
            {
                JsonValueKind.String => value.GetString(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Number => value.GetRawText(),
                _ => throw new McpException($"The setting {key} takes text, a number or true or false."),
            };
        }
    }
}
