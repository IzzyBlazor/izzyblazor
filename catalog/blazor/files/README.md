# {{ProjectName}}

<!--#if (ShellStarter) -->
A Blazor Web App made with IzzyBlazor's {{Starter}} starter.
<!--#else -->
A Blazor Web App made with the IzzyBlazor App starter.
<!--#endif -->

## Run it

<!--#if (UseWebAssembly) -->
```
dotnet run --project {{ProjectName}}
```

<!--#if (InteractiveAtRoot) -->
The solution has two projects: `{{ProjectName}}` is the server, and `{{ProjectName}}.Client` holds what runs in the browser. Every page is interactive, so the layout and the pages are in `{{ProjectName}}.Client`; the other paths below are in `{{ProjectName}}`.
<!--#else -->
The solution has two projects: `{{ProjectName}}` is the server, and `{{ProjectName}}.Client` holds the components that run in the browser. The paths below are in `{{ProjectName}}`.
<!--#endif -->
<!--#else -->
```
dotnet run
```
<!--#endif -->

Open the URL it prints. The home page shows how the app was set up and your theme in a few components.
<!--#if (!NoEditorFiles) -->

In VS Code, F5 runs it in the debugger with the `https` profile from `launchSettings.json` (`.vscode/launch.json`, with the C# extension).
<!--#endif -->

## How pages render

<!--#if (Interactivity == "None") -->
Every page is static: the server renders it, and the browser needs no circuit and no WebAssembly download. IzzyBlazor's components still work on static pages. Forms post, and IzzyBlazor's script runs the menus, dialogs and other moving parts.
<!--#elif (InteractiveAtRoot) -->
Every page is interactive ({{Interactivity}}), set once on `Routes` in `Components/App.razor`.
<!--#else -->
Pages are static unless they ask to be interactive with `@rendermode` ({{Interactivity}}). IzzyBlazor's components work either way, so add a render mode only where a page needs C# to run on each click.
<!--#endif -->

[Render modes](https://izzyblazor.com/docs/common/render-modes) explains the choice.

## Where things are

| What | File |
| --- | --- |
| The shell: header, navigation and where pages go | `Components/Layout/MainLayout.razor` |
| Pages | `Components/Pages/` |
| The theme (preset and brand color) | `IzzyTheme` in `Components/App.razor` |
| Your own styles | `wwwroot/app.css` |
| Services and settings | `Program.cs`, `appsettings.json` |
<!--#if (EntraAuth) -->
| Login | `Program.cs`, and `AzureAd` in `appsettings.json` |
<!--#elif (OidcAuth) -->
| Login and logout | `Authentication/`, `Program.cs`, and `Authentication:Oidc` in `appsettings.json` |
<!--#endif -->
<!--#if (IndividualLocalAuth) -->
| Login pages | `Components/Account/` |
| Accounts and the database | `Data/` |
<!--#elif (AppDb) -->
| The database | `Data/AppDbContext.cs` |
<!--#endif -->

To add a page, add a `.razor` file with an `@page` line to `Components/Pages/`, then a `NavItem` for it in `MainLayout.razor`.

<!--#if (IndividualLocalAuth) -->
## Login

The app has its own accounts, kept by ASP.NET Core Identity.

<!--#if (EmailLogin) -->
- **No passwords:** people log in with a link or a six-digit code emailed to them, a passkey, or a login such as Google (`izzy auth add google`). The link works once, for 15 minutes (`Components/Account/SignInLinks.cs`).
<!--#if (Registration) -->
- **Make an account:** run the app, choose Log in and enter any email address. The first link or code it opens makes the account.
<!--#else -->
- **Accounts:** an address with no account is sent nothing, so people can't make their own. Create accounts in your own code with `UserManager<ApplicationUser>`.
<!--#endif -->
- **Sending email:** the app can't send email yet, so in Development the Login page shows the link and code itself; anywhere else nobody can log in until it can. `izzy email add smtp` sends real email through your provider's SMTP server (`izzy email set --host … --password-stdin`).
<!--#elif (Registration) -->
- **Make an account:** run the app and choose Register. Nobody has an account until someone registers.
- **Confirming an email address:** the app can't send email yet, so the page after Register shows the confirmation link itself. `izzy email add smtp` sends real email through your provider's SMTP server (`izzy email set --host … --password-stdin`).
<!--#else -->
- **Accounts:** there is no Register page, so people can't make their own. Create accounts in your own code with `UserManager<ApplicationUser>`.
<!--#endif -->
<!--#if (UseLocalDB && UseWebAssembly) -->
- **The database:** SQL Server LocalDB, named in `appsettings.json`. Create it with `dotnet ef database update --project {{ProjectName}}` before the first login.
<!--#elif (UseLocalDB) -->
- **The database:** SQL Server LocalDB, named in `appsettings.json`. Create it with `dotnet ef database update` before the first login.
<!--#elif (DbSqlServer && UseWebAssembly) -->
- **The database:** SQL Server, on this machine to start with (`appsettings.json`), logged in as your Windows account. Point it at your server with `dotnet izzy database set`, then create the tables with `dotnet ef database update --project {{ProjectName}}` before the first login. For SQL Server in a container (on a Mac, on Linux): `dotnet izzy database set --auth sql --user sa --password-stdin --trust-server-certificate`.
<!--#elif (DbSqlServer) -->
- **The database:** SQL Server, on this machine to start with (`appsettings.json`), logged in as your Windows account. Point it at your server with `dotnet izzy database set`, then create the tables with `dotnet ef database update` before the first login. For SQL Server in a container (on a Mac, on Linux): `dotnet izzy database set --auth sql --user sa --password-stdin --trust-server-certificate`.
<!--#elif (DbPostgres && UseWebAssembly) -->
- **The database:** PostgreSQL, on this machine to start with (`appsettings.json`). Point it at your server with `dotnet izzy database set`, then create the tables with `dotnet ef database update --project {{ProjectName}}` before the first login.
<!--#elif (DbPostgres) -->
- **The database:** PostgreSQL, on this machine to start with (`appsettings.json`). Point it at your server with `dotnet izzy database set`, then create the tables with `dotnet ef database update` before the first login.
<!--#else -->
- **The database:** SQLite, in the file `Data/app.db`. It starts with no accounts.
<!--#endif -->
- **Pages only for logged-in people:** add `@attribute [Authorize]` to the page.

<!--#endif -->
<!--#if (ExternalAuth) -->
## Login

<!--#if (EntraAuth) -->
People log in with their organization's Microsoft Entra ID account. The app keeps no passwords: it sends people to Microsoft, and keeps who they are in its own cookie.

- **Register the app:** in the Microsoft Entra admin center, add an app registration (Web) with the redirect URI `dotnet izzy auth` prints, then give its IDs with `dotnet izzy auth add entra --tenant-id <id> --client-id <id> --client-secret-stdin`. The IDs go to `appsettings.json` (`AzureAd`), the client secret to the project's user secrets.
- **Roles:** app roles you define in the registration arrive in the `roles` claim, so `[Authorize(Roles = "Admin")]` works.
<!--#else -->
People log in with an OpenID Connect provider, such as Auth0, Okta or Keycloak. The app keeps no passwords: it sends people to the provider, and keeps who they are in its own cookie.

- **Register the app:** at your provider, add a web app (a confidential client using the authorization code flow) with the redirect URI `dotnet izzy auth` prints, then give its details with `dotnet izzy auth add oidc --authority <url> --client-id <id> --client-secret-stdin`. They go to `appsettings.json` (`Authentication:Oidc`), the client secret to the project's user secrets.
- **Roles:** roles come from the provider's `roles` claim, so `[Authorize(Roles = "Admin")]` works when it sends one.
<!--#endif -->
- **Pages only for logged-in people:** add `@attribute [Authorize]` to the page.
- **In production:** set the client secret as an environment variable or in Azure Key Vault; user secrets are only on this machine.

<!--#endif -->
<!--#if (AppDb) -->
## Database

<!--#if (DbSqlServer) -->
The app keeps its data in SQL Server through Entity Framework Core: `AppDbContext` in `Data/`, registered in `Program.cs`.
<!--#if (!UseLocalDB) -->
The connection logs in as your Windows account; for SQL Server in a container (on a Mac, on Linux), run `dotnet izzy database set --auth sql --user sa --password-stdin --trust-server-certificate`.
<!--#endif -->
<!--#elif (DbPostgres) -->
The app keeps its data in PostgreSQL through Entity Framework Core: `AppDbContext` in `Data/`, registered in `Program.cs`.
<!--#else -->
The app keeps its data in SQLite through Entity Framework Core: `AppDbContext` in `Data/`, registered in `Program.cs`. The database is the file `Data/app.db`.
<!--#endif -->

<!--#if (UseWebAssembly) -->
- **Your models:** give `AppDbContext` a `DbSet` for each, then make the tables with `dotnet ef migrations add <Name> --project {{ProjectName}}` and `dotnet ef database update --project {{ProjectName}}`.
<!--#else -->
- **Your models:** give `AppDbContext` a `DbSet` for each, then make the tables with `dotnet ef migrations add <Name>` and `dotnet ef database update`.
<!--#endif -->
- **The connection:** `dotnet izzy database check` tests it, and `dotnet izzy database set` changes it. A password goes to the project's user secrets, never into `appsettings.json`; in production, set the `ConnectionStrings__DefaultConnection` environment variable.

<!--#endif -->
## Add to it

The `izzy` command adds finished parts to this app. The app comes with its own copy, at the version of its IzzyBlazor package (`.config/dotnet-tools.json`), so nothing needs to be on your PATH. Run `dotnet tool restore` once after cloning the app, then:

```
dotnet izzy list                 # the blocks, starters and kits you can add
dotnet izzy add block hero       # a page section, placed on a page for you
dotnet izzy add crud Product     # a page that lists, adds, edits and deletes a model class
```

Add `--dry-run` to see what a command would change before it writes anything. Some items need a free account: `dotnet izzy login` logs this machine in once.

<!--#if (Mcp) -->
## Coding agents

`.mcp.json` connects your coding agent to IzzyBlazor's docs MCP server, so it can look up components and examples while it works. `dotnet izzy agent` also adds a skill that teaches it to build with IzzyBlazor.

<!--#endif -->
## Learn more

- [Components](https://izzyblazor.com/docs/components): every component, with examples in each render mode
- [Docs](https://izzyblazor.com/docs): theming, forms, data and layout
- [Templates](https://izzyblazor.com/templates) and [Blocks](https://izzyblazor.com/blocks)

The code in this folder is yours to change and ship. [License](https://izzyblazor.com/tools/license) has the details.
