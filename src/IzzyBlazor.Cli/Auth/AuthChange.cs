using System.Text.RegularExpressions;
using IzzyBlazor.Generation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IzzyBlazor.Cli;

static partial class Auth
{
    /// <summary>
    /// The starter the app was made from, to take the login's files from: its settings as recorded in
    /// .izzy/items.json (or as izzy reads them from the app), and a way to make its files with other settings, by
    /// the app's paths.
    /// </summary>
    public sealed record Starter(IReadOnlyDictionary<string, string> Settings, Func<IReadOnlyDictionary<string, string>, Dictionary<string, FileCreate>> Render);

    /// <summary>What auth add does: the changeset, the secret to write after it and what to tell the user.</summary>
    public sealed record Change
    {
        public required Changeset Changeset { get; init; }
        public required Provider Provider { get; init; }
        public string? SecretKey { get; init; }
        /// <summary>The client secret, for the user secrets. Never printed.</summary>
        public string? Secret { get; init; }
        public string? SecretsPath { get; init; }
        public string? SecretsId { get; init; }
        public required List<string> Notes { get; init; }
        public required List<string> RedirectUris { get; init; }
        /// <summary>The starter's settings to record in .izzy/items.json after the change (Auth and its switches).</summary>
        public required Dictionary<string, string> Recorded { get; init; }
    }

    /// <summary>
    /// The changes that add a way to log in, or change the one the app has: the starter's files for it (the
    /// account pages, the login endpoints), Program.cs, the project files, appsettings.json and the client
    /// secret for user secrets. <paramref name="created"/> is izzy new's: the starter has made its files already.
    /// With <paramref name="preview"/>, an app that gains its login gets Preview as a role too, as izzy preview add writes it.
    /// </summary>
    public static Change Add(State state, Provider p, IReadOnlyDictionary<string, string> given, string? secret, Starter? starter, Func<string, byte[]?> starterFile,
        Database.State? database, string? databaseProvider, bool created, bool preview = false)
    {
        var project = state.Project;
        var host = project.Host;
        var warnings = new List<string>();
        var notes = new List<string>();
        var creates = new List<FileCreate>();
        var conflicts = new List<string>();
        var texts = new Dictionary<string, (string Original, string Text)>(StringComparer.Ordinal);
        string? Text(string path)
        {
            if (texts.TryGetValue(path, out var t)) return t.Text;
            if (project.ReadFile(path) is not { } read) return null;
            texts[path] = (read, read);
            return read;
        }
        void Write(string path, string text) => texts[path] = (texts[path].Original, text);
        string? Given(string name) => given.TryGetValue(name, out var v) ? v : null;
        bool? Switch(string name) => Given(name) is { } v ? (v.Length == 0 || v.Equals("true", StringComparison.OrdinalIgnoreCase) ? true
            : v.Equals("false", StringComparison.OrdinalIgnoreCase) ? false
            : throw new UsageException($"--{Fields.First(f => f.Name == name).Option} is true or false, not \"{v}\".")) : null;
        foreach (var name in given.Keys)
            if (!Fields.Any(f => f.Provider == p.Id && f.Name == name && !f.Secret && !f.ReadOnly))
                throw new UsageException($"{p.Title} has no setting --{Fields.FirstOrDefault(f => f.Name == name)?.Option ?? name}. Its settings: {string.Join(", ", Fields.Where(f => f.Provider == p.Id && !f.ReadOnly).Select(f => "--" + (f.Secret ? "client-secret-stdin" : f.Option)))}.");
        if (secret is not null && !Fields.Any(f => f.Provider == p.Id && f.Secret))
            throw new UsageException($"{p.Title} takes no client secret.");

        // One way to log in at a time: Individual (with logins on top), Entra or OpenID Connect.
        var hasOther = state.Entra ? "Microsoft Entra ID" : state.Oidc ? "OpenID Connect" : null;
        switch (p.Kind)
        {
            case "individual" when hasOther is not null:
                throw new UsageException($"{project.Name} logs people in with {hasOther}, and Individual accounts would be a second login beside it. izzy sets up one: Individual accounts keep their own passwords, {hasOther} keeps them at the provider.");
            case "external" when !state.Individual:
                throw new UsageException(hasOther is not null
                    ? $"{p.Title} logins go on top of Individual accounts, and {project.Name} logs people in with {hasOther}: add {p.Title} to {hasOther}'s own login page at the provider instead."
                    : $"{p.Title} logins go on top of Individual accounts, which {project.Name} doesn't have. izzy auth add individual adds them, then izzy auth add {p.Id}.");
            case "entra" or "oidc" when state.Individual:
                throw new UsageException($"{p.Title} replaces Individual accounts, and {project.Name} has them: izzy doesn't take an app's accounts and pages out. Make the app with izzy new … --auth {p.Id}"
                    + (p.Kind == "entra" ? ", or keep Individual accounts and add work and school accounts with izzy auth add microsoft (a Microsoft account login takes both)." : "."));
            case "entra" when state.Oidc:
            case "oidc" when state.Entra:
                throw new UsageException($"{project.Name} logs people in with {hasOther}: izzy sets up one provider. Change {hasOther}'s settings with izzy auth add {(state.Entra ? "entra" : "oidc")}.");
        }

        var adding = p.Kind switch { "individual" => !state.Individual, "entra" => !state.Entra, "oidc" => !state.Oidc, _ => !state.External.Contains(p.Id) };
        var program = Text(state.ProgramCs)!;
        var csproj = Text(state.Csproj) ?? throw new UsageException($"{state.Csproj} isn't there, so izzy can't add the login's packages.");
        var version = AspNetVersion(csproj);
        var ns = project.RootNamespace;
        var recorded = new Dictionary<string, string>(StringComparer.Ordinal);

        var emailLogin = p.Kind == "individual" && (adding ? Switch("Passwords") is false : state.EmailLogin);
        // The starter's files for this login: what it makes beside the app's, and the shared files it changes.
        Dictionary<string, FileCreate>? goal = null;
        var context = "ApplicationDbContext";
        var databaseMode = "new";
        string? connectionName = null;
        var provider = "sqlite";
        if (p.Kind == "individual" && adding)
        {
            var registration = database?.Registration;
            if (registration is not null)
            {
                provider = database!.Provider ?? throw new UsageException($"{registration.Path}:{registration.Line} registers {registration.Context} without UseSqlite, UseSqlServer or UseNpgsql, so izzy can't tell which database the accounts go in.");
                if (databaseProvider is not null && !databaseProvider.Equals(provider, StringComparison.OrdinalIgnoreCase))
                    throw new UsageException($"{project.Name}'s database is {Database.Title(provider)}: the accounts go in it. izzy database set --provider {databaseProvider} moves it first.");
                connectionName = registration.ConnectionName ?? Database.DefaultName;
                var own = database.Own;
                var empty = registration.Context == "AppDbContext" && database.Contexts.FirstOrDefault(c => c.Name == "AppDbContext") is { } app
                    && project.ReadFile(app.Path) is { } appText && starterFile("{{ProjectName}}/Data/AppDbContext.cs") is { } template
                    && Same(appText, System.Text.Encoding.UTF8.GetString(template).Replace("{{RootNamespace}}", ns, StringComparison.Ordinal));
                if (empty && own.Count == 0)
                {
                    // The empty AppDbContext izzy wrote becomes the accounts' context.
                    databaseMode = "reuse";
                    context = "AppDbContext";
                    var path = database.Contexts.First(c => c.Name == "AppDbContext").Path;
                    Text(path);
                    Write(path, $"using Microsoft.AspNetCore.Identity.EntityFrameworkCore;\nusing Microsoft.EntityFrameworkCore;\n\nnamespace {ns}.Data;\n\n// The app's database: the accounts' tables (IdentityDbContext), and a DbSet for each of your models.\npublic class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityDbContext<ApplicationUser>(options)\n{{\n{(emailLogin ? "    /// <summary>The login links and codes sent and not used yet (Components/Account/SignInLinks.cs).</summary>\n    public DbSet<SignInLink> SignInLinks => Set<SignInLink>();\n" : "")}}}\n"
                        .ReplaceLineEndings(Newline(project.ReadFile(path)!)));
                    notes.Add($"{path} is the accounts' context now (IdentityDbContext<ApplicationUser>), with the Identity migration for {Database.Title(provider)}.");
                }
                else
                {
                    databaseMode = "beside";
                    notes.Add($"The accounts have a context of their own, ApplicationDbContext, in {Database.Title(provider)} beside {registration.Context}: dotnet ef takes --context ApplicationDbContext (or --context {registration.Context}) now, such as {Database.Update(project, "ApplicationDbContext", several: true)}.");
                }
            }
            else if (databaseProvider is not null)
            {
                provider = databaseProvider.ToLowerInvariant();
                if (!Database.Providers.Contains(provider)) throw new UsageException($"--database is sqlite, sqlserver or postgres, not \"{databaseProvider}\".");
            }
            recorded["Database"] = provider switch { "sqlserver" => "SqlServer", "postgres" => "Postgres", _ => "Sqlite" };
        }
        var auth = p.Kind switch { "individual" or "external" => "Individual", "entra" => "Entra", _ => "Oidc" };
        recorded["Auth"] = auth;
        // With no passwords, people log in by email: there's no email to confirm first and no two-factor.
        if (emailLogin)
            foreach (var name in new[] { "ConfirmEmail", "TwoFactor" })
                if (Given(name) is not null)
                    throw new UsageException($"--{Fields.First(f => f.Name == name).Option} is for accounts with passwords. With --passwords false, logging in by email confirms the address, and the email is the second step.");
        if (p.Kind == "individual")
        {
            if (adding)
            {
                foreach (var name in new[] { "Registration", "ConfirmEmail", "TwoFactor", "Passwords" })
                    recorded[name] = Switch(name) is false ? "false" : "true";
                if (emailLogin) recorded["TwoFactor"] = "false";
            }
            else
            {
                if (Switch("Passwords") is { } passwords && passwords == state.EmailLogin)
                    throw new UsageException(passwords
                        ? $"{project.Name}'s accounts log in by email, with no passwords: izzy chooses that when it adds the accounts, and doesn't add the password pages after."
                        : $"{project.Name}'s accounts have passwords: izzy chooses that when it adds the accounts, and doesn't take the password pages out. A new app made with --auth individual --passwords false logs in by email.");
                if (Switch("Registration") is { } open && open != state.Registration)
                    throw new UsageException(state.EmailLogin
                        ? $"{project.Name}'s accounts were made {(open ? "for people, with no sign-up" : "on their first login")}: change that in Components/Account/SignInLinks.cs and its Login page. izzy chooses it when it adds the accounts."
                        : open
                        ? $"{project.Name}'s accounts were made without Register, so izzy can't add its pages to them. Add Components/Account/Pages/Register.razor from a new app made with --auth individual."
                        : $"{project.Name}'s accounts have Register: delete Components/Account/Pages/Register.razor and RegisterConfirmation.razor and the links to them to close it. izzy doesn't take pages out.");
            }
        }

        if (!created && adding && p.Kind is "individual" or "entra" or "oidc" && starter is not null)
        {
            var settings = new Dictionary<string, string>(starter.Settings, StringComparer.Ordinal) { ["Auth"] = "None", ["UseLocalDB"] = "false" };
            var before = starter.Render(settings);
            foreach (var (key, value) in recorded) settings[key] = value;
            goal = starter.Render(settings);
            // Whether the app's file is the starter's as it made it, which becomes the starter's with login.
            bool StarterLayout(string path) => project.ReadFile(path) is { } mine && before.TryGetValue(path, out var was) && was.Text is not null && Same(mine, was.Text);
            foreach (var (path, file) in goal.OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                if (Skipped(path, project)) continue;
                before.TryGetValue(path, out var was);
                if (was is not null && Same(was, file)) continue;
                var at = path;
                var text = file.Text;
                // The starter's layout puts Log in at the foot of the phone's menu panel; a layout of the app's own (a stock
                // app's) has none, so the account menu shows Log in and Register at every width.
                if (text is not null && path == host + "Components/Layout/AccountMenu.razor" && !StarterLayout(host + "Components/Layout/MainLayout.razor"))
                    text = text.Replace(" VisibleFrom=\"Breakpoint.Lg\"", "", StringComparison.Ordinal);
                // Login links use the accounts' context, which is the app's own AppDbContext when it's reused.
                if (databaseMode == "reuse" && text is not null && path == host + "Components/Account/SignInLinks.cs")
                    text = text.Replace("ApplicationDbContext", "AppDbContext", StringComparison.Ordinal);
                // The accounts' context and its migration, as the app's database has them.
                if (p.Kind == "individual" && path.StartsWith(host + "Data/", StringComparison.Ordinal))
                {
                    if (databaseMode == "reuse")
                    {
                        if (path == host + "Data/ApplicationDbContext.cs") continue;
                        if (text is not null)
                        {
                            text = text.Replace("ApplicationDbContextModelSnapshot", "AppDbContextModelSnapshot", StringComparison.Ordinal)
                                .Replace("ApplicationDbContext", "AppDbContext", StringComparison.Ordinal);
                            at = at.Replace("ApplicationDbContextModelSnapshot", "AppDbContextModelSnapshot", StringComparison.Ordinal);
                        }
                    }
                    if (path == host + "Data/app.db")
                    {
                        var file2 = database?.Connection is { } cs && Database.TryValues("sqlite", cs)?["File"] is { } f ? ((string?)f)?.Replace('\\', '/') : "Data/app.db";
                        if (provider != "sqlite" || file2 != "Data/app.db" || File.Exists(Path.Combine(project.Directory!, host, "Data", "app.db")))
                        {
                            notes.Add($"Make the accounts' tables with {Database.Update(project, "ApplicationDbContext", several: databaseMode == "beside")} (in development, the app's error page offers to apply the migration too).");
                            continue;
                        }
                    }
                }
                var mine = project.ReadFile(at);
                if (was is null)
                {
                    if (file.Bytes is not null)
                    {
                        if (!File.Exists(Path.Combine(project.Directory!, at))) creates.Add(new FileCreate(at, null, file.Bytes));
                    }
                    else if (mine is null) creates.Add(new FileCreate(at, text, null));
                    else if (!Same(mine, text!)) conflicts.Add(at);
                    continue;
                }
                if (mine is null || text is null) continue;
                Text(at);
                // A file of the starter's as it made it: the starter's own with login. Otherwise the lines
                // login needs, in the app's own file.
                if (Same(mine, was.Text!)) Write(at, mine.Contains("\r\n", StringComparison.Ordinal) ? text.ReplaceLineEndings("\r\n") : text);
                else if (Markup(at, mine, p, project, warnings) is { } edited && edited != mine) Write(at, edited);
            }
        }
        else if (!created && adding && p.Kind is "individual" or "entra" or "oidc")
            throw new UsageException($"izzy needs the blazor starter's files to add {p.Title}, and this izzy has none.");

        // Program.cs.
        var before0 = program;
        var server = state.UsesServer;
        if (p.Kind == "individual" && adding)
        {
            var variable = Regex.IsMatch(program, @"\bconnectionString\b") ? "accountsConnection" : "connectionString";
            var use = provider switch { "sqlserver" => "UseSqlServer", "postgres" => "UseNpgsql", _ => "UseSqlite" };
            List<string> lines =
            [
                "// Login: accounts kept by ASP.NET Core Identity in the app's database, with passkeys (izzy auth add individual).",
                "builder.Services.AddCascadingAuthenticationState();",
                "builder.Services.AddScoped<IdentityRedirectManager>();",
                .. server ? ["builder.Services.AddScoped<AuthenticationStateProvider, IdentityRevalidatingAuthenticationStateProvider>();"] : Array.Empty<string>(),
                "",
                "builder.Services.AddAuthentication(options =>",
                "    {",
                "        options.DefaultScheme = IdentityConstants.ApplicationScheme;",
                "        options.DefaultSignInScheme = IdentityConstants.ExternalScheme;",
                "    })",
                "    .AddIdentityCookies();",
                .. server ? Array.Empty<string>() : ["builder.Services.AddAuthorization();"],
                "",
            ];
            if (databaseMode == "new")
                lines.AddRange([
                    $"var {variable} = builder.Configuration.GetConnectionString(\"DefaultConnection\") ?? throw new InvalidOperationException(\"Connection string 'DefaultConnection' not found.\");",
                    "builder.Services.AddDbContext<ApplicationDbContext>(options =>",
                    $"    options.{use}({variable}));",
                ]);
            else if (databaseMode == "beside")
                lines.AddRange([
                    "builder.Services.AddDbContext<ApplicationDbContext>(options =>",
                    $"    options.{use}(builder.Configuration.GetConnectionString(\"{connectionName}\")));",
                ]);
            lines.AddRange([
                "builder.Services.AddDatabaseDeveloperPageExceptionFilter();",
                "",
                "builder.Services.AddIdentityCore<ApplicationUser>(options =>",
                "    {",
                $"        options.SignIn.RequireConfirmedAccount = {(Switch("ConfirmEmail") is false && !emailLogin ? "false" : "true")};",
                .. emailLogin ? Array.Empty<string>() :
                [
                    "        // A long password and no rules about what's in it (NIST SP 800-63B). The password fields' hint and",
                    "        // their checks follow these (Components/Account/IdentityPasswordAttribute.cs).",
                    "        options.Password.RequiredLength = 12;",
                    "        options.Password.RequireDigit = options.Password.RequireLowercase = false;",
                    "        options.Password.RequireUppercase = options.Password.RequireNonAlphanumeric = false;",
                ],
                "        options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;",
                "    })",
                $"    .AddEntityFrameworkStores<{context}>()",
                "    .AddSignInManager()",
                "    .AddDefaultTokenProviders();",
                "",
                "builder.Services.AddSingleton<IEmailSender<ApplicationUser>, IdentityNoOpEmailSender>();",
            ]);
            if (emailLogin)
                lines.AddRange([
                    "",
                    "// Log in with a link or code sent to the address, with no passwords (Components/Account/SignInLinks.cs).",
                    "// The emails go through the sender above. The login pages take 30 requests a minute from an IP address: the",
                    "// client's, from X-Forwarded-For, which only a proxy in front of the app should set.",
                    "builder.Services.AddSingleton<ISignInEmailSender>(services => (ISignInEmailSender)services.GetRequiredService<IEmailSender<ApplicationUser>>());",
                    "builder.Services.AddScoped<SignInLinks>();",
                    "builder.Services.AddSingleton<SignInGuard>();",
                    "builder.Services.AddRateLimiter(options =>",
                    "{",
                    "    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;",
                    "    options.AddPolicy(SignInLinks.RateLimit, http => RateLimitPartition.GetFixedWindowLimiter(",
                    "        http.Connection.RemoteIpAddress?.ToString() ?? \"\",",
                    "        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));",
                    "});",
                ]);
            program = Code.BeforeBuild(program, lines, state.ProgramCs);
            program = Code.DevOnly(program, "app.UseMigrationsEndPoint();");
            program = Code.BeforeRun(program, ["// Add additional endpoints required by the Identity /Account Razor components.", "app.MapAdditionalIdentityEndpoints();"], state.ProgramCs);
            program = Code.Usings(program, [.. server ? ["Microsoft.AspNetCore.Components.Authorization"] : Array.Empty<string>(), "Microsoft.AspNetCore.Identity", "Microsoft.EntityFrameworkCore", .. emailLogin ? ["System.Threading.RateLimiting"] : Array.Empty<string>()]);
            program = Code.Usings(program, [ns + ".Components.Account", ns + ".Data"]);
        }
        else if (p.Kind == "individual")
        {
            if (Switch("ConfirmEmail") is { } confirm)
            {
                var m = Regex.Match(program, @"RequireConfirmedAccount\s*=\s*(true|false)");
                if (!m.Success) throw new UsageException($"{state.ProgramCs} doesn't set options.SignIn.RequireConfirmedAccount, so izzy can't change it there: set it in AddIdentityCore's options.");
                program = program[..m.Groups[1].Index] + (confirm ? "true" : "false") + program[(m.Groups[1].Index + m.Groups[1].Length)..];
            }
            if (Switch("TwoFactor") is { } twoFactor && twoFactor != state.TwoFactor)
            {
                var path = host + "Components/Account/Shared/ManageNavMenu.razor";
                var nav = Text(path) ?? throw new UsageException($"{path} isn't there, so izzy can't {(twoFactor ? "link" : "unlink")} the two-factor pages.");
                var nl = Newline(nav);
                var entry = $"            new(\"Two-factor authentication\", \"Account/Manage/TwoFactorAuthentication\",{nl}                \"TwoFactorAuthentication\", \"EnableAuthenticator\", \"ResetAuthenticator\", \"Disable2fa\", \"GenerateRecoveryCodes\"),{nl}";
                var anchor = Regex.Match(nav, @"^[ \t]*new\(""Passkeys"",", RegexOptions.Multiline);
                var edited = twoFactor ? (anchor.Success ? nav.Insert(anchor.Index, entry) : null) : nav.Contains(entry, StringComparison.Ordinal) ? nav.Replace(entry, "", StringComparison.Ordinal) : null;
                if (edited is null) throw new UsageException($"{path} isn't the starter's, so izzy can't find its sections: {(twoFactor ? "add" : "take out")} Two-factor authentication there.");
                Write(path, edited);
            }
            recorded["ConfirmEmail"] = (Switch("ConfirmEmail") ?? state.ConfirmEmail ?? true) ? "true" : "false";
            recorded["TwoFactor"] = (Switch("TwoFactor") ?? state.TwoFactor) ? "true" : "false";
        }
        else if (p.Kind == "external" && adding)
        {
            var section = p.Section!;
            var body = new List<string>
            {
                $".{p.Method}(options =>",
                "{",
                $"    options.ClientId = builder.Configuration[\"{section}:ClientId\"] ?? throw new InvalidOperationException(\"{section}:ClientId isn't set.\");",
                $"    // Without the secret, Development still runs and only logging in with {p.Title} fails.",
                $"    options.ClientSecret = builder.Configuration[\"{section}:ClientSecret\"]",
                $"        ?? (builder.Environment.IsDevelopment() ? \"not-set\" : throw new InvalidOperationException(\"{section}:ClientSecret isn't set: dotnet izzy auth add {p.Id} --client-secret-stdin, or the {section.Replace(":", "__", StringComparison.Ordinal)}__ClientSecret environment variable.\"));",
            };
            if (p.Id == "github") body.Add("    options.Scope.Add(\"user:email\");");
            body.Add("})");
            // On the app's chain of logins, else a chain of its own after Identity's cookies.
            var chained = Providers.Where(o => o.Kind == "external" && o.Id != p.Id && state.External.Contains(o.Id)).Select(o => Code.Chain(program, o.Method, body)).FirstOrDefault(c => c is not null);
            program = chained
                ?? Code.AfterStatement(program, "AddIdentityCookies", [$"// Log in with {p.Title}: the client ID in appsettings.json, the secret in user secrets.", "builder.Services.AddAuthentication()", .. body[..^1].Select(l => "    " + l), "    });"])
                ?? Code.BeforeBuild(program, [$"// Log in with {p.Title}: the client ID in appsettings.json, the secret in user secrets.", "builder.Services.AddAuthentication()", .. body[..^1].Select(l => "    " + l), "    });"], state.ProgramCs);
        }
        else if (p.Kind == "entra" && adding)
        {
            program = Code.BeforeBuild(program,
            [
                "// Login: Microsoft Entra ID (AzureAd in appsettings.json, the client secret in user secrets). The tokens stay",
                "// on the server; the browser gets the app's cookie.",
                "builder.Services.AddAuthentication(OpenIdConnectDefaults.AuthenticationScheme)",
                "    .AddMicrosoftIdentityWebApp(builder.Configuration.GetSection(\"AzureAd\"));",
                "// App roles from the app registration, for [Authorize(Roles = \"...\")] and policies.",
                "builder.Services.Configure<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme,",
                "    options => options.TokenValidationParameters.RoleClaimType = \"roles\");",
                "// Someone logged in without a page's policy sees Access denied (Components/Pages/AccessDenied.razor).",
                "builder.Services.Configure<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme,",
                "    options => options.AccessDeniedPath = \"/access-denied\");",
                "builder.Services.AddCascadingAuthenticationState();",
                "builder.Services.AddAuthorization();",
            ], state.ProgramCs);
            program = Code.BeforeRun(program, ["// /authentication/login and /authentication/logout, Microsoft.Identity.Web's.", "app.MapGroup(\"/authentication\").MapLoginAndLogout();"], state.ProgramCs);
            program = Code.Usings(program, ["Microsoft.AspNetCore.Authentication.Cookies", "Microsoft.AspNetCore.Authentication.OpenIdConnect", "Microsoft.Identity.Web"]);
        }
        else if (p.Kind == "oidc" && adding)
        {
            program = Code.BeforeBuild(program,
            [
                "// Login: an OpenID Connect provider (Authentication:Oidc in appsettings.json, the client secret in user",
                "// secrets), by the authorization code flow with PKCE. The tokens stay on the server, in the app's cookie.",
                "builder.Services.AddAuthentication(OpenIdConnectDefaults.AuthenticationScheme)",
                "    .AddOpenIdConnect(OpenIdConnectDefaults.AuthenticationScheme, oidcOptions =>",
                "    {",
                "        var oidc = builder.Configuration.GetSection(\"Authentication:Oidc\");",
                "        oidcOptions.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;",
                "        oidcOptions.Authority = oidc[\"Authority\"];",
                "        oidcOptions.ClientId = oidc[\"ClientId\"];",
                "        oidcOptions.ClientSecret = oidc[\"ClientSecret\"];",
                "        oidcOptions.ResponseType = OpenIdConnectResponseType.Code;",
                "        // A provider on this machine over http, such as Keycloak in a container, in development only.",
                "        oidcOptions.RequireHttpsMetadata = !builder.Environment.IsDevelopment();",
                "        foreach (var scope in (oidc[\"Scope\"] ?? \"\").Split(' ', StringSplitOptions.RemoveEmptyEntries)) oidcOptions.Scope.Add(scope);",
                "        // The token's own claim names: name, and roles for [Authorize(Roles = \"...\")] and policies.",
                "        oidcOptions.MapInboundClaims = false;",
                "        oidcOptions.TokenValidationParameters.NameClaimType = \"name\";",
                "        oidcOptions.TokenValidationParameters.RoleClaimType = \"roles\";",
                "    })",
                "    // Someone logged in without a page's policy sees Access denied (Components/Pages/AccessDenied.razor).",
                "    .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, options => options.AccessDeniedPath = \"/access-denied\");",
                "// offline_access and SaveTokens, and a new access token when the old one expires (Authentication/CookieOidcRefresher.cs).",
                "builder.Services.ConfigureCookieOidc(CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme);",
                "builder.Services.AddCascadingAuthenticationState();",
                "builder.Services.AddAuthorization();",
            ], state.ProgramCs);
            program = Code.BeforeRun(program, ["// /authentication/login and /authentication/logout (Authentication/LoginLogoutEndpointRouteBuilderExtensions.cs).", "app.MapGroup(\"/authentication\").MapLoginAndLogout();"], state.ProgramCs);
            program = Code.Usings(program, ["Microsoft.AspNetCore.Authentication.Cookies", "Microsoft.AspNetCore.Authentication.OpenIdConnect", "Microsoft.IdentityModel.Protocols.OpenIdConnect"]);
        }
        // Built in for every login: the auth state in the browser's components, and the proxy's headers.
        if (state.UsesWebAssembly && !program.Contains("AddAuthenticationStateSerialization(", StringComparison.Ordinal))
            program = Code.Chain(program, "AddInteractiveWebAssemblyComponents", [".AddAuthenticationStateSerialization()"]) ?? program;
        if (!program.Contains("UseForwardedHeaders(", StringComparison.Ordinal))
        {
            program = Code.BeforeBuild(program, ForwardedHeaderLines([]), state.ProgramCs);
            program = Code.AfterBuild(program, "app.UseForwardedHeaders();");
            program = Code.Usings(program, ["Microsoft.AspNetCore.HttpOverrides"]);
        }
        // Authentication after the forwarded headers: without the calls, ASP.NET Core runs it before the app's own
        // middleware, so the login sees the proxy's http.
        if (!program.Contains("UseAuthentication(", StringComparison.Ordinal))
            program = Code.AfterForwardedHeaders(program,
            [
                "// Authentication runs after the forwarded headers, so the login sees the browser's https scheme.",
                "app.UseAuthentication();",
                .. program.Contains("UseAuthorization(", StringComparison.Ordinal) ? Array.Empty<string>() : ["app.UseAuthorization();"],
            ]) ?? program;
        if (emailLogin && adding)
            notes.Add("People log in by email, with no passwords. In Development the Login page shows the link and code; izzy email add smtp sends them, which the app needs anywhere else.");
        // The login pages' rate limit, after authentication.
        if (emailLogin && adding && !program.Contains("UseRateLimiter(", StringComparison.Ordinal))
            program = Code.AfterStatement(program, "UseAuthorization", ["app.UseRateLimiter();"])
                ?? throw new UsageException($"{state.ProgramCs} has no app.UseAuthorization(); for izzy to add app.UseRateLimiter() after: add it there.");
        if (program != before0) Write(state.ProgramCs, program);

        // The project files: the provider's package at the app's ASP.NET Core version.
        var packages = new List<(string Id, string Version, bool Private)>();
        if (p.Kind == "individual" && adding)
        {
            packages.Add(("Microsoft.AspNetCore.Diagnostics.EntityFrameworkCore", version, false));
            packages.Add(("Microsoft.AspNetCore.Identity.EntityFrameworkCore", version, false));
            if (databaseMode == "new")
            {
                packages.Add((Database.PackageOf(provider), provider == "postgres" ? Database.NpgsqlVersionOf(version) : version, false));
                packages.Add(("Microsoft.EntityFrameworkCore.Design", version, true));
                packages.Add(("Microsoft.EntityFrameworkCore.Tools", version, false));
            }
        }
        else if (adding && p.Package is { } package)
            packages.Add((package, p.Kind switch { "entra" => "4.18.0", _ when p.Id == "github" => GitHubVersion(version), _ => version }, false));
        foreach (var (id, v, isPrivate) in packages)
            if (!Regex.IsMatch(csproj, $@"Include=""{Regex.Escape(id)}""", RegexOptions.IgnoreCase)) csproj = Database.Csproj.Add(csproj, id, v, isPrivate);
        // SQLite's starting database, copied beside the app, as the starter has it.
        if (creates.Any(c => c.Path == host + "Data/app.db") && !Regex.IsMatch(csproj, @"Data[\\/]app\.db"))
        {
            var nl = Newline(csproj);
            csproj = csproj.Replace("</Project>", $"  <ItemGroup>{nl}    <None Update=\"Data\\app.db\" CopyToOutputDirectory=\"PreserveNewest\" ExcludeFromSingleFile=\"true\" />{nl}  </ItemGroup>{nl}{nl}</Project>", StringComparison.Ordinal);
        }
        var secretsId = state.SecretsId;
        if (secretsId is null && (secret is not null || p.Kind == "individual" && adding))
        {
            var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(Path.Combine(project.Directory!, state.Csproj))));
            secretsId = $"aspnet-{ns}-{new Guid(hash.AsSpan(0, 16))}";
            csproj = AppSettings.SetProperty(csproj, "UserSecretsId", secretsId);
        }
        if (csproj != texts[state.Csproj].Text) Write(state.Csproj, csproj);

        // The .Client project: the auth state from the server, and its package.
        if (project.Client is { } client && adding && p.Kind is "individual" or "entra" or "oidc")
        {
            var clientProgram = client + "Program.cs";
            if (Text(clientProgram) is { } code && !code.Contains("AddAuthenticationStateDeserialization(", StringComparison.Ordinal))
            {
                var run = Regex.Match(code, @"^(?<i>[ \t]*)await\s+builder\.Build\(\)\.RunAsync\(\)\s*;", RegexOptions.Multiline);
                if (run.Success)
                {
                    var nl = Newline(code);
                    var i = run.Groups["i"].Value;
                    Write(clientProgram, code.Insert(run.Index, $"{i}builder.Services.AddAuthorizationCore();{nl}{i}builder.Services.AddCascadingAuthenticationState();{nl}{i}builder.Services.AddAuthenticationStateDeserialization();{nl}{nl}"));
                }
                else warnings.Add($"{clientProgram} has no await builder.Build().RunAsync(); for izzy to add the auth state before: add builder.Services.AddAuthorizationCore(), AddCascadingAuthenticationState() and AddAuthenticationStateDeserialization() there.");
            }
            var clientCsproj = client + (project.ClientNamespace is { } cn && project.ReadFile(client + cn + ".csproj") is not null ? cn : project.Name + ".Client") + ".csproj";
            if (Text(clientCsproj) is { } cp && !cp.Contains("Microsoft.AspNetCore.Components.WebAssembly.Authentication", StringComparison.OrdinalIgnoreCase))
                Write(clientCsproj, Database.Csproj.Add(cp, "Microsoft.AspNetCore.Components.WebAssembly.Authentication", version, privateAssets: false));
        }

        // appsettings.json: the IDs (never the secret), and the accounts' connection.
        var settingsPath = host + "appsettings.json";
        var settingsText = Text(settingsPath);
        string SetValue(string text, string key, string value) =>
            Settings.Set(text, key, value) ?? throw new UsageException($"{settingsPath} isn't JSON izzy can change. Set {key} there by hand.");
        var json = settingsText ?? "{\n}\n";
        if (p.Kind == "individual" && adding && databaseMode == "new" && Database.Json.ConnectionStrings(json)?.ContainsKey("DefaultConnection") != true)
            json = Database.Json.SetConnectionString(json, "DefaultConnection", provider switch
            {
                "sqlserver" => $"Server=localhost;Database={ns};Trusted_Connection=True;MultipleActiveResultSets=true",
                "postgres" => $"Host=localhost;Database={Names.HostName(project.Name)};Username=postgres",
                _ => "DataSource=Data/app.db;Cache=Shared",
            }) ?? throw new UsageException($"{settingsPath} isn't JSON izzy can change.");
        foreach (var field in Fields.Where(f => f.Provider == p.Id && f.Key is not null && !f.Secret))
        {
            var current = Settings.Get(json, field.Key!);
            var value = Given(field.Name) ?? (current is not null ? null : field.Default ?? field.Placeholder ?? (field.Name == "Scope" ? null : ""));
            if (value is not null && value != current) json = SetValue(json, field.Key!, value.Trim());
        }
        // A placeholder where an ID isn't given, so the app runs and only logging in fails, as dotnet new's templates do.
        var placeholders = Fields.Where(f => f.Provider == p.Id && f.Placeholder is not null && Settings.Get(json, f.Key!) == f.Placeholder).ToList();
        if (placeholders.Count > 0)
            notes.Add($"{string.Join(" and ", placeholders.Select(f => f.Key))} {(placeholders.Count == 1 ? "is a placeholder" : "are placeholders")} in appsettings.json, so the app runs but logging in fails until you set {(placeholders.Count == 1 ? "it" : "them")}: izzy auth add {p.Id} {string.Join(" ", placeholders.Select(f => $"--{f.Option} <value>"))}.");
        if (p.Kind == "entra")
        {
            // Code flow with the client secret; without one, the ID token from the authorization endpoint.
            var hasSecret = secret is not null || state.SecretsSet.Contains("AzureAd:ClientSecret");
            var responseType = hasSecret ? "code" : "id_token";
            if (Settings.Get(json, "AzureAd:ResponseType") != responseType) json = SetValue(json, "AzureAd:ResponseType", responseType);
            if (!hasSecret) notes.Add("Without a client secret, the registration must issue ID tokens (Authentication, Implicit grant and hybrid flows: ID tokens). With one (--client-secret-stdin), login uses the authorization code flow, as Microsoft recommends.");
        }
        if (settingsText is null) creates.Add(new FileCreate(settingsPath, json, null));
        else if (json != settingsText) Write(settingsPath, json);

        // The secret, for user secrets.
        var secretField = Fields.FirstOrDefault(f => f.Provider == p.Id && f.Secret);
        var secretsPath = secretsId is null ? null : state.SecretsPath ?? Database.SecretsPath(secretsId, state.SecretsRoot);
        if (secretField is not null)
        {
            var env = secretField.Key!.Replace(":", "__", StringComparison.Ordinal);
            notes.Add(secret is not null
                ? $"The client secret is in this machine's user secrets for {project.Name} ({secretField.Key}); appsettings.json has the IDs only."
                : state.SecretsSet.Contains(secretField.Key!) ? $"The client secret stays in this machine's user secrets ({secretField.Key})."
                : p.Kind is "external" ? $"Give the client secret with izzy auth add {p.Id} --client-secret-stdin, which reads it from standard input: izzy puts it in user secrets ({secretField.Key}). Until then, logging in with {p.Title} fails in Development, and elsewhere the app stops at its first request." : $"A client secret, when the provider gives one, goes in with izzy auth add {p.Id} --client-secret-stdin, which reads it from standard input ({secretField.Key} in user secrets).");
            notes.Add($"In production, set the {env} environment variable, or keep it in Azure Key Vault. User secrets are for development on this machine: they aren't encrypted, and nothing deploys them.");
        }

        if (preview && adding && p.Kind != "external")
        {
            var made = AppPreview.Read(project with { ReadFile = path => texts.TryGetValue(path, out var t) ? t.Text : creates.FirstOrDefault(c => c.Path == path)?.Text ?? project.ReadFile(path) });
            if (!made.Installed)
                try
                {
                    // The files made here have their lines already; the ones changed here take them on top.
                    foreach (var lines in AppPreview.Changes(made).Where(i => !creates.Any(c => c.Path == i.Path)).GroupBy(i => i.Path).ToList())
                        if (Text(lines.Key) is { } text)
                        {
                            foreach (var line in lines.Reverse().OrderByDescending(i => i.Offset)) text = text[..line.Offset] + line.Text + text[(line.Offset + line.Length)..];
                            Write(lines.Key, text);
                        }
                    notes.Add(AppPreview.Added);
                }
                catch (UsageException e)
                {
                    warnings.Add($"Preview as a role wasn't set up: {e.Message}");
                }
        }

        var inserts = new List<TextInsert>();
        foreach (var (path, (original, text)) in texts.OrderBy(t => t.Key, StringComparer.Ordinal))
            if (text != original) inserts.Add(AppSettings.Replace(path, original, text));
        // The account pages space themselves with Container's Gap, new in alpha.50.
        if (creates.Any(c => c.Path.EndsWith("/AccountPanel.razor", StringComparison.Ordinal)) && project.OlderThan("0.1.0-alpha.50") is { } older)
            warnings.Add($"The account pages are made for IzzyBlazor 0.1.0-alpha.50 or newer, and the app has {older}. In an older version there's no space between a page's header and its form. Update IzzyBlazor first: izzy upgrade --apply.");
        var shown = new Dictionary<string, string>(StringComparer.Ordinal) { ["Provider"] = p.Id };
        foreach (var (key, value) in given) shown[key] = value;
        return new Change
        {
            Changeset = new Changeset { Creates = [.. creates.OrderBy(c => c.Path, StringComparer.Ordinal)], Inserts = inserts, Packages = [], Conflicts = conflicts, Warnings = warnings, Settings = shown },
            Provider = p, SecretKey = secretField?.Key, Secret = secret, SecretsPath = secret is null ? null : secretsPath, SecretsId = secretsId,
            Notes = notes, RedirectUris = RedirectUris(state, p), Recorded = recorded,
        };
    }

    static bool Same(string a, string b) => a.ReplaceLineEndings("\n") == b.ReplaceLineEndings("\n");

    static bool Same(FileCreate a, FileCreate b) => a.Text is not null && b.Text is not null ? Same(a.Text, b.Text) : a.Bytes is not null && b.Bytes is not null && a.Bytes.AsSpan().SequenceEqual(b.Bytes);

    static string Newline(string text) => text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    // The files auth add writes as code (Program.cs, the project files, settings) or leaves (the README, launch settings).
    static bool Skipped(string path, ProjectInfo project)
    {
        var name = path[(path.LastIndexOf('/') + 1)..];
        return name is "Program.cs" or "launchSettings.json" or "README.md" or "items.json" || name.EndsWith(".csproj", StringComparison.Ordinal)
            || name.StartsWith("appsettings", StringComparison.Ordinal) || path.StartsWith(".", StringComparison.Ordinal);
    }

    // The lines login needs in a file of the app's own that the starter changes for it.
    static string? Markup(string path, string text, Provider p, ProjectInfo project, List<string> warnings)
    {
        var nl = Newline(text);
        var name = path[(path.LastIndexOf('/') + 1)..];
        switch (name)
        {
            case "_Imports.razor":
                if (text.Contains("@using Microsoft.AspNetCore.Components.Authorization", StringComparison.Ordinal)) return text;
                var after = Regex.Matches(text, @"^@using System[^\r\n]*\r?\n", RegexOptions.Multiline) is { Count: > 0 } system ? system[^1].Index + system[^1].Length : 0;
                return text.Insert(after, "@using Microsoft.AspNetCore.Components.Authorization" + nl);
            case "Routes.razor":
                var view = Regex.Match(text, @"^(?<i>[ \t]*)<RouteView\s+RouteData=""routeData""\s+DefaultLayout=""(?<l>[^""]+)""\s*/>", RegexOptions.Multiline);
                if (!view.Success)
                {
                    if (!text.Contains("<AuthorizeRouteView", StringComparison.Ordinal))
                        warnings.Add($"{path} has no <RouteView RouteData=\"routeData\" … />: make it an AuthorizeRouteView with <NotAuthorized><RedirectToLogin /></NotAuthorized>, so a page with [Authorize] sends people to log in.");
                    return text;
                }
                var i = view.Groups["i"].Value;
                var replaced = text[..view.Index] + $"{i}<AuthorizeRouteView RouteData=\"routeData\" DefaultLayout=\"{view.Groups["l"].Value}\">{nl}{i}    <NotAuthorized>{nl}{i}        <RedirectToLogin />{nl}{i}    </NotAuthorized>{nl}{i}</AuthorizeRouteView>" + text[(view.Index + view.Length)..];
                if (p.Kind == "individual" && project.Client is null && !replaced.Contains(".Components.Account.Shared", StringComparison.Ordinal))
                    replaced = $"@using {project.RootNamespace}.Components.Account.Shared{nl}" + replaced;
                return replaced;
            case "App.razor":
                if (p.Kind != "individual" || text.Contains("PasskeySubmit.razor.js", StringComparison.Ordinal)) return text;
                var script = Regex.Match(text, @"^(?<i>[ \t]*)<script src=""@Assets\[""_framework/blazor\.web\.js""\]""></script>[^\r\n]*\r?\n", RegexOptions.Multiline);
                if (!script.Success)
                {
                    warnings.Add($"{path} has no blazor.web.js script for izzy to add the passkey script after: add <script src=\"@Assets[\"Components/Account/Shared/PasskeySubmit.razor.js\"]\" type=\"module\"></script> after it.");
                    return text;
                }
                return text.Insert(script.Index + script.Length, $"{script.Groups["i"].Value}<script src=\"@Assets[\"Components/Account/Shared/PasskeySubmit.razor.js\"]\" type=\"module\"></script>{nl}");
            case "MainLayout.razor":
                if (text.Contains("<AccountMenu", StringComparison.Ordinal)) return text;
                var header = Regex.Match(text, @"^(?<i>[ \t]*)</AppHeader>", RegexOptions.Multiline);
                if (!header.Success)
                {
                    warnings.Add($"{path} has no AppHeader for izzy to put the account menu in: add <AccountMenu /> where people should log in and out, such as the top of the app's menu. It shows Log in at every width.");
                    return text;
                }
                // At the end of the header, where the account menu shows Log in at every width (phones too).
                return text.Insert(header.Index, $"{header.Groups["i"].Value}    <AccountMenu />{nl}");
            default:
                return text;
        }
    }

    // The app's ASP.NET Core package version (the WebAssembly server's, Identity's), else EF Core's, else .NET 10's.
    static string AspNetVersion(string csproj)
    {
        foreach (Match m in Regex.Matches(csproj, @"<PackageReference\b[^>]*\bInclude=""(?<id>Microsoft\.(AspNetCore|EntityFrameworkCore)[\w.]*)""[^>]*\bVersion=""(?<v>\d+\.\d+\.\d+)""", RegexOptions.IgnoreCase))
            if (!m.Groups["id"].Value.StartsWith("Microsoft.AspNetCore.Authentication.", StringComparison.OrdinalIgnoreCase)) return m.Groups["v"].Value;
        var major = Regex.Match(csproj, @"<TargetFrameworks?>\s*net(?<m>\d+)\.") is { Success: true } t ? t.Groups["m"].Value : "10";
        return major == "10" ? "10.0.16" : $"{major}.0.0";
    }

    // AspNet.Security.OAuth.GitHub follows ASP.NET Core's major version with versions of its own.
    static string GitHubVersion(string aspnet) => aspnet.Split('.')[0] switch { "10" => "10.1.0", "9" => "9.4.1", var m => $"{m}.0.0" };

    /// <summary>Program.cs changed in place: lines before builder.Build() and app.Run(), usings, a call chained on.</summary>
    internal static class Code
    {
        static Match Build(string code, string path) =>
            Regex.Match(code, @"^(?<indent>[ \t]*)var\s+app\s*=\s*builder\.Build\(\)\s*;[^\r\n]*(\r?\n)?", RegexOptions.Multiline) is { Success: true } m ? m
                : throw new UsageException($"{path} has no var app = builder.Build(); for izzy to add the login's services before. Add them by hand: izzy new starter blazor --auth … makes an app to copy them from.");

        static string Lines(IEnumerable<string> lines, string indent, string nl) => string.Concat(lines.Select(l => (l.Length == 0 ? "" : indent + l) + nl));

        /// <summary>The lines before var app = builder.Build();, after a blank line.</summary>
        public static string BeforeBuild(string code, IEnumerable<string> lines, string path)
        {
            var nl = Newline(code);
            var build = Build(code, path);
            var at = build.Index;
            // After the blank line before Build, so the new lines have one before and after.
            return code.Insert(at, Lines(lines, build.Groups["indent"].Value, nl) + nl);
        }

        /// <summary>A line straight after var app = builder.Build();.</summary>
        public static string AfterBuild(string code, string line)
        {
            var build = Build(code, "Program.cs");
            var nl = Newline(code);
            return code.Insert(build.Index + build.Length, build.Groups["indent"].Value + line + nl);
        }

        /// <summary>Lines before app.Run(), after a blank line.</summary>
        public static string BeforeRun(string code, IEnumerable<string> lines, string path)
        {
            var nl = Newline(code);
            var run = Regex.Match(code, @"^(?<indent>[ \t]*)(await\s+)?app\.Run(Async)?\([^)]*\)\s*;", RegexOptions.Multiline);
            if (!run.Success) throw new UsageException($"{path} has no app.Run(); for izzy to map the login's endpoints before. Add them by hand.");
            return code.Insert(run.Index, Lines(lines, run.Groups["indent"].Value, nl) + nl);
        }

        /// <summary>
        /// Lines straight after the app.UseForwardedHeaders(…); statement (with its options or without), null when
        /// the app doesn't call it.
        /// </summary>
        public static string? AfterForwardedHeaders(string code, IEnumerable<string> lines)
        {
            if (ForwardedHeaders(code) is not { } statement) return null;
            var nl = Newline(code);
            var lineStart = code.LastIndexOf('\n', Math.Max(0, statement.SpanStart - 1)) + 1;
            var indent = Regex.Match(code[lineStart..], @"^[ \t]*").Value;
            var end = code.IndexOf('\n', statement.Span.End);
            return end < 0 ? code + nl + Lines(lines, indent, nl) : code.Insert(end + 1, Lines(lines, indent, nl));
        }

        /// <summary>The statement that calls UseForwardedHeaders, or null.</summary>
        public static ExpressionStatementSyntax? ForwardedHeaders(string code) =>
            CSharpSyntaxTree.ParseText(code).GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "UseForwardedHeaders" })?.FirstAncestorOrSelf<ExpressionStatementSyntax>();

        /// <summary>
        /// A top-level UseForwardedHeaders statement moved to straight after var app = builder.Build();, the first
        /// middleware, as ASP.NET Core's proxy guidance has it; null when it's inside a block izzy leaves alone.
        /// </summary>
        public static string? ForwardedHeadersFirst(string code)
        {
            if (ForwardedHeaders(code) is not { Parent: GlobalStatementSyntax } statement) return null;
            var lineStart = code.LastIndexOf('\n', Math.Max(0, statement.SpanStart - 1)) + 1;
            var end = code.IndexOf('\n', statement.Span.End);
            end = end < 0 ? code.Length : end + 1;
            var moved = code[lineStart..end].TrimEnd('\r', '\n').TrimStart(' ', '\t');
            return AfterBuild(code.Remove(lineStart, end - lineStart), moved);
        }

        /// <summary>A line run only in development: in the app's if (app.Environment.IsDevelopment()) block, or one of its own.</summary>
        public static string DevOnly(string code, string line)
        {
            if (code.Contains(line, StringComparison.Ordinal)) return code;
            var nl = Newline(code);
            var dev = Regex.Match(code, @"^(?<indent>[ \t]*)if\s*\(\s*app\.Environment\.IsDevelopment\(\)\s*\)\s*\r?\n[ \t]*\{[^\r\n]*\r?\n", RegexOptions.Multiline);
            if (dev.Success) return code.Insert(dev.Index + dev.Length, dev.Groups["indent"].Value + "    " + line + nl);
            var build = Build(code, "Program.cs");
            var i = build.Groups["indent"].Value;
            var at = build.Index + build.Length;
            // After UseForwardedHeaders, when it's straight after Build.
            var forwarded = Regex.Match(code[at..], @"^[ \t]*app\.UseForwardedHeaders\(\)\s*;[^\r\n]*\r?\n([ \t]*(//|app\.UseAuthentication\(\)\s*;|app\.UseIzzyPreview\(\)\s*;|app\.UseAuthorization\(\)\s*;)[^\r\n]*\r?\n)*");
            if (forwarded.Success) at += forwarded.Length;
            return code.Insert(at, $"{nl}{i}if (app.Environment.IsDevelopment()){nl}{i}{{{nl}{i}    {line}{nl}{i}}}{nl}");
        }

        /// <summary>The usings, after the file's own.</summary>
        public static string Usings(string code, IEnumerable<string> namespaces)
        {
            var nl = Newline(code);
            var root = (CompilationUnitSyntax)CSharpSyntaxTree.ParseText(code).GetRoot();
            var have = root.Usings.Select(u => u.Name?.ToString()).ToHashSet();
            // A using inside #if (a template's) counts too.
            var add = namespaces.Where(n => n.Length > 0 && !have.Contains(n) && !Regex.IsMatch(code, $@"^\s*using\s+{Regex.Escape(n)}\s*;", RegexOptions.Multiline)).Distinct().Select(n => $"using {n};{nl}").ToList();
            if (add.Count == 0) return code;
            // System's and Microsoft's before the app's own, as the templates have them.
            if (root.Usings.FirstOrDefault(u => u.Name?.ToString() is { } n && !n.StartsWith("System", StringComparison.Ordinal) && !n.StartsWith("Microsoft.", StringComparison.Ordinal)) is { } app
                && namespaces.All(n => n.StartsWith("System", StringComparison.Ordinal) || n.StartsWith("Microsoft.", StringComparison.Ordinal)))
            {
                var lineStart = code.LastIndexOf('\n', Math.Max(0, app.SpanStart - 1)) + 1;
                return code.Insert(lineStart, string.Concat(add));
            }
            var at = root.Usings.Count > 0 ? code.IndexOf('\n', root.Usings[^1].Span.End - 1) + 1 : 0;
            if (at <= 0 && root.Usings.Count > 0) at = root.Usings[^1].Span.End;
            return code.Insert(at, string.Concat(add) + (root.Usings.Count == 0 ? nl : ""));
        }

        /// <summary>Lines after the statement that calls <paramref name="method"/>, after a blank line; null when no statement calls it.</summary>
        public static string? AfterStatement(string code, string method, IEnumerable<string> lines)
        {
            var root = CSharpSyntaxTree.ParseText(code).GetRoot();
            var call = root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: var n } && n == method);
            if (call?.FirstAncestorOrSelf<ExpressionStatementSyntax>() is not { } statement) return null;
            var nl = Newline(code);
            var lineStart = code.LastIndexOf('\n', Math.Max(0, statement.SpanStart - 1)) + 1;
            var indent = Regex.Match(code[lineStart..], @"^[ \t]*").Value;
            var end = code.IndexOf('\n', statement.Span.End - 1);
            end = end < 0 ? code.Length : end + 1;
            return code.Insert(end, nl + Lines(lines, indent, nl));
        }

        /// <summary>
        /// Calls chained onto the statement that calls <paramref name="method"/>, before its semicolon, a line each,
        /// indented as the chain is; null when no statement calls it.
        /// </summary>
        public static string? Chain(string code, string method, IReadOnlyList<string> lines)
        {
            var root = CSharpSyntaxTree.ParseText(code).GetRoot();
            var call = root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: var n } && n == method);
            if (call?.FirstAncestorOrSelf<ExpressionStatementSyntax>() is not { } statement) return null;
            var nl = Newline(code);
            var lineStart = code.LastIndexOf('\n', Math.Max(0, statement.SpanStart - 1)) + 1;
            var baseIndent = Regex.Match(code[lineStart..], @"^[ \t]*").Value;
            var semicolon = statement.SemicolonToken.SpanStart;
            var text = string.Concat(lines.Select(l => nl + baseIndent + "    " + l));
            return code.Insert(semicolon, text);
        }
    }
}
