using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace IzzyBlazor.Generation.Tests;

/// <summary>
/// izzy's login commands as a developer uses them: accounts added to an app made without them, then a Google
/// login whose secret lands in user secrets, never in the project; and a new app on an OpenID Connect provider.
/// No build: the files are read as written.
/// </summary>
public sealed class AuthTests : IDisposable
{
    readonly string _work = Directory.CreateTempSubdirectory("izzy-auth-").FullName;
    readonly string _secrets = Directory.CreateTempSubdirectory("izzy-secrets-").FullName;

    (int Exit, string Out, string Error) Izzy(string? input, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), _work, output, error, proRoot: ProjectBuild.PrivateCatalog, access: ItemTier.Pro,
            input: input is null ? null : new StringReader(input), userSecrets: _secrets).Run(args);
        return (exit, output.ToString(), error.ToString());
    }

    string Read(string path) => File.ReadAllText(Path.Combine(_work, path)).ReplaceLineEndings("\n");

    [Fact]
    public void Accounts_and_a_Google_login_are_added_to_an_app_made_without_them()
    {
        Assert.Equal(0, Izzy(null, "new", "starter", "blazor", "-o", ".", "-n", "Shop", "--no-restore").Exit);
        var accounts = Izzy(null, "auth", "add", "individual", "--two-factor", "false");
        Assert.True(accounts.Exit == 0, accounts.Error);
        // The starter's own files with accounts, as izzy new --auth individual makes them.
        Assert.Contains("<AccountMenu />", Read("Components/Layout/MainLayout.razor"));
        Assert.Contains("<AuthorizeRouteView", Read("Components/Routes.razor"));
        Assert.True(File.Exists(Path.Combine(_work, "Components", "Account", "Pages", "Login.razor")));
        Assert.True(File.Exists(Path.Combine(_work, "Data", "app.db")));
        Assert.DoesNotContain("TwoFactorAuthentication", Read("Components/Account/Shared/ManageNavMenu.razor"));
        var program = Read("Program.cs");
        Assert.Contains(".AddEntityFrameworkStores<ApplicationDbContext>()", program);
        Assert.Contains("options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;", program);
        Assert.Contains("app.UseForwardedHeaders();", program);

        // The secret from standard input: never on the command line, in the JSON or in the project's files.
        const string secret = "GOCSPX-s3cr3t";
        var google = Izzy(secret, "auth", "add", "google", "--client-id", "1234.apps.googleusercontent.com", "--client-secret-stdin", "--json");
        Assert.True(google.Exit == 0, google.Error);
        Assert.DoesNotContain(secret, google.Out);
        var json = JsonNode.Parse(google.Out)!;
        Assert.Equal("set", (string)json["secrets"]!["action"]!);
        Assert.EndsWith("/signin-google", (string)json["redirectUris"]![0]!);
        Assert.Contains("    .AddGoogle(options =>", Read("Program.cs"));
        Assert.Contains("Include=\"Microsoft.AspNetCore.Authentication.Google\" Version=\"10.0.16\"", Read("Shop.csproj"));
        var settings = Read("appsettings.json");
        Assert.Contains("\"ClientId\": \"1234.apps.googleusercontent.com\"", settings);
        Assert.DoesNotContain(secret, settings);
        var secrets = Directory.GetFiles(_secrets, "secrets.json", SearchOption.AllDirectories).Single();
        Assert.Contains(Regex.Match(Read("Shop.csproj"), "<UserSecretsId>(.+)</UserSecretsId>").Groups[1].Value, secrets);
        Assert.Equal(secret, (string)JsonNode.Parse(File.ReadAllText(secrets))!["Authentication:Google:ClientSecret"]!);

        // izzy auth reads it as the app does; the form's secret is write-only.
        var described = Izzy(null, "auth", "--json");
        Assert.Equal(0, described.Exit);
        Assert.DoesNotContain(secret, described.Out);
        var d = JsonNode.Parse(described.Out)!;
        Assert.Equal(["individual", "google"], d["providers"]!.AsArray().Select(p => (string)p!["id"]!));
        Assert.True((bool)d["providers"]![1]!["secret"]!["set"]!);
        Assert.False((bool)d["individual"]!["twoFactor"]!);
        var field = d["settings"]!["properties"]!["Google"]!["properties"]!["ClientSecret"]!;
        Assert.True((bool)field["writeOnly"]! && (bool)field["x-has-value"]!);
        Assert.Null(field["default"]);
        Assert.Equal("1234.apps.googleusercontent.com", (string)d["settings"]!["properties"]!["Google"]!["properties"]!["ClientId"]!["default"]!);
        // Only that it sends no email yet, so the page after Register shows the confirmation link.
        Assert.Equal(["confirm-email-no-sender"], d["warningsDetail"]!.AsArray().Select(w => (string?)w!["id"]));

        // Entra replaces Individual accounts: refused, with what to do instead.
        var entra = Izzy(null, "auth", "add", "entra", "--tenant-id", "contoso.onmicrosoft.com", "--client-id", "x");
        Assert.Equal(1, entra.Exit);
        Assert.Contains("replaces Individual accounts", entra.Error);
    }

    [Fact]
    public void An_app_with_accounts_moves_to_Entra_ID_keeping_its_people_and_policies()
    {
        Assert.Equal(0, Izzy(null, "new", "starter", "blazor", "-o", ".", "-n", "Shop", "--auth", "individual", "--no-restore").Exit);
        Assert.Equal(0, Izzy(null, "auth", "add", "google", "--client-id", "1234.apps.googleusercontent.com").Exit);
        Assert.Equal(0, Izzy(null, "policy", "add", "Admin", "--role", "Admin").Exit);

        // A login on top of the accounts goes first, and goes back to what it was.
        var refused = Izzy(null, "auth", "remove", "individual");
        Assert.Equal(1, refused.Exit);
        Assert.Contains("izzy auth remove google", refused.Error);
        Assert.Equal(0, Izzy(null, "auth", "remove", "google").Exit);
        Assert.DoesNotContain("AddGoogle", Read("Program.cs"));
        Assert.DoesNotContain("Google", Read("Shop.csproj"));
        Assert.DoesNotContain("Google", Read("appsettings.json"));

        // The account pages go; the people's tables and the policies stay.
        var removed = Izzy(null, "auth", "remove", "individual", "--json");
        Assert.True(removed.Exit == 0, removed.Error);
        Assert.Contains(JsonNode.Parse(removed.Out)!["deletes"]!.AsArray(), d => (string)d! == "Components/Account/Pages/Login.razor");
        Assert.False(File.Exists(Path.Combine(_work, "Components", "Account", "Pages", "Login.razor")));
        Assert.True(File.Exists(Path.Combine(_work, "Data", "ApplicationDbContext.cs")));
        var program = Read("Program.cs");
        Assert.DoesNotContain("AddIdentityCore", program);
        Assert.Contains("AddDbContext<ApplicationDbContext>", program);
        Assert.Contains("<RouteView RouteData=\"routeData\"", Read("Components/Routes.razor"));
        Assert.DoesNotContain("<AccountMenu />", Read("Components/Layout/MainLayout.razor"));
        Assert.Contains("RequireRole(\"Admin\")", Read("Security/Policies.cs"));

        var entra = Izzy(null, "auth", "add", "entra", "--tenant-id", "contoso.onmicrosoft.com", "--client-id", "11111111-2222-3333-4444-555555555555");
        Assert.True(entra.Exit == 0, entra.Error);
        Assert.Contains(".AddMicrosoftIdentityWebApp(", Read("Program.cs"));
    }

    [Fact]
    public void A_new_app_signs_in_with_an_OpenID_Connect_provider()
    {
        const string secret = "kc-s3cr3t";
        var made = Izzy(secret, "new", "starter", "blazor", "-o", ".", "-n", "Portal", "--interactivity", "Auto", "--auth", "oidc",
            "--authority", "https://id.example.com/realms/portal", "--client-id", "portal", "--client-secret-stdin", "--no-restore");
        Assert.True(made.Exit == 0, made.Error);
        Assert.Contains("https://localhost:", made.Out);
        Assert.Contains("/signin-oidc", made.Out);
        var program = Read("Portal/Program.cs");
        Assert.Contains(".AddOpenIdConnect(OpenIdConnectDefaults.AuthenticationScheme, oidcOptions =>", program);
        Assert.Contains("builder.Services.ConfigureCookieOidc(", program);
        Assert.Contains(".AddAuthenticationStateSerialization()", program);
        Assert.Contains("app.MapGroup(\"/authentication\").MapLoginAndLogout();", program);
        Assert.Contains("AddAuthenticationStateDeserialization()", Read("Portal.Client/Program.cs"));
        Assert.True(File.Exists(Path.Combine(_work, "Portal", "Authentication", "CookieOidcRefresher.cs")));
        Assert.True(File.Exists(Path.Combine(_work, "Portal.Client", "RedirectToLogin.razor")));
        Assert.Contains("action=\"authentication/logout\"", Read("Portal/Components/Layout/AccountMenu.razor"));
        Assert.False(Directory.Exists(Path.Combine(_work, "Portal", "Components", "Account")));
        var settings = Read("Portal/appsettings.json");
        Assert.Contains("\"Authority\": \"https://id.example.com/realms/portal\"", settings);
        Assert.DoesNotContain(secret, settings);
        Assert.Equal(secret, (string)JsonNode.Parse(File.ReadAllText(Directory.GetFiles(_secrets, "secrets.json", SearchOption.AllDirectories).Single()))!["Authentication:Oidc:ClientSecret"]!);
    }

    [AccountFact]
    public void A_policy_puts_a_page_and_its_nav_link_behind_a_role_on_the_server_and_in_the_browser()
    {
        Assert.Equal(0, Izzy(null, "new", "starter", "blazor", "-o", ".", "-n", "Shop", "--interactivity", "Auto", "--auth", "individual", "--no-restore").Exit);
        var policy = Izzy(null, "policy", "add", "Admin", "--role", "Admin");
        Assert.True(policy.Exit == 0, policy.Error);
        // In the .Client project, registered by both, so a page or link in the browser checks the same rule.
        Assert.Contains("options.AddPolicy(Admin, policy => policy.RequireRole(\"Admin\"));", Read("Shop.Client/Security/Policies.cs"));
        Assert.Contains("builder.Services.AddAuthorization(options => options.AddAppPolicies());", Read("Shop/Program.cs"));
        Assert.Contains(".AddRoles<IdentityRole>()", Read("Shop/Program.cs"));
        Assert.Contains("builder.Services.AddAuthorizationCore(options => options.AddAppPolicies());", Read("Shop.Client/Program.cs"));
        Assert.Contains("@using Shop.Client.Security", Read("Shop/Components/_Imports.razor"));

        var page = Izzy(null, "add", "page", "--name", "Reports", "--mode", "auto", "--access", "admin", "--nav");
        Assert.True(page.Exit == 0, page.Error);
        Assert.Contains("@attribute [Authorize(Policy = Policies.Admin)]", Read("Shop.Client/Pages/Reports.razor"));
        // alpha.32's NavItem has no Policy: the link goes in without it, and izzy says so.
        if (Read("Shop/Shop.csproj").Contains("Include=\"IzzyBlazor\" Version=\"0.1.0-alpha.32\"", StringComparison.Ordinal))
        {
            Assert.Contains("<NavItem Href=\"reports\" Icon=\"Lucide.File\">Reports</NavItem>", Read("Shop/Components/Layout/MainLayout.razor"));
            Assert.Contains("has no NavItem Policy", page.Error);
        }
        else Assert.Contains("<NavItem Href=\"reports\" Icon=\"Lucide.File\" Policy=\"@Policies.Admin\">Reports</NavItem>", Read("Shop/Components/Layout/MainLayout.razor"));
        var unknown = Izzy(null, "add", "page", "--name", "Sales", "--access", "Sales");
        Assert.Equal(1, unknown.Exit);
        Assert.Contains("one of its policies: Admin", unknown.Error);

        var described = JsonNode.Parse(Izzy(null, "auth", "--json").Out)!;
        var admin = described["policies"]!.AsArray().Single()!;
        Assert.Equal("Admin", (string)admin["name"]!);
        Assert.Equal(["Admin"], admin["roles"]!.AsArray().Select(r => (string)r!));
        Assert.True((bool)described["policiesFile"]!["client"]!);
        Assert.Equal(["confirm-email-no-sender"], described["warningsDetail"]!.AsArray().Select(w => (string?)w!["id"]));
    }

    [AccountFact]
    public void A_policy_is_changed_renamed_and_removed_once_no_page_asks_for_it()
    {
        Assert.Equal(0, Izzy(null, "new", "starter", "blazor", "-o", ".", "-n", "Shop", "--auth", "individual", "--no-restore").Exit);
        Assert.Equal(0, Izzy(null, "policy", "add", "Admin", "--role", "Admin").Exit);
        Assert.Equal(0, Izzy(null, "add", "page", "--name", "Reports", "--access", "Admin", "--nav").Exit);

        // Where it's used: the page behind it, with its route, and the nav link; policy add's form with the roles.
        var listed = JsonNode.Parse(Izzy(null, "policy", "--json").Out)!;
        var uses = listed["policies"]![0]!["uses"]!.AsArray();
        Assert.Contains(uses, u => (string)u!["kind"]! == "page" && (string)u["route"]! == "/reports" && ((string)u["path"]!).EndsWith("Reports.razor", StringComparison.Ordinal));
        Assert.Equal(["Admin"], listed["roles"]!.AsArray().Select(r => (string)r!["name"]!));
        var form = JsonNode.Parse(Izzy(null, "policy", "add", "--help", "--json").Out)!["parameters"]!["properties"]!;
        Assert.Equal(["Admin"], form["Role"]!["items"]!["x-suggestions"]!.AsArray().Select(r => (string)r!));
        Assert.Equal("boolean", (string)form["Authenticated"]!["type"]!);

        // The rule replaced, and the description izzy wrote follows it.
        var set = Izzy(null, "policy", "set", "admin", "--role", "Admin", "--role", "Owner");
        Assert.True(set.Exit == 0, set.Error);
        var policies = Read("Security/Policies.cs");
        Assert.Contains("options.AddPolicy(Admin, policy => policy.RequireRole(\"Admin\", \"Owner\"));", policies);
        Assert.Contains("/// <summary>People with the Admin or Owner role.</summary>", policies);
        Assert.Equal(0, Izzy(null, "policy", "set", "Admin", "--authenticated", "true", "--role", "Owner").Exit);
        Assert.Contains(".RequireAuthenticatedUser()", Read("Security/Policies.cs"));

        // A new name everywhere the app names it.
        var renamed = Izzy(null, "policy", "rename", "Admin", "--to", "Managers");
        Assert.True(renamed.Exit == 0, renamed.Error);
        Assert.Contains("public const string Managers = nameof(Managers);", Read("Security/Policies.cs"));
        Assert.Contains("options.AddPolicy(Managers, policy => policy", Read("Security/Policies.cs"));
        Assert.Contains("@attribute [Authorize(Policy = Policies.Managers)]", Read("Components/Pages/Reports.razor"));

        // Refused while the page asks for it, with the places; then gone.
        var refused = Izzy(null, "policy", "remove", "Managers", "--json");
        Assert.Equal(7, refused.Exit);
        Assert.Contains(JsonNode.Parse(refused.Out)!["uses"]!.AsArray(), u => (string)u!["kind"]! == "page");
        Assert.Equal(0, Izzy(null, "set", "Components/Pages/Reports.razor", "--access", "Authenticated").Exit);
        var removed = Izzy(null, "policy", "remove", "Managers");
        Assert.True(removed.Exit == 0, removed.Error);
        Assert.DoesNotContain("Managers", Read("Security/Policies.cs"));
        Assert.DoesNotContain("Policies.Managers", Read("Components/Layout/MainLayout.razor"));
    }

    // The Users page is Pro: its files are in the private catalog.
    [AccountFact]
    public void A_new_app_has_a_Users_page_whose_roles_follow_the_policies()
    {
        var made = Izzy(null, "new", "starter", "blazor", "-o", ".", "-n", "Shop", "--auth", "individual", "--users", "--admin", "owner@example.com", "--no-restore");
        Assert.True(made.Exit == 0, made.Error);
        Assert.Contains("@attribute [Authorize(Policy = Policies.ManageUsers)]", Read("Components/Pages/Admin/Users.razor"));
        Assert.Contains("options.AddPolicy(ManageUsers, policy => policy.RequireRole(\"Admin\"));", Read("Security/Policies.cs"));
        var program = Read("Program.cs");
        // After AddRoles, which would replace it; then the invites' token provider.
        Assert.Matches(@"\.AddRoles<IdentityRole>\(\)[^;]*\.AddClaimsPrincipalFactory<ConfiguredAdminsClaimsPrincipalFactory>\(\)[^;]*\.AddTokenProvider<InviteTokenProvider>\(InviteTokenProvider\.Name\);", program);
        Assert.Contains("builder.Services.AddScoped<UserAdmin>();", program);
        // It takes the place of the starter's name claim factory, and adds the name claim itself.
        Assert.DoesNotContain("NameClaimsPrincipalFactory", program);
        Assert.Equal("owner@example.com", (string)JsonNode.Parse(Read("appsettings.json"))!["Users"]!["Admins"]!);
        Assert.Contains("<NavItem Href=\"admin/users\" Icon=\"Lucide.Users\"", Read("Components/Layout/MainLayout.razor"));

        // A policy's role is one the page can give.
        Assert.Equal(0, Izzy(null, "policy", "add", "EditPosts", "--role", "Editor").Exit);
        Assert.Contains("public static IReadOnlyList<string> All { get; } = [Admin, Editor];", Read("Security/Roles.cs"));

        // The first Admin of an app that sends no email: confirmed and given the role in the database.
        Cli.Database.UseSystemSqlite();
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(_work, "Data", "app.db")};Pooling=False"))
        {
            db.Open();
            using var insert = db.CreateCommand();
            insert.CommandText = """
                INSERT INTO AspNetUsers (Id, UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount)
                VALUES ('u1', 'owner@example.com', 'OWNER@EXAMPLE.COM', 'owner@example.com', 'OWNER@EXAMPLE.COM', 0, 0, 0, 1, 0)
                """;
            insert.ExecuteNonQuery();
        }
        var set = Izzy(null, "user", "set", "Owner@example.com", "--confirm-email", "--role", "admin", "--json");
        Assert.True(set.Exit == 0, set.Error);
        var changed = JsonNode.Parse(set.Out)!;
        Assert.True((bool)changed["emailConfirmed"]!);
        Assert.Equal(["Admin"], changed["rolesGiven"]!.AsArray().Select(r => (string)r!));
        Assert.Contains("has the Admin role already", Izzy(null, "user", "set", "owner@example.com", "--role", "Admin").Out);
        // The accounts as Configure lists them, with the roles user set gives.
        var listed = JsonNode.Parse(Izzy(null, "user", "--json").Out)!;
        var owner = listed["users"]!.AsArray().Single()!;
        Assert.True((bool)owner["confirmed"]!);
        Assert.Equal(["Admin"], owner["roles"]!.AsArray().Select(r => (string)r!));
        Assert.Equal(["Admin", "Editor"], listed["roles"]!.AsArray().Select(r => (string)r!["name"]!));

        // Run again, nothing changes; an app logging in elsewhere is refused.
        Assert.Contains("Nothing to change", Izzy(null, "add", "page", "users").Out);
        // The mode is the app's for good: the other one's pages would answer the same address.
        var switched = Izzy(null, "add", "page", "users", "--mode", "pages");
        Assert.Equal(1, switched.Exit);
        Assert.Contains("izzy doesn't switch modes", switched.Error);
        Assert.Equal(0, Izzy(null, "new", "starter", "blazor", "-o", Beside("Portal"), "-n", "Portal", "--auth", "oidc", "--no-restore").Exit);
        var refused = Izzy(null, "add", "page", "users", "--project", Beside("Portal"));
        Assert.Equal(1, refused.Exit);
        Assert.Contains("The Users page is for Individual accounts", refused.Error);

        // A help desk manages users beside Admin, keeping the app's policy; without Admin it's refused.
        foreach (var (app, roles, exit) in new[] { ("Desk", new[] { "Admin", "Support" }, 0), ("Help", new[] { "Support" }, 1) })
        {
            Assert.Equal(0, Izzy(null, "new", "starter", "blazor", "-o", Beside(app), "-n", app, "--auth", "individual", "--no-restore").Exit);
            Assert.Equal(0, Izzy(null, ["policy", "add", "ManageUsers", .. roles.SelectMany(r => new[] { "--role", r }), "--project", Beside(app)]).Exit);
            var added = Izzy(null, "add", "page", "users", "--project", Beside(app));
            Assert.True(added.Exit == exit, added.Error);
        }
        Assert.Contains("\"Support\"", File.ReadAllText(Path.Combine(Beside("Desk"), "Security", "Policies.cs")));
        Assert.Contains("@attribute [Authorize(Policy = Policies.ManageUsers)]", File.ReadAllText(Path.Combine(Beside("Desk"), "Components", "Pages", "Admin", "Users.razor")));
        Assert.Contains("add the Admin role", Izzy(null, "add", "page", "users", "--project", Beside("Help")).Error);

        // An IDE's Add page asks before the click: whether the template fits, whether the app has it, and who may open it.
        JsonNode Template(string project) => JsonNode.Parse(Izzy(null, "add", "page", "users", "--help", "--json", "--project", project).Out)!;
        var has = Template(".");
        Assert.Equal((true, "Grid", "/admin/users"), ((bool)has["fits"]!, (string)has["has"]![0]!["mode"]!, (string)has["has"]![0]!["route"]!));
        Assert.Equal("admin", (string)has["parameters"]!["properties"]!["Admins"]!["x-option"]!);
        Assert.Equal(["Admin", "Support"], Template(Beside("Desk"))["access"]!["roles"]!.AsArray().Select(r => (string)r!));
        var portal = Template(Beside("Portal"));
        Assert.False((bool)portal["fits"]!);
        Assert.Contains("The Users page is for Individual accounts", (string)portal["reason"]!);
        Assert.Contains("individual-accounts", portal["missing"]!.AsArray().Select(r => (string)r!));
    }

    [Fact]
    public void Identity_emails_go_through_an_SMTP_server_whose_password_is_in_user_secrets()
    {
        Assert.Equal(0, Izzy(null, "new", "starter", "blazor", "-o", ".", "-n", "Shop", "--auth", "individual", "--no-restore").Exit);
        const string password = "re_s3cr3t";
        var added = Izzy(password, "email", "add", "smtp", "--host", "smtp.example.com", "--from", "noreply@example.com", "--user", "resend", "--password-stdin", "--json");
        Assert.True(added.Exit == 0, added.Error);
        Assert.DoesNotContain(password, added.Out);
        var program = Read("Program.cs");
        Assert.Contains("builder.Services.AddSingleton<IEmailSender<ApplicationUser>, IdentityEmailSender>();", program);
        Assert.Contains("builder.Services.AddSingleton<EmailSender>();", program);
        Assert.Contains("Include=\"MailKit\"", Read("Shop.csproj"));
        // The page after Register shows the link only while email goes to the log.
        Assert.Contains("EmailSender is IdentityEmailSender { ShowsLinks: true }", Read("Components/Account/Pages/RegisterConfirmation.razor"));
        var email = JsonNode.Parse(Read("appsettings.json"))!["Email"]!;
        Assert.Equal("smtp.example.com", (string)email["Host"]!);
        Assert.Equal("Shop", (string)email["FromName"]!);
        Assert.Null(email["Password"]);
        var secrets = Directory.GetFiles(_secrets, "secrets.json", SearchOption.AllDirectories).Single();
        Assert.Equal(password, (string)JsonNode.Parse(File.ReadAllText(secrets))!["Email:Password"]!);

        var described = JsonNode.Parse(Izzy(null, "email", "--json").Out)!;
        Assert.Equal("smtp", (string)described["provider"]!);
        Assert.True((bool)described["identity"]!["throughEmailSender"]!);
        Assert.True((bool)described["password"]!["set"]!);
        Assert.Equal(["mailpit", "resend", "sendgrid", "other"], described["settings"]!["x-presets"]!.AsArray().Select(p => (string)p!["id"]!));
        Assert.Contains("already sends email", Izzy(null, "email", "add", "smtp").Error);
    }

    [Fact]
    public void A_warning_names_the_command_that_fixes_it_and_the_fix_clears_it()
    {
        Assert.Equal(0, Izzy(null, "new", "starter", "blazor", "-o", ".", "-n", "Shop", "--auth", "individual", "--no-restore").Exit);
        // An app that lost the proxy's headers, and a page still on <PageTitle>.
        var program = Read("Program.cs");
        File.WriteAllText(Path.Combine(_work, "Program.cs"), Regex.Replace(program, @"// Behind a proxy[\s\S]*?app\.UseAuthorization\(\);\n", "var app = builder.Build();\n"));
        File.WriteAllText(Path.Combine(_work, "Components", "Pages", "Old.razor"), "@page \"/old\"\n\n<PageTitle>Old page</PageTitle>\n");

        foreach (var (service, id) in new[] { ("auth", "forwarded-headers"), ("app", "page-titles") })
        {
            var detail = JsonNode.Parse(Izzy(null, service, "--json").Out)!["warningsDetail"]!.AsArray().Single(w => (string?)w!["id"] == id)!;
            var fix = detail["fix"]!["args"]!.AsArray().Select(a => (string)a!).ToArray();
            var applied = Izzy(null, fix);
            Assert.True(applied.Exit == 0, applied.Error);
            Assert.DoesNotContain(JsonNode.Parse(Izzy(null, service, "--json").Out)!["warningsDetail"]!.AsArray(), w => (string?)w!["id"] == id);
        }
        Assert.Contains("app.UseForwardedHeaders();", Read("Program.cs"));
        Assert.Contains("<AppTitle>Old page</AppTitle>", Read("Components/Pages/Old.razor"));
    }

    [Fact]
    public void A_page_under_a_folder_that_asks_for_login_opens_to_everyone_on_its_own()
    {
        Assert.Equal(0, Izzy(null, "new", "starter", "blazor", "-o", ".", "-n", "Shop", "--auth", "individual", "--no-restore").Exit);
        JsonNode Access(string path) => JsonNode.Parse(Izzy(null, "routes", "--json").Out)!["pages"]!.AsArray().Single(p => (string)p!["path"]! == path)!["access"]!;
        const string page = "Components/Account/Pages/Manage/Email.razor";
        Assert.Equal("authenticated", (string)Access(page)["kind"]!);
        Assert.Equal("Components/Account/Pages/Manage/_Imports.razor", (string)Access(page)["from"]!);

        var set = Izzy(null, "set", page, "--access", "Everyone");
        Assert.True(set.Exit == 0, set.Error);
        Assert.Contains("@attribute [AllowAnonymous]", Read(page));
        Assert.Equal("everyone", (string)Access(page)["kind"]!);
    }

    [Fact]
    public void Accounts_with_no_passwords_log_in_by_email_once_the_app_sends_it()
    {
        Assert.Equal(0, Izzy(null, "new", "starter", "blazor", "-o", ".", "-n", "Shop", "--no-restore").Exit);
        var accounts = Izzy(null, "auth", "add", "individual", "--passwords", "false");
        Assert.True(accounts.Exit == 0, accounts.Error);
        // The email's link and code in place of passwords: no password or two-factor pages, and the links' table.
        Assert.Contains("Email me a login link", Read("Components/Account/Pages/Login.razor"));
        Assert.True(File.Exists(Path.Combine(_work, "Components", "Account", "Pages", "LoginLink.razor")));
        Assert.False(File.Exists(Path.Combine(_work, "Components", "Account", "Pages", "Register.razor")));
        Assert.False(File.Exists(Path.Combine(_work, "Components", "Account", "Pages", "Manage", "ChangePassword.razor")));
        Assert.True(File.Exists(Path.Combine(_work, "Data", "Migrations", "00000000000001_AddSignInLinks.cs")));
        var program = Read("Program.cs");
        Assert.Contains("builder.Services.AddScoped<SignInLinks>();", program);
        Assert.Contains("app.UseRateLimiter();", program);
        Assert.DoesNotContain("options.Password.RequiredLength", program);

        // Until it sends email, izzy auth says nobody can log in outside Development.
        var described = JsonNode.Parse(Izzy(null, "auth", "--json").Out)!;
        Assert.False((bool)described["individual"]!["passwords"]!);
        Assert.True((bool)described["individual"]!["registration"]!);
        Assert.Contains(described["warnings"]!.AsArray(), w => ((string)w!).Contains("no email sender", StringComparison.Ordinal));
        var mail = Izzy(null, "email", "add", "smtp");
        Assert.True(mail.Exit == 0, mail.Error);
        Assert.Contains(", ISignInEmailSender", Read("Components/Account/IdentityEmailSender.cs"));
        Assert.Contains("EmailSender is IdentityEmailSender { ShowsLinks: true }", Read("Components/Account/Pages/Login.razor"));
        Assert.Empty(JsonNode.Parse(Izzy(null, "auth", "--json").Out)!["warnings"]!.AsArray());

        // Chosen when the accounts are added.
        var passwords = Izzy(null, "auth", "add", "individual", "--passwords", "true");
        Assert.Equal(1, passwords.Exit);
        Assert.Contains("log in by email", passwords.Error);
    }

    [Fact]
    public void An_app_without_Register_gets_its_first_Admin_from_user_add()
    {
        Assert.Equal(0, Izzy(null, "new", "starter", "blazor", "-o", ".", "-n", "Shop", "--auth", "individual", "--registration", "false", "--no-restore").Exit);
        Assert.Equal(0, Izzy(null, "policy", "add", "Admins", "--role", "Admin").Exit);
        // There's no Register page to make the account with: user set says what does.
        Assert.Contains("izzy user add owner@example.com", Izzy(null, "user", "set", "owner@example.com", "--role", "Admin").Error);

        var added = Izzy(null, "user", "add", "Owner@example.com", "--role", "admin", "--json");
        Assert.True(added.Exit == 0, added.Error);
        var made = JsonNode.Parse(added.Out)!;
        Assert.Equal(["Admin"], made["rolesGiven"]!.AsArray().Select(r => (string)r!));
        Assert.Contains("/Account/ResetPassword?userId=", (string)made["passwordLink"]!);
        // The user class's own columns as Register fills them: Created starts at now.
        Assert.StartsWith(DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), (string)made["filled"]!["Created"]!);
        // In the database as the app reads it: confirmed, with the role.
        var owner = JsonNode.Parse(Izzy(null, "user", "--json").Out)!["users"]!.AsArray().Single()!;
        Assert.Equal("Owner@example.com", (string)owner["email"]!);
        Assert.True((bool)owner["confirmed"]!);
        Assert.Equal(["Admin"], owner["roles"]!.AsArray().Select(r => (string)r!));
        Assert.Contains("has an account already", Izzy(null, "user", "add", "owner@example.com").Error);

        // The only Admin keeps the role; once a second account has it, the first can give it up.
        Assert.Contains("only account with the Admin role", Izzy(null, "user", "set", "owner@example.com", "--remove-role", "Admin").Error);
        Assert.Equal(0, Izzy(null, "user", "add", "second@example.com", "--role", "Admin").Exit);
        var removed = Izzy(null, "user", "set", "owner@example.com", "--remove-role", "Admin", "--json");
        Assert.True(removed.Exit == 0, removed.Error);
        Assert.Equal(["Admin"], JsonNode.Parse(removed.Out)!["rolesRemoved"]!.AsArray().Select(r => (string)r!));
        var after = JsonNode.Parse(Izzy(null, "user", "--json").Out)!["users"]!.AsArray();
        Assert.Empty(after.Single(u => (string)u!["email"]! == "Owner@example.com")!["roles"]!.AsArray());
    }

    // A second app goes beside the first: izzy new refuses a folder inside a project's folder.
    string Beside(string app) => Path.Combine(_work + "-apps", app);

    public void Dispose()
    {
        foreach (var folder in new[] { _work, _work + "-apps", _secrets })
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
