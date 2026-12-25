using System.Text.RegularExpressions;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

/// <summary>
/// The app's email (izzy email add smtp, email set, izzy email): an SMTP server, through MailKit, written
/// into the app as Email/EmailSender.cs, with Identity's emails on top of it for Individual accounts. The
/// server's settings go to appsettings.json's Email section, its password to the project's user secrets.
/// </summary>
static class AppEmail
{
    /// <summary>A setting: its name in the Email section, its option, title, what it says, its default and its choices.</summary>
    public sealed record Field(string Name, string Option, string Title, string Description, string Default, string[]? Choices = null)
    {
        public string Key => "Email:" + Name;
    }

    /// <summary>The option's word for each of MailKit's SecureSocketOptions.</summary>
    public static readonly (string Option, string Value)[] Security = [("auto", "Auto"), ("starttls", "StartTls"), ("ssl", "SslOnConnect"), ("none", "None")];

    /// <summary>A provider's settings to start from (email --json's x-presets), checked against each provider's SMTP docs.</summary>
    public sealed record Preset(string Id, string Title, string Description, IReadOnlyDictionary<string, object> Values, string PasswordHint, string? Docs);

    /// <summary>The servers the front ends offer first: a test inbox on this machine, two API-key providers, any other.</summary>
    public static readonly Preset[] Presets =
    [
        new("mailpit", "Mailpit on this machine", "A test inbox: nothing leaves the machine, and each email shows at http://localhost:8025.",
            new Dictionary<string, object> { ["Host"] = "localhost", ["Port"] = 1025, ["Security"] = "none", ["UserName"] = "" },
            "No password: Mailpit takes mail without a login.", "https://mailpit.axllent.org/docs/install/"),
        new("resend", "Resend", "Resend's SMTP server, with TLS from the start. The From address must be on a domain verified in Resend.",
            new Dictionary<string, object> { ["Host"] = "smtp.resend.com", ["Port"] = 465, ["Security"] = "ssl", ["UserName"] = "resend" },
            "An API key from Resend (API Keys), with sending access.", "https://resend.com/docs/send-with-smtp"),
        new("sendgrid", "SendGrid", "SendGrid's SMTP relay over STARTTLS. The From address must be a verified sender or on an authenticated domain.",
            new Dictionary<string, object> { ["Host"] = "smtp.sendgrid.net", ["Port"] = 587, ["Security"] = "starttls", ["UserName"] = "apikey" },
            "An API key from SendGrid (Settings, API Keys) with Mail Send access. The user name is the word apikey, not the key.",
            "https://www.twilio.com/docs/sendgrid/for-developers/sending-email/integrating-with-the-smtp-api"),
        new("other", "Other server", "Any SMTP server: your provider's or your organization's. Its settings page gives the server, port and login.",
            new Dictionary<string, object> { ["Port"] = 587, ["Security"] = "auto" },
            "The account's password, or the API key the provider gives for SMTP.", null),
    ];

    public static readonly Field[] Fields =
    [
        new("Host", "host", "Server", "The SMTP server's name, such as smtp.example.com. Empty: in Development each email is written to the log instead, elsewhere sending fails.", ""),
        new("Port", "port", "Port", "587 for STARTTLS (most providers), 465 for TLS from the start, 1025 for Mailpit on this machine.", "587"),
        new("Security", "security", "Security", "auto (TLS on 465, STARTTLS when the server offers it), starttls, ssl (TLS from the start) or none (a server on this machine).", "auto", [.. Security.Select(s => s.Option)]),
        new("UserName", "user", "User name", "The account to log in to the server with; for an API-key provider, the name it gives (apikey, resend). Empty: no login.", ""),
        new("From", "from", "From address", "The address email comes from, which the provider must allow, such as noreply@example.com.", ""),
        new("FromName", "from-name", "From name", "The name shown beside the address, such as the app's name.", ""),
    ];

    public const string PasswordKey = "Email:Password";

    public const string SenderPath = "Email/EmailSender.cs";

    /// <summary>A From address, or nothing (no address set): what --from takes, and its pattern in email --json's settings.</summary>
    public const string AddressPattern = @"^([^@\s<>""]+@[^@\s<>""]+)?$";

    /// <summary>The app's email as it is.</summary>
    public sealed record State
    {
        public required ProjectInfo Project { get; init; }
        public required Auth.State Auth { get; init; }
        /// <summary>Whether Program.cs registers EmailSender.</summary>
        public bool Registered { get; init; }
        /// <summary>Whether Identity's emails go through it (IdentityEmailSender is registered).</summary>
        public bool Identity { get; init; }
        /// <summary>The Identity email sender Program.cs registers, by its class name; null when none.</summary>
        public string? IdentitySender { get; init; }
        /// <summary>Each setting's value in appsettings.json (and its Development file), by name; never the password.</summary>
        public required Dictionary<string, string?> Values { get; init; }
        public bool PasswordSet { get; init; }
        public bool PasswordInSettings { get; init; }
        public required List<string> Warnings { get; init; }
    }

    static string SettingsPath(ProjectInfo project) => project.Host + "appsettings.json";

    public static State Read(ProjectInfo project, string? secretsRoot)
    {
        var auth = Auth.Read(project, secretsRoot);
        var program = auth.Program;
        var registered = Regex.IsMatch(program, @"\bAdd(Singleton|Scoped|Transient)<\s*([\w.]+\.)?EmailSender\s*>");
        // AddScoped<IEmailSender<User>, Sender>(), or a factory that hands one over: (s => s.GetRequiredService<Sender>()).
        var identitySender = (Regex.Match(program, @"\bAdd\w+<\s*IEmailSender<[^>]+>\s*,\s*(?<t>[\w.]+)\s*>") is { Success: true } m ? m
            : Regex.Match(program, @"\bAdd\w+<\s*IEmailSender<[^>]+>\s*>\s*\(\s*\w+\s*=>\s*\w+\.GetRequiredService<\s*(?<t>[\w.]+)\s*>")) is { Success: true } found
            ? found.Groups["t"].Value.Split('.')[^1] : null;
        var settings = project.ReadFile(SettingsPath(project));
        var development = project.ReadFile(project.Host + "appsettings.Development.json");
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var field in Fields)
            values[field.Name] = (development is null ? null : Get(development, field.Key)) ?? (settings is null ? null : Get(settings, field.Key));
        var inSettings = settings is not null && Get(settings, PasswordKey) is { Length: > 0 };
        var warnings = new List<string>();
        if (inSettings) warnings.Add($"{SettingsPath(project)} has Email:Password: move it to user secrets (izzy email set --password-stdin) and out of the repo.");
        var passwordSet = Auth.Secrets.Has(auth.SecretsPath, PasswordKey) || inSettings;
        // Half set up: the server takes no email without a From address, and no login without its password.
        if (registered && !string.IsNullOrWhiteSpace(values["Host"]) && string.IsNullOrWhiteSpace(values["From"]))
            warnings.Add("Email:From isn't set, so the server refuses the app's email. izzy email set --from noreply@example.com sets the address it comes from.");
        if (registered && !string.IsNullOrWhiteSpace(values["UserName"]) && !passwordSet)
            warnings.Add($"Email:UserName is {values["UserName"]}, and its password isn't in this machine's user secrets, so the server refuses the login. izzy email set --password-stdin puts it there.");
        return new State
        {
            Project = project, Auth = auth, Registered = registered, IdentitySender = identitySender,
            Identity = identitySender == "IdentityEmailSender" || (identitySender is not null && Through(project, identitySender, 2)),
            Values = values, PasswordSet = passwordSet, PasswordInSettings = inSettings, Warnings = warnings,
        };
    }

    // A value as the app reads it, a number or text.
    internal static string? Get(string json, string key)
    {
        if (Auth.Settings.Get(json, key) is { } text) return text;
        try
        {
            System.Text.Json.Nodes.JsonNode? node = System.Text.Json.Nodes.JsonNode.Parse(json, documentOptions: new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true });
            foreach (var part in key.Split(':'))
                node = node is System.Text.Json.Nodes.JsonObject o ? o.FirstOrDefault(p => p.Key.Equals(part, StringComparison.OrdinalIgnoreCase)).Value : null;
            return node is System.Text.Json.Nodes.JsonValue v ? v.ToString() : null;
        }
        catch (System.Text.Json.JsonException) { return null; }
    }

    // Whether the class named takes EmailSender in its constructor, or (to depth) a class that does: an app's own
    // Identity sender that writes its emails in its own words and sends them through Email/EmailSender.cs.
    static bool Through(ProjectInfo project, string type, int depth)
    {
        foreach (var (_, text) in Crud.SourceFiles(project))
        {
            var ctor = Regex.Match(text, $@"\bclass\s+{Regex.Escape(type)}\s*\((?<p>[^)]*)\)") is { Success: true } primary ? primary
                : Regex.Match(text, $@"\bpublic\s+{Regex.Escape(type)}\s*\((?<p>[^)]*)\)");
            if (!ctor.Success) continue;
            var types = Regex.Matches(ctor.Groups["p"].Value, @"(?:^|,)\s*(?:[\w.]+\.)?(?<t>\w+)(?:<[^>]*>)?\??\s+\w+\s*(?=,|$)").Select(t => t.Groups["t"].Value).ToList();
            return types.Contains("EmailSender") || (depth > 1 && types.Any(t => t != type && Through(project, t, depth - 1)));
        }
        return false;
    }

    // The types a C# file declares, each as namespace.Name.
    static IEnumerable<string> Declared(string text)
    {
        var ns = Regex.Match(text, @"^\s*namespace\s+(?<n>[\w.]+)", RegexOptions.Multiline) is { Success: true } n ? n.Groups["n"].Value + "." : "";
        return Regex.Matches(text, @"^[ \t]*(?:(?:public|internal|private|protected|sealed|static|abstract|partial|readonly|file)\s+)*(?:class|record|struct|interface|enum)\s+(?<t>\w+)", RegexOptions.Multiline)
            .Select(t => ns + t.Groups["t"].Value);
    }

    /// <summary>What add or email set does: the changeset, the password to write after it and what to tell the user.</summary>
    public sealed record Change(Changeset Changeset, List<string> Notes, List<string> ItemFiles, string? Password, string? SecretsPath);

    /// <summary>
    /// The changes that add the email sender (<paramref name="add"/>) or change its settings: the item's files,
    /// Program.cs's lines, Identity's sender and the page after Register, the package, appsettings.json and the
    /// project's user secrets id. The item's files the app has are kept as they are.
    /// </summary>
    public static Change Set(State state, bool add, IReadOnlyDictionary<string, string> given, string? password, ItemDefinition item)
    {
        var project = state.Project;
        var host = project.Host;
        if (!add && !state.Registered)
            throw new UsageException($"{project.Name} doesn't send email yet: izzy email add smtp adds the sender, with these settings.");
        if (add && state.Registered)
            throw new UsageException($"{project.Name} already sends email ({project.Host}{SenderPath}): izzy email set changes its settings.");
        foreach (var (name, value) in given) Check(Fields.First(f => f.Name == name), value);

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

        var creates = new List<FileCreate>();
        var itemFiles = new List<string>();
        var auth = state.Auth;
        var ns = project.RootNamespace;
        if (add)
        {
            // The item's files, with the app's user type for Identity's sender.
            var tokens = new Dictionary<string, string>(project.Tokens);
            if (auth.Individual)
            {
                var model = IdentityModel.Read(project, auth.Program, IdentityModel.ContextOf(auth.Program));
                tokens["UserType"] = model.UserType;
                tokens["UserNamespace"] = model.UserType == "IdentityUser" ? "Microsoft.AspNetCore.Identity" : AppUsers.Namespace(project, model.UserType) ?? ns + ".Data";
            }
            // An app whose own Identity sender goes through EmailSender keeps it: no IdentityEmailSender beside it.
            var ownIdentity = state.Identity && state.IdentitySender != "IdentityEmailSender";
            var generated = Generator.Generate(item, new Dictionary<string, string>
            {
                ["Identity"] = auth.Individual && !ownIdentity ? "true" : "false", ["SignInLinks"] = auth.EmailLogin ? "true" : "false",
            }, project with { Tokens = tokens });
            foreach (var kept in generated.Conflicts) notes.Add($"{kept} is there already, with your changes: izzy kept it.");
            var made = generated.Creates.Where(c => project.ReadFile(c.Path) is null).ToList();
            // A type the app has already, in the same namespace, would stop it building (CS0101): refuse, naming it.
            var paths = made.Select(c => c.Path).ToHashSet(StringComparer.Ordinal);
            var mine = made.Where(c => c.Path.EndsWith(".cs", StringComparison.Ordinal)).SelectMany(c => Declared(c.Text ?? "").Select(t => (Type: t, c.Path))).ToList();
            if (mine.Count > 0)
                foreach (var (path, text) in Crud.SourceFiles(project).Where(f => !paths.Contains(f.Path)))
                    if (mine.FirstOrDefault(t => Declared(text).Contains(t.Type)) is { Type: not null } clash)
                        throw new UsageException($"{path} already defines {clash.Type}, which izzy would write in {clash.Path}, and the app wouldn't build with both. The app may send email its own way: to use izzy's sender, rename or remove its {clash.Type.Split('.')[^1]}, then run izzy email add smtp again.");
            creates.AddRange(made);
            itemFiles.AddRange(generated.Creates.Select(c => c.Path).Concat(generated.Conflicts).Distinct().Order(StringComparer.Ordinal));
            warnings.AddRange(generated.Warnings);

            // Program.cs: the sender and its settings, and Identity's emails through it.
            var program = Text(auth.ProgramCs)!;
            var before = program;
            if (!state.Registered)
                program = Auth.Code.BeforeBuild(program,
                [
                    "// Email through an SMTP server (Email/EmailSender.cs, izzy email add smtp): the Email section of",
                    "// appsettings.json, the password in user secrets. In Development with no Email:Host, each email goes to the log.",
                    "builder.Services.Configure<EmailOptions>(builder.Configuration.GetSection(EmailOptions.Section));",
                    "builder.Services.AddSingleton<EmailSender>();",
                ], auth.ProgramCs);
            if (auth.Individual)
            {
                var noOp = Regex.Match(program, @"(?<a>\bAdd\w+<\s*IEmailSender<[^>]+>\s*,\s*)(?<t>([\w.]+\.)?IdentityNoOpEmailSender)(?=\s*>)");
                if (noOp.Success)
                {
                    program = program[..noOp.Groups["t"].Index] + "IdentityEmailSender" + program[(noOp.Groups["t"].Index + noOp.Groups["t"].Length)..];
                    if (project.ReadFile(host + "Components/Account/IdentityNoOpEmailSender.cs") is not null)
                        notes.Add($"{host}Components/Account/IdentityNoOpEmailSender.cs isn't used now: delete it.");
                }
                else if (state.IdentitySender is null)
                    program = Auth.Code.AfterStatement(program, "AddEntityFrameworkStores", ["builder.Services.AddSingleton<IEmailSender<" + tokens["UserType"] + ">, IdentityEmailSender>();"])
                        ?? throw new UsageException($"{auth.ProgramCs} has no Identity chain with .AddEntityFrameworkStores<…>() for izzy to register Identity's emails after: add builder.Services.AddSingleton<IEmailSender<{tokens["UserType"]}>, IdentityEmailSender>(); there.");
                else if (state.IdentitySender != "IdentityEmailSender" && !ownIdentity)
                    warnings.Add($"{auth.ProgramCs} sends Identity's emails with {state.IdentitySender}, its own, so izzy left it: register IdentityEmailSender in its place to send them through Email/EmailSender.cs.");

                // The login page shows the login link and code while the app only logs email, in Development.
                var login = host + "Components/Account/Pages/Login.razor";
                // Not when the app's own sender sends Identity's emails: IdentityEmailSender isn't written then.
                if (!ownIdentity && auth.EmailLogin && Text(login) is { } loginPage && loginPage.Contains("EmailSender is IdentityNoOpEmailSender", StringComparison.Ordinal))
                    Write(login, loginPage
                        .Replace("EmailSender is IdentityNoOpEmailSender", "EmailSender is IdentityEmailSender { ShowsLinks: true }", StringComparison.Ordinal)
                        .Replace("No email sender is set up, so the link and code are shown here instead of emailed.", "No SMTP server is set (Email:Host), so the link and code are shown here instead of emailed.", StringComparison.Ordinal));

                // The page after Register shows the link while the app only logs email.
                var confirmation = host + "Components/Account/Pages/RegisterConfirmation.razor";
                if (!ownIdentity && Text(confirmation) is { } page && page.Contains("EmailSender is IdentityNoOpEmailSender", StringComparison.Ordinal))
                    Write(confirmation, page
                        .Replace("EmailSender is IdentityNoOpEmailSender", "EmailSender is IdentityEmailSender { ShowsLinks: true }", StringComparison.Ordinal)
                        .Replace("No email sender is set up, so the confirmation link is shown here instead of emailed.", "No SMTP server is set (Email:Host), so the confirmation link is shown here instead of emailed.", StringComparison.Ordinal)
                        .Replace("To send real email, see <Anchor Href=\"https://aka.ms/aspaccountconf\" External>Microsoft's guide to account confirmation</Anchor>.", "izzy email set --host … sends real email.", StringComparison.Ordinal));
            }
            if (program != before)
                Write(auth.ProgramCs, Auth.Code.Usings(program, [ns + ".Email", .. auth.Individual && !ownIdentity ? [ns + ".Components.Account"] : Array.Empty<string>()]));

            // The package, and a user secrets id for the password.
            var csproj = Text(auth.Csproj) ?? throw new UsageException($"{auth.Csproj} isn't there, so izzy can't add the email package.");
            var edited = csproj;
            foreach (var package in item.Manifest.Packages)
                if (!Regex.IsMatch(edited, $@"Include=""{Regex.Escape(package.Id)}""", RegexOptions.IgnoreCase)) edited = Database.Csproj.Add(edited, package.Id, package.Version, false);
            if (auth.SecretsId is null)
            {
                var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(Path.Combine(project.Directory!, auth.Csproj))));
                edited = AppSettings.SetProperty(edited, "UserSecretsId", $"aspnet-{ns}-{new Guid(hash.AsSpan(0, 16))}");
            }
            if (edited != csproj) Write(auth.Csproj, edited);
        }

        // appsettings.json: what was given, and on add every setting the section lacks, so all of them are there to fill in.
        var settingsPath = SettingsPath(project);
        if (Text(settingsPath) is { } json)
        {
            var text = json;
            foreach (var field in Fields)
            {
                var value = given.TryGetValue(field.Name, out var g) ? Stored(field, g) : null;
                if (value is null && add && Get(text, field.Key) is null) value = field.Name == "FromName" ? project.Name : Stored(field, field.Default);
                if (value is null || Get(text, field.Key) == value) continue;
                text = Auth.Settings.Set(text, field.Key, value) ?? throw new UsageException($"{settingsPath} isn't JSON izzy can read, so set {field.Key} there yourself.");
            }
            if (text != json) Write(settingsPath, text);
        }
        else warnings.Add($"{settingsPath} isn't there, so set the Email section with environment variables: Email__Host, Email__From and the rest.");

        // The values the app will have, for the notes.
        string? Value(string name) => given.TryGetValue(name, out var v) ? v : state.Values.GetValueOrDefault(name);
        if (string.IsNullOrWhiteSpace(Value("Host")))
            notes.Add($"No SMTP server is set, so in Development each email goes to the log{(state.Auth.EmailLogin ? " (and the Login page shows the login link and code)" : state.Auth.Individual && state.Auth.Registration && state.Auth.ConfirmEmail is not false ? " (and the page after Register shows its link)" : "")}. izzy email set --host smtp.example.com --from noreply@example.com --user … --password-stdin sends real email; Mailpit on this machine is --host localhost --port 1025 --security none.");
        else if (string.IsNullOrWhiteSpace(Value("From")))
            notes.Add("Set the address email comes from, which your provider allows: izzy email set --from noreply@example.com.");
        if (password is null && !state.PasswordSet && !string.IsNullOrWhiteSpace(Value("UserName")))
            notes.Add("The server's password isn't set: izzy email set --password-stdin keeps it in user secrets.");
        if (password is not null || state.PasswordSet)
            notes.Add("In production, set the Email__Password environment variable, or keep it in Azure Key Vault. User secrets are for development on this machine: they aren't encrypted, and nothing deploys them.");

        var inserts = new List<TextInsert>();
        foreach (var (path, text) in texts.OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            if (originals[path] is not { } original) creates.Add(new FileCreate(path, text, null));
            else if (original != text) inserts.Add(AppSettings.Replace(path, original, text));
        }
        var secretsPath = auth.SecretsPath;
        if (secretsPath is null && password is not null && texts.TryGetValue(auth.Csproj, out var written)
            && Regex.Match(written, @"<UserSecretsId>\s*(?<id>[^<]+?)\s*</UserSecretsId>") is { Success: true } id)
            secretsPath = Database.SecretsPath(id.Groups["id"].Value, auth.SecretsRoot);
        if (password is not null && secretsPath is null)
            throw new UsageException($"{auth.Csproj} has no UserSecretsId for the password: izzy email add smtp gives it one, or run dotnet user-secrets init.");
        return new Change(new Changeset
        {
            Creates = [.. creates.OrderBy(c => c.Path, StringComparer.Ordinal)], Inserts = inserts, Packages = [], Conflicts = [], Warnings = warnings,
        }, notes, itemFiles, password, secretsPath);
    }

    // A value as appsettings.json keeps it: the security option as MailKit names it.
    static string Stored(Field field, string value) =>
        field.Name == "Security" ? Security.First(s => s.Option.Equals(value, StringComparison.OrdinalIgnoreCase) || s.Value.Equals(value, StringComparison.OrdinalIgnoreCase)).Value : value;

    static void Check(Field field, string value)
    {
        switch (field.Name)
        {
            case "Port" when !int.TryParse(value, out var port) || port is < 1 or > 65535:
                throw new UsageException($"--port is a port number from 1 to 65535, not \"{value}\".");
            case "Security" when !Security.Any(s => s.Option.Equals(value, StringComparison.OrdinalIgnoreCase) || s.Value.Equals(value, StringComparison.OrdinalIgnoreCase)):
                throw new UsageException($"--security is {string.Join(", ", Security.Select(s => s.Option))}, not \"{value}\".");
            case "Host" when value.Contains("://", StringComparison.Ordinal) || value.Any(char.IsWhiteSpace):
                throw new UsageException($"--host is the server's name, such as smtp.example.com, not \"{value}\".");
            case "From" when !Regex.IsMatch(value, AddressPattern):
                throw new UsageException($"--from is an email address, such as noreply@example.com, not \"{value}\": the name goes in --from-name.");
        }
    }

    /// <summary>The value appsettings.json has, shown as the option takes it.</summary>
    public static string? Shown(Field field, string? value) =>
        field.Name == "Security" && value is not null ? Security.FirstOrDefault(s => s.Value.Equals(value, StringComparison.OrdinalIgnoreCase)).Option ?? value : value;
}
