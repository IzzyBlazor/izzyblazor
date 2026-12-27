using System.Text.Json.Nodes;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

// izzy email add smtp, email set and izzy email.
sealed partial class Cli
{
    // izzy email add smtp --host smtp.example.com --from noreply@example.com --user apikey --password-stdin
    int ChangeEmail(Args args, bool add)
    {
        var usage = add
            ? "izzy email add smtp [--host <server>] [--port <n>] [--security auto|starttls|ssl|none] [--user <name>] [--from <address>] [--from-name <name>] [--password-stdin] [--project <path>] [--dry-run] [--diff] [--json]"
            : "izzy email set [--host <server>] [--port <n>] [--security auto|starttls|ssl|none] [--user <name>] [--from <address>] [--from-name <name>] [--password-stdin] [--project <path>] [--dry-run] [--diff] [--json]";
        Words(args, add ? 3 : 2, usage);
        if (add && !args.Words[2].Equals("smtp", StringComparison.OrdinalIgnoreCase))
            throw new UsageException($"izzy email add takes smtp, not \"{args.Words[2]}\": an SMTP server is how most providers take mail (SendGrid, Mailgun, Postmark, Resend, Amazon SES, Microsoft 365, Gmail).");
        _projectFolder = args.Take("project");
        var flags = Flags(args);
        var fromStdin = args.Switch("password-stdin");
        var password = args.Take("password");
        if (password is not null && fromStdin) throw new UsageException("Give the password once: --password or --password-stdin.");
        var given = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (option, value) in args.Options)
        {
            var field = AppEmail.Fields.FirstOrDefault(f => f.Option == option || f.Name.Equals(option, StringComparison.OrdinalIgnoreCase))
                ?? throw new UsageException($"Email has no setting --{option}. Settings: {string.Join(", ", AppEmail.Fields.Select(f => "--" + f.Option))}, --password-stdin.");
            given[field.Name] = (value ?? throw new UsageException($"--{field.Option} needs a value.")).Trim();
        }
        args.Options.Clear();
        if (fromStdin)
        {
            password = ReadStdin().TrimEnd('\r', '\n');
            if (password.Length == 0) throw new UsageException("--password-stdin read no password from standard input.");
        }
        var project = AppProject();
        var state = AppEmail.Read(project, userSecrets);
        var item = Catalog["email"];
        var change = AppEmail.Set(state, add, given, password, item);
        if (add && AppUsers.MadeWithout(project, "email") is { } later) change.Notes.Add(later);
        var changes = change.Changeset;
        Expect(changes);
        var secretChanges = password is not null;
        var write = !flags.DryRun;
        if (flags.Diff && !flags.Json) _data.Write(MaskedDiff(changes, project));
        if (flags.Json)
        {
            var json = ChangesetJson(changes, write, add ? item.Manifest : null);
            // Where the password goes, never the password.
            json["secrets"] = new JsonObject
            {
                ["path"] = change.SecretsPath, ["key"] = AppEmail.PasswordKey, ["action"] = secretChanges ? "set" : null, ["written"] = write && secretChanges,
            };
            json["notes"] = new JsonArray([.. change.Notes.Select(n => (JsonNode)n)]);
            Print(json);
        }
        foreach (var warning in changes.Warnings) error.WriteLine($"warning: {warning}");
        if (changes.Creates.Count == 0 && changes.Inserts.Count == 0 && !secretChanges)
        {
            if (!flags.Json) output.WriteLine($"Nothing to change: {project.Name} sends email with these settings.");
            return 0;
        }
        if (!write)
        {
            if (!flags.Json)
            {
                if (!flags.Diff) Summary(changes, "Would create", "Would change", "Would add package");
                if (secretChanges) output.WriteLine($"Would put {AppEmail.PasswordKey} in the user secrets of {project.Name}");
                foreach (var note in change.Notes) output.WriteLine(note);
            }
            return 0;
        }
        ChangesetWriter.Apply(changes, project.Directory!);
        if (secretChanges) Auth.Secrets.Set(change.SecretsPath!, AppEmail.PasswordKey, password!);
        if (add)
            Record(project.Directory!, item.Manifest, new Changeset
            {
                Creates = [.. change.ItemFiles.Select(p => new FileCreate(p, null, null))], Inserts = [], Packages = [], Conflicts = [], Warnings = [],
            });
        if (flags.Json) return 0;
        Summary(changes, "Created", "Changed", "Added package");
        if (secretChanges) output.WriteLine($"Put {AppEmail.PasswordKey} in the user secrets of {project.Name} ({change.SecretsPath})");
        foreach (var note in change.Notes) output.WriteLine(note);
        output.WriteLine("izzy email check logs in to the server.");
        return 0;
    }

    // izzy email [--check]: the server's settings (the password only as set or not), whether Identity's
    // emails go through it, the settings as JSON Schema; email check connects and logs in, sending nothing.
    int DescribeEmail(Args args)
    {
        Words(args, 2, "izzy email [show] [--project <path>] [--json], or izzy email check [--project <path>] [--json]");
        var json = args.Switch("json");
        var check = args.Switch("check");
        _projectFolder = args.Take("project");
        NoSettings(args);
        var project = AppProject();
        var state = AppEmail.Read(project, userSecrets);
        var host = state.Values.GetValueOrDefault("Host");
        JsonObject? tested = null;
        if (check)
        {
            if (!state.Registered) throw new UsageException($"{project.Name} doesn't send email: izzy email add smtp adds the sender.");
            if (string.IsNullOrWhiteSpace(host)) throw new UsageException("No SMTP server is set (Email:Host), so there's nothing to check: izzy email set --host smtp.example.com.");
            var secret = state.Auth.SecretsPath is { } secrets && File.Exists(secrets) ? EmailCheck.Password(secrets) : null;
            tested = EmailCheck.Run(state.Values, secret, TimeSpan.FromSeconds(15));
        }
        if (json)
        {
            var settings = new JsonObject();
            foreach (var field in AppEmail.Fields)
            {
                var property = new JsonObject { ["title"] = field.Title, ["description"] = field.Description, ["type"] = field.Name == "Port" ? "integer" : "string" };
                if (field.Choices is { } choices) property["enum"] = new JsonArray([.. choices.Select(c => (JsonNode)c)]);
                // An address or nothing, as email add smtp and email set check it.
                if (field.Name == "From") property["pattern"] = AppEmail.AddressPattern;
                var value = AppEmail.Shown(field, state.Values.GetValueOrDefault(field.Name)) ?? field.Default;
                property["default"] = field.Name == "Port" && int.TryParse(value, out var port) ? port : value;
                property["x-option"] = field.Option;
                // Without them the app sends nothing, though izzy writes the rest.
                if (field.Name is "Host" or "From") property["x-required-for"] = new JsonArray("smtp");
                settings[field.Name] = property;
            }
            settings["Password"] = new JsonObject
            {
                ["title"] = "Password", ["type"] = "string", ["writeOnly"] = true, ["x-option"] = "password-stdin",
                ["description"] = "The account's password or API key. It goes to the project's user secrets on this machine, never into appsettings.json; --password-stdin reads it.",
            };
            var described = new JsonObject
            {
                ["version"] = Generator.IzzyBlazorVersion,
                ["project"] = new JsonObject { ["name"] = project.Name, ["folder"] = project.Directory, ["server"] = project.Host },
                ["provider"] = state.Registered ? "smtp" : null,
                ["sender"] = state.Registered ? project.Host + AppEmail.SenderPath : null,
                ["identity"] = state.Auth.Individual ? new JsonObject { ["sender"] = state.IdentitySender, ["throughEmailSender"] = state.Identity } : null,
                ["logsOnly"] = state.Registered && string.IsNullOrWhiteSpace(host),
                ["password"] = new JsonObject { ["set"] = state.PasswordSet, ["key"] = AppEmail.PasswordKey, ["inSettings"] = state.PasswordInSettings },
                ["userSecrets"] = new JsonObject { ["id"] = state.Auth.SecretsId, ["path"] = state.Auth.SecretsPath },
                ["settings"] = new JsonObject
                {
                    ["type"] = "object", ["properties"] = settings,
                    // Where to start: each fills the settings it names, and says what the password is.
                    ["x-presets"] = new JsonArray([.. AppEmail.Presets.Select(p => (JsonNode)new JsonObject
                    {
                        ["id"] = p.Id, ["title"] = p.Title, ["description"] = p.Description,
                        ["values"] = new JsonObject(p.Values.Select(v => KeyValuePair.Create(v.Key, v.Value is int n ? (JsonNode?)n : (string)v.Value))),
                        ["passwordHint"] = p.PasswordHint, ["docs"] = p.Docs,
                    })]),
                },
                ["warnings"] = new JsonArray([.. state.Warnings.Select(w => (JsonNode)w)]),
                ["warningsDetail"] = WarningDetails.Of(state.Warnings),
            };
            if (tested is not null) described["check"] = tested;
            Print(described);
            return tested is not null && !(bool)tested["ok"]! ? 1 : 0;
        }
        output.WriteLine($"{project.Name} ({project.Host}{project.Name}.csproj)");
        string Row(string title, string value) => $"  {title,-12}{value}";
        if (!state.Registered)
        {
            output.WriteLine(Row("Email", state.IdentitySender is { } own ? $"none of izzy's (Identity's emails: {own})" : "(none)"));
            output.WriteLine();
            output.WriteLine("izzy email add smtp adds an SMTP sender.");
            foreach (var warning in state.Warnings) error.WriteLine($"warning: {warning}");
            return 0;
        }
        string? V(string name) => state.Values.GetValueOrDefault(name) is { Length: > 0 } v ? v : null;
        output.WriteLine(Row("Email", string.IsNullOrWhiteSpace(host)
            ? "SMTP, no server set: in Development each email goes to the log"
            : $"SMTP, {host}:{V("Port") ?? "587"}, {(AppEmail.Shown(AppEmail.Fields[2], V("Security")) ?? "auto") switch { "none" => "no TLS", "ssl" => "TLS", "starttls" => "STARTTLS", _ => "TLS or STARTTLS as the server offers" }}"));
        output.WriteLine(Row("Login", V("UserName") is { } user ? $"{user}, password {(state.PasswordSet ? "in user secrets" : "not set")}" : "(none)"));
        output.WriteLine(Row("From", V("From") is { } from ? (V("FromName") is { } name ? $"{name} <{from}>" : from) : "(not set)"));
        if (state.Auth.Individual)
            output.WriteLine(Row("Identity", state.Identity ? "confirmation and reset emails go through it" : $"sent by {state.IdentitySender ?? "nothing registered"}"));
        if (tested is not null)
            output.WriteLine(Row("Check", (bool)tested["ok"]!
                ? $"connected{((bool)tested["authenticated"]! ? " and logged in" : "")}"
                : $"failed ({(string)tested["error"]!["kind"]!}): {(string)tested["error"]!["message"]!}"));
        output.WriteLine();
        output.WriteLine("izzy email set --<setting> <value> changes it; izzy email check logs in to the server.");
        foreach (var warning in state.Warnings) error.WriteLine($"warning: {warning}");
        return tested is not null && !(bool)tested["ok"]! ? 1 : 0;
    }
}

/// <summary>email check: connects to the server and logs in as the app would, sending nothing.</summary>
static class EmailCheck
{
    public static string? Password(string secretsPath)
    {
        try
        {
            var root = JsonNode.Parse(File.ReadAllText(secretsPath)) as JsonObject;
            if (root?.FirstOrDefault(p => p.Key.Equals(AppEmail.PasswordKey, StringComparison.OrdinalIgnoreCase)).Value is JsonValue flat) return (string?)flat;
            return (root?.FirstOrDefault(p => p.Key.Equals("Email", StringComparison.OrdinalIgnoreCase)).Value as JsonObject)
                ?.FirstOrDefault(p => p.Key.Equals("Password", StringComparison.OrdinalIgnoreCase)).Value is JsonValue nested ? (string?)nested : null;
        }
        catch (System.Text.Json.JsonException) { return null; }
    }

    public static JsonObject Run(IReadOnlyDictionary<string, string?> values, string? password, TimeSpan timeout)
    {
        var host = values.GetValueOrDefault("Host")!;
        var port = int.TryParse(values.GetValueOrDefault("Port"), out var p) ? p : 587;
        var security = Enum.TryParse<MailKit.Security.SecureSocketOptions>(values.GetValueOrDefault("Security"), true, out var s) ? s : MailKit.Security.SecureSocketOptions.Auto;
        var user = values.GetValueOrDefault("UserName");
        using var limit = new CancellationTokenSource(timeout);
        using var client = new MailKit.Net.Smtp.SmtpClient { Timeout = (int)timeout.TotalMilliseconds };
        try
        {
            client.ConnectAsync(host, port, security, limit.Token).GetAwaiter().GetResult();
            var authenticated = false;
            if (!string.IsNullOrEmpty(user))
            {
                if (password is null) return Failed("auth", "The server's password isn't in user secrets: izzy email set --password-stdin.");
                client.AuthenticateAsync(user, password, limit.Token).GetAwaiter().GetResult();
                authenticated = true;
            }
            client.DisconnectAsync(true, limit.Token).GetAwaiter().GetResult();
            return new JsonObject { ["ok"] = true, ["authenticated"] = authenticated, ["secure"] = client.IsSecure };
        }
        catch (MailKit.Security.AuthenticationException e) { return Failed("auth", e.Message); }
        catch (MailKit.Security.SslHandshakeException e) { return Failed("tls", e.Message.Split('\n')[0]); }
        catch (Exception e) when (e is System.Net.Sockets.SocketException or OperationCanceledException or TimeoutException or IOException)
        {
            return Failed("network", e is OperationCanceledException ? $"No answer from {host}:{port} in {(int)timeout.TotalSeconds} seconds." : e.Message);
        }
        catch (Exception e) when (e is MailKit.ProtocolException or MailKit.Net.Smtp.SmtpCommandException or MailKit.Net.Smtp.SmtpProtocolException or NotSupportedException)
        {
            return Failed("other", e.Message);
        }
    }

    static JsonObject Failed(string kind, string message) => new() { ["ok"] = false, ["error"] = new JsonObject { ["kind"] = kind, ["message"] = message } };
}
