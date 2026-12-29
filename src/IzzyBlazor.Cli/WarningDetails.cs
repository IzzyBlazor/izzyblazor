using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

/// <summary>
/// A warning as an object for front ends (<c>warningsDetail</c>, beside the <c>warnings</c> sentences): a stable
/// <c>id</c>, the sentence, the file it's about when a front end acts on it, the command that fixes it when izzy can run it with no more input (previewed with
/// --dry-run --json like any change), and a page to read more. A sentence izzy doesn't know here has a null id.
/// </summary>
static class WarningDetails
{
    /// <summary>One kind of warning: its id, how to know its sentence, its fix from what the sentence names, and docs; a suggestion is something only the person can add, not something wrong.</summary>
    sealed record Kind(string Id, Regex Pattern, Func<Match, (string[] Args, string Label)?>? Fix = null, string? Docs = null, bool Suggestion = false);

    const string ProxyDocs = "https://learn.microsoft.com/aspnet/core/host-and-deploy/proxy-load-balancer";

    static Regex R(string pattern) => new(pattern, RegexOptions.CultureInvariant);

    static readonly Kind[] Kinds =
    [
        // izzy add. The update is to this izzy's own version, which every item it has is made for, so the app's izzy stays.
        new("package-older", R(@"^\S+ it's made for IzzyBlazor \S+ or newer, and the app has \S+\. "),
            _ => (["upgrade", "--apply", "--to", Generator.IzzyBlazorVersion, "--no-build"], "Update IzzyBlazor")),
        new("footer-exists", R(@"^footer: (?<path>.+) already has an AppFooter")),
        new("footer-replaced", R(@"^footer: (?<path>.+) had an AppFooter, and this block replaces")),

        // izzy auth
        new("client-secret-in-settings", R(@"appsettings\.json \(or its Development file\) has \S+: anyone with the code has it")),
        new("two-logins", R(@"adds Individual accounts and .+ as the app's login: izzy sets up one of them")),
        new("login-setting-missing", R(@"^\S+ (isn't set|is still izzy's placeholder), so logging in with .+ fails")),
        new("client-secret-missing", R(@"client secret isn't in this machine's user secrets")),
        new("forwarded-headers", R(@"has no UseForwardedHeaders: behind a proxy"),
            _ => (["auth", "set", "--forwarded-headers"], "Add to Program.cs"), ProxyDocs),
        new("authentication-order", R(@"has no app\.UseAuthentication\(\) after UseForwardedHeaders|calls app\.UseAuthentication\(\) before UseForwardedHeaders"),
            m => (["auth", "set", "--forwarded-headers"], m.Value.StartsWith("calls", StringComparison.Ordinal) ? "Move it first" : "Add to Program.cs"), ProxyDocs),
        new("email-login-no-sender", R(@"The accounts log in by email, and the app has no email sender"), _ => (["email", "add", "smtp"], "Add an email sender")),
        new("confirm-email-no-sender", R(@"^People confirm their email, and the app has no email sender"), _ => (["email", "add", "smtp"], "Add an email sender")),
        new("auth-state-serialization", R(@"has no AddAuthenticationStateSerialization")),

        // izzy preview
        new("preview-no-login", R(@"^The app has no login, so there's no one to preview as"), _ => (["auth", "add", "individual"], "Add accounts")),
        new("preview-middleware-missing", R(@"calls AddIzzyPreview but not app\.UseIzzyPreview\(\)"), _ => (["preview", "add"], "Add to Program.cs")),
        new("preview-services-missing", R(@"calls app\.UseIzzyPreview\(\) without builder\.Services\.AddIzzyPreview\(\)"), _ => (["preview", "add"], "Add to Program.cs")),
        new("preview-middleware-order", R(@"calls app\.UseIzzyPreview\(\) somewhere other than right after app\.UseAuthentication\(\)"), _ => (["preview", "add"], "Move it")),
        new("preview-revalidation", R(@"signs a preview persona out at its next check"), _ => (["preview", "add"], "Keep personas")),

        // izzy email
        new("email-password-in-settings", R(@"has Email:Password: move it to user secrets")),
        new("email-from-missing", R(@"^Email:From isn't set, so the server refuses")),
        new("email-password-missing", R(@"^Email:UserName is .+, and its password isn't in this machine's user secrets")),
        new("identity-sender-own", R(@"sends Identity's emails with .+, its own, so izzy left it")),
        new("email-settings-file-missing", R(@"isn't there, so set the Email section with environment variables")),

        // izzy app
        new("program-missing", R(@"isn't there, so izzy can't read the app's name")),
        new("izzyblazor-not-set-up", R(@"doesn't call AddIzzyBlazor\(\), so the library's services"), _ => (["init"], "Set up IzzyBlazor")),
        new("app-name-missing", R(@"gives the app no name \(AddIzzyBlazor's AppName\)")),
        new("client-not-set-up", R(@"doesn't call AddIzzyBlazorCore\(\), so pages the browser renders")),
        new("client-name-differs", R(@"names the app .+: a page's title changes when the browser takes it over")),
        new("brand-name-differs", R(@"'s AppBrand says "".*"", and \S+ names the app")),
        new("brand-logo-own", R(@"'s AppBrand has a Logo of its own"), Suggestion: true),
        new("brand-image-missing", R(@"^The header shows .+, which isn't in the project")),
        new("page-titles", R(@"<PageTitle>, so (its title doesn't|their titles don't) end with the app's name"),
            _ => (["app", "set", "--titles", "app"], "Change them to AppTitle")),
        new("app-razor-missing", R(@"isn't there, so izzy can't read the page's head")),
        new("html-lang-missing", R(@"'s <html> has no lang")),
        new("description-missing", R(@"^The app has no description"), Suggestion: true),
        new("social-image-relative", R(@"og:image")),
        new("icon-file-missing", R(@" as an icon, and .+ isn't in the project")),
        new("manifest-unreadable", R(@"links the manifest .+, and izzy can't read")),
        new("manifest-name-differs", R(@"'s name is "".*"", and \S+ names the app")),
        new("site-icon-missing", R(@"^The app links no site icon")),
        new("tab-icon-missing", R(@"^No SVG and no 32px icon")),
        new("apple-icon-missing", R(@"^No 180px PNG")),
        new("manifest-icons-missing", R(@"px PNG in the manifest, which Android")),

        // izzy database
        new("provider-unknown", R(@"^izzy doesn't know which database \S+ is")),
        new("provider-package-missing", R(@"^(?<name>\S+) is .+, and \S+ doesn't reference \S+: izzy database set --connection \S+ adds it"),
            m => (["database", "set", "--connection", m.Groups["name"].Value], "Add the package")),
        new("connection-string-missing", R(@"^No connection string \S+ in appsettings\.json")),
        new("context-not-registered", R(@"registered in \S+ \(AddDbContext\), so the app has no database to use"), _ => (["database", "add"], "Register it")),
        new("no-database", R(@"^The app has no database\.")),
        new("context-provider-unknown", R(@"without UseSqlite, UseSqlServer or UseNpgsql in its options")),
        new("context-package-missing", R(@"calls \S+, and \S+ doesn't reference \S+: add it, or izzy database set --provider (?<provider>\w+) adds it"),
            m => (["database", "set", "--provider", m.Groups["provider"].Value], "Add the package")),
        new("database-password-in-settings", R(@"has the database password in ConnectionStrings:")),
        new("user-secrets-id-missing", R(@"has no UserSecretsId, so a password has nowhere to go")),
        new("localdb-not-here", R(@"^The connection is SQL Server LocalDB")),
        new("trust-server-certificate", R(@"trusts the server's certificate whatever it is \(TrustServerCertificate\)")),
        new("connection-from-environment", R(@"^The ConnectionStrings__\S+ environment variable is set here")),
        new("migrations-other-provider", R(@"^The migrations (of \S+ were made for|\(.+\) are still)"),
            _ => (["database", "set", "--new-migrations"], "Replace the migrations")),
        new("migration-step-dropped", R(@"has a step of its own that the new migration doesn't")),
    ];

    /// <summary>The objects for <paramref name="warnings"/>, in the same order.</summary>
    public static JsonArray Of(IEnumerable<string> warnings) => new([.. warnings.Select(w => (JsonNode)Of(w))]);

    /// <summary>Whether a sentence is a suggestion, which a person sees as one too.</summary>
    public static bool Suggests(string warning) => Kinds.Any(k => k.Suggestion && k.Pattern.IsMatch(warning));

    /// <summary>One warning as an object: <c>{ id, level, message, path?, fix?: { args, label }, docs? }</c>.</summary>
    public static JsonObject Of(string warning)
    {
        foreach (var kind in Kinds)
        {
            var match = kind.Pattern.Match(warning);
            if (!match.Success) continue;
            var detail = new JsonObject { ["id"] = kind.Id, ["level"] = kind.Suggestion ? "suggestion" : "warning", ["message"] = warning };
            if (match.Groups["path"] is { Success: true } path) detail["path"] = path.Value;
            if (kind.Fix?.Invoke(match) is { } fix)
                detail["fix"] = new JsonObject { ["args"] = new JsonArray([.. fix.Args.Select(a => (JsonNode)a)]), ["label"] = fix.Label };
            if (kind.Docs is not null) detail["docs"] = kind.Docs;
            return detail;
        }
        return new JsonObject { ["id"] = null, ["level"] = "warning", ["message"] = warning };
    }
}
