using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;

namespace IzzyBlazor.Cli;

/// <summary>
/// The app's login (izzy new --auth, auth add, izzy auth): Individual accounts (ASP.NET Core Identity, with
/// Google, Microsoft and GitHub logins on top), Microsoft Entra ID (Microsoft.Identity.Web) or any OpenID Connect
/// provider. Every one keeps tokens on the server and gives the browser a cookie. IDs go to appsettings.json, a
/// client secret to the project's user secrets, never into the repo.
/// </summary>
static partial class Auth
{
    /// <summary>A way to log in: its id (as auth add names it), title, kind, package, Program.cs call and where it's registered.</summary>
    public sealed record Provider(string Id, string Title, string Kind, string? Package, string Method, string? Callback, string RegisterAt, string? Section);

    public static readonly Provider[] Providers =
    [
        new("individual", "Individual accounts", "individual", null, "AddIdentityCore", null, "", null),
        new("google", "Google", "external", "Microsoft.AspNetCore.Authentication.Google", "AddGoogle", "/signin-google", "https://console.cloud.google.com/apis/credentials (an OAuth client ID, type Web application)", "Authentication:Google"),
        new("microsoft", "Microsoft account", "external", "Microsoft.AspNetCore.Authentication.MicrosoftAccount", "AddMicrosoftAccount", "/signin-microsoft", "https://entra.microsoft.com, App registrations (accounts in any organizational directory and personal Microsoft accounts, platform Web)", "Authentication:Microsoft"),
        new("github", "GitHub", "external", "AspNet.Security.OAuth.GitHub", "AddGitHub", "/signin-github", "https://github.com/settings/developers (an OAuth app)", "Authentication:GitHub"),
        new("entra", "Microsoft Entra ID", "entra", "Microsoft.Identity.Web", "AddMicrosoftIdentityWebApp", "/signin-oidc", "https://entra.microsoft.com, App registrations (accounts in this organizational directory only, platform Web)", "AzureAd"),
        new("oidc", "OpenID Connect", "oidc", "Microsoft.AspNetCore.Authentication.OpenIdConnect", "AddOpenIdConnect", "/signin-oidc", "your provider's admin console (Auth0, Okta, Keycloak: a web app or confidential client using the authorization code flow)", "Authentication:Oidc"),
    ];

    public static Provider Find(string id) =>
        Providers.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
        ?? throw new UsageException($"izzy auth add takes {string.Join(", ", Providers.Select(p => p.Id))}, not \"{id}\".");

    /// <summary>A setting of a provider: its name in the schema, its option, title, what it says and its key in configuration.</summary>
    public sealed record Field(string Provider, string Name, string Option, string Title, string Description, string? Key, bool Secret = false, string Type = "string", string? Default = null, bool ReadOnly = false, string? Placeholder = null)
    {
        /// <summary>Whether the app has a value of its own: set, and not the placeholder izzy wrote so the app runs.</summary>
        public bool IsSet(string? value) => !string.IsNullOrEmpty(value) && value != Placeholder;
    }

    public static readonly Field[] Fields =
    [
        new("individual", "Registration", "registration", "Let people register", "Whether people can make their own accounts (Register). Off for an app whose accounts are made for people, such as by invite. Chosen when the accounts are added.", null, Type: "boolean", Default: "true"),
        new("individual", "Passwords", "passwords", "Passwords", "People log in with a password. Off: no passwords; they log in with a link or code emailed to them, a passkey, or a login such as Google, and the first login makes the account when people can register. Chosen when the accounts are added.", null, Type: "boolean", Default: "true"),
        new("individual", "ConfirmEmail", "confirm-email", "Confirm email before login", "People confirm their email address before they can log in (RequireConfirmedAccount in Program.cs).", null, Type: "boolean", Default: "true"),
        new("individual", "TwoFactor", "two-factor", "Two-factor authentication", "Links the pages where people turn on an authenticator app and recovery codes.", null, Type: "boolean", Default: "true"),
        new("individual", "Passkeys", "passkeys", "Passkeys", "People log in with a passkey (Identity schema version 3, as .NET 10's template has it). Always on.", null, Type: "boolean", Default: "true", ReadOnly: true),
        .. External("google", "Google"), .. External("microsoft", "Microsoft"), .. External("github", "GitHub"),
        new("entra", "Instance", "instance", "Instance", "The Microsoft identity platform's address: https://login.microsoftonline.com/ for the public cloud.", "AzureAd:Instance", Default: "https://login.microsoftonline.com/"),
        new("entra", "TenantId", "tenant-id", "Directory (tenant) ID", "The directory (tenant) ID from the app registration's overview, or your domain, such as contoso.onmicrosoft.com.", "AzureAd:TenantId", Placeholder: "22222222-2222-2222-2222-222222222222"),
        new("entra", "ClientId", "client-id", "Application (client) ID", "The application (client) ID from the app registration's overview.", "AzureAd:ClientId", Placeholder: "11111111-1111-1111-11111111111111111"),
        new("entra", "CallbackPath", "callback-path", "Redirect path", "The path of the redirect URI the registration has, after the app's address.", "AzureAd:CallbackPath", Default: "/signin-oidc"),
        new("entra", "ClientSecret", "client-secret", "Client secret", "A client secret from the registration's Certificates & secrets. It goes to the project's user secrets on this machine, never into appsettings.json; --client-secret-stdin reads it. Without one, login takes the ID token from the authorization endpoint, which the registration must allow (ID tokens, under Authentication).", "AzureAd:ClientSecret", Secret: true),
        new("oidc", "Authority", "authority", "Authority", "The provider's address, where /.well-known/openid-configuration is: https://example.auth0.com/, https://example.okta.com/oauth2/default or https://keycloak.example.com/realms/app.", "Authentication:Oidc:Authority", Placeholder: "https://your-provider.example.com/"),
        new("oidc", "ClientId", "client-id", "Client ID", "The client ID the provider gave the app.", "Authentication:Oidc:ClientId", Placeholder: "your-client-id"),
        new("oidc", "Scope", "scope", "More scopes", "Scopes to ask for beside openid, profile and offline_access, separated by spaces, such as email or an API's scope.", "Authentication:Oidc:Scope"),
        new("oidc", "ClientSecret", "client-secret", "Client secret", "The client secret the provider gave the app. It goes to the project's user secrets on this machine, never into appsettings.json; --client-secret-stdin reads it. A public client has none.", "Authentication:Oidc:ClientSecret", Secret: true),
    ];

    static Field[] External(string id, string section) =>
    [
        new(id, "ClientId", "client-id", "Client ID", $"The client ID {Title(id)} gave the app.", $"Authentication:{section}:ClientId", Placeholder: "your-client-id"),
        new(id, "ClientSecret", "client-secret", "Client secret", $"The client secret {Title(id)} gave the app. It goes to the project's user secrets on this machine, never into appsettings.json; --client-secret-stdin reads it.", $"Authentication:{section}:ClientSecret", Secret: true),
    ];

    static string Title(string id) => id switch { "google" => "Google", "microsoft" => "Microsoft", "github" => "GitHub", _ => id };

    // ---------------------------------------------------------------- What the app has

    /// <summary>The app's login as it is.</summary>
    public sealed record State
    {
        public required ProjectInfo Project { get; init; }
        public required string ProgramCs { get; init; }
        public required string Program { get; init; }
        public required string Csproj { get; init; }
        public bool Individual { get; init; }
        public bool Entra { get; init; }
        public bool Oidc { get; init; }
        public required List<string> External { get; init; }
        public bool? ConfirmEmail { get; init; }
        public bool Registration { get; init; }
        public bool TwoFactor { get; init; }
        public bool Passkeys { get; init; }
        /// <summary>Whether the accounts log in by email with no passwords (Components/Account/SignInLinks.cs).</summary>
        public bool EmailLogin { get; init; }
        public bool ForwardedHeaders { get; init; }
        public bool UsesServer { get; init; }
        public bool UsesWebAssembly { get; init; }
        public bool Serialization { get; init; }
        public string? SecretsId { get; init; }
        public string? SecretsPath { get; init; }
        public string? SecretsRoot { get; init; }
        /// <summary>Each field's value as the app reads it in Development, by configuration key; never a secret.</summary>
        public required Dictionary<string, string?> Values { get; init; }
        /// <summary>The secret keys user secrets has.</summary>
        public required HashSet<string> SecretsSet { get; init; }
        public string? DevUrl { get; init; }
        public required List<string> Warnings { get; init; }

        public List<string> Active => [.. Individual ? ["individual"] : Array.Empty<string>(), .. External, .. Entra ? ["entra"] : Array.Empty<string>(), .. Oidc && !Entra ? ["oidc"] : Array.Empty<string>()];
    }

    public static State Read(ProjectInfo project, string? secretsRoot)
    {
        var host = project.Host;
        var programCs = host + "Program.cs";
        var program = project.ReadFile(programCs) ?? throw new UsageException($"{programCs} isn't there, so izzy can't tell how the app logs people in.");
        var csproj = host + project.Name + ".csproj";
        var csprojText = project.ReadFile(csproj) ?? "";
        var individual = Regex.IsMatch(program, @"\b(AddIdentityCore|AddIdentity|AddDefaultIdentity)\s*<");
        var entra = program.Contains("AddMicrosoftIdentityWebApp(", StringComparison.Ordinal);
        var oidc = !entra && program.Contains("AddOpenIdConnect(", StringComparison.Ordinal);
        var external = Providers.Where(p => p.Kind == "external" && Regex.IsMatch(program, $@"\.{p.Method}\s*\(")).Select(p => p.Id).ToList();
        var confirm = Regex.Match(program, @"RequireConfirmedAccount\s*=\s*(?<v>true|false)") is { Success: true } c ? c.Groups["v"].Value == "true" : (bool?)null;
        var nav = project.ReadFile(host + "Components/Account/Shared/ManageNavMenu.razor");
        var secretsId = Regex.Match(csprojText, @"<UserSecretsId>\s*(?<id>[^<]+?)\s*</UserSecretsId>") is { Success: true } idMatch ? idMatch.Groups["id"].Value : null;
        var secretsPath = secretsId is null ? null : Database.SecretsPath(secretsId, secretsRoot);
        var warnings = new List<string>();

        // The values as the app reads them in Development: appsettings.json, its Development file, then user secrets.
        var folder = Path.GetFullPath(Path.Combine(project.Directory!, host));
        var builder = new ConfigurationBuilder();
        if (Directory.Exists(folder))
        {
            builder.AddJsonFile(new PhysicalFileProvider(folder), "appsettings.json", optional: true, reloadOnChange: false);
            builder.AddJsonFile(new PhysicalFileProvider(folder), "appsettings.Development.json", optional: true, reloadOnChange: false);
        }
        IConfigurationRoot config;
        try { config = builder.Build(); }
        catch (Exception e) when (e is FormatException or InvalidDataException or System.Text.Json.JsonException)
        {
            throw new UsageException($"A settings file of the app's isn't valid JSON: {e.InnerException?.Message ?? e.Message} Fix it, then run izzy again.");
        }
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var secretsSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in Fields.Where(f => f.Key is not null))
        {
            if (field.Secret)
            {
                if (Secrets.Has(secretsPath, field.Key!)) secretsSet.Add(field.Key!);
                if (!string.IsNullOrEmpty(config[field.Key!]))
                    warnings.Add($"{host}appsettings.json (or its Development file) has {field.Key}: anyone with the code has it. izzy auth add {field.Provider} --client-secret-stdin moves it to user secrets; take it out of the file, and if it was ever committed, make a new secret.");
                continue;
            }
            values[field.Key!] = config[field.Key!];
        }

        var state = new State
        {
            Project = project, ProgramCs = programCs, Program = program, Csproj = csproj,
            Individual = individual, Entra = entra, Oidc = oidc, External = external, ConfirmEmail = confirm,
            // People make their own accounts: Register, or with no passwords, the first login by email.
            Registration = project.ReadFile(host + "Components/Account/Pages/Register.razor") is not null
                || (project.ReadFile(host + "Components/Account/SignInLinks.cs")?.Contains("userManager.CreateAsync(", StringComparison.Ordinal) ?? false),
            TwoFactor = nav?.Contains("Account/Manage/TwoFactorAuthentication", StringComparison.Ordinal) ?? individual,
            Passkeys = program.Contains("IdentitySchemaVersions.Version3", StringComparison.Ordinal),
            EmailLogin = individual && Regex.IsMatch(program, @"\bAdd\w+<\s*([\w.]+\.)?SignInLinks\s*>"),
            ForwardedHeaders = program.Contains("UseForwardedHeaders(", StringComparison.Ordinal),
            UsesServer = program.Contains("AddInteractiveServerComponents(", StringComparison.Ordinal),
            UsesWebAssembly = program.Contains("AddInteractiveWebAssemblyComponents(", StringComparison.Ordinal),
            Serialization = program.Contains("AddAuthenticationStateSerialization(", StringComparison.Ordinal),
            SecretsId = secretsId, SecretsPath = secretsPath, SecretsRoot = secretsRoot,
            Values = values, SecretsSet = secretsSet, DevUrl = DevUrl(project), Warnings = warnings,
        };

        // What's wrong or half done.
        if (individual && (entra || oidc))
            warnings.Add($"{programCs} adds Individual accounts and {(entra ? "Microsoft Entra ID" : "OpenID Connect")} as the app's login: izzy sets up one of them. Keep one.");
        foreach (var id in state.Active.Where(i => i is not "individual"))
        {
            foreach (var field in Fields.Where(f => f.Provider == id && f.Key is not null && !f.Secret && f.Default is null && f.Name is not "Scope"))
                if (!field.IsSet(values[field.Key!]))
                    warnings.Add($"{field.Key} {(string.IsNullOrEmpty(values[field.Key!]) ? "isn't set" : "is still izzy's placeholder")}, so logging in with {Find(id).Title} fails. izzy auth add {id} --{field.Option} <value> sets it.");
            var secret = Fields.First(f => f.Provider == id && f.Secret);
            if (!secretsSet.Contains(secret.Key!) && id is "google" or "microsoft" or "github")
                warnings.Add($"The {Find(id).Title} client secret isn't in this machine's user secrets ({secret.Key}). izzy auth add {id} --client-secret-stdin puts it there.");
        }
        if (state.Active.Count > 0 && !state.ForwardedHeaders)
            warnings.Add($"{programCs} has no UseForwardedHeaders: behind a proxy (Fly, Cloudflare, a load balancer) the redirect URI is http and login fails. izzy auth set --forwarded-headers adds it.");
        else if (state.Active.Count > 0 && UseAuthentication(program) is null)
            warnings.Add($"{programCs} has no app.UseAuthentication() after UseForwardedHeaders, so ASP.NET Core runs authentication first and, behind a proxy, login sees http: the redirect URI doesn't match. izzy auth set --forwarded-headers adds it.");
        else if (state.Active.Count > 0 && Code.ForwardedHeaders(program) is { } forwarded && forwarded.SpanStart > UseAuthentication(program))
            warnings.Add($"{programCs} calls app.UseAuthentication() before UseForwardedHeaders, so behind a proxy login sees http: the redirect URI doesn't match. izzy auth set --forwarded-headers moves UseForwardedHeaders first.");
        var noSender = Regex.IsMatch(program, @"\bAdd\w+<\s*IEmailSender<[^>]+>\s*,\s*([\w.]+\.)?IdentityNoOpEmailSender\s*>");
        if (state.EmailLogin && noSender)
            warnings.Add("The accounts log in by email, and the app has no email sender: in Development the Login page shows the link and code, but anywhere else nobody can log in. izzy email add smtp adds one.");
        // Identity's template shows the confirmation link on the page after Register while there's no sender, in production too.
        else if (individual && state.Registration && confirm is not false && noSender
            && project.ReadFile(host + "Components/Account/Pages/RegisterConfirmation.razor") is { } confirmation && confirmation.Contains("is IdentityNoOpEmailSender", StringComparison.Ordinal))
            warnings.Add("People confirm their email, and the app has no email sender: the page after Register shows the confirmation link wherever the app runs, so anyone can confirm an address that isn't theirs. izzy email add smtp adds one.");
        if (state.Active.Count > 0 && state.UsesWebAssembly && !state.Serialization)
            warnings.Add($"{programCs} has no AddAuthenticationStateSerialization, so components running in the browser don't know who logged in.");
        return state;
    }

    // The https address the app runs at in development (launchSettings.json), else its http one.
    static string? DevUrl(ProjectInfo project)
    {
        if (project.ReadFile(project.Host + "Properties/launchSettings.json") is not { } text) return null;
        try
        {
            var root = JsonNode.Parse(text, documentOptions: new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var urls = (root?["profiles"] as JsonObject ?? []).Select(p => (string?)p.Value?["applicationUrl"]).Where(u => u is not null)
                .SelectMany(u => u!.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToList();
            return (urls.FirstOrDefault(u => u.StartsWith("https:", StringComparison.OrdinalIgnoreCase)) ?? urls.FirstOrDefault())?.TrimEnd('/');
        }
        catch (System.Text.Json.JsonException) { return null; }
    }

    /// <summary>The redirect URIs to register for a provider, at the app's development address.</summary>
    public static List<string> RedirectUris(State state, Provider p)
    {
        var at = state.DevUrl ?? "https://localhost:<port>";
        var callback = p.Kind == "entra" ? state.Values.GetValueOrDefault("AzureAd:CallbackPath") ?? p.Callback : p.Callback;
        if (callback is null) return [];
        List<string> uris = [at + callback];
        if (p.Kind is "oidc" or "entra") uris.Add(at + "/signout-callback-oidc");
        return uris;
    }

    // ---------------------------------------------------------------- The settings, as JSON Schema

    /// <summary>auth add's settings: the providers as a multi-select, then each one's fields, its defaults the app's values.</summary>
    public static JsonObject Schema(State state)
    {
        JsonObject Of(Field f)
        {
            var o = new JsonObject { ["title"] = f.Title, ["type"] = f.Type, ["description"] = f.Description, ["x-option"] = f.Option };
            if (f.Secret)
            {
                o["writeOnly"] = true;
                o["x-secret"] = true;
                o["x-format"] = "password";
                o["x-has-value"] = state.SecretsSet.Contains(f.Key!);
                o["x-stdin"] = "client-secret-stdin";
                return o;
            }
            if (f.ReadOnly) o["readOnly"] = true;
            var value = f.Provider == "individual" ? f.Name switch
            {
                "Registration" => state.Individual ? (state.Registration ? "true" : "false") : f.Default,
                "Passwords" => state.Individual ? (state.EmailLogin ? "false" : "true") : f.Default,
                "ConfirmEmail" => state.ConfirmEmail is { } ce ? (ce ? "true" : "false") : f.Default,
                "TwoFactor" => state.Individual ? (state.TwoFactor ? "true" : "false") : f.Default,
                _ => f.Default,
            } : state.Values.GetValueOrDefault(f.Key!) is { Length: > 0 } v && f.IsSet(v) ? v : f.Default;
            if (value is not null) o["default"] = f.Type == "boolean" ? JsonValue.Create(value == "true") : JsonValue.Create(value);
            if (f.Provider == "individual" && state.Individual && (f.Name is "Registration" or "Passwords" || state.EmailLogin && f.Name is "ConfirmEmail" or "TwoFactor")) o["x-fixed"] = true;
            return o;
        }
        var properties = new JsonObject
        {
            ["Providers"] = new JsonObject
            {
                ["title"] = "Login", ["type"] = "array", ["uniqueItems"] = true,
                ["description"] = "How people log in. Google, Microsoft account and GitHub are logins on top of Individual accounts; Microsoft Entra ID and OpenID Connect replace them, one at a time.",
                ["items"] = new JsonObject
                {
                    ["type"] = "string",
                    ["enum"] = new JsonArray([.. Providers.Select(p => (JsonNode)p.Id)]),
                    ["x-enum-titles"] = new JsonArray([.. Providers.Select(p => (JsonNode)p.Title)]),
                },
                ["default"] = new JsonArray([.. state.Active.Select(a => (JsonNode)a)]),
                ["x-requires"] = new JsonObject { ["google"] = "individual", ["microsoft"] = "individual", ["github"] = "individual" },
                ["x-exclusive"] = new JsonArray(new JsonArray("individual", "entra", "oidc")),
            },
        };
        foreach (var p in Providers)
        {
            var fields = Fields.Where(f => f.Provider == p.Id).ToList();
            var required = fields.Where(f => !f.Secret && f.Default is null && f.Name is not "Scope").Select(f => (JsonNode)f.Name).ToArray();
            var o = new JsonObject
            {
                ["title"] = p.Title, ["type"] = "object", ["x-provider"] = p.Id,
                ["properties"] = new JsonObject([.. fields.Select(f => KeyValuePair.Create(f.Name, (JsonNode?)Of(f)))]),
            };
            if (required.Length > 0) o["required"] = new JsonArray(required);
            if (p.Callback is not null) o["x-redirect-uris"] = new JsonArray([.. RedirectUris(state, p).Select(u => (JsonNode)u)]);
            if (p.RegisterAt.Length > 0) o["x-register-at"] = p.RegisterAt;
            properties[Pascal(p.Id)] = o;
        }
        return new JsonObject
        {
            ["$schema"] = "https://json-schema.org/draft/2020-12/schema",
            ["type"] = "object",
            ["properties"] = properties,
            // Each provider's fields show when it's picked.
            ["allOf"] = new JsonArray([.. Providers.Select(p => (JsonNode)new JsonObject
            {
                ["if"] = new JsonObject { ["properties"] = new JsonObject { ["Providers"] = new JsonObject { ["contains"] = new JsonObject { ["const"] = p.Id } } } },
                ["else"] = new JsonObject { ["properties"] = new JsonObject { [Pascal(p.Id)] = false } },
            })]),
        };
    }

    public static string Pascal(string id) => id switch { "github" => "GitHub", "oidc" => "Oidc", _ => char.ToUpperInvariant(id[0]) + id[1..] };
}
