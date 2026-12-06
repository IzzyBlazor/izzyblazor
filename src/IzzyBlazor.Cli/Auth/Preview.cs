using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

/// <summary>
/// Preview as a role (izzy preview): the library's Development-only middleware (AddIzzyPreview and UseIzzyPreview)
/// replaces the user when a request carries X-Izzy-Preview-As and the run's token, so the VS Code preview and
/// izzy audit --as show the app as a role, a policy's holder, a custom persona or signed out. This reads whether
/// the app has it, writes its lines, and keeps the custom personas in the server project's .izzy/preview.json.
/// </summary>
static partial class AppPreview
{
    // The names the library's IzzyBlazor.IzzyPreview has.
    public const string AsHeader = "X-Izzy-Preview-As";
    public const string TokenHeader = "X-Izzy-Preview-Token";
    public const string TokenEnvironmentVariable = "IZZY_PREVIEW_TOKEN";
    public const string TokenFile = "obj/izzy/preview-token";
    public const string PersonaFile = ".izzy/preview.json";

    /// <summary>The starter's revalidating provider, from the server project's folder.</summary>
    public const string ProviderFile = "Components/Account/IdentityRevalidatingAuthenticationStateProvider.cs";

    public const string NoLogin = "The app has no login, so there's no one to preview as. Add one first: izzy auth add individual.";

    const string Comment = "// Development only: the VS Code preview and izzy audit --as show the app as a role or signed out (izzy preview).";
    const string Middleware = "app.UseIzzyPreview();";
    const string KeepComment = "// A preview persona (izzy preview) isn't a signed-in account: keep it.";
    const string Keep = "if (IzzyBlazor.IzzyPreview.IsPreview(authenticationState.User)) return true;";

    /// <summary>What the app has of it.</summary>
    public sealed record State
    {
        public required ProjectInfo Project { get; init; }
        public required string ProgramCs { get; init; }
        public required string Program { get; init; }
        /// <summary>Whether the app logs people in (Individual accounts, an external login, Entra ID or OIDC).</summary>
        public bool Login { get; init; }
        /// <summary>The Identity user type with Individual accounts (ApplicationUser), else null.</summary>
        public string? UserType { get; init; }
        /// <summary>builder.Services.AddIzzyPreview(…).</summary>
        public bool Services { get; init; }
        /// <summary>app.UseIzzyPreview().</summary>
        public bool Middleware { get; init; }
        /// <summary>Whether app.UseIzzyPreview() is the first statement after app.UseAuthentication().</summary>
        public bool InPlace { get; init; }
        /// <summary>The revalidating provider, when the app has one, and whether it keeps a persona.</summary>
        public string? ProviderPath { get; init; }
        public string? ProviderText { get; init; }
        public bool ProviderKeeps { get; init; }
        public required List<string> Warnings { get; init; }

        public bool Installed => Services && Middleware;
    }

    public static State Read(ProjectInfo project)
    {
        var programCs = project.Host + "Program.cs";
        var program = project.ReadFile(programCs) ?? throw new UsageException($"{programCs} isn't there, so izzy can't tell whether the app has Preview as a role.");
        var login = Crud.SignsIn(program);
        var user = IdentityUser().Match(program) is { Success: true } u ? u.Groups["t"].Value.Split('.')[^1] : null;
        var services = AddPreview().IsMatch(program);
        var middleware = UsePreview().IsMatch(program);
        var inPlace = middleware && InPlaceAfterAuthentication(program);
        var providerPath = project.Host + ProviderFile;
        var providerText = project.ReadFile(providerPath);
        var keeps = providerText?.Contains("IzzyPreview.IsPreview(", StringComparison.Ordinal) == true;
        var warnings = new List<string>();
        if (!login) warnings.Add(NoLogin);
        else
        {
            if (services && !middleware)
                warnings.Add($"{programCs} calls AddIzzyPreview but not app.UseIzzyPreview(), so the preview's headers change nothing: izzy preview add puts it right after app.UseAuthentication().");
            if (middleware && !services)
                warnings.Add($"{programCs} calls app.UseIzzyPreview() without builder.Services.AddIzzyPreview(), so the app has no personas to make: izzy preview add registers it.");
            if (middleware && !inPlace)
                warnings.Add($"{programCs} calls app.UseIzzyPreview() somewhere other than right after app.UseAuthentication(), so the login's user can replace the persona: izzy preview add moves it.");
            if ((services || middleware) && providerText is not null && !keeps)
                warnings.Add($"{providerPath} signs a preview persona out at its next check (its ValidateAuthenticationStateAsync has no IzzyPreview.IsPreview line): izzy preview add keeps personas.");
        }
        return new State
        {
            Project = project, ProgramCs = programCs, Program = program, Login = login, UserType = user,
            Services = services, Middleware = middleware, InPlace = inPlace,
            ProviderPath = providerText is null ? null : providerPath, ProviderText = providerText, ProviderKeeps = keeps,
            Warnings = warnings,
        };
    }

    /// <summary>
    /// izzy preview add: the contract's lines in Program.cs (and the revalidating provider's), each an insert in the
    /// file as it is, so they go with other inserts in one changeset (izzy init's). None when the app has them.
    /// </summary>
    public static List<TextInsert> Changes(State state)
    {
        if (!state.Login) throw new UsageException(NoLogin);
        var inserts = new List<TextInsert>();
        var program = state.Program;
        var nl = Newline(program);
        var hash = Inserts.Hash(program);
        if (!state.Services)
        {
            var build = Build().Match(program);
            if (!build.Success)
                throw new UsageException($"{state.ProgramCs} has no var app = builder.Build(); for izzy to register Preview as a role before. Add {ServicesLine(state)} there by hand.");
            var indent = build.Groups["indent"].Value;
            inserts.Add(new TextInsert(state.ProgramCs, build.Index, indent + Comment + nl + indent + ServicesLine(state) + nl + nl, hash));
        }
        if (!state.Middleware || !state.InPlace)
        {
            // A misplaced one goes, whole line, before it's put in its place.
            if (state.Middleware && UsePreviewLine().Match(program) is { Success: true } misplaced)
                inserts.Add(new TextInsert(state.ProgramCs, misplaced.Index, "", hash) { Length = misplaced.Length });
            // Authorization after it, so a page's [Authorize] checks the persona. Without app.UseAuthorization(), ASP.NET
            // Core adds it at the pipeline's start, before the persona is made.
            var authorization = UseAuthorization().IsMatch(program) ? null : "app.UseAuthorization();";
            if (UseAuthentication().Match(program) is { Success: true } authentication)
            {
                var lineEnd = program.IndexOf('\n', authentication.Index + authentication.Length);
                var at = lineEnd < 0 ? program.Length : lineEnd + 1;
                var indent = authentication.Groups["indent"].Value;
                inserts.Add(new TextInsert(state.ProgramCs, at, (lineEnd < 0 ? nl : "") + indent + Middleware + nl + (authorization is null ? "" : indent + authorization + nl), hash));
            }
            else
            {
                // An app that leaves authentication to ASP.NET Core (dotnet new's): it goes in, the persona after it,
                // straight after var app = builder.Build() (or app.UseForwardedHeaders(), which comes first).
                var build = Build().Match(program);
                if (!build.Success)
                    throw new UsageException($"{state.ProgramCs} has no var app = builder.Build(); for izzy to put app.UseAuthentication() and app.UseIzzyPreview() after. Add them there by hand.");
                var after = ForwardedHeadersLine().Match(program) is { Success: true } forwarded ? forwarded : build;
                var lineEnd = program.IndexOf('\n', after.Index + after.Length);
                var at = lineEnd < 0 ? program.Length : lineEnd + 1;
                var indent = build.Groups["indent"].Value;
                inserts.Add(new TextInsert(state.ProgramCs, at, (lineEnd < 0 ? nl : "")
                    + indent + "// The login's user, then the preview's persona in its place (izzy preview), then what each may open." + nl
                    + indent + "app.UseAuthentication();" + nl + indent + Middleware + nl + (authorization is null ? "" : indent + authorization + nl), hash));
            }
        }
        if (state.ProviderText is { } provider && !state.ProviderKeeps
            && Validate().Match(provider) is { Success: true } validate)
        {
            var pnl = Newline(provider);
            var brace = validate.Groups["brace"].Value;
            var indent = brace + "    ";
            inserts.Add(new TextInsert(state.ProviderPath!, validate.Index + validate.Length, indent + KeepComment + pnl + indent + Keep + pnl, Inserts.Hash(provider)));
        }
        return inserts;
    }

    /// <summary>builder.Services.AddIzzyPreview&lt;ApplicationUser&gt;(); with Identity's accounts, else the plain one.</summary>
    public static string ServicesLine(State state) =>
        state.UserType is { } user ? $"builder.Services.AddIzzyPreview<{user}>();" : "builder.Services.AddIzzyPreview();";

    /// <summary>
    /// Program.cs after a login is taken out (izzy auth remove): the preview's lines go when the app has no login
    /// left, and AddIzzyPreview&lt;TUser&gt;() becomes AddIzzyPreview() when Identity's accounts went
    /// (<paramref name="identity"/> false) and another login stays.
    /// </summary>
    public static string WithoutLogin(string program, bool identity)
    {
        if (!Crud.SignsIn(program))
        {
            program = Regex.Replace(program, @"^[ \t]*// Development only: the VS Code preview[^\r\n]*\r?\n", "", RegexOptions.Multiline);
            program = Regex.Replace(program, @"^[ \t]*builder\.Services\.AddIzzyPreview\s*(?:<[^>()]*>)?\s*\(\s*\)\s*;[^\r\n]*\r?\n", "", RegexOptions.Multiline);
            return UsePreviewLine().Replace(program, "");
        }
        return identity ? program : Regex.Replace(program, @"\bAddIzzyPreview\s*<[^>()]*>\s*\(", "AddIzzyPreview(");
    }

    static string Newline(string text) => text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    // The first statement after app.UseAuthentication() (blank and comment lines skipped) is app.UseIzzyPreview().
    static bool InPlaceAfterAuthentication(string program)
    {
        var authentication = UseAuthentication().Match(program);
        if (!authentication.Success) return false;
        var rest = program[(authentication.Index + authentication.Length)..].Split('\n').Skip(1)
            .Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("//", StringComparison.Ordinal));
        return rest.FirstOrDefault()?.Contains("UseIzzyPreview(", StringComparison.Ordinal) == true;
    }

    // ---------------------------------------------------------------- .izzy/preview.json

    /// <summary>A custom persona: the roles and claims it has, and the account it stands for by email.</summary>
    public sealed record Persona(string Name, List<string> Roles, Dictionary<string, string> Claims, string? User);

    /// <summary>The custom personas: the file's path from the app's folder, its text (null when there's none) and its personas.</summary>
    public static (string Path, string? Text, List<Persona> Personas) ReadPersonas(ProjectInfo project)
    {
        var path = project.Host + PersonaFile;
        var text = project.ReadFile(path);
        if (text is null) return (path, null, []);
        JsonNode? root;
        try { root = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); }
        catch (JsonException e) { throw new UsageException($"{path} isn't valid JSON: {e.Message} Fix it, then run izzy again."); }
        var personas = new List<Persona>();
        foreach (var node in root?["personas"] as JsonArray ?? [])
        {
            if (node is not JsonObject o || o["name"]?.GetValueKind() != JsonValueKind.String) continue;
            var roles = (o["roles"] as JsonArray ?? []).Where(r => r?.GetValueKind() == JsonValueKind.String).Select(r => (string)r!).ToList();
            var claims = new Dictionary<string, string>(StringComparer.Ordinal);
            if (o["claims"] is JsonObject c)
                foreach (var (type, value) in c)
                    if (value?.GetValueKind() == JsonValueKind.String) claims[type] = (string)value!;
            personas.Add(new Persona((string)o["name"]!, roles, claims, o["user"]?.GetValueKind() == JsonValueKind.String ? (string)o["user"]! : null));
        }
        return (path, text, personas);
    }

    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, IndentSize = 2, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The personas file written with <paramref name="personas"/>: created, or changed in place.</summary>
    public static Changeset WritePersonas(string path, string? text, IEnumerable<Persona> personas)
    {
        var root = new JsonObject
        {
            ["personas"] = new JsonArray([.. personas.Select(p =>
            {
                var o = new JsonObject { ["name"] = p.Name };
                if (p.Roles.Count > 0) o["roles"] = new JsonArray([.. p.Roles.Select(r => (JsonNode)r)]);
                if (p.Claims.Count > 0) o["claims"] = new JsonObject(p.Claims.Select(c => KeyValuePair.Create(c.Key, (JsonNode?)c.Value)));
                if (p.User is not null) o["user"] = p.User;
                return (JsonNode)o;
            })]),
        };
        var written = root.ToJsonString(Indented).ReplaceLineEndings(text is null ? "\n" : Newline(text)) + (text is null ? "\n" : Newline(text));
        if (text is null) return new Changeset { Creates = [new FileCreate(path, written, null)], Inserts = [], Packages = [], Conflicts = [], Warnings = [] };
        return new Changeset { Creates = [], Inserts = written == text ? [] : [AppSettings.Replace(path, text, written)], Packages = [], Conflicts = [], Warnings = [] };
    }

    /// <summary>A persona's name as the header carries it: letters, digits, spaces and - _ . only.</summary>
    public static bool ValidName(string name) => PersonaName().IsMatch(name);

    [GeneratedRegex(@"^[\p{L}\p{N}][\p{L}\p{N} ._-]*$")]
    private static partial Regex PersonaName();

    [GeneratedRegex(@"\bAdd(?:IdentityCore|DefaultIdentity|Identity)<\s*(?<t>[\w.]+)")]
    private static partial Regex IdentityUser();

    [GeneratedRegex(@"\bAddIzzyPreview\s*(?:<[^>()]*>)?\s*\(")]
    private static partial Regex AddPreview();

    [GeneratedRegex(@"\bUseIzzyPreview\s*\(")]
    private static partial Regex UsePreview();

    [GeneratedRegex(@"^[ \t]*\w+\.UseIzzyPreview\(\)\s*;[^\r\n]*(\r?\n)?", RegexOptions.Multiline)]
    private static partial Regex UsePreviewLine();

    [GeneratedRegex(@"^(?<indent>[ \t]*)\w+\.UseAuthentication\(\)\s*;[^\r\n]*", RegexOptions.Multiline)]
    private static partial Regex UseAuthentication();

    [GeneratedRegex(@"\b\w+\.UseAuthorization\(\)\s*;")]
    private static partial Regex UseAuthorization();

    [GeneratedRegex(@"^[ \t]*\w+\.UseForwardedHeaders\(\)\s*;[^\r\n]*", RegexOptions.Multiline)]
    private static partial Regex ForwardedHeadersLine();

    [GeneratedRegex(@"^(?<indent>[ \t]*)var\s+app\s*=\s*builder\.Build\(\)\s*;", RegexOptions.Multiline)]
    private static partial Regex Build();

    // ValidateAuthenticationStateAsync's declaration through the line of its body's opening brace.
    [GeneratedRegex(@"\bValidateAuthenticationStateAsync\s*\([^)]*\)[ \t]*\r?\n(?<brace>[ \t]*)\{[^\r\n]*\r?\n")]
    private static partial Regex Validate();
}
