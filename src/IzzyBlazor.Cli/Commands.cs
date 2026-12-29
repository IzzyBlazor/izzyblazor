using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace IzzyBlazor.Cli;

/// <summary>
/// A command as izzy capabilities and the help give it: its usage line and the plan it needs (free, account, pro,
/// or item: the item's own tier, as izzy list --json gives it), with the options of its that need Pro.
/// </summary>
sealed record Command(string Name, string Usage, string Plan, string? Note, Dictionary<string, string[]>? ProChoices)
{
    /// <summary>Its group in the help: Find, Create, Change, Check, Update, Account, or For editors and agents.</summary>
    public string Group { get; init; } = "";

    /// <summary>What it does, in one line of the help.</summary>
    public string Summary { get; init; } = "";

    /// <summary>The options its usage line names (--json, -n), without placeholders such as --&lt;setting&gt;.</summary>
    public List<string> Options => [.. Regex.Matches(Usage, @"(?<![\w-])--?[a-z][a-z-]*\b(?!>)").Select(m => m.Value).Where(o => o != "-" ).Distinct()];

    /// <summary>Whether it takes an item's or a component's own settings as options (--&lt;setting&gt; &lt;value&gt;).</summary>
    public bool Settings => Usage.Contains("--<setting>", StringComparison.Ordinal) || Usage.Contains("--<option>", StringComparison.Ordinal);
}

/// <summary>
/// Every command this izzy has, in the help's order: the one list the help's usage lines and izzy capabilities
/// are made from, so a front end reads what this version takes instead of comparing version numbers.
/// </summary>
static class Commands
{
    /// <summary>
    /// The contract with front ends (the VS Code extension, agents): raised when a command's answer changes shape or
    /// a front end must do something new. 1 is 0.1.0-alpha.30's, 2 alpha.31's (3: color remove's refusal is exit code 7; 4 alpha.33's; 5 the VS Code hand-off items 40 to 57, alpha.34's; 6 the Dec 6 review of warnings and errors: --diff writes nothing, izzy user add; 8 add page notifications; 9 add page notes; 10 add component puts the tag alone; 11 add crud --sample; 12 add page help-center; 13 add crud --views and --bulk; 14 add crud --board; 15 add page contact-form; 16 add crud --import; 17 add page reports; 18 the VS Code hand-off items 65 to 69: Preview as any account, page templates' route, migration and report models; 19 items 71 to 76: a page's new address and its links, layouts' pictures, suggestions; 20 the models' changes in database check and update, kits' own migrations; 21 database set --new-migrations; 22 app set --brand-image, and no icon); <see cref="Features"/> says what each raise added.
    /// </summary>
    public const int Contract = 25;

    /// <summary>What a front end can rely on, each with the contract that brought it.</summary>
    public static readonly (string Id, int Contract, string Summary)[] Features =
    [
        ("upgrade.one", 4, "izzy upgrade is the one command for a move: without --apply its JSON is the plan (from, to, renamesFrom, renamesTo, pro, inserts for the versions and, with Pro, the renames; changes; uses, each renamed: true when Pro renames it), --apply writes it and builds. izzy update and izzy check are gone; --global is dotnet tool update -g IzzyBlazor.Cli."),
        ("cli.groups", 4, "The app's services are noun groups, the bare group showing their state: izzy app [set], database [add|set|check], auth [add <provider>], policy [add], user set <email>, email [add smtp|set|check], color [add|rename|remove] (was add/rename/remove token and list tokens). describe is gone: izzy show starter|kit|block <id> and show component <Name>; list tokens (the library's variables) and list icons [<word>]; a command's settings with --help --json (add page|razor|crud [<Model>], add page <template>, add block <id>, new starter|kit <id>, init, color add). add users is add page users (was add users-page), set page <file> --access is set <file> --access. MCP: show_item, describe_app, show_database and show_auth are show_*, check_database is its own tool, add_users is add_users_page, and show_email, add_email, set_email and check_email are new."),
        ("catalog.no-recipes", 5, "The recipe kind is gone: izzy list --json has no email item, and izzy show recipe email and izzy add recipe email are refused. Email is izzy email add smtp, under Configure."),
        ("email.presets", 5, "izzy email --json's settings have x-presets: [{ id (mailpit, resend, sendgrid, other), title, description, values { Host?, Port, Security, UserName? } (setting names as in properties; Port a number), passwordHint, docs (null for other) }]. A preset fills those settings; Password is still the person's."),
        ("warnings.detail", 5, "Every --json with warnings (auth, email, database, app, color list, upgrade, and every changeset's) has warningsDetail beside them, in the same order: [{ id (kebab-case, stable across releases; null for a sentence izzy doesn't classify yet), message (the warnings sentence), fix? { args (an izzy command without --project, to preview with --dry-run --json), label }, docs? (a URL) }]. forwarded-headers and authentication-order fix with auth set --forwarded-headers; page-titles with app set --titles app."),
        ("auth.forwarded-headers", 5, "izzy auth set --forwarded-headers [--proxy <address|network> ...]: a changeset over Program.cs that reads the proxy's X-Forwarded-For and X-Forwarded-Proto (ForwardedHeadersOptions, app.UseForwardedHeaders(), then app.UseAuthentication() and UseAuthorization() when missing). With no --proxy the trusted lists are cleared (a hosted proxy has no fixed address: keep the app reachable through it alone); --proxy 10.0.0.5 or 10.0.0.0/8 trusts only those (KnownProxies, KnownIPNetworks), replacing the cleared lists of an app that has them. Nothing to change: empty inserts, exit 0. auth add no longer names itself as this fix."),
        ("routes", 5, "izzy routes [--json]: { version, project, pages: [{ path, line (its first @page), routes, title (AppTitle's or PageTitle's plain text, else null), access { kind: everyone|authenticated|policy|roles, policy?, roles?, from? } }] }, every routed .razor file of the app by path. access is the page's own [Authorize] or [AllowAnonymous], else the nearest _Imports.razor's (from names it), else Program.cs's fallback policy (from is Program.cs); [AllowAnonymous] wins over [Authorize]."),
        ("set.access.inherited", 5, "izzy set <file> --access Everyone (and add page --access Everyone) on a page whose folder's _Imports.razor has @attribute [Authorize…] writes @attribute [AllowAnonymous] on the page, as it does under a fallback policy, instead of an empty change."),
        ("app.titles", 5, "izzy app set --titles app: a changeset turning every .razor file's <PageTitle> into <AppTitle> (the title inside kept), so titles end with the app's name. The page-titles warning lists every file and names it."),
        ("policy.schema", 5, "izzy policy add --help --json and policy set --help --json: { id, name, kind: policy, tier, summary, parameters } as color add's, parameters JSON Schema with Name (x-positional; add: pattern ^[A-Z][A-Za-z0-9_]*$; set: enum of the app's policies), Role (array, x-option role, items.x-suggestions the app's roles), Authenticated (boolean, x-option authenticated: --authenticated alone, or --authenticated true|false, both taken now), Claim (array, x-option claim, type or type=value) and Description; the CRM kit's leaves out Authenticated and Claim, permissions leave out Role. The same schema is izzy policy --json's settings."),
        ("policy.roles", 5, "izzy policy --json and izzy auth --json give roles: [{ name, source: roles|policies, path }], the roles izzy user set --role takes (Security/Roles.cs's, or the CRM kit's Roles, else the ones the policies ask for)."),
        ("policy.uses", 5, "izzy policy --json and izzy auth --json give each policy rule, permission (the Roles page's) and uses: [{ path, line, column, kind: page|part, route, text }]: a page when it's a routed page's @attribute [Authorize(…)] line (route its @page), a part otherwise (a nav link's Policy, AuthorizeView, code). Read from the app's .razor and .cs files outside comments: Policies.<Name>, and Policy=\"<value>\" written out. izzy policy --json also gives permissions and settings."),
        ("policy.edit", 5, "izzy policy set <Name> [--role <Role> ...] [--authenticated true|false] [--claim <type>[=<value>] ...] [--description <text>]: the rule replaced by the one given (left out, it stays), and the summary izzy wrote follows it; policy rename <Name> --to <New>: the constant and every Policies.<Name> in the app (and Policy=\"<Name>\" when its value is nameof(Name)); policy remove <Name>: refused while the app names it, exit 7, and with --json { removed: false, reason: \"in-use\", message, uses } as color remove. All three are changesets (--dry-run --json); permissions (the Roles page's) refuse set and rename. MCP: set_policy, rename_policy, remove_policy."),
        ("user.list", 5, "izzy user [list] [--json]: { version, project, users: [{ id, email, confirmed, roles }], roles: [{ name, source: roles|policies|database, path }] }, the app's Individual accounts read from its database as user set opens it; an app without them, or a database izzy can't open, exits 1 with why. MCP: list_users."),
        ("auth.remove", 5, "izzy auth remove individual|google|microsoft|github|entra|oidc [--dry-run --json]: a changeset (with deletes) taking a way to log in out, the reverse of auth add. google, microsoft, github: its .Add<Login>(…) call, package and settings section. individual, entra, oidc: the starter's files for it (Components/Account/, AccountMenu, Auth, AccessDenied, RedirectToLogin, Authentication/), its Program.cs lines and usings (UseAuthentication when nothing authenticates), its package and settings, and the shared files as the starter has them without login (or login's lines out of them); individual keeps the accounts' context, migrations and database, and Identity's package. Refused (exit 1) for individual while a login on top, the Users or Roles pages, the audit log or the CRM kit needs it. warnings name the pages that ask for login; notes the client secret left in user secrets. MCP: remove_auth."),
        ("user.add", 6, "izzy user add <email> [--role <Role> ...] [--dry-run] [--json]: an Individual account made in the app's database as UserManager.CreateAsync makes it (the email its user name, its email confirmed, no password), with the roles given as user set gives them, in one transaction; refused (exit 1) when the email has an account. Its JSON is user set's ({ user { id, email }, emailConfirmedBefore, emailConfirmed, rolesGiven, rolesHad, written }) with created: true, logsInByEmail (an app without passwords: the account logs in by email) and passwordLink: in Development, for an app with passwords, the app's /Account/ResetPassword link with a reset token (Identity's default provider, the app's Data Protection keys on this machine), which sets the password once, within a day; null otherwise. MCP: add_user."),
        ("capabilities", 2, "izzy capabilities --json: this list."),
        ("changeset.expect", 2, "Every changeset's JSON has hash and generated; --expect <hash> writes only the previewed changes, else exit code 6."),
        ("audit.files-with-json", 2, "audit --json --out writes every --format, report.html with its pictures."),
        ("describe.important", 2, "show component marks up to 8 options x-priority: important, as the library names them."),
        ("theme.vars", 2, "izzy theme vars --json: IzzyTheme's head for the given settings, from the app's own library."),
        ("theme.sample", 2, "izzy theme sample --json: a page showing the theme on the library's components."),
        ("describe.tokens", 2, "izzy list tokens --json: the library's CSS variables, their values per scheme, renames and token types."),
        ("token.edit", 2, "izzy color add, color rename and color remove: the app's own colors as changesets."),
        ("check", 2, "izzy upgrade --json (was izzy check --json): where the app uses what a release renamed or removed, CSS variables too, with the replacement."),
        ("describe.pictures", 2, "list and show component --json give each component a picture { light, dark }: its first example."),
        ("describe.code", 2, "Option, event and slot descriptions keep code in Markdown backticks (`Refresh=\"TimeSpan.FromSeconds(30)\"`), from libraries after alpha.30."),
        ("item.keywords", 2, "list --json and show <kind> <id> --json give each item keywords: other words people search for it by (CRUD)."),
        ("describe.modes-note", 2, "show <kind> <id> --json gives modesNote: why the item runs only partly in the modes marked partial."),
        ("describe.crud-defaults", 2, "add crud --help --json --model <Model> sets each setting's default to what add crud would choose for that model in this app."),
        ("describe.crud-models", 3, "add crud --help --json --project <path> lists models: [{ name, path, line, modes, note }], the classes add crud would take, with the modes each can have (Grid, Pages) and note saying why one isn't possible (null when both are); one it can't take at all has modes [] and crud's reason."),
        ("describe.crud-columns", 5, "add crud --help --json --project <path> gives each model it can take key, contexts, columns: [{ name (as --fields takes it: a link by what it links to), property, label, kind (text, email, integer, money, date, enum, link, ...), type, required, readOnly, shown: true, neededFor (the actions, of add and edit, whose form can't leave it out), searchable and searchDefault (--search), filter (choice, yesNo, record, dates or numbers: how the list's bar filters it; null when it can't, with filterWhy) and filterDefault (--filters) }] then those crud leaves out ({ name, property, shown: false, why }), references: [{ name, property, navigation, target, display, displayChoices }] and collections: [{ navigation, target }], for a form's tree of models and columns."),
        ("database.connections", 4, "--connection <Name> on database add, set, show, check, tables and pull: another connection beside the app's database, ConnectionStrings:<Name> (password in user secrets as the app's), a database to pull models from. database add --connection writes the string and the provider's package, no context, and records the provider in .izzy/items.json (id database-connection: settings { Name, Provider }); pull registers its context on that connection, and a pull again reads the connection recorded with it (settings.Connection). izzy database --json adds main and connections: [{ name, main, provider, context, value (masked), source }]. MCP show_database, check_database, add_database and set_database take connection."),
        ("crud.models", 4, "add crud <Model> <Model> ... (Pro) makes each model's pages in one changeset, the shared options applying to every one (--name, --route, --singular and --plural are refused); each set is recorded on its own. --fields [<Model>=]<a,b,c> (Pro, once a model) chooses the columns; --actions view,add,edit,delete (free) what people can do (Pages mode leaves out Details.razor without view and Edit.razor without add and edit; the API maps only the changes some set of the model's pages makes). Columns, Display, Actions and Icon are recorded in the set's settings and kept by a run that doesn't give them, as are Mode, Render, Route, Singular, Plural, Folder, Layout, Nav, Authorize, ViewPolicy and EditPolicy."),
        ("crud.filters", 1, "add crud --search [<Model>=]<a,b>|none and --filters [<Model>=]<a,b,c>|none (once a model) choose the list's search columns and the filters in its grid's toolbar, each keyed to its column: a choice (enum) as a select, a yes-no as Yes and No, a link by what it links to as a record picker, a date as a range and a number as a lowest and highest. By default the search covers the record's name and the list's text and email (up to 3), and the filters are the status, the links the list shows (up to 2) and its main date, at most 4. --search none is free; choosing columns and --filters are Pro. Recorded in the set's settings (Search, Filters; [\"none\"] for none) and kept by a run that doesn't give them. The store's search covers every set's columns."),
        ("crud.sets", 3, "add crud for a model with pages already, under another --name, adds a second set of pages that shares the model's store and export; its --store defaults to the model's, and another store is refused before anything is written."),
        ("inspect.choices", 2, "inspect --json gives choices for Accent and Color options, the app's own with the library's."),
        ("add.razor-options", 2, "add razor takes --parameter <Name:type> (once per value), --child-content, --typeparam, --code-behind and --css; add razor --help --json lists them."),
        ("describe.lists", 2, "A setting given once per value (add razor's --parameter) is \"type\": \"array\" of strings in --help --json, and an array in a changeset's settings."),
        ("describe.paths", 2, "show <kind> <id> --json marks path settings x-format (folder or file) and x-relative (true: from the app's project; false: anywhere); describe starter|kit gives a new app's Name and Output first."),
        ("audit.sign-in-required", 2, "A page that led to a login page has signInRequired: true beside landed (one the logged-in account may not open, accessDenied: true), is not checked (its error says so) and has a line in the run's warnings, with signInCommand to run; the reports never say no findings for it."),
        ("audit.sign-in", 2, "audit --login opens a browser window for you to log in, --login sample logs in as an izzy kit's sample user, and later audits of the host reuse it (.izzy/login.json) until --logout; results have signIn { as, at, kept } when logged in."),
        ("new.editor-files", 3, "new and init write .vscode/launch.json and tasks.json, so F5 runs the app in VS Code without C# Dev Kit (init only when the app has no launch.json); --no-editor-files leaves out every editor file: those, the MCP settings and the skill."),
        ("upgrade.plan", 2, "izzy upgrade --plan --json: the app's IzzyBlazor packages and izzy, what the release needs (framework, packages) and whether the app has it, needsYou (global.json, Dockerfiles, CI, a trial restore), unchecked, and the uses of what it renamed."),
        ("list.tokens", 3, "izzy color --json: the app's own colors, each with its variable, light and dark values, the text on it, types, where theme.css and its members declare it, and how many places use it; warnings for a half-made one."),
        ("describe.token", 3, "izzy color add --help --json: color add's settings as JSON Schema (Name with its pattern, Light and Dark as x-format color, On, Types)."),
        ("token.in-use", 3, "color remove refused because the app uses the color exits 7, and with --json prints { removed: false, reason: \"in-use\", message, uses: [{ path, line, column, text }] }. rename and remove find var(--ib-color-…) in .razor and .cs files too; rename refuses a library color's name."),
        ("items.files", 3, ".izzy/items.json entries made from now have key (a short id, kept when crud remakes its entry), and for an item that isn't a whole app files (the files it created, its main one first) and changed (the files it edited)."),
        ("describe.page-nav", 3, "add page --help --json --project <path> --json sets Nav's default to whether the app has a menu a link can go in, and its description names the file (or says there's none)."),
        ("add.razor-starter", 3, "add razor writes a root element and each parameter once inside it, names the parameters in its usage line, warns of a type parameter no parameter uses, and takes --item-template (RenderFragment<TItem> ItemTemplate for a list of TItem). Parameters' items are x-format parameter with x-suggestions."),
        ("help.topics", 3, "izzy help <command> and izzy <command> --help print that command's usage and what it does; izzy --help is one line per command, by group."),
        ("mcp.database-pull", 4, "izzy mcp has list_tables (database tables --json) and pull_models (database pull, Pro: tables, all, remove, schemas, connection, context, store, client, dryRun, overwrite)."),
        ("mcp.edit-tools", 3, "izzy mcp has inspect_component, set_options, wrap_element (suggest too), unwrap_element and extract_component."),
        ("utf8", 3, "izzy reads standard input and writes its output as UTF-8 whatever the console's code page."),
        ("theme.sample-links", 3, "theme sample's page has no <base>: its stylesheets and fonts are whole addresses under --base (or the assets folder), and its links stay on the page (#, #id), so a preview needn't catch clicks."),
        ("tokens.summary", 3, "color add and color rename give each Accent and Color member they write /// <summary>A user-defined color.</summary> when it has none, and keep one that's there; inspect --json fills an own choice's summary from it."),
        ("add.block-markup", 3, "add block puts the block's markup on the page (--into or --at: any .razor file), its @code in the page's, its ids unique there (hero-title, then hero-2-title); adding it again adds another copy, never a conflict. No Components/Blocks file, except cookies' notice. A block's Into is x-format file."),
        ("describe.icons", 3, "izzy list icons [<word>] [--set <id>] --json: { version, source, sets: [{ id, name, license, count, style, current, note }], icons: [{ name, write, set, keywords, viewBox, body }] }, from the app's own library. A word finds icons by name and keyword, best first; current is null for Brands, logos IconSet never draws. izzy mcp's find_icons gives the names a word finds."),
        ("options.x-kind-icon", 3, "show component --json marks IconData options x-kind icon (they were other), for a picker filled from list icons; set takes the value as write gives it (--start-icon Lucide.Trash2)."),
        ("describe.app", 3, "izzy app --json: { version, project: { name, folder, server, client }, settings (app set's settings as JSON Schema, each default the app's value; Icons and SocialImage x-format file, x-relative true (from the app's folder; a full path works too); BrandIcon x-kind icon), icons: [{ path, href, rel, type, sizes, exists }] read from the files (rel manifest for one only the manifest lists), warnings }."),
        ("new.database", 3, "izzy new starter blazor (and the starters made over it) takes --database none|sqlite|sqlserver|postgres: EF Core on that provider, read from ConnectionStrings:DefaultConnection in appsettings.json. With --auth Individual it's ApplicationDbContext with the Identity migration for that provider (SQLite unless another is given); without, --database writes an empty AppDbContext in Data/ registered in Program.cs, and none (the default) writes no database. --use-local-db is SQL Server on LocalDB. The CRM kit is SQLite only: it refuses --database."),
        ("describe.database", 3, "izzy database --json: { version, project, provider (sqlite, sqlserver, postgres or null), context { name, path, line, call, method }, package { id, version }, connection { name, value (the password as ********), source (appsettings.json, appsettings.<Environment>.json, user-secrets, environment), environment, fields }, userSecrets { id, path, exists }, migrations { folder, ids, provider, fromStarter }, settings (database add's and database set's settings as JSON Schema: Provider, ConnectionString, then each field with x-providers, allOf if/then setting the other providers' fields false; Password writeOnly, x-format password, x-has-value, never a default; TrustServerCertificate x-dev-only), warnings }."),
        ("database.check", 3, "izzy database check [--timeout <seconds>] opens the connection as the app resolves it (appsettings.json, the environment's file, user secrets in Development, environment variables) and adds check: { ok: true, serverVersion, database, migrations { applied, pending, notInApp } } or { ok: false, error { kind: auth|network|tls|database-missing|other, field (the settings property to show it on), message } }, exit code 1 when it fails. A SQLite file is opened read only. Microsoft Entra login isn't tested (kind other, field Auth)."),
        ("database.tables", 4, "izzy database tables [--schema <s> ...] [--timeout <seconds>] --json: { version, project, provider, connection, ok, database, defaultSchema, tables: [{ schema, name, kind: table|view, class (the model's name; null for a join table), comment, key, columns: [{ name, property, type (the database's), clrType (as EF Core's model has it; SQLite's from the data where the declared type doesn't say; null: it can't map it), nullable, key, default, computed, generated: on-add|on-add-or-update|on-update|computed|null }], foreignKeys: [{ name, columns, principal { schema, table, columns }, onDelete: cascade|set-null|set-default|restrict|no-action }], joinTable, migrations (the context whose migrations make it, history for __EFMigrationsHistory, or null), pulled (the context database pull put it in, Dapper for a pull with --store dapper, or null), pullable, notPulled (why not), notes }], warnings }, read with EF Core's reverse engineering, as database pull reads it; a connection that fails is { ok: false, error } as database check's, exit 1."),
        ("database.pull", 4, "izzy database pull [--table <name> ...] [--all] [--remove <name> ...] [--schema <s> ...] [--context <Name>] [--store ef|dapper] (Pro): a changeset (with deletes) writing Data/Generated (a partial context and partial entities with data annotations, as EF Core's reverse engineering writes them) and AddDbContextFactory in Program.cs; with --store dapper, the entities only (each with [Table], without EF Core's own attributes), AddSqlDataSource for the connection and the Dapper packages, the entities in the .Client project's Data/Generated with --client or when the app's pages run in the browser (crud's Http store then has Dapper behind its API). Recorded in .izzy/items.json (id database-pull: settings { Context, Connection, Schemas } or { Store: Dapper, Connection, Client (true when the models are in the .Client project), Schemas }, tables, files, hashes); crud's store for a model pulled for Dapper is Dapper. Its JSON adds ok, context (null for Dapper), store (ef|dapper), folder, tables [{ schema, name, class }], available, behind [{ model, added, removed [{ property, uses [{ path, line }] }] }] and notes. A file edited since it was written is a conflict, exit 2; a database that can't be read is { ok: false, error }, exit 1."),
        ("add.database", 3, "izzy database add [--provider sqlite|sqlserver|postgres] with database set's settings: a changeset that writes an AppDbContext in Data/ (or registers the app's one unregistered DbContext), its AddDbContext in Program.cs before builder.Build(), the provider's package and Microsoft.EntityFrameworkCore.Design, and ConnectionStrings:DefaultConnection; refused when Program.cs registers a DbContext already. Its JSON is database set's."),
        ("set.database", 3, "izzy database add and izzy database set --provider, --connection-string, --file, --host, --port, --name, --auth, --user, --password or --password-stdin, --encrypt, --trust-server-certificate, --ssl-mode, --force: a changeset over Program.cs (AddDbContext and its Use… call), the server project file (the provider's package at the app's EF Core version, a UserSecretsId) and appsettings.json, and for a switch the starter's Identity migration for the new provider; the app's own migrations are refused without --force. Its JSON adds provider, connection { name, value (masked) }, secrets { id, path, key, action: set|remove|null, written } and notes. A connection with a password goes whole to user secrets and without it to appsettings.json; the password is never printed, in the diff or the JSON. izzy mcp has show_database, add_database and set_database, which take no password."),
        ("new.kit-steps", 4, "izzy new kit <id> runs the kit's steps (its izzy.json \"steps\": izzy add page users|roles|audit-log, add crud <Model>, each with an optional \"if\" on the kit's settings) over the new app in memory, so --dry-run, --diff, --json and --expect see one changeset with the pages they make; each step's item is recorded in .izzy/items.json as the command records it. Its dotnet steps (dotnet ef database update) run in the app after the write and restore; with --dry-run or --no-restore, or when one fails, a note says what to run. The admin kit (Pro) is the first with steps; --admin goes to its Users step."),
        ("new.auth", 3, "izzy new starter blazor (and the starters made over it) takes --auth none|individual|entra|oidc, and with Individual --registration, --confirm-email and --two-factor (true or false, each true by default; passkeys always on). --auth entra takes --tenant-id, --client-id, --instance, --callback-path and --client-secret-stdin; --auth oidc takes --authority, --client-id, --scope and --client-secret-stdin: the same changes izzy auth add makes, on the new app's files. The CRM kit is Individual only: it refuses another --auth."),
        ("add.auth", 3, "izzy auth add individual|google|microsoft|github|entra|oidc [--<setting> <value> ...] [--client-secret-stdin] [--database sqlite|sqlserver|postgres] [--overwrite]: a changeset over the starter's login files (taken from the starter as the app was made: .izzy/items.json), Program.cs, the project files and appsettings.json (the IDs; never a secret). Google, Microsoft and GitHub need Individual accounts; Entra and OIDC refuse an app with them, and each other. Individual on an app with izzy's empty AppDbContext makes it the accounts' context; with another context, ApplicationDbContext goes beside it. Run again, it changes the provider's settings (--confirm-email and --two-factor too). Its JSON adds provider, redirectUris, registerAt, secrets { id, path, key, action: set|null, written } and notes. izzy mcp has add_auth, which takes no secret."),
        ("describe.auth", 3, "izzy auth --json: { version, project, providers: [{ id, title, kind: individual|external|entra|oidc, package, settings (non-secret values as the app reads them in Development), secret { key, set, environment } or null, redirectUris, registerAt }], individual { registration, confirmEmail, twoFactor, passkeys } or null, devUrl, forwardedHeaders, authStateSerialization (null without WebAssembly), userSecrets { id, path, exists }, settings (JSON Schema: Providers an array of provider ids with x-enum-titles, x-requires and x-exclusive; an object per provider (Individual, Google, Microsoft, GitHub, Entra, Oidc) with x-provider, x-redirect-uris, x-register-at and its fields, each with x-option; a ClientSecret writeOnly, x-secret, x-format password, x-has-value, x-stdin, never a default; allOf hides a provider's object unless it's chosen), warnings }."),
        ("add.policy", 3, "izzy policy add <Name> [--role <Role> ...] [--authenticated] [--claim <type>[=<value>] ...] [--description <text>]: a changeset that writes the app's policies file (Security/Policies.cs, in the .Client project when there is one) with the policy's constant and its rule, registers it in the server's Program.cs (AddAuthorization(options => options.AddAppPolicies())) and the .Client project's (AddAuthorizationCore), and adds its namespace and Microsoft.AspNetCore.Authorization to the _Imports.razor files; later ones add a constant and a rule. A role in Individual accounts adds .AddRoles<IdentityRole>(); a claim in an app with WebAssembly sets SerializeAllClaims. The CRM kit's file takes --role only, in its Policies.All. Refused for a name the app has (any case) and for an app without login. Its JSON adds policy and notes. izzy mcp has add_policy."),
        ("page.access", 3, "add page and add crud take --access Everyone|Authenticated|<Policy> (a policy of the app's by name, any case; an unknown one is refused with the list): the page gets @attribute [Authorize] or [Authorize(Policy = Policies.X)] (Everyone: nothing, or [AllowAnonymous] when Program.cs sets a fallback policy; no --access: no attribute) and its nav link Policy=\"@Policies.X\". izzy set <file> --access changes a page's attribute and its nav link's Policy. add page --help --json --project --json gives Access x-suggestions: Everyone, and with login Authenticated and the app's policies. izzy mcp has access on add_page and set_page_access."),
        ("describe.auth-policies", 3, "izzy auth --json adds policies: [{ name, value, summary, roles, authenticated, claims: [{ type, values }], path, line }] and policiesFile { path, namespace, server, client } (whether each Program.cs registers them; client null without a .Client project) or null; warnings name a policies file Program.cs doesn't register and role policies in Individual accounts without AddRoles."),
        ("add.users", 3, "izzy add page users [--mode grid|pages] [--admin <email> ...] (and izzy new starter blazor --auth individual --users [--admin <email> ...], grid mode): (Pro, and so is --users; exit 3 without it) a changeset that writes the Users pages at /admin/users, static: --mode grid (the default) is Components/Pages/Admin/Users.razor with UserDialogs.razor (invite, edit name and roles, delete, the link to hand over), --mode pages is UserList.razor, User.razor (a page per person: details, roles, account actions, recent activity with the audit log, delete) and InviteUser.razor; both list people with search, Role and Status filters in the address; the account actions (resend or revoke an invite, send a password reset, unlock, reset two-factor, deactivate, reactivate, delete) are grid mode's row menu and pages mode's person page, whose list menu has resend, reset, deactivate, reactivate and delete. Only an Admin gives Admin or acts on an Admin's account; others with ManageUsers (roles the policy lists beside Admin, or the Roles page gives it) manage the rest; an existing ManageUsers without the Admin role, or asking for a claim or only a login, is refused (exit 1). Also Components/Account/Pages/AcceptInvite.razor (an invite link lasts 7 days), Admin/UserAdmin.cs, UserEmails.cs, InviteTokens.cs, SignInTimes.cs and ConfiguredAdmins.cs, Name, Created and LastSignIn on the app's user class (a migration line when it didn't have them), the app's roles in Security/Roles.cs beside the policies file (Admin and every role a policy asks for; policy add --role adds to it after), the ManageUsers policy (role Admin) the pages ask for, Program.cs's .AddRoles<IdentityRole>(), .AddClaimsPrincipalFactory<ConfiguredAdminsClaimsPrincipalFactory>() (in place of the starter's NameClaimsPrincipalFactory: it adds the name claim too), .AddTokenProvider<InviteTokenProvider>(), AddScoped<UserEmails>() and AddScoped<UserAdmin>(), Users:Admins in appsettings.json (--admin appends an email) and a nav link with Policy. The audit log and email are taken in when the pages are made: add them first (izzy add page audit-log and email add smtp print a note when they come after). The mode is chosen once: a run again keeps it without --mode, and a different --mode is refused (exit 1) until the Users pages are deleted. Someone Users:Admins names gets Admin at login once their email is confirmed. Individual accounts only; refused for the CRM kit, which has its own team screen. Its JSON adds page, route, policy and notes; izzy auth --json adds users { page, route, admins } (null without the page). izzy mcp has add_users_page"),
        ("add.roles", 4, "izzy add page roles (Pro): a changeset that writes the Roles pages (Components/Pages/Admin/RoleList.razor at /admin/roles, Role.razor at /admin/roles/{name} and /admin/roles/new; static), Admin/RoleAdmin.cs and Admin/PermissionSeed.cs, and turns Policies.cs into permissions: each policy that asks only for roles loses its rule and is listed in Policies.All (new(Name, Title, Description)) beside a Permission record, AddAppPolicies giving each to the Admin role and to roles with a permission role claim; the roles it named become the seed, given once at the next start. A policy with another rule keeps it. Also ManageUsers (Admin), Security/Roles.cs (Admin), Program.cs's AddRoles, AddScoped<RoleAdmin>(), AddPermissionClaims() (each request adds a person's permissions from a per-role memory cache the Roles page clears; the login cookie keeps roles only), await PermissionSeed.ApplyAsync(app.Services) after Build, and a nav link with Policy. After it, policy add adds a permission Admin has and refuses --role, --authenticated and --claim, and add crud (no --access, policy or --authorize false) gives the model's pages its record permissions: a nested class of Policies (Policies.Customers.View, .Add, .Edit, .Delete, the actions the set has) and Policies.All entries naming the record (Permission's Record), the Roles page's Records rows, in the order the models are given; the pages check ViewPolicy, AddPolicy, EditPolicy and DeletePolicy. Crud sets made before get their permissions declared, and a note prints their izzy set <page> --access <Plural>.View lines (add, edit and delete stay as made). Individual accounts only; refused for the CRM kit. Its JSON adds page, route, policy and notes (the set lines among them). MCP: add_item with kind page."),
        ("add.audit-log", 3, "izzy add page audit-log (Pro): a changeset that writes the audit log's files (Auditing/: AuditEvent, [Audited], the SaveChanges interceptor, Audit, AuditingSignInManager with Individual accounts, AuditText; the log at /admin/audit, an event's page, RecordHistory), the log's DbSet in the accounts' context (else the first Program.cs registers), Program.cs's lines (AddHttpContextAccessor, the interceptor and Audit, ConfigureDbContext<T> adding the interceptor to every registered context, AddSignInManager<AuditingSignInManager>), the ViewAudit policy (role Admin), [Audited(name fields, Page = route)] on each model crud made pages for (a pulled model's on a partial beside Generated/; Audited.cs in the .Client project when there is one, which AuditedModels reads too), and a nav link with Policy. A Dapper or memory store records its own changes (Audit.RecordChangeAsync). After the log, add crud puts [Audited] on its model, ends a record page with RecordHistory, and adds the interceptor to a context the log doesn't watch yet (a second connection's pulled after it). Refused without login and for the CRM kit. Its JSON adds page, route, policy, context and notes. MCP: add_item with kind page."),
        ("set.user", 3, "izzy user set <email> [--confirm-email] [--role <Role> ...] [--dry-run] [--json], for Individual accounts: confirms the account's email and gives it roles in the accounts' database (the context AddEntityFrameworkStores names), opened as database check opens it, read-write; SQLite, SQL Server and PostgreSQL. String, Guid and int keys (IdentityUser<TKey>); the tables, schema and columns are the context's migration snapshot's (renamed tables, HasDefaultSchema, naming conventions), and an app that renames them in code without migrations is refused. A role missing from AspNetRoles is made (a Guid key, or the database's for a number); a role is one of Security/Roles.cs's roles, or without that file one a policy asks for (any case, written as the app spells it). Refused without .AddRoles, without an account of that email, with several, or when the accounts' context's registration isn't found. JSON: { user { id, email }, emailConfirmedBefore, emailConfirmed, rolesGiven, rolesHad, written }. izzy mcp has set_user."),
        ("catalog.pictures", 5, "Every picture izzy names (list's and show's picture, show's screens, a component's picture) is { light, dark, light2x, dark2x, width, height }: light and dark the 1x files, light2x and dark2x the 2x, width and height the size to show it at in CSS pixels. Blocks, page templates and desktop screens are the page frame, 1280 by 800: a 1280 by 800 viewport at 1x and 2x, never scaled, a block centered top to bottom and a screen top-aligned, cut at the bottom with a fade when the page runs on; a starter's or kit's card 720 by 450; a phone screen 375 by 812 (screens keep thumbnail and thumbnailDark); every component 640 by 320, one frame for all, its picture scene (made for the frame) at its real size, never scaled or cut, except AppShell, AppSidebar and SiteNav, which are a whole page in the page frame, 1280 by 800. light and dark on a screen were its 2x files before contract 5."),
        ("set.app", 3, "izzy app set --name, --name-in-title, --short-name, --description, --language, --icon <file> (once per file; SVG, PNG or ICO, checked by its bytes; --icon \"\" takes them all out), --brand-icon, --social-image (PNG, JPEG, WebP or GIF), --social-title, --author, --company, --copyright, --license, --repository, --version: a changeset over Program.cs (both projects'), the layouts' AppBrand, App.razor's head, wwwroot/manifest.webmanifest and the server project file. An empty value takes a tag or property out; the same values again change nothing. izzy mcp has show_app and set_app."),
        ("crud.route-taken", 5, "izzy add crud refuses an address another page of the app has (its list, and in Pages mode its record and form pages, a parameter matching any parameter), before anything is written: \"/activities is already the route of Components/Pages/Activities/Tasks.razor. Choose another --route.\", exit 1, as add page refuses one. The set's own pages from an earlier run don't count. add crud --help --json's models give such a model a note: \"/activities is already the route of …: set Route to another address.\" (after the model's other note, if it has one)."),
        ("crud.words-per-model", 5, "izzy add crud with several models takes --route, --name, --singular and --plural as Model=value (--route Deal=sales/deals --plural Deal=Opportunities, once a model or with commas), as --fields does; a bare value is the one model's when there's one, and refused when there are several."),
        ("page.template-in-app", 5, "izzy add page <template> --help --json (and show page <template> --json) in an app (--project, else the folder izzy runs in) adds fits (false when the add would refuse: reason is its sentence; for a template that only needs login, the add's check), missing (what it needs that the app hasn't, by id: individual-accounts, sign-in, ef-database) and has: null, or an array with each copy the app has, { files, route, mode? } (Legal can be added more than once; mode for users), or { starter: true, files, route } for the login starter's own Access denied page. Outside an app the three are left out."),
        ("page.admin-access", 5, "add page users|roles|audit-log --help --json adds access { policy, roles }: the policy the pages ask for (ManageUsers, ManageUsers, ViewAudit) and the roles that have it in the app, else Admin. users' parameters have Admins (type array, items format email, x-option admin)."),
        ("preview.as", 5, "izzy preview [show] [--json]: { version, contract, project { name, folder, server }, installed (Program.cs has both builder.Services.AddIzzyPreview(…) and app.UseIzzyPreview()), header: X-Izzy-Preview-As, tokenHeader: X-Izzy-Preview-Token, tokenEnv: IZZY_PREVIEW_TOKEN, tokenFile: obj/izzy/preview-token (from the server project's folder), personas: [{ name, as (the header's exact value), roles, claims { type: value }, user (an account's email or null), source: builtin|derived|policy|custom }], warnings, warningsDetail }. Builtins Me (me) and Signed out (signed-out); derived one per role izzy policy --json lists, then each role a page's [Authorize(Roles = …)] names then the role store's when izzy can open the accounts' database (role:<Role>, user the email of the first account with it by user name, else null); policy one per policy (policy:<Name>, named by its description else its name); custom from .izzy/preview.json in the server project (persona:<Name>). warningsDetail ids: preview-no-login (fix auth add individual), preview-middleware-missing, preview-services-missing, preview-middleware-order and preview-revalidation (fix preview add). izzy preview add [--dry-run --diff --json]: a changeset writing builder.Services.AddIzzyPreview<TUser>(); (the app's Identity user type; AddIzzyPreview() without Individual accounts) with its comment line before var app = builder.Build();, app.UseIzzyPreview(); on the line after app.UseAuthentication(); (a misplaced one moved), and the revalidating provider's IsPreview line when the app has Components/Account/IdentityRevalidatingAuthenticationStateProvider.cs; with Identity's accounts it turns a plain AddIzzyPreview() into AddIzzyPreview<TUser>(); an app that leaves authentication to ASP.NET Core gets app.UseAuthentication(), app.UseIzzyPreview() and app.UseAuthorization() after Build (or the UseForwardedHeaders() straight after it); empty inserts when it's all there; an app with no login, or with an IzzyBlazor older than 0.1.0-alpha.34, exits 1. izzy preview persona [list] [--json] gives { version, project, path, personas }; persona add <name> [--role <Role> ...] [--claim <type>=<value> ...] [--user <email>] and persona remove <name> are changesets over .izzy/preview.json ({ personas: [{ name, roles?, claims?, user? }] }); a name the file has (add) or hasn't (remove) exits 1. izzy audit --as <persona> (me, signed-out, role:<R>, policy:<P>, persona:<N>, or a persona's name) sends both headers on every request the browser makes, the WebSocket's included, and none on a request to another site (Fetch interception takes them off), with the token from IZZY_PREVIEW_TOKEN, else the project's obj/izzy/preview-token (--run gives the app a token of izzy's). The first page's answer must carry X-Izzy-Preview, else exit 1 with why; a 400 exits 1 with the app's reason. Results have previewAs, and report.md and report.html say the run was as a persona; --recheck reuses the past run's previewAs. init takes Preview (true by default; applied only to an app with login). MCP: show_preview, add_preview, add_preview_persona, remove_preview_persona; audit_page and recheck_finding take as."),
        ("component.markup-only", 5, "izzy add component --at refuses a line (or line and column) inside the page's @code or @functions block, or inside a tag's attributes: \"Components/Pages/Reports.razor:5 is inside the page's @code block (lines 4 to 20), which is C#, not markup. Give a line outside it, such as 4, above @code.\", exit 1. --type <TParam>=<Type> (once a type parameter) is written first on the tag (TItem=\"Deal\"); a type parameter not given is a warning."),
        ("diff.preview", 6, "--diff is a preview: it writes nothing, as --dry-run doesn't, wherever a command takes it (every changeset command, izzy upgrade --apply). The changeset's written is false. To write, run the command again without --diff. --dry-run --diff --json answers as before."),
        ("crud.routes-taken", 7, "add crud --help --json --project (the models are listed only with --project or a model name; MCP show_item crud with project) and add crud <Model> --help --json give each model routeTaken: every default address of its pages another page has, with the modes that would make it, as add crud refuses them: [{ \"route\": \"/notes/{id}\", \"file\": \"Components/Pages/Notes/Detail.razor\", \"modes\": [\"Pages\"] }]. The list's address is in every mode the model can have; the record's (/{route}/{id}) and the form's (/{route}/new, /{route}/{id}/edit) are Pages mode's. Always there: [] when none is taken, and for a model with no modes. add page list|details|form <Model> --help --json lists only that page's own addresses, with modes [\"Pages\"]; there the list-address note is only on add page list. The note for a taken list address stays as it was."),
        ("init.app", 7, "izzy init --json (its dry run and its write), and izzy init --help --json run in an app (or with --project; MCP show_item init with project), carry app: what init found. { \"kind\": \"blazor-web-app\" | \"razor-pages\" | \"mvc\" | \"aspnet-core\" | \"blazor-wasm\" | \"blazor-server\" | \"other\", \"framework\": \"net10.0\" (the project file's TargetFramework, null when it isn't there), \"styles\": [{ \"name\": \"Bootstrap\", \"version\": \"5.3.8\" (null when izzy can't tell), \"file\": \"Pages/Shared/_Layout.cshtml\" }], \"login\": true, \"reason\": null }. reason is why init can't set the app up (a standalone WebAssembly app, a Blazor Server app with _Host, below .NET 10, not ASP.NET Core), the sentence init refuses with; null when it can. reason is only ever set in --help --json: init itself, dry run too, refuses such an app with that sentence on stderr and exit 1, no JSON. --keep-css acts on a Blazor app's Components/App.razor; an MVC or Razor Pages app's layout keeps its Bootstrap whatever it says, since init's Blazor root has its own. Outside an app init --help --json has no app."),
        ("user.remove-role", 7, "izzy user set <email> --remove-role <Role> (once per role, or with commas) takes a role away, beside --role; a role in both is refused. JSON adds rolesRemoved (the roles taken, as the database spells them) and rolesNotHad (asked for but the account hasn't them: a note, not a failure) to { user, emailConfirmedBefore, emailConfirmed, rolesGiven, rolesHad, written }; user add's JSON has both, empty. Taking the Admin role from the only account with it is refused (exit 1), dry run too: \"<email> is the only account with the Admin role that can log in, so taking it away would leave nobody who can manage the app's people and roles. Give another account the role first (izzy user set <email> --role Admin), then take it from <email>.\" Only accounts that can log in count: one locked out (LockoutEnd ahead, the CRM kit's Deactivate) doesn't keep the role for the app. A change of roles gives the account a new security stamp, as UserManager does, so the app's stamp check logs the person in again with their new roles. MCP: set_user takes removeRoles."),
        ("user.add-columns", 7, "izzy user add fills the accounts' columns beyond Identity's own (the user class's Created, Name…) as the app's Register page would: each property's starting value (a literal, DateTime.UtcNow and the like, Guid.NewGuid()), else its type's default; a column with a database default and a nullable one without a starting value are left to the database. Its JSON adds filled: { Property: value }: numbers as JSON numbers, true/false, dates and times as ISO 8601 in UTC (a starting value such as DateTime.Now is stored as UTC), Guids and the rest as strings. A column that needs a value izzy can't tell (a required string with no starting value, a starting value izzy can't work out, a column the class has no property for, such as a foreign key EF Core keeps out of it) is refused before anything is written, dry run too, exit 1, naming the table's column and the property: \"izzy can't make the account: AspNetUsers.Plan needs a value, and ApplicationUser.Plan starts as Plans.Default(), which izzy can't work out. …\". The CRM kit's accounts (Created) are made now."),
        ("database.update", 7, "izzy database update [--connection <Name>] [--timeout <seconds>] [--project <path>] [--dry-run] [--json] applies the app's pending migrations, making the database first when it isn't there, without the dotnet-ef tool: izzy builds the server project and runs EF Core's ef.dll (the app's Microsoft.EntityFrameworkCore.Tools package's, else izzy's own) in the app's runtime, as dotnet ef database update does. JSON: { version, project { name, folder, server }, provider, connection, context, ok: true, database, applied: [migration ids] (with --dry-run, those it would apply), created (the database was missing and is made; with --dry-run, would be made), written (false with --dry-run and when there's nothing to apply), notes } (nothing pending: applied [] and a note; when EF Core applied them but izzy's check afterward fails, ok stays true, applied is what was pending, and a note says so); a failure is { …, ok: false, error { kind, field, message }, applied: [], created: false, written: false } with database check's kinds (auth, network, tls, other; a build failure, no Microsoft.EntityFrameworkCore.Design, or EF Core's own error is other), exit 1. An app with no migrations, or a connection no context reads, exits 1 with why. MCP: update_database."),
        ("database.migrates-on-start", 7, "database check's and database tables' database-missing error has migratesOnStart: true when the app's server code calls Database.Migrate, MigrateAsync, EnsureCreated or EnsureCreatedAsync on the connection's context, or on one the code doesn't name (the CRM kit's Data/Setup.cs), not in a comment; else false. Its message says the app makes the database the first time it runs, or that izzy database update makes it now (it named dotnet ef database update before). user, user add and user set fail as text on stderr (exit 1, no JSON), with the same wording; every note that asked for dotnet ef database update now names izzy database update (dotnet ef's still where the line needs --context for one of several contexts)."),
        ("email.from-pattern", 7, "izzy email --json's settings.properties.From has pattern ^([^@\\s<>\"]+@[^@\\s<>\"]+)?$ (an address, or empty for none): the check email add smtp and email set make, which refuse any other --from (exit 1, dry run too: \"--from is an email address, such as noreply@example.com, not \\\"…\\\": the name goes in --from-name.\")."),
        ("email.add-once", 7, "email add smtp refuses (exit 1) an app that already sends email through Email/EmailSender.cs (\"… already sends email (Email/EmailSender.cs): izzy email set changes its settings.\"), and an app with a type of the same namespace and name as one it would write (\"Email/Mailer.cs already defines App.Email.EmailOptions, which izzy would write in Email/EmailOptions.cs …\"), dry run too. izzy email reads an Identity sender registered through a factory (AddScoped<IEmailSender<User>>(s => s.GetRequiredService<Sender>())), and identity.throughEmailSender is true for the app's own sender when it, or a class it takes, takes EmailSender."),
        ("kit.crm-email", 7, "izzy new kit crm runs email add smtp as a step: the kit's mail (invitations, resets, reminders) goes through Email/EmailSender.cs, so izzy email reports provider smtp (identity.sender IdentityEmails, throughEmailSender true), and email set and email check work on it. Its Email:FromName starts empty (the workspace's name is used), and Email:Security is StartTls, as the kit's own mail required. The kit's own EmailOptions is gone; Email:AppUrl, set only when the app's address is given, is read from configuration by Email/Mailer.cs. Without Email:Host the kit sends nothing: its team page gives the admin each link, and new kit's note says so."),
        ("add.notifications", 8, "izzy add page notifications (Pro): a changeset that writes notifications (Notifications/: the model, INotificationService and NotificationService, NotificationTypes, the hourly NotificationWorker for summaries and clean-up; the pages at /notifications, /notifications/{id} and /notifications/preferences; Components/Layout/NotificationBell.razor), their DbSets in the accounts' context, Program.cs's lines, and the bell before the layout's <AccountMenu />. It refuses (exit 1) an app without Individual accounts in an EF Core database or without email (Email/EmailSender.cs). --json adds page, route, context and notes. A kit's steps can run it. add page notifications --help --json in an app gives missing the new id email (izzy email add smtp) beside individual-accounts and ef-database."),
        ("add.notes", 9, "izzy add page notes (Pro): a changeset that writes notes on a record (Notes/: Note, NotePeople, whose handles are each email's name, and NoteMentions; Components/Notes/RecordNotes.razor, a section for a details page), the Note DbSet in the accounts' context, Program.cs's lines (NotePeople, NoteMentions, Identity roles), the ManageNotes policy (role Admin), and with notifications the Mentioned kind in NotificationTypes.cs. After it, add crud puts RecordNotes on the record pages it makes; earlier ones get a note with the line. Refused without Individual accounts in EF Core and for the CRM kit. Its JSON adds section, context and notes. MCP: add_item with kind page."),
        ("component.tag-only", 10, "izzy add component puts the component's tag alone (its required options empty); it takes no --tag or --example, and adds no usage example from the docs."),
        ("crud.sample", 11, "izzy add crud --sample (setting Sample; no model's name) makes the pages with no model, database or package: it writes Data/Customer.cs, 25 records in Data/CustomerSamples.cs and the memory store that starts with them, in either mode. With --store http (Pro) the model goes in the .Client project. It is refused with a model's name, with --store ef or dapper, and in an app with a Customer or CustomerStatus of its own (exit 1). A run again keeps both files as they are. MCP add_crud takes Sample in settings, with model left out."),
        ("add.help-center", 12, "izzy add page help-center [--route help] [--contact <address>] [--votes false] [--sample] (Pro): a changeset that writes a public help center (Components/HelpCenter/: front page with search and topics, topic pages, articles), its editor (Components/Pages/Admin/ArticleList, ArticleEditor and ArticleCategories.razor, at /admin/articles) and its articles (Articles/: Article, ArticleCategory, IArticleStore), the two DbSets in the accounts' context (else the first Program.cs registers), Program.cs's lines, the ManageArticles policy (role Admin) and the nav links. --sample keeps 12 sample articles in memory, with no database; in an app with no login it makes only the public pages. A run again keeps its settings and updates the files still as izzy wrote them; --sample false moves to the database. Refused without login or a DbContext (unless --sample), and with an Article class of the app's own. Its JSON adds route, adminRoute (null with no editor), context (null in memory) and notes. MCP: add_item with kind page."),
        ("crud.views", 13, "izzy add crud <Model> --mode pages (and add page list) takes Views and Bulk (Pro), both arrays. Views are the list's tabs with counts: \"Yours=Assignee:me\", \"Open=Status:New+Open\" (+ between values, a space before another field), \"All\", or a choice alone (\"Status\") for All and a tab for each value; the values are a choice's names, yes, no, me (the logged-in person's account) and none. Bulk names what people can do to selected rows: a choice, a yes-no, a link, or Delete. Both can name their model first (Order=Status), are kept for later runs and take none. A link to the app's account class (ApplicationUser) is a picker of accounts, by name or email, with the EF store on the server."),
        ("crud.board", 14, "izzy add crud <Model> --mode pages (and add page list) takes Board, BoardAsk and BoardCard (Pro), arrays. Board is the choice the columns are, \"Status\" for every value or \"Status:New+Open\" for some, in that order; the page then has a Board / List switch (?show=board), and phones have the list. BoardAsk names the columns that ask for a reason first and the text field that keeps it, \"OnHold:HoldReason\". BoardCard names what a card shows under its name. Each can name its model first (Order=Status), is kept for later runs and takes none."),
        ("add.contact-form", 15, "izzy add page contact-form [--route contact] [--to <email>] [--confirm false] [--topics \"Sales,Support\"] [--sample] (Pro): a changeset that writes a public contact form (Components/ContactUs/: ContactPage and ConfirmMessage.razor, at /contact and /contact/confirm) and its messages (ContactMessages/: ContactMessage, PendingContactMessage, IContactStore), the two DbSets in the accounts' context (else the first Program.cs registers), Program.cs's lines, the ContactForm section of appsettings.json (To, Confirm, Topics) and the nav link. Refused with no DbContext, or with no Email/EmailSender.cs while Confirm is true or To is set (unless --sample), and at an address another page has: the starter's own Contact page is at /contact. A run again keeps its settings and updates the files still as izzy wrote them; --sample false moves to the database. Its JSON adds route, context (null in memory) and notes. MCP: add_item with kind page."),
        ("crud.import", 16, "izzy add crud <Model> (either mode, and add page list) takes Import (Pro), an array: the list imports a CSV file, on a page at /<route>/import that matches its columns, shows what each row does, then saves every good row or none. The value is the field that finds a record already here (\"Email\"), fields that find it together (\"Warehouse+Sku\"), new to add every row, or none; it can name its model first (Order=Customer+Number) and is kept for later runs. Refused with --store http, with no Add action, and for a field that can't tell records apart (exit 1). Added to pages made without it, its lines go into the files there, changed or not; notes name the files left as they are, and give the button when the list's page can't take it."),
        ("color.from", 19, "izzy color --json's tokens have darkFrom: light when the dark color is what izzy works out from the light one today, else given; and onFrom: color or given, the same for the text on it (null with no text color). Both are null when the library's palette can't be read."),
        ("schema.required", 19, "The settings as JSON Schema say what a command can't do without. required: izzy refuses without them (add page and add razor: Name; add page list, details and form: Model). x-one-of: [[names]] beside properties: at least one of each list (policy add: Role, Authenticated, Claim, those the app's policies take; add page reports and add crud: Model, Sample). x-required-for on a setting: the kinds it has to be filled in for to work, though izzy may write the change without it (izzy email --json's Host and From: smtp; izzy database --json's Host and Name: sqlserver, postgres, and File: sqlite, unless ConnectionString is given)."),
        ("set.route", 19, "izzy set <file> --route <address> [--from <address>] [--with-pages-under] [--dry-run] [--json] [--expect <hash>]: a changeset that changes the page's @page line, its nav link and every link to it written as text in .razor and .cs, a value in the address ({id}) and a query kept; the file and class keep their names. --from says which address when the page has several (refused without it, with the list); an address another page has, and one with other parameters than the page's, are refused. The JSON adds route: { path, from, to }, links (how many change), unsure: [{ path, line, column, text, reason }] (places that may lead to the page, left as they are: an address put together in code, compared or handed to a method izzy doesn't know) and under: [{ path, from, to, moved }] (pages whose addresses start with this one's; they stay unless --with-pages-under, which moves them and their links). What izzy made the pages with (.izzy/items.json) follows, so its command again keeps the new address."),
        ("routes.links", 19, "izzy routes <address> --json is that page alone, by any of its addresses as its @page line has them ({Id:int} or {Id}), with links: [{ path, line, column, text, route, sure, reason }]: every place that links to it; reason is null when sure."),
        ("page.parameters", 19, "izzy add page --route 'deals/{Id:int}' writes a [Parameter] for each parameter in the address, of its constraint's type (string? with none; nullable with ?)."),
        ("database.model-changes", 20, "izzy database check --json's check.migrations has modelChanges: true when the models have changes no migration has (EF Core's HasPendingModelChanges), false when they don't, null when izzy couldn't compare them (the app isn't restored yet or doesn't build), with modelChangesNote saying what to run, or why not. It builds an app that is restored. izzy database update fails with error.kind model-changes and exit 1 in place of saying there's nothing to apply; its message has the command. --dry-run doesn't build, so it doesn't compare."),
        ("database.new-migrations", 21, "izzy database set --provider <p> --new-migrations replaces the migrations of the app's context with one first migration for the new provider, <today>000000_InitialCreate, which EF Core makes from the models in a copy of the app under obj (a build, with --dry-run too): the old files are in deletes, the new ones in creates, the snapshot an insert, so --expect works. Without --provider it replaces migrations another provider made (after --force). Its JSON adds replaced: { migrations: [old ids], migration, custom: [{ path, line, call, text }] } (null without the option); custom is every step of the old migrations' the models can't make again (Sql, data no model has, a helper given the MigrationBuilder), each a warning too (migration-step-dropped). A switch refused for the app's own migrations answers --json with { version, written: false, ok: false, error { kind: own-migrations, message, migrations: [ids], option: new-migrations } }, and a migration that can't be made with kind new-migration (option null), exit 1 with nothing changed; the message is on stderr too. MCP: set_database's newMigrations."),
        ("app.brand-image", 22, "izzy app set --brand-icon \"\" takes the header's icon out; --brand-image <file> and --brand-image-dark <file> (SVG or PNG, by its bytes) put the app's own logo in each AppBrand's place of it, copied into wwwroot as logo.svg or logo-dark.svg (.png) unless it's there already, and --brand-icon goes back to an icon; --brand-hide-name true|false is HideLabel. izzy app --json has BrandImage and BrandImageDark (x-format file, x-relative true, x-accept) and BrandHideName (boolean); BrandIcon can be empty. An AppBrand with a Logo the person wrote isn't changed: warningsDetail has brand-logo-own."),
        ("database.copy", 23, "izzy database copy --from <SQLite file or connection string> --from-provider sqlite|sqlserver|postgres [--password-stdin] [--connection <Name>] [--timeout <seconds>] [--project <path>] [--dry-run] [--json] copies the rows of another database into the app's: { version, project, from { provider, connection (masked) }, to { provider, connection, database }, ok, written, tables: [{ schema, name, read, written }], notes, error }. The tables are the app's database's, matched by name, without EF Core's own. error is null or { kind, side (from, to or null), field, message, items }: migrations-pending (items the ids), target-rows (items the tables), cannot-copy (items what doesn't fit), no-tables, same-database, row-count, or database check's kinds for the side that failed. Everything is copied or nothing; --dry-run reads every value and writes nothing (written 0). Exit 1 when ok is false. database set's warnings about data left behind name it."),
        ("add.layout", 24, "izzy add layout <id> --name <Name> makes a new page already arranged for you to build in (dashboard-overview, list-and-detail, record-tabs, settings-sections, …). It takes izzy add page's settings. izzy list has the page layouts with kind: layout, which izzy show layout <id> and izzy add layout <id> --help --json describe."),
        ("page.title", 24, "izzy add page and izzy add layout take --title <text> (the heading, the browser's tab and the nav link; the name's words without it) and --description <text> (a line under the title; none without it)."),
        ("add.layout-account", 25, "izzy add layout comes with a free account, as blocks do: tier account in izzy list, plan account in capabilities. Without a login it ends with exit code 4 and says to run izzy login. izzy add page --name and izzy add razor need no account."),
        ("add.package-older", 25, "izzy add warns when the item is made for a newer IzzyBlazor than the app has and an older one makes a difference to it: warningsDetail id package-older, whose message says what differs and whose fix is upgrade --apply. Nothing is refused."),
        ("add.footer-ids", 25, "izzy add block footer's warnings have ids and the layout's path in warningsDetail: footer-exists (the layout has an AppFooter, so nothing was added; exit code 2) and footer-replaced (with --overwrite)."),
        ("new.kit-migrations", 20, "The admin, help desk and requests kits come with the migration of their own tables (Data/Migrations/00000000000001_…), as the CRM kit does, so izzy database update alone makes a new app's database, after --no-restore too. No dotnet ef migrations add in their notes."),
        ("warnings.level", 19, "Every warningsDetail entry has level: warning, or suggestion for one that's only the person's to add (description-missing), the only entry izzy app --json has in a new app: starters and kits come with the whole icon set and a manifest."),
        ("show.block.pictures", 19, "izzy show block <id> --json has x-pictures on a Layout setting: { <choice>: { light, dark, light2x, dark2x, width, height } }, and picture is the default layout's. Every block picture has its 1x file."),
        ("preview.accounts", 18, "The preview takes X-Izzy-Preview-As: user:<email>, any account in the app's accounts database, and answers X-Izzy-Preview: user:<email>; an unknown one is refused with \"Preview refused: no account <email>.\". izzy preview --json has accounts: true when the app can (Individual accounts and an IzzyBlazor from 0.1.0-alpha.42), without listing them: izzy user --json does. izzy audit --as takes user:<email> too."),
        ("preview.installs", 18, "An app that gains its login (izzy auth add individual|entra|oidc) or moves to another IzzyBlazor (izzy upgrade --apply) without Preview as a role gets izzy preview add's lines in the same changeset, said in notes. izzy upgrade --json and upgrade --plan --json list it in adds: [{ id: preview, paths, message }], empty when there's nothing to add. izzy upgrade --no-preview leaves it out, and so does an app izzy init set up with --preview false."),
        ("show.page.data", 18, "izzy show page <id> --json has route (where the page goes with its default settings; null for notes, a reports page and a blank page) and migration (the name izzy suggests for its tables: Notifications, Notes, ContactForm, HelpCenter, AuditLog, Users; null with none, and in an app that has them already). Notes says fits and reason as the other pages do."),
        ("show.page.reports", 18, "izzy show page reports --json in an app has models: [{ name, path, line, note (why it can't have a report, else null), contexts, route, routeTaken (the page that has the address, else null), date, amount, by: { choices: [{ name, label }], default } }]: what --date, --amount and --by take, and izzy's own pick (none for no amount or breakdown). With more than one context, --context is needed."),
        ("crud.list-settings", 18, "add crud --help --json's models say what --views, --bulk, --board, --board-ask, --board-card and --import can use. Each column has view (choice, yesNo or account; null for none: a view can still ask for :none where canBeEmpty, and :me of a text column that keeps an account's id), canBeEmpty (:none in a view), bulk, board, boardNone (its board can have a none column), boardReason (--board-ask), boardCard, importKey and unique (the source says no two records share it; without it, --import warns), and an enum's values: [{ name, label }] in its order. keyImport: people type the model's key, so --import takes it too. made: the settings the model's pages were made with, by their names here with a small first letter (mode, views, boardAsk; lists as arrays, those not picked left out), null when izzy made none; it's the pages with the usual name, which a run without --name makes again, else the first. madeOthers: its other sets of pages, the same way. A run keeps the picks it isn't given, but not mode: give --mode again."),
        ("doctor.templates", 18, "izzy doctor has a templates check when this machine is logged in: whether the account's templates for this izzy are here and whole. A copy with files missing isn't used: izzy downloads it again. Each izzy version keeps its own copy; one unused for 30 days is cleared away."),
        ("add.reports", 17, "izzy add page reports <Model> [--date <field>] [--amount <field>|none] [--by <field>|none] [--route reports/orders] [--access <who>] [--context <DbContext>] [--nav false], or --sample with no model (Pro): a changeset that writes a page of a model's figures and charts by month, quarter or year (Components/Pages/Orders/Reports.razor) and the class that reads them (Data/OrderReport.cs), Program.cs's line and the nav link. It reads the model as crud does and picks the date, the amount and the breakdown left out; its first warning says which. --sample writes an Order class and two years of orders, in memory. Refused for a model with no date or no DbSet. A run again for the model keeps the settings it isn't given."),
    ];

    /// <summary>The options every command that answers with a changeset takes.</summary>
    public static readonly string[] ChangesetOptions = ["--dry-run", "--diff", "--json", "--expect"];

    public static readonly Command[] All =
    [
        new("list", "izzy list [starter|kit|page|layout|block|component] [--tag <tag>] [--json]", "free", null, null) { Group = "Find", Summary = "The catalog's starters, kits, pages, page layouts, blocks and components, or those with a tag." },
        new("show", "izzy show starter|kit|page|layout|block <id> [--json]", "free", null, null) { Group = "Find", Summary = "One starter, kit, page, page layout or block: what it is and its settings." },
        new("show component", "izzy show component <Name> [--json]", "free", null, null) { Group = "Find", Summary = "A component's options, content, events and examples." },
        new("show component --all", "izzy show component --all --json", "free", null, null) { Group = "For editors and agents", Summary = "Every component and part in one answer." },
        new("list tokens", "izzy list tokens [--json]", "free", null, null) { Group = "Find", Summary = "The library's CSS variables and IzzyTheme's settings." },
        new("list icons", "izzy list icons [<word>] [--set <id>] [--project <path>] [--json]", "free", null, null) { Group = "Find", Summary = "The library's icons and logos, found by name and keyword." },
        new("--help --json", "izzy <command> --help --json, for add page|razor|crud [<Model>] [--project <path>], add block|layout <id>, new starter|kit <id>, init, color add and policy add|set [--project <path>]", "free", null, null) { Group = "For editors and agents", Summary = "A command's settings as JSON Schema." },
        new("app", "izzy app [show] [--project <path>] [--json]", "free", null, null) { Group = "Configure", Summary = "What the app is: its name, icons, description and the rest." },
        new("auth", "izzy auth [show] [--project <path>] [--json]", "free", null, null) { Group = "Configure", Summary = "How the app logs people in, and the redirect URIs to register." },
        new("policy", "izzy policy [list] [--project <path>] [--json]", "free", null, null) { Group = "Configure", Summary = "The app's policies, who has each and where each is used." },
        new("database", "izzy database [show] [--connection <Name>] [--project <path>] [--json]", "free", null, null) { Group = "Configure", Summary = "The app's database: its provider, connection and migrations." },
        new("add block", "izzy add block <id> [--<setting> <value> ...] [--at <file>:<line>] [--project <path>] [--dry-run] [--diff] [--json] [--overwrite]", "item", "The plan is the block's: izzy list --json gives each item's tier.", null) { Group = "Create", Summary = "A block on a page: a hero, pricing, a footer." },
        new("add page", "izzy add page --name <Name> [--title <text>] [--description <text>] [--route <path>] [--folder <folder>] [--mode Static|Server|WebAssembly|Auto] [--layout <Layout>] [--nav] [--access Everyone|Authenticated|<Policy>] [--project <path>] [--dry-run] [--diff] [--json]", "free", null, null) { Group = "Create", Summary = "A new page with its route." },
        new("add layout", "izzy add layout <id> --name <Name> [--title <text>] [--description <text>] [--route <path>] [--folder <folder>] [--mode Static|Server|WebAssembly|Auto] [--layout <Layout>] [--nav] [--access Everyone|Authenticated|<Policy>] [--project <path>] [--dry-run] [--diff] [--json]", "account", null, null) { Group = "Create", Summary = "A new page already arranged for you to build in, such as a dashboard, a record or a form in steps." },
        new("policy add", "izzy policy add <Name> [--role <Role> ...] [--authenticated [true|false]] [--claim <type>[=<value>] ...] [--description <text>] [--project <path>] [--dry-run] [--diff] [--json]", "free", null, null) { Group = "Configure", Summary = "A named rule for who may open a page: a role, a claim or login." },
        new("add page list|add page details|add page form", "izzy add page list|details|form <Model> [--actions view,add,edit,delete] [--fields <a,b,c>] [--search <a,b>|none] [--filters <a,b>|none] [--filter-style Bar|Header|Both] [--views <Name>=<Field>:<value>[+<value>],...|<Field>|none] [--bulk <a,b,delete>|none] [--board <Field>[:<value>+<value>]|none] [--board-ask <value>:<Field>,...|none] [--board-card <a,b>|none] [--import <Field>[+<Field>]|new|none] [--store Ef|Memory|Dapper|Http] [--connection <Name>] [--context <DbContext>] [--folder <folder>] [--layout <Layout>] [--render Server|WebAssembly|Auto] [--nav false] [--icon <Icon>] [--name <Plural>] [--singular <words>] [--plural <words>] [--route <path>] [--access Everyone|Authenticated|<Policy>] [--project <path>] [--dry-run] [--diff] [--json] [--overwrite]", "pro", null, null) { Group = "Create", Summary = "One of a model's pages alone: its list, a record's page or its form." },
        new("add page users", "izzy add page users [--mode grid|pages] [--admin <email> ...] [--project <path>] [--dry-run] [--diff] [--json]", "pro", "Pro, and so is izzy new's --users.", null) { Group = "Create", Summary = "Users pages where admins invite people, give them roles and manage their accounts." },
        new("add page roles", "izzy add page roles [--project <path>] [--dry-run] [--diff] [--json]", "pro", null, null) { Group = "Create", Summary = "Roles your admins change in the app, each with its permissions." },
        new("add page audit-log", "izzy add page audit-log [--project <path>] [--dry-run] [--diff] [--json]", "pro", null, null) { Group = "Create", Summary = "An audit log: who changed which record, and when, and every login." },
        new("add page notifications", "izzy add page notifications [--project <path>] [--dry-run] [--diff] [--json]", "pro", null, null) { Group = "Create", Summary = "Notifications in the app and by email, with a bell and preferences." },
        new("add page notes", "izzy add page notes [--project <path>] [--dry-run] [--diff] [--json]", "pro", null, null) { Group = "Create", Summary = "Notes on records for your team, with @mentions." },
        new("add page contact-form", "izzy add page contact-form [--route <path>] [--to <email>] [--confirm [true|false]] [--topics <a,b,c>] [--sample [true|false]] [--project <path>] [--dry-run] [--diff] [--json]", "pro", null, null) { Group = "Create", Summary = "A contact form that people confirm by email, with each message saved and sent to your team." },
        new("add page reports", "izzy add page reports <Model>|--sample [--date <field>] [--amount <field>|none] [--by <field>|none] [--route <path>] [--access <who>] [--context <DbContext>] [--nav [true|false]] [--project <path>] [--overwrite] [--dry-run] [--diff] [--json]", "pro", null, null) { Group = "Create", Summary = "Figures and charts on a model's records, by month, quarter or year." },
        new("add page help-center", "izzy add page help-center [--route <path>] [--contact <address>] [--votes false] [--sample [true|false]] [--project <path>] [--dry-run] [--diff] [--json]", "pro", null, null) { Group = "Create", Summary = "A public help center with search and topics, and an editor for its articles." },
        new("add razor", "izzy add razor --name <Name> [--folder <folder>] [--parameter <Name:type> ...] [--child-content] [--typeparam <T>] [--item-template] [--code-behind] [--css] [--project <path>] [--dry-run] [--diff] [--json]", "free", null, null) { Group = "Create", Summary = "A new component, with no route." },
        new("add component", "izzy add component <Name> [--type <TParam>=<Type> ...] --at <file>:<line>[:<col>] [--stdin] [--project <path>] [--dry-run] [--diff] [--json]", "free", null, null) { Group = "Create", Summary = "A component's tag on a page, at a line or the cursor." },
        new("auth add", "izzy auth add individual|google|microsoft|github|entra|oidc [--<setting> <value> ...] [--client-secret-stdin] [--project <path>] [--dry-run] [--diff] [--json]", "free", null, null) { Group = "Configure", Summary = "Login: accounts, Google, Microsoft or GitHub logins, Entra ID or OpenID Connect." },
        new("database add", "izzy database add [--connection <Name>] [--provider sqlite|sqlserver|postgres] [--<setting> <value> ...] [--connection-string <string>] [--password-stdin] [--project <path>] [--dry-run] [--diff] [--json]", "free", null, null) { Group = "Configure", Summary = "A database for an app without one: SQLite, SQL Server or PostgreSQL." },
        new("color", "izzy color [list] [--project <path>] [--json]", "free", null, null) { Group = "Configure", Summary = "The app's own colors, their values and where they're used." },
        new("color add", "izzy color add <name> --light <color> [--dark <color>] [--on <color>[,<dark color>]] [--types accent,color] [--project <path>] [--dry-run] [--diff] [--json]", "free", null, null) { Group = "Configure", Summary = "The app's own color, for light and dark mode." },
        new("color rename", "izzy color rename <name> <new name> [--project <path>] [--dry-run] [--diff] [--json]", "free", null, null) { Group = "Configure", Summary = "Renames one of the app's colors, wherever it's used." },
        new("color remove", "izzy color remove <name> [--project <path>] [--dry-run] [--diff] [--json]", "free", null, null) { Group = "Configure", Summary = "Removes one of the app's colors." },
        new("auth set", "izzy auth set --forwarded-headers [--proxy <address|network> ...] [--project <path>] [--dry-run] [--diff] [--json]", "free", null, null) { Group = "Configure", Summary = "Reads a proxy's headers in Program.cs, so login works behind it." },
        new("routes", "izzy routes [<address>] [--project <path>] [--json]", "free", null, null) { Group = "Find", Summary = "The app's pages: each one's routes and who may open it, and the links to one." },
        new("app set", "izzy app set --<setting> <value> ... [--icon <file> ...] [--titles app] [--project <path>] [--dry-run] [--diff] [--json]", "free", null, null) { Group = "Configure", Summary = "The app's name, icons, description and the rest." },
        new("database set", "izzy database set [--connection <Name>] [--provider sqlite|sqlserver|postgres] [--<setting> <value> ...] [--connection-string <string>] [--password-stdin] [--new-migrations] [--force] [--project <path>] [--dry-run] [--diff] [--json]", "free", null, null) { Group = "Configure", Summary = "The app's database provider or connection, its password kept out of the code." },
        new("database check", "izzy database check [--connection <Name>] [--timeout <seconds>] [--project <path>] [--json]", "free", null, null) { Group = "Configure", Summary = "Opens the database's connection and says which migrations it lacks." },
        new("database update", "izzy database update [--connection <Name>] [--timeout <seconds>] [--project <path>] [--dry-run] [--json]", "free", null, null) { Group = "Configure", Summary = "Applies the app's migrations, making the database when it isn't there." },
        new("database copy", "izzy database copy --from <file or connection string> --from-provider sqlite|sqlserver|postgres [--password-stdin] [--connection <Name>] [--timeout <seconds>] [--project <path>] [--dry-run] [--json]", "free", null, null) { Group = "Configure", Summary = "Copies another database's rows into the app's, after a switch of provider." },
        new("database tables", "izzy database tables [--connection <Name>] [--schema <schema> ...] [--timeout <seconds>] [--project <path>] [--json]", "free", null, null) { Group = "Configure", Summary = "The database's tables, their columns and links, and which can be pulled." },
        new("database pull", "izzy database pull [--table <name> ...] [--all] [--remove <name> ...] [--schema <schema> ...] [--connection <Name>] [--context <Name>] [--store ef|dapper] [--client] [--timeout <seconds>] [--project <path>] [--dry-run] [--diff] [--json] [--overwrite]", "pro", null, null) { Group = "Configure", Summary = "Models of the database's tables, kept in step with it (Pro)." },
        new("email", "izzy email [show] [--project <path>] [--json]", "free", null, null) { Group = "Configure", Summary = "The email the app sends: its SMTP server and whether Identity's emails go through it." },
        new("email add", "izzy email add smtp [--host <server>] [--port <n>] [--security auto|starttls|ssl|none] [--user <name>] [--from <address>] [--from-name <name>] [--password-stdin] [--project <path>] [--dry-run] [--diff] [--json]", "free", null, null) { Group = "Configure", Summary = "Email through an SMTP server, with Identity's emails when the app has accounts." },
        new("email set", "izzy email set [--host <server>] [--port <n>] [--security auto|starttls|ssl|none] [--user <name>] [--from <address>] [--from-name <name>] [--password-stdin] [--project <path>] [--dry-run] [--diff] [--json]", "free", null, null) { Group = "Configure", Summary = "The SMTP server's settings, its password kept out of the code." },
        new("email check", "izzy email check [--project <path>] [--json]", "free", null, null) { Group = "Configure", Summary = "Connects to the SMTP server and logs in, sending nothing." },
        new("policy set", "izzy policy set <Name> [--role <Role> ...] [--authenticated true|false] [--claim <type>[=<value>] ...] [--description <text>] [--project <path>] [--dry-run] [--diff] [--json]", "free", null, null) { Group = "Configure", Summary = "Changes a policy's rule: who has it." },
        new("policy rename", "izzy policy rename <Name> --to <New name> [--project <path>] [--dry-run] [--diff] [--json]", "free", null, null) { Group = "Configure", Summary = "Renames a policy, wherever the app names it." },
        new("policy remove", "izzy policy remove <Name> [--project <path>] [--dry-run] [--diff] [--json]", "free", null, null) { Group = "Configure", Summary = "Removes a policy no page asks for." },
        new("preview", "izzy preview [show] [--project <path>] [--json]", "free", null, null) { Group = "Configure", Summary = "Who the app can run as in Development: its roles, policies and personas." },
        new("preview add", "izzy preview add [--project <path>] [--dry-run] [--diff] [--json]", "free", null, null) { Group = "Configure", Summary = "Lets the VS Code preview and izzy audit --as run the app as a role." },
        new("preview persona", "izzy preview persona [list] [--project <path>] [--json]", "free", null, null) { Group = "Configure", Summary = "The personas to preview as, the app's own with the ones izzy derives." },
        new("preview persona add", "izzy preview persona add <name> [--role <Role> ...] [--claim <type>=<value> ...] [--user <email>] [--project <path>] [--dry-run] [--diff] [--json]", "free", null, null) { Group = "Configure", Summary = "A persona of your own: its roles, claims and account." },
        new("preview persona remove", "izzy preview persona remove <name> [--project <path>] [--dry-run] [--diff] [--json]", "free", null, null) { Group = "Configure", Summary = "Removes one of your personas." },
        new("user", "izzy user [list] [--project <path>] [--json]", "free", null, null) { Group = "Configure", Summary = "The app's accounts and their roles." },
        new("user add", "izzy user add <email> [--role <Role> ...] [--project <path>] [--dry-run] [--json]", "free", null, null) { Group = "Configure", Summary = "Makes an account in the app's database, with a link to choose its password." },
        new("auth remove", "izzy auth remove individual|google|microsoft|github|entra|oidc [--project <path>] [--dry-run] [--diff] [--json]", "free", null, null) { Group = "Configure", Summary = "Takes a way to log in out of the app." },
        new("user set", "izzy user set <email> [--confirm-email] [--role <Role> ...] [--remove-role <Role> ...] [--project <path>] [--dry-run] [--json]", "free", null, null) { Group = "Configure", Summary = "Confirms an account's email or changes its roles, in the app's database." },
        new("set --route", "izzy set <file> --route <address> [--from <address>] [--with-pages-under] [--project <path>] [--dry-run] [--diff] [--json]", "free", null, null) { Group = "Change", Summary = "A page's address, and every link to it." },
        new("set --access", "izzy set <file> --access Everyone|Authenticated|<Policy> [--project <path>] [--dry-run] [--diff] [--json]", "free", null, null) { Group = "Change", Summary = "Who may open a page, and who sees its nav link." },
        new("inspect", "izzy inspect <file>:<line>:<col> [--stdin] [--project <path>] --json", "account", null, null) { Group = "For editors and agents", Summary = "The component at a place on a page and what its attributes say." },
        new("set", "izzy set <file>:<line>:<col> --<option> <value> ... [--unset <option>] [--stdin] [--project <path>] [--dry-run] [--diff] [--json]", "account", null, null) { Group = "Change", Summary = "Changes or removes a component's options on a page." },
        new("wrap", "izzy wrap <file>:<line>:<col>[-<line>:<col>] --with <component> [--<option> <value> ...] [--stdin] [--project <path>] [--dry-run] [--diff] [--json]", "account", null, null) { Group = "Change", Summary = "Puts a component around markup on a page." },
        new("wrap --suggest", "izzy wrap <file>:<line>:<col>[-<line>:<col>] --suggest --json", "account", null, null) { Group = "For editors and agents", Summary = "The wrappers that fit at a place." },
        new("unwrap", "izzy unwrap <file>:<line>:<col> [--stdin] [--project <path>] [--dry-run] [--diff] [--json]", "account", null, null) { Group = "Change", Summary = "Takes a wrapper away and keeps what it holds." },
        new("extract", "izzy extract <file>:<line>:<col>[-<line>:<col>] --name <Name> [--folder <folder>] [--stdin] [--project <path>] [--dry-run] [--diff] [--json]", "account", null, null) { Group = "Change", Summary = "Moves markup to a component of its own." },
        new("add crud", "izzy add crud <Model> [<Model> ...] | --sample [--fields [<Model>=]<a,b,c> ...] [--display <Model>=<column>,...] [--search [<Model>=]<a,b>|none ...] [--filters [<Model>=]<a,b>|none ...] [--filter-style Bar|Header|Both] [--views [<Model>=]<Name>=<Field>:<value>[+<value>],...|<Field>|none] [--bulk [<Model>=]<a,b,delete>|none] [--board [<Model>=]<Field>[:<value>+<value>]|none] [--board-ask [<Model>=]<value>:<Field>,...|none] [--board-card [<Model>=]<a,b>|none] [--import [<Model>=]<Field>[+<Field>]|new|none] [--actions view,add,edit,delete] [--folder <folder>] [--layout <Layout>] [--render Server|WebAssembly|Auto] [--nav false] [--icon [<Model>=]<Icon>,...] [--name [<Model>=]<Plural> ...] [--singular [<Model>=]<words> ...] [--plural [<Model>=]<words> ...] [--route [<Model>=]<path> ...] [--mode Grid|Pages] [--store Ef|Memory|Dapper|Http] [--connection <Name>] [--context <DbContext>] [--access Everyone|Authenticated|<Policy>] [--authorize] [--view-policy <name>] [--edit-policy <name>] [--add-policy <name>] [--delete-policy <name>] [--project <path>] [--dry-run] [--diff] [--json] [--overwrite]", "account", "A free account in grid mode; --mode Pages, --store Dapper and --store Http are Pro (proChoices), and so are several models in one run, --fields, --display, --filters, --views, --bulk, --board and choosing --search's columns (--search none is free).", new Dictionary<string, string[]> { ["--mode"] = ["Pages"], ["--store"] = ["Dapper", "Http"] }) { Group = "Create", Summary = "Pages that list, add, edit and delete a model's records." },
        new("new", "izzy new starter|kit <id> [-n <name>] [-o <folder>] [--<setting> <value> ...] [--dry-run] [--diff] [--json] [--overwrite]", "item", "The plan is the starter's or kit's: izzy list --json gives each item's tier.", null) { Group = "Create", Summary = "A new app from a starter or an app kit." },
        new("init", "izzy init [--preset <preset>] [--brand <color>] [--interactivity None|Server] [--keep-css] [--mcp] [--preview false] [--no-editor-files] [--project <path>] [--no-build] [--dry-run] [--diff] [--json] [--overwrite]", "free", null, null) { Group = "Create", Summary = "IzzyBlazor in the app you have." },
        new("upgrade", "izzy upgrade [--to <version>] [--apply] [--from <version>] [--no-build] [--no-preview] [--project <path>] [--dry-run] [--diff] [--json]", "free", "The renames with --apply are Pro's.", null) { Group = "Update", Summary = "Moves the app to the newest IzzyBlazor, with what the releases renamed or removed." },
        new("upgrade --plan", "izzy upgrade --plan [--to <version>] [--no-restore] [--project <path>] [--json]", "pro", null, null) { Group = "Update", Summary = "What a move to another release takes (Pro)." },
        new("audit", "izzy audit <url> [--sizes 1440,375] [--schemes light,dark] [--login [sample]] [--logout] [--as <persona>] [--cookie <name=value>] [--out <folder>] [--format md,json,tasks,html,sarif] [--fail-on any|real|new] [--baseline <results.json>] [--browser <path>] [--json]", "free", "One page, with everything, free; the verdicts come with a free account (logged out, the checks still run). Several pages in a run are Pro.", null) { Group = "Check", Summary = "A page's accessibility, with a report to work through." },
        new("audit --site", "izzy audit --site <url> [--max-pages 500], or izzy audit --urls <file>", "pro", null, null) { Group = "Check", Summary = "Every page of a site (Pro)." },
        new("audit --run", "izzy audit [<path> ...] --run [--site] [--project <path>]", "free", "Free for one page; --site or several pages is Pro.", null) { Group = "Check", Summary = "Starts this app for the audit and stops it after." },
        new("audit --recheck", "izzy audit --recheck <finding id> [--run] [--project <path>]", "free", null, null) { Group = "Check", Summary = "Whether a finding is fixed." },
        new("agent", "izzy agent [--project <path>] [--dry-run]", "free", null, null) { Group = "For editors and agents", Summary = "The IzzyBlazor skill and MCP settings for coding agents." },
        new("mcp", "izzy mcp", "account", "Its tools follow the commands' plans.", null) { Group = "For editors and agents", Summary = "The MCP server: izzy's commands as tools for an agent." },
        new("doctor", "izzy doctor [--build] [--browser <path>] [--project <path>] [--json]", "free", null, null) { Group = "Check", Summary = "What izzy needs on this machine and in this app." },
        new("theme vars", "izzy theme vars [--preset <preset>] [--brand <color>] [--gray <color>] [--radius <radius>] [--density <density>] [--chart-palette <palette>] [--scrollbars <scrollbars>] [--color-scheme auto|light|dark] [--theme-color <color>|none] [--body-font <fonts>] [--heading-font <fonts>] [--mono-font <fonts>] [--heading-weight <weight>] [--project <path>] [--json]", "free", null, null) { Group = "For editors and agents", Summary = "The tags IzzyTheme writes into <head> for these settings." },
        new("theme sample", "izzy theme sample [the same settings] [--base <url>] [--project <path>] [--json]", "free", null, null) { Group = "For editors and agents", Summary = "A page showing the theme on the library's components." },
        new("login", "izzy login [--no-browser]", "free", null, null) { Group = "Account", Summary = "Logs this machine in to your free IzzyBlazor account." },
        new("logout", "izzy logout", "free", null, null) { Group = "Account", Summary = "Logs this machine out." },
        new("account", "izzy account [--json]", "free", null, null) { Group = "Account", Summary = "Who's logged in and the plan." },
        new("capabilities", "izzy capabilities --json", "free", null, null) { Group = "For editors and agents", Summary = "What this izzy takes, for a front end." },
        new("feedback", "izzy feedback [\"<what happened>\"] [--about \"<command>\"] [--yes] [--json]", "pro", "Pro and Pro preview.", null) { Group = "Account", Summary = "Tells us what works and what doesn't (Pro)." },
    ];

    static readonly string[] Services = ["app", "auth", "policy", "user", "preview", "database", "email", "color"];

    static readonly string[] Groups = ["Find", "Create", "Change", "Configure", "Check", "Update", "Account", "For editors and agents"];

    /// <summary>The help: one line per command, by group.</summary>
    public static string Help
    {
        get
        {
            var width = All.Max(c => c.Name.Length) + 2;
            var lines = new List<string> { "izzy: IzzyBlazor apps, blocks and pages from IzzyBlazor's catalog.", "" };
            foreach (var group in Groups)
            {
                lines.Add(group + ":");
                lines.AddRange(All.Where(c => c.Group == group).OrderBy(c => c.Name is "new" or "init" ? 0 : 1)
                    // Configure by service, each group's own state first, then its verbs.
                    .ThenBy(c => group == "Configure" ? Array.IndexOf(Services, c.Name.Split(' ')[0]) : 0).ThenBy(c => group == "Configure" && c.Name.Contains(' ') ? 1 : 0)
                    .Select(c => "  " + c.Name.PadRight(width) + c.Summary));
                lines.Add("");
            }
            lines.Add("izzy help <command> says what a command does and takes, such as izzy help add crud.");
            lines.AddRange(Changes.Split('\n').Take(2));
            return string.Join("\n", lines);
        }
    }

    /// <summary>
    /// izzy help add crud, izzy add crud --help: the usage of each command named so (izzy help add: every add
    /// command), what it does, and for a command that changes files what --dry-run and the rest do; null when
    /// no command is named so.
    /// </summary>
    public static string? HelpFor(string topic)
    {
        topic = string.Join(' ', topic.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
        var named = All.Where(c => c.Name == topic || c.Name.StartsWith(topic + " ", StringComparison.Ordinal) || c.Name.Split('|').Contains(topic)
            || c.Name.StartsWith(topic + "|", StringComparison.Ordinal)).ToList();
        // izzy help token: the commands with that word in their name.
        if (named.Count == 0) named = [.. All.Where(c => (" " + c.Name.Replace('|', ' ') + " ").Contains(" " + topic + " ", StringComparison.Ordinal))];
        if (named.Count == 0) return null;
        var lines = new List<string>();
        foreach (var c in named)
        {
            lines.Add(c.Usage);
            lines.Add("  " + c.Summary + (c.Note is null ? "" : " " + c.Note.Replace(" (proChoices)", "", StringComparison.Ordinal)));
            if (Details.TryGetValue(c.Name, out var details)) lines.AddRange(details.Split('\n').Select(l => "  " + l));
            lines.Add("");
        }
        if (named.Any(c => c.Usage.Contains("--dry-run", StringComparison.Ordinal))) lines.Add(Changes);
        return string.Join("\n", lines).TrimEnd();
    }

    // What every command that changes files takes.
    const string Changes = """
        --dry-run writes nothing; --diff shows the changes as a unified diff and writes nothing either; --json
        prints them as data. Files that exist with other content are never replaced without --overwrite.
        To write what a preview showed, run the command again without --dry-run and --diff, with each of the preview's
        "generated" settings and --expect <its "hash">: if the changes differ, nothing is written (exit code 6).
        """;

    // What a command does, beyond its line in the help.
    static readonly Dictionary<string, string> Details = new()
    {
        ["show"] = "Settings are the item's, as izzy show lists them (izzy show block hero), such as --layout Split.",
        ["list icons"] = """
            Finds the icons an icon option takes by name and keyword, best first, and prints each as you write it,
            such as izzy list icons pencil: Lucide.Pencil first, then the other pencils. Without a word it
            lists the sets: Lucide, which the components' own icons come from, and Brands, the logos
            (Brands.GitHub). --set lucide lists one set. --json gives each icon's keywords, view box and SVG, from
            the app's own library.
            """,
        ["app"] = """
            Shows what the app is, as izzy app set sets it: its name and whether page titles end with it, the
            short name, description, language, site icons (each read from its file, with its sizes), the header
            icon or image, the social image and title, and the project's author, company, copyright, license, repository
            and version. Warnings say what's missing or half done: a layout's AppBrand with another name, pages
            still on <PageTitle>, no 180px icon for an iPhone, no 192 and 512px PNGs for the manifest, no
            description. --json gives the settings as JSON Schema with the app's values as defaults.
            """,
        ["app set"] = """
            Writes each setting where it belongs. --name sets AppName in Program.cs (and the .Client project's),
            each layout's AppBrand that said the old name, the manifest's name and og:site_name; page titles
            follow through AppTitle. --name-in-title false keeps the name out of titles. --description writes
            <meta name="description">, the manifest's and og:description; --language <html lang>. --icon takes
            an SVG, PNG or ICO you have, once per file: izzy copies each into wwwroot (icon.svg, favicon.ico,
            apple-touch-icon.png for a 180px PNG, icon-192.png), links it in App.razor's head in place of the
            old ones and lists the 192 and 512px PNGs and the SVG in manifest.webmanifest; a file there under
            that name is replaced, and a warning says so. It doesn't make or resize images.
            --brand-icon Lucide.Handshake is the icon on each AppBrand, and "" none. --brand-image puts your own logo
            there instead, an SVG or PNG copied into wwwroot as logo.svg or logo.png; --brand-image-dark is the one
            for the dark scheme, and --brand-hide-name true hides the name beside a logo that spells it. A <Logo>
            you wrote yourself is left as it is, with a warning. --social-image and
            --social-title write og:image (a path from the site's root), og:title and twitter:card. --author,
            --company, --copyright, --license (an SPDX id), --repository and --version set the server
            project's Authors, Company, Copyright, PackageLicenseExpression, RepositoryUrl and Version. --short-name
            or --icon makes the manifest when there's none. An empty value takes a tag or property out.
            --titles app turns every page's <PageTitle> into <AppTitle>, the title inside kept, so each ends
            with the app's name.
            """,
        ["database"] = """
            Shows the app's database: the provider (SQLite, SQL Server or PostgreSQL) and its package, the DbContext
            Program.cs registers, the connection string as the app reads it here (appsettings.json, the
            environment's file, user secrets, environment variables) with its password masked, and the migrations.
            Warnings name a password in appsettings.json, no UserSecretsId, LocalDB on a machine that isn't Windows,
            a trusted certificate, and migrations made for another provider. izzy database check opens the connection, runs
            SELECT 1 and says which migrations the database hasn't applied, and, in an app that's restored, whether the
            models have changes no migration has (it builds the app to ask EF Core); a failure says whether it's the
            login, the network, TLS or a missing database; izzy database update applies the migrations, making the
            database when it isn't there. --json gives all of it, and database add's and set's settings as JSON Schema (settings).
            It lists the app's other connections too, each a database to pull from; --connection <Name> shows one.
            """,
        ["database update"] = """
            Applies the migrations the database hasn't applied, as dotnet ef database update does, without the
            dotnet-ef tool: izzy builds the app, then runs EF Core's own runner with the app's EF Core, provider and
            DbContext. A database that isn't there yet (a new app's SQLite file, a database the server hasn't got)
            is made first. It uses the app's DbContext and connection as the app reads them here; --connection
            <Name> applies another context's migrations. --dry-run says which migrations it would apply, without
            building. A connection that fails (the login, the network, TLS) stops it before the build, with
            database check's reason. When your models have changes no migration has, it says so and exits 1, with
            the dotnet ef command that adds one.
            """,
        ["database copy"] = """
            Copies the rows of the database the app used before into the one it uses now, after database set changed
            the provider and database update made the tables. --from is a SQLite file (from the app's folder, as in
            the app's connection string) or a connection string, --from-provider which database that is, and
            --password-stdin reads its password from standard input. It copies between SQLite, SQL Server and
            PostgreSQL in every direction, each value as the new column's type, and keeps the rows' own ids. The old
            database is only read. Copy before the app runs on the new database: it refuses tables that already have
            rows, and a database that lacks the app's migrations. Everything is copied or nothing, and each table's
            rows are counted in both before it's saved. Dates with no time zone are taken as UTC where the new
            column keeps one, and it says which. --dry-run reads every value, lists the tables with their rows, and
            says what doesn't fit, such as a text longer than its column.
            """,
        ["database tables"] = """
            Lists the database's tables and views as EF Core reads them, which is what database pull makes models
            from: each one's columns, key and foreign keys (with what a delete does). It says which can't be
            pulled and why: the tables the app's migrations make (Identity's, __EFMigrationsHistory), views, and
            tables with no primary key. Notes name a column type EF Core can't map, an …Id column with no
            foreign key, and a join table, which becomes a many-to-many. --schema reads one schema (once per
            schema); --json gives every column, its type in the database and in C#, and how it's generated.
            --connection <Name> reads another connection's database (izzy database add --connection adds one).
            """,
        ["database pull"] = """
            Writes models of the tables you choose, and a context for them, with EF Core's own reverse engineering
            (what dotnet ef dbcontext scaffold --data-annotations writes) into Data/Generated, and registers the
            context in Program.cs on the app's connection. Run again, it brings them up to date with the database:
            the tables pulled before, plus --table, less --remove. A new table is listed, never pulled unasked.
            The generated files are izzy's: put your code in partial classes beside them. A file changed by hand
            is a conflict (exit 2) unless --overwrite. It ends with what crud's pages are behind: a new column
            they don't show, and a column gone that they use. Tables the app's migrations make, views and tables
            with no primary key aren't pulled. --connection <Name> pulls from another database of the app's
            (izzy database add --connection Legacy adds it), into a context of its own on that connection; a pull
            again reads the connection it was made from. --store dapper writes the models with no context, for
            crud's Dapper store: each with [Table] and without EF Core's own attributes, and registers the
            connection's data source (AddSqlDataSource) with the Dapper packages. izzy add crud reads and writes a
            model pulled for Dapper with Dapper, on that connection. In an app whose pages run in the browser, the
            models for Dapper go in the .Client project, and crud's --store http puts Dapper behind its API; --client
            puts them there in any app with a .Client project. A pull again keeps the store and the place. Every
            pull writes to Data/Generated, so two pulls can't both have a model of one name. A computed column and
            a whole-number key the database doesn't make get [DatabaseGenerated], which crud reads.
            """,
        ["auth"] = """
            Shows how the app logs people in: Individual accounts (and whether people register, confirm their
            email, use two-factor and passkeys), Google, Microsoft and GitHub logins, Microsoft Entra ID or OpenID
            Connect, each with its IDs as the app reads them, whether its client secret is in user secrets, and the
            redirect URI to register at the app's development address, then the app's policies and what each
            asks for. Warnings name a secret in appsettings.json, an ID not set, a missing UseForwardedHeaders and
            policies Program.cs doesn't register. --json gives auth add's settings as JSON Schema.
            """,
        ["auth set"] = """
            --forwarded-headers makes Program.cs read a proxy's X-Forwarded-For and X-Forwarded-Proto (Fly,
            Cloudflare, a load balancer), with authentication after them in an app with a login (UseForwardedHeaders
            moved first when it ran after UseAuthentication), so login sees the browser's https and
            the redirect URIs match. With no --proxy it trusts the headers from any address, since a hosted
            proxy has none fixed: keep the app reachable through the proxy alone. --proxy 10.0.0.5 or
            10.0.0.0/8, once per address or network, trusts only those, as Microsoft's proxy guidance recommends.
            """,
        ["preview"] = """
            Shows whether the app has Preview as a role, and who it can run as: Me, Signed out, each role, each
            policy's holder and your own personas from .izzy/preview.json. A role's persona names the account the
            app uses for it when izzy can open the accounts' database. The VS Code preview and izzy audit --as send
            X-Izzy-Preview-As with the run's token, and the app's middleware makes that user, in Development only.
            With Individual accounts, user:<email> runs it as any account (izzy user lists them).
            Warnings name a half-done setup, and izzy preview add fixes each.
            """,
        ["preview add"] = """
            Writes builder.Services.AddIzzyPreview() (AddIzzyPreview<ApplicationUser>() with Identity's accounts)
            before var app = builder.Build(), and app.UseIzzyPreview() right after app.UseAuthentication(), so the
            persona replaces the login's user. With Individual accounts it keeps a persona past the revalidating
            provider's check. It does nothing outside Development, and needs the app's login: izzy auth add first.
            """,
        ["preview persona add"] = """
            Adds a persona of your own to .izzy/preview.json: --role once per role, --claim Region=West once per
            claim, and --user <email> for the account it stands for, so pages that load the current user work.
            The app reads the file on each request, so a new persona needs no restart.
            """,
        ["routes"] = """
            Lists the app's pages: each one's routes, its file and line, and who may open it: everyone, anyone
            logged in, a policy or roles, from the page's own [Authorize] or [AllowAnonymous], else the nearest
            _Imports.razor's, else Program.cs's fallback policy. izzy set <file> --access changes it.
            With an address (izzy routes deals), that page and every place that links to it. One izzy isn't sure
            of, such as an address put together in code, says why.
            """,
        ["policy add"] = """
            Adds a named policy: a constant in the app's policies file (Security/Policies.cs, in the .Client
            project when the app has one) and its rule. --role takes a role, once per role (any of them will do);
            --authenticated lets in anyone logged in; --claim department=Sales asks for a claim, with or without
            a value. The first one writes the file, registers it in Program.cs (and the .Client project's, so
            pages and links in the browser check the same rules) and adds its namespace to _Imports.razor. With
            Individual accounts a role adds Identity's roles (AddRoles). It needs login: izzy auth add first.
            """,
        ["add page list|add page details|add page form"] = """
            Makes one of crud's Pages-mode pages for a model, on crud's options: the list (with its search, filters,
            export and nav link), a record's page, or the form for new and edit. Each does only what it's for unless
            --actions says more: the list is a list to read (view links each record to its page; add and edit link to
            the form), a record's page is read-only (edit links to the form, delete deletes there), and the form adds
            and edits. The pages share the model's store, made by the first one. A page links to the model's other
            pages at their usual addresses; one that isn't made yet gets a TODO comment in the page, and izzy says
            which command makes it. Pro.
            """,
        ["add page users"] = """
            Adds Users pages at /admin/users, for apps with Individual accounts: everyone who can log in, with
            search and filters, invites by email, each person's name and roles, and account actions (send a
            password reset, unlock, reset two-factor, deactivate, delete). --mode grid (the default) is one page
            whose dialogs invite and edit people; --mode pages is a list, a page for each person and an invite
            page. Choose up front: a run again keeps the mode, and to change it you delete the Users pages first.
            Add the audit log and email before it: the pages log their actions and email invites only if the
            app has those when they're made. The roles are the app's own, in Security/Roles.cs: Admin, and every
            role a policy asks for (izzy policy add --role adds one there). The pages ask for the ManageUsers
            policy, which the Admin role has. --admin names the first Admin in appsettings.json (Users:Admins;
            Users__Admins in production): they get the role when they log in, once their email is confirmed,
            and outside Development only in an app that sends email. A run again keeps the pages' files as
            you've changed them. izzy new starter blazor --auth individual --users makes an app with them (grid
            mode). Pro; without it, izzy user set --role gives an account a role.
            """,
        ["add page roles"] = """
            Adds a Roles page at /admin/roles, for apps with Individual accounts: the app's roles, what each is for
            and who has it, and a page for each where an Admin ticks what it lets people do. The app's policies
            become permissions: who had each is given it once, at the next start, and after that it's changed on
            the page, counting from each person's next request. Admin has every permission. izzy policy add adds a
            permission, which Admin has until you tick it for other roles. After it, izzy add crud gives a model's
            pages their own permissions (Customers.View, .Add, .Edit, .Delete), a row of the page's Records table;
            for pages made before, izzy prints the izzy set --access lines that use them. Pro.
            """,
        ["add page audit-log"] = """
            Adds an audit log at /admin/audit: every change to a logged record, with each field's value before and
            after, and every login, newest first, filtered by person, action, type and date. Each event has a page,
            and RecordHistory shows a record's history on its own page. A model is logged when it has [Audited]:
            izzy puts it on the models izzy add crud made pages for. The log is a table in the accounts' context
            (else the app's first), whatever database a record is in: make it with dotnet ef migrations add. The
            pages ask for the ViewAudit policy, which the Admin role has. Pro.
            """,
        ["add page notifications"] = """
            Adds notifications, for apps with Individual accounts and email: a page at /notifications with each
            person's, newest first, All and Unread, marking them read; a page for one with no page of its own;
            preferences at /notifications/preferences, Email and In app for each kind and a daily or weekly
            summary; and a bell in the header with the unread count. Your code sends them with
            INotificationService.NotifyAsync, naming a kind from Notifications/NotificationTypes.cs. Emails go at
            once through the app's sender, or in the person's summary. The notifications are tables in the
            accounts' context: make them with dotnet ef migrations add. Pro.
            """,
        ["add page notes"] = """
            Adds notes on records, for apps with Individual accounts: RecordNotes, a section for a record's details
            page with a box to add a note and the notes, newest first. A note is plain text; @ada mentions a person
            by their email's name and, with notifications, tells them. Authors edit and delete their own; the
            Admin role deletes anyone's (ManageNotes). izzy add crud puts it on the record pages it makes after
            this. The notes are a table in the accounts' context: make it with dotnet ef migrations add. Pro.
            """,
        ["add page reports"] = """
            Adds a page at /reports/orders that sums up a model's records: this month, this quarter or this year,
            each compared with the same days of the one before. It has the total, the count and the average, a chart
            over time, a chart by status or another field, and the period's records in a grid. A click on a bar in
            the second chart filters the grid. The database does the math. izzy reads the model and picks the date,
            the amount and the field to break it down by: --date Placed, --amount Total and --by Customer choose
            others, and --amount none counts records. --access says who may open it; left out, whoever may open the
            model's own pages, else everyone who logs in. --sample makes the page with its own orders, with no model
            or database. The page is yours to change. Run again for the same model, it keeps your settings, and
            --overwrite replaces files you changed. Pro.
            """,
        ["add page contact-form"] = """
            Adds a contact form at /contact, open to everyone. It emails people a link, and their message is sent
            when they confirm on the page it opens, so nobody can write from an address that isn't theirs. Someone
            logged in with a confirmed email skips the link. Each message is saved in the accounts' context (else the app's first):
            make the tables with dotnet ef migrations add. --to emails each one to your team too, and a reply goes
            to its sender. --topics "Sales,Billing,Support" asks what it's about, and --confirm false sends
            messages at once. --route gives the form another address, which an app with a page at /contact needs.
            --to, --confirm and --topics are the ContactForm section of appsettings.json: change them there, or run
            this again. It needs izzy email add smtp; --sample tries it with no email or database, and --sample
            false moves it to yours. Pro.
            """,
        ["add page help-center"] = """
            Adds a help center at /help, open to everyone: a front page with a search and topics, a page for each
            topic and each article. Your team writes the articles at /admin/articles, with drafts, a preview and
            the topics' order, for the ManageArticles policy, which the Admin role has. --route gives it another
            address. --contact shows a Contact support card that goes to a page, a URL or an email address, and
            --votes false leaves out "Was this helpful?". The articles are tables in the accounts' context (else
            the app's first): make them with dotnet ef migrations add. With no database yet, --sample starts it
            with 12 sample articles in memory; with no login either, it makes the public pages alone. Run it again
            with --sample false to move to the database: your changed files stay as they are. Pro.
            """,
        ["user set"] = """
            Changes an account in the app's database, for Individual accounts: --confirm-email confirms its email,
            --role gives it a role (once per role; Security/Roles.cs's roles when the app has the Users page,
            else the roles its policies ask for), and --remove-role takes one away. izzy won't take the Admin role
            from the only account that has it.
            It's how the first Admin gets the role when the app sends no email, and it works on any database izzy
            can open: the connection as the app reads it here (izzy database check tests it). The
            account must exist: register it in the app, or make it with izzy user add.
            """,
        ["user add"] = """
            Makes an account in the app's database, for Individual accounts, as the app's Register page would: the
            email is its user name, it's confirmed, and the app's own columns (such as Created) get the values the
            user class starts with. --role gives it a role, as user set does. It's how an app
            without Register (--registration false) gets its first account. It has no password: in Development
            izzy prints the app's own link to choose one, which works once, for a day. An app without passwords
            logs it in by email. izzy never takes a password.
            """,
        ["set --route"] = """
            Changes a page's address: its @page line, its nav link, and every link to it written as text in the
            app's .razor and .cs files, with the values and query each has. The file and class keep their names.
            Places that may lead to the page, such as an address put together in code, are listed and left alone.
            --from says which address changes when the page has several. Pages whose addresses start with this
            one's stay where they are; --with-pages-under moves them and their links too. A parameter in the
            address ({Id:int}) stays as the page reads it. --dry-run shows what would change. The old address
            stops working: links to it from outside the app need a redirect of your own.
            """,
        ["set --access"] = """
            Changes who may open a page: its @attribute [Authorize] (with the policy, or none for Everyone) and
            the Policy of its nav link, so the menu hides the link from people without the policy. Everyone on a
            page whose folder's _Imports.razor asks for login writes [AllowAnonymous] on the page.
            """,
        ["auth add"] = """
            Adds a way to log in, as izzy new --auth makes it. individual adds ASP.NET Core Identity's pages
            (Components/Account, drawn with IzzyBlazor), passkeys, the account menu, and the accounts' database:
            the app's own (izzy's empty AppDbContext becomes an IdentityDbContext), or SQLite (--database sqlserver
            or postgres for a server). --registration, --confirm-email and --two-factor take true or false.
            google, microsoft and github add a login on top of Individual accounts: --client-id goes to
            appsettings.json and --client-secret-stdin reads the secret into the project's user secrets. entra
            (--tenant-id, --client-id) adds Microsoft Entra ID through Microsoft.Identity.Web, app roles as the
            roles claim; oidc (--authority, --client-id, --scope) any OpenID Connect provider by the code flow
            with PKCE, refreshing its tokens. Either replaces Individual accounts, so it refuses an app with them.
            Every one keeps tokens on the server and gives the browser a cookie, passes the login to components
            in the browser, and trusts a proxy's X-Forwarded-Proto so redirect URIs stay https. It prints where
            to register the app and the redirect URI; run again, it changes the settings. In production, set the
            secret as an environment variable (Authentication__Google__ClientSecret) or in Key Vault.
            """,
        ["database add"] = """
            Gives an app without a database one: an empty AppDbContext in Data/ (or the app's own DbContext, when
            it has one unregistered), registered in Program.cs with UseSqlite, UseSqlServer or UseNpgsql, the
            provider's package and EF Core's design package, and ConnectionStrings:DefaultConnection. With nothing
            but --provider it's the starter's: Data/app.db, or a server on localhost. It takes database set's
            settings. --connection <Name> adds another connection beside the app's database instead, a database
            to pull models from (ConnectionStrings:<Name>, its password in user secrets the same way): give its
            --provider and its server and database (or --file). It writes no context; database pull makes one.
            """,
        ["database set"] = """
            Changes the database's provider or connection, each where it belongs. Give the fields (--host, --port,
            --name, --user, --password, --auth sql|windows|entra-default|entra-managed-identity|entra-service-principal
            and --encrypt for SQL Server, --ssl-mode for PostgreSQL, --file for SQLite) or a whole
            --connection-string, which izzy reads into the same fields with the provider's own client. A
            password never goes into appsettings.json: the whole string goes to the project's user secrets (a
            UserSecretsId is added when there's none) and appsettings.json keeps it without the password.
            --password-stdin reads the password from standard input, so it isn't on the command line.
            --trust-server-certificate is for development only. In production, set the
            ConnectionStrings__DefaultConnection environment variable or use Key Vault; on Azure a managed
            identity needs no password. --provider changes Program.cs's Use… call and the package, and puts the
            starter's Identity migration for the new provider in place of the old one's; the data isn't moved
            (izzy database copy does that).
            Migrations of the app's own are the old provider's, so it refuses them without --new-migrations, which
            replaces them with one for the new provider, InitialCreate, made from the app's models. izzy builds a copy
            of the app to make it, so --dry-run shows the real one, and an app that doesn't build is left as it was. It
            lists each step the models can't make again, such as SQL of your own. --force leaves the old migrations
            for you to replace; --new-migrations alone replaces them later. --dry-run writes no secrets either.
            --connection <Name> changes another connection the same way; its pulled context's Use… call follows
            a new provider, and a pull again reads the models from the new database.
            """,
        ["add layout"] = """
            Makes a page as izzy add page does, already arranged for every screen size. Give each part its title,
            and put your content where its Skeleton is. izzy list layout lists them.
            """,
        ["add block"] = "Its settings are the block's, as izzy show block <id> lists them, such as --layout Split.",
        ["add component"] = """
            Puts a component's tag on a page, with its required options empty: at a column it goes into the line,
            at a line it takes a line of its own. --type TItem=Deal writes a type argument on it. A line inside
            the page's @code or @functions block, or inside a tag's attributes, is refused: markup can't go there.
            """,
        ["inspect"] = "Answers with the component at a place on a page and what each of its attributes says, for an editor's side panel (a free account).",
        ["set"] = "Changes or removes the options of the component at a place (a free account).",
        ["wrap"] = """
            Puts a component or an HTML element around the element at a place, or around the elements from it to a
            second place in the same parent (a free account).
            """,
        ["unwrap"] = "Takes an element away and keeps what it holds (a free account).",
        ["extract"] = "Moves markup to a component of its own and passes it what it read from the page's @code as parameters (a free account).",
        ["add crud"] = """
            Makes a page whose grid adds, edits and deletes a model's records (list, detail and form pages are
            --mode pages, Pro), for a model class in your app read from its source: no build needed. --sample
            needs no model and no database: it writes a Customer class and 25 sample customers, kept in memory,
            for you to replace with your own data. --actions
            says what people can do besides list them (view, add, edit, delete; --actions view is a list to read).
            With Pro, name several models to make pages for each in one run, with the shared options applying to
            all; --fields Order=OrderDate,Customer,Total chooses a model's columns (once a model), and --display
            Customer=CompanyName the column a linked model is shown by. --route, --name, --singular and --plural
            name their model too (--route Order=sales/orders). An address another page has is refused. The list searches the record's name and
            its text by default; the grid's toolbar filters its status, its links and its main date, and the headers every
            column that isn't text: --search Name,Email (Pro)
            chooses the searched columns and --search none removes the search (free); --filters
            Order=Status,Customer,OrderDate (Pro) chooses the filters, or none. --filter-style puts them in the grid's
            toolbar (Pages' default), in the columns' headers (Grid's) or both. With --mode pages, --views
            "Yours=Assignee:me,Unassigned=Assignee:none,Open=Status:New+Open,All" puts the list in tabs, each a named
            view with its count (--views Status: All and a tab for each status), and --bulk Status,Assignee,Delete
            lets people change or delete the rows they select. --board Status adds a board with a column
            for each status, beside the list (--board Status:New+Open for some); --board-ask OnHold:HoldReason asks
            for a reason, saved in that field, and --board-card Total,Due is what a card shows.
            --import Email (Pro, either mode) imports a CSV file: the field finds the record a row is, Warehouse+Sku
            finds it by both, and new adds every row. --icon Users
            (Customer=Users with several) is the nav link's icon, Lucide.Rows3 by default. --store dapper (Pro)
            reads and writes the table in SQL with Dapper on --connection's database, and is the default for a
            model izzy database pull --store dapper wrote. A run again for a set of pages keeps what it was made
            with unless given: its mode, route, folder, layout, render mode, words, nav, access, columns, display
            columns, search, filters, filter style, views, bulk actions, board, import, actions and icon.
            """,
        ["init"] = """
            Sets up IzzyBlazor in the app you have: a Blazor Web App, or an MVC or Razor Pages app, which gets a
            Blazor root beside its pages. It builds the app afterwards and says how to fix a name clash.
            In an app with login it sets up Preview as a role too, as izzy preview add does; --preview false leaves it out.
            """,
        ["upgrade"] = """
            Moves the app in this folder to the newest IzzyBlazor, or --to a version. Without --apply it is the
            plan and writes nothing: the package versions and the izzy in the app's tool manifest it would move,
            and every use in the app's .razor, .cs and .css files of what the releases in between renamed or
            removed, by file, line and column. --apply moves the versions and builds the app (--no-build
            doesn't), and with IzzyBlazor Pro renames what has a new name; the rest is left to change by hand.
            An app with a login gets Preview as a role with the move when it lacks it, as izzy preview add writes
            it; --no-preview leaves it out.
            An izzy older than the release moves the app's izzy too: run dotnet izzy upgrade --apply again, and
            the new one finishes. --from names the release for an app moved by hand. To update the izzy on this
            machine: dotnet tool update -g IzzyBlazor.Cli --prerelease.
            """,
        ["doctor"] = """
            Checks what izzy needs on this machine and in this app: the .NET SDK, the app's IzzyBlazor package and
            its own izzy against this izzy, your account and its templates, and the browser for the audit. --build builds the app
            too. It changes nothing.
            """,
        ["theme vars"] = """
            Prints the tags IzzyTheme writes into <head> for these settings, which take IzzyTheme's values (a hex
            brand or gray, or a built-in name): meta tags for what the theme CSS chooses by name, and a style block
            for a hex color's palette, the charts' brand colors and the fonts. A preview with izzyblazor.css puts
            them in its <head> to show a theme with no app running. It renders the IzzyTheme of the app's own
            IzzyBlazor package once restored, so its options are that version's; else this izzy's.
            """,
        ["theme sample"] = """
            Takes theme vars' settings and prints a page that shows the theme on the library's own components (a
            project tracker's shell, type, colors, buttons, a form, data, navigation and overlays), drawn with no
            script. Its stylesheets and fonts are linked from the library's folder (--base sets the address
            they're served from), and its links stay on the page. Each section has an id and data-izzy-section,
            to scroll to.
            """,
        ["audit"] = """
            Checks a page's accessibility with axe-core and izzy's own checks (target size, focus hidden under a
            header that stays in place, and focus and indicators in forced colors), in the Chrome or Edge on this
            machine, at two widths, in light and dark and once more in forced colors. It writes a report to read
            (report.md) and the same as data (results.json) in .izzy/audit/, and changes no code. --fail-on any
            ends with exit code 5 when there are findings, for CI.
            With a free account each finding has a verdict (real, needs a person, accepted, demo page, false
            positive), your own decisions are read from .izzy/audit.json, --format tasks writes tasks.md, and
            --baseline <results.json> with --fail-on new fails on real findings the past run lacks. Each finding
            names the IzzyBlazor component that drew the element and the fix; with --run or --project it has the
            file and line in your source, and --format sarif writes results.sarif for code scanning. --format
            html writes report.html, one file with a picture of each element, to hand to a client.
            A page behind a login is reported as needing it, not checked: --login opens a browser window for
            you to log in, however the app has you do it, and the audits after use that login (kept in
            .izzy/login.json, never committed) until --logout; --login sample logs in as the sample user
            of an izzy kit's sample data (the CRM kit's Jamie Davis). --cookie sends a cookie with every request.
            --as audits the page as a persona instead, with no login: Signed out, a role (--as Sales or
            role:Sales), a policy's holder or one of your own, as izzy preview lists them. It needs Preview as a
            role in the app (izzy preview add) and the running app's token, which izzy reads from the project's
            obj/izzy/preview-token; with --run izzy gives the app its own.
            Closed dialogs, keyboard order and screen reader output are not checked: a report with no findings is
            not a statement of conformance. One page a run is free; the verdicts and the reports beyond the
            first two need the account.
            """,
        ["audit --site"] = """
            Audits every page of a site: those its sitemap.xml lists, else those its links lead to; izzy audit
            --run --site is the whole app. --urls <file> audits a list, one address a line, and several addresses
            can be given at once (IzzyBlazor Pro).
            """,
        ["audit --recheck"] = """
            Audits again the page a finding of a past run in .izzy/audit/ is on, by the finding's id from
            report.md, and says whether it is fixed (exit code 5 when it is still there and open).
            """,
        ["agent"] = """
            Writes what a coding agent reads in your project: the IzzyBlazor skill, and the docs server and izzy
            mcp in the MCP settings of Claude Code, Copilot, Cursor and Visual Studio. It replaces the skill with
            this izzy's, and keeps the other servers a settings file has.
            """,
        ["mcp"] = """
            The server izzy agent's settings start: izzy's commands as tools for an agent, with a free account.
            list_items, show_item, add_item, add_crud, add_page, new_app and init_app make things;
            inspect_component, set_options, wrap_element, unwrap_element and extract_component change markup on a
            page; show_app and set_app read and change the app's name, icons and description;
            show_database, check_database, update_database, copy_database, add_database and set_database the database (never its password),
            list_tables and pull_models models of a database the app has already; show_auth
            and add_auth the login (never a client secret), add_policy and set_page_access who may open a
            page; find_icons
            gives the icons a word finds; audit_page and recheck_finding check one page's
            accessibility.
            """,
        ["login"] = """
            Logs this machine in to your free IzzyBlazor account, which comes with app starters, blocks, pages
            and the CRM kit. After that they are created on this machine, online or not. In CI, set IZZY_KEY to a key
            from your account page instead.
            """,
        ["feedback"] = """
            Asks what happened, shows the post and asks before sending it to IzzyBlazor's public discussions on
            GitHub, without your name or email (IzzyBlazor Pro and its preview). For anything private, write to
            support@izzyblazor.com.
            """,
    };

    /// <summary>izzy capabilities --json.</summary>
    public static JsonObject Capabilities(string version) => new()
    {
        ["version"] = version,
        ["contract"] = Contract,
        ["plans"] = new JsonArray("free", "account", "pro", "item"),
        ["changesetOptions"] = new JsonArray(ChangesetOptions.Select(o => (JsonNode)o).ToArray()),
        ["commands"] = new JsonArray(All.Select(c => (JsonNode)new JsonObject
        {
            ["name"] = c.Name, ["usage"] = c.Usage, ["plan"] = c.Plan,
            ["options"] = new JsonArray(c.Options.Select(o => (JsonNode)o).ToArray()),
            ["settings"] = c.Settings,
            ["proChoices"] = c.ProChoices is null ? new JsonObject() : new JsonObject(c.ProChoices.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)new JsonArray(kv.Value.Select(v => (JsonNode)v).ToArray())))),
            ["note"] = c.Note,
        }).ToArray()),
        ["features"] = new JsonArray(Features.Select(f => (JsonNode)new JsonObject { ["id"] = f.Id, ["contract"] = f.Contract, ["summary"] = f.Summary }).ToArray()),
    };
}
