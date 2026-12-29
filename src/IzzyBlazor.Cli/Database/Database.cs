using System.Data.Common;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Npgsql;

namespace IzzyBlazor.Cli;

/// <summary>
/// The app's database (izzy database add, database set, izzy database): the DbContext Program.cs registers
/// and the provider its options call (UseSqlite, UseSqlServer, UseNpgsql), the provider's package, the connection
/// string (ConnectionStrings:DefaultConnection) as the app reads it, and the migrations. A password never goes
/// into appsettings.json: the whole string goes to the project's user secrets, and appsettings.json keeps it
/// without the password.
/// </summary>
static partial class Database
{
    /// <summary>The providers, as --provider names them.</summary>
    public static readonly string[] Providers = ["sqlite", "sqlserver", "postgres"];

    /// <summary>The connection a new app's database reads, as Microsoft's template names it.</summary>
    public const string DefaultName = "DefaultConnection";

    public static string Title(string provider) => provider switch { "sqlite" => "SQLite", "sqlserver" => "SQL Server", _ => "PostgreSQL" };

    static string Package(string provider) => provider switch
    {
        "sqlite" => "Microsoft.EntityFrameworkCore.Sqlite", "sqlserver" => "Microsoft.EntityFrameworkCore.SqlServer", _ => "Npgsql.EntityFrameworkCore.PostgreSQL",
    };

    public static string PackageOf(string provider) => Package(provider);

    /// <summary>The string's fields (<see cref="Values"/>), or null when its provider's client can't read it.</summary>
    public static JsonObject? TryValues(string provider, string text) => TryParse(provider, text) is { } b ? Values(provider, b) : null;

    static string Method(string provider) => provider switch { "sqlite" => "UseSqlite", "sqlserver" => "UseSqlServer", _ => "UseNpgsql" };

    static readonly Dictionary<string, string> MethodProviders = new()
    {
        ["UseSqlite"] = "sqlite", ["UseSqlServer"] = "sqlserver", ["UseAzureSql"] = "sqlserver", ["UseNpgsql"] = "postgres",
    };

    /// <summary>The provider a context is registered with; null when it isn't registered here, or its options name none.</summary>
    public static string? ProviderOf(ProjectInfo project, string context) =>
        ServerSources(project).SelectMany(s => Registrations(s.Path, s.Text)).Where(r => r.Context == context && r.Method is not null).Select(r => MethodProviders[r.Method!]).FirstOrDefault();

    // The starter's folder of each provider's Identity migrations.
    static string TemplateFolder(string provider) => provider switch { "sqlite" => "SqlLite", "sqlserver" => "SqlServer", _ => "Postgres" };

    /// <summary>The Identity migration the blazor starter ships for every provider.</summary>
    const string IdentityMigration = "00000000000000_CreateIdentitySchema";

    /// <summary>A setting of the connection: its name in the schema, its option, title, what it says and the providers it's for.</summary>
    public sealed record Field(string Name, string Option, string Title, string Description, string[] For, string Type = "string", string[]? Choices = null);

    public static readonly string[] SqlServerAuth = ["sql", "windows", "entra-default", "entra-managed-identity", "entra-service-principal"];

    public static readonly string[] SslModes = ["disable", "allow", "prefer", "require", "verify-ca", "verify-full"];

    public static readonly Field[] Fields =
    [
        new("File", "file", "File", "The database file, from the server project's folder, such as Data/app.db.", ["sqlite"]),
        new("Host", "host", "Server", "The server's name or address, such as localhost or db.example.com. For SQL Server an instance too (localhost\\SQLEXPRESS), or LocalDB: (localdb)\\mssqllocaldb.", ["sqlserver", "postgres"]),
        new("Port", "port", "Port", "The server's port, when it isn't the provider's own (1433 for SQL Server, 5432 for PostgreSQL).", ["sqlserver", "postgres"], "integer"),
        new("Name", "name", "Database", "The database's name on the server.", ["sqlserver", "postgres"]),
        new("Auth", "auth", "Authentication", "How the app logs in to SQL Server: sql (a user and password), windows (the Windows account the app runs as), entra-default (Microsoft Entra ID as you're logged in to Azure on this machine), entra-managed-identity (an Azure app's managed identity: no password) or entra-service-principal (an app registration's client id and secret).", ["sqlserver"], Choices: SqlServerAuth),
        new("User", "user", "User", "The user the app logs in as: a SQL Server login, a PostgreSQL role, or with entra-service-principal the app registration's client id (entra-managed-identity: a user-assigned identity's client id).", ["sqlserver", "postgres"]),
        new("Password", "password", "Password", "The user's password (with entra-service-principal, the client secret). It goes to the project's user secrets on this machine, never into appsettings.json. --password-stdin reads it from standard input.", ["sqlserver", "postgres"]),
        new("Encrypt", "encrypt", "Encrypt", "Whether the connection to SQL Server is encrypted: true (the default), strict (TDS 8, the certificate always checked) or false.", ["sqlserver"], Choices: ["true", "strict", "false"]),
        new("TrustServerCertificate", "trust-server-certificate", "Trust the server's certificate", "Accepts a certificate nothing vouches for, such as a local SQL Server's own. For development only: it lets anyone between the app and the server read the connection.", ["sqlserver"], "boolean"),
        new("SslMode", "ssl-mode", "SSL mode", "How the connection to PostgreSQL uses TLS: disable, allow, prefer (Npgsql's default), require, verify-ca or verify-full (the certificate and the host checked, for production).", ["postgres"], Choices: SslModes),
    ];

    // ---------------------------------------------------------------- What the app has

    /// <summary>Where Program.cs registers a DbContext: its call, the provider's method and the connection it reads.</summary>
    public sealed record Registration(string Path, int Line, string Context, string Call, string? Method, int MethodStart, int MethodLength, int MethodArguments, string? ConnectionName);

    /// <summary>A DbContext class in the app.</summary>
    public sealed record ContextClass(string Name, string Namespace, string Path);

    /// <summary>A migration in the app's source: its id, the context it's for and its file.</summary>
    public sealed record Migration(string Id, string? Context, string Path, string? Namespace);

    /// <summary>The app's database as it is.</summary>
    public sealed record State
    {
        public required ProjectInfo Project { get; init; }
        public required string ProgramCs { get; init; }
        public required string Csproj { get; init; }
        public Registration? Registration { get; init; }
        public required List<ContextClass> Contexts { get; init; }
        public string? Provider { get; init; }
        public required string ConnectionName { get; init; }
        /// <summary>The connection string as the app reads it in this environment, secrets and all: never printed.</summary>
        public string? Connection { get; init; }
        /// <summary>Where it comes from: appsettings.json, appsettings.Development.json, user-secrets or environment.</summary>
        public string? Source { get; init; }
        public string? UserSecretsId { get; init; }
        public string? SecretsPath { get; init; }
        /// <summary>The user secrets folder izzy was given (a test's), or null for the machine's.</summary>
        public string? SecretsRoot { get; init; }
        public required string Environment { get; init; }
        public required List<Migration> Migrations { get; init; }
        /// <summary>The provider the migrations' snapshot was made for.</summary>
        public string? MigrationsProvider { get; init; }
        public string? EfVersion { get; init; }
        public required Dictionary<string, string> Packages { get; init; }
        public required List<string> Warnings { get; init; }

        /// <summary>
        /// A connection of the app's beside its database (--connection Legacy): a database to pull from, whose
        /// registration, when there is one, is the pulled context's. It has no migrations, and nothing of the
        /// app's database (its context, its migrations, its package) is changed through it.
        /// </summary>
        public bool Named { get; init; }

        /// <summary>The app's database's connection, when this is another one.</summary>
        public string? MainConnectionName { get; init; }

        /// <summary>The server project's folder, which a SQLite file's path is from.</summary>
        public string ContentRoot => System.IO.Path.GetFullPath(System.IO.Path.Combine(Project.Directory!, Project.Host));

        /// <summary>The migrations of the registered context (none for another connection's).</summary>
        public List<Migration> Own => Named && Registration is null ? []
            : [.. Migrations.Where(m => Registration is null || m.Context is null || m.Context == Registration.Context || m.Context.EndsWith("." + Registration.Context, StringComparison.Ordinal))];

        /// <summary>A dotnet ef line for the registered context, as it runs from the folder izzy ran in.</summary>
        public string Ef(string command) => Database.Ef(Project, command, Registration?.Context, Contexts.Count > 1);
    }

    /// <summary>The id of a connection's entry in .izzy/items.json, which keeps the provider of a connection no context reads yet.</summary>
    public const string ConnectionId = "database-connection";

    /// <summary>The connections database add --connection recorded: name and provider.</summary>
    public static Dictionary<string, string> RecordedConnections(ProjectInfo project)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (JsonNode.Parse(project.ReadFile(".izzy/items.json") ?? "{}")?["items"] is JsonArray items)
                foreach (var item in items.OfType<JsonObject>().Where(i => (string?)i["id"] == ConnectionId))
                    if ((string?)item["settings"]?["Name"] is { } name && (string?)item["settings"]?["Provider"] is { } provider) found[name] = provider;
        }
        catch (System.Text.Json.JsonException) { }
        return found;
    }

    /// <summary>.izzy/items.json with a connection's provider recorded (one entry per name).</summary>
    public static void RecordConnection(string directory, string name, string provider, System.Text.Json.JsonSerializerOptions json)
    {
        var path = System.IO.Path.Combine(directory, ".izzy", "items.json");
        JsonObject root;
        try { root = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? [] : []; }
        catch (System.Text.Json.JsonException)
        {
            throw new UsageException($".izzy/items.json isn't valid JSON, so the provider of {name} wasn't recorded in it. The files above were written.");
        }
        if (root["items"] is not JsonArray items) root["items"] = items = [];
        var earlier = items.OfType<JsonObject>().FirstOrDefault(i => (string?)i["id"] == ConnectionId && string.Equals((string?)i["settings"]?["Name"], name, StringComparison.OrdinalIgnoreCase));
        if (earlier is not null && (string?)earlier["settings"]?["Provider"] == provider) return;
        if (earlier is not null) items.Remove(earlier);
        items.Add(new JsonObject
        {
            ["key"] = (string?)earlier?["key"] ?? Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(4)),
            ["id"] = ConnectionId,
            ["version"] = Generator.IzzyBlazorVersion,
            ["settings"] = new JsonObject { ["Name"] = name, ["Provider"] = provider },
        });
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllText(path, root.ToJsonString(json) + "\n");
    }

    /// <summary>A connection of the app's, as izzy database lists them.</summary>
    public sealed record ConnectionInfo(string Name, string? Provider, string? Context, string? Value, string? Source, bool Main);

    /// <summary>
    /// Every connection string the app has (ConnectionStrings in its settings, user secrets and environment, and
    /// those database add --connection recorded), the app's database's first, each with its provider and the
    /// context that reads it.
    /// </summary>
    public static List<ConnectionInfo> Connections(State state)
    {
        var project = state.Project;
        var config = Configuration(project, state.Environment, state.SecretsPath).Config;
        var recorded = RecordedConnections(project);
        var names = config.GetSection("ConnectionStrings").GetChildren().Where(c => !string.IsNullOrWhiteSpace(c.Value)).Select(c => c.Key)
            .Concat(recorded.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var main = state.Named ? state.MainConnectionName ?? DefaultName : state.ConnectionName;
        var registrations = ServerSources(project).SelectMany(s => Registrations(s.Path, s.Text)).ToList();
        var list = new List<ConnectionInfo>();
        foreach (var name in names.OrderBy(n => n.Equals(main, StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            var registration = registrations.FirstOrDefault(r => string.Equals(r.ConnectionName, name, StringComparison.OrdinalIgnoreCase));
            var provider = registration?.Method is { } m && MethodProviders.TryGetValue(m, out var p) ? p : recorded.GetValueOrDefault(name);
            var (value, source) = Resolve(project, name, state.Environment, state.SecretsPath);
            list.Add(new ConnectionInfo(name, provider, registration?.Context, value is null || provider is null ? null : Masked(provider, value), source, name.Equals(main, StringComparison.OrdinalIgnoreCase)));
        }
        return list;
    }

    /// <summary>
    /// The app's database: Program.cs's registration (the server project's .cs files, Program.cs first), the
    /// connection through the standard configuration sources in their order (appsettings.json, the environment's
    /// file, user secrets in Development, environment variables), the packages and the migrations.
    /// </summary>
    /// <param name="secretsRoot">The user secrets folder (each id's folder in it), or null for the machine's.</param>
    /// <param name="context">The DbContext whose registration to read (the accounts' one); null for the first.</param>
    /// <param name="connectionName">Another connection of the app's to read (--connection Legacy), or null for the app's database's.</param>
    public static State Read(ProjectInfo project, string? secretsRoot, string? context = null, string? connectionName = null)
    {
        var warnings = new List<string>();
        var sources = ServerSources(project);
        var programCs = project.Host + "Program.cs";
        Registration? registration = null;
        var all = sources.OrderBy(s => s.Path == programCs ? 0 : 1).SelectMany(s => Registrations(s.Path, s.Text)).ToList();
        registration = all.FirstOrDefault(r => context is null || r.Context == context || r.Context.EndsWith("." + context, StringComparison.Ordinal));
        // Another connection: the context that reads it (a pulled one), if any. The app's database's own name is the app's database.
        var mainName = registration?.ConnectionName ?? DefaultName;
        var named = connectionName is not null && !connectionName.Equals(mainName, StringComparison.OrdinalIgnoreCase);
        if (named) registration = all.FirstOrDefault(r => string.Equals(r.ConnectionName, connectionName, StringComparison.OrdinalIgnoreCase));
        var contexts = ContextClasses(sources);
        var csproj = project.Host + project.Name + ".csproj";
        var csprojText = project.ReadFile(csproj) ?? "";
        var packages = PackageReferences(csprojText);
        var provider = registration?.Method is { } m && MethodProviders.TryGetValue(m, out var p) ? p
            : named ? RecordedConnections(project).GetValueOrDefault(connectionName!)
            : Providers.FirstOrDefault(pr => packages.ContainsKey(Package(pr)));
        var efVersion = packages.Where(kv => Regex.IsMatch(kv.Key, @"^Microsoft\.(EntityFrameworkCore(\.\w+)?|AspNetCore\.(Identity|Diagnostics|DataProtection)\.EntityFrameworkCore)$") && kv.Value.Length > 0)
            .Select(kv => kv.Value).FirstOrDefault();
        var name = named ? registration?.ConnectionName ?? connectionName! : registration?.ConnectionName ?? DefaultName;
        var secretsId = Regex.Match(csprojText, @"<UserSecretsId>\s*(?<id>[^<]+?)\s*</UserSecretsId>") is { Success: true } idMatch ? idMatch.Groups["id"].Value : null;
        var secretsPath = secretsId is null ? null : SecretsPath(secretsId, secretsRoot);
        var environment = System.Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? System.Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") ?? "Development";
        var (connection, source) = Resolve(project, name, environment, secretsPath);

        var migrations = MigrationsIn(sources);
        string? snapshotProvider = null;
        foreach (var (_, text) in sources.Where(s => !named && Regex.IsMatch(s.Text, @":\s*ModelSnapshot\b")))
            if (registration is null || text.Contains($"typeof({registration.Context})", StringComparison.Ordinal) || Regex.IsMatch(text, $@"typeof\([\w.]*\.{Regex.Escape(registration.Context)}\)"))
                snapshotProvider = text.Contains("NpgsqlModelBuilderExtensions", StringComparison.Ordinal) || text.Contains("Npgsql:", StringComparison.Ordinal) ? "postgres"
                    : text.Contains("SqlServerModelBuilderExtensions", StringComparison.Ordinal) || text.Contains("SqlServer:", StringComparison.Ordinal) ? "sqlserver" : "sqlite";

        var state = new State
        {
            Project = project, ProgramCs = registration?.Path ?? programCs, Csproj = csproj, Registration = registration, Contexts = contexts,
            Provider = provider, ConnectionName = name, Connection = connection, Source = source, UserSecretsId = secretsId, SecretsPath = secretsPath, SecretsRoot = secretsRoot,
            Environment = environment, Migrations = migrations, MigrationsProvider = snapshotProvider, EfVersion = efVersion, Packages = packages, Warnings = warnings,
            Named = named, MainConnectionName = named ? mainName : null,
        };

        // What's wrong or half done.
        if (named)
        {
            if (connection is null && provider is null)
                return state;
            if (provider is null)
                warnings.Add($"izzy doesn't know which database {name} is: izzy database set --connection {name} --provider sqlite|sqlserver|postgres says.");
            else if (!packages.ContainsKey(Package(provider)) && !(provider == "sqlserver" && registration?.Method == "UseAzureSql"))
                warnings.Add($"{name} is {Title(provider)}, and {csproj} doesn't reference {Package(provider)}: izzy database set --connection {name} adds it.");
            if (connection is null)
                warnings.Add($"No connection string {name} in appsettings.json, appsettings.{environment}.json, user secrets or the environment. izzy database add --connection {name} adds it.");
        }
        else if (registration is null)
        {
            warnings.Add(contexts.Count > 0
                ? $"{string.Join(" and ", contexts.Select(c => c.Name))} {(contexts.Count == 1 ? "isn't" : "aren't")} registered in {programCs} (AddDbContext), so the app has no database to use. izzy database add registers {(contexts.Count == 1 ? "it" : "one")}."
                : "The app has no database. izzy database add --provider sqlite adds one: a DbContext, its registration and its connection.");
            return state;
        }
        else
        {
            if (registration.Method is null)
                warnings.Add($"{registration.Path}:{registration.Line} registers {registration.Context} without UseSqlite, UseSqlServer or UseNpgsql in its options, so izzy can't tell its provider.");
            else if (!packages.ContainsKey(Package(provider!)) && !(provider == "sqlserver" && registration.Method == "UseAzureSql"))
                warnings.Add($"{registration.Path}:{registration.Line} calls {registration.Method}, and {csproj} doesn't reference {Package(provider!)}: add it, or izzy database set --provider {provider} adds it.");
            if (connection is null)
                warnings.Add($"No connection string {name} in appsettings.json, appsettings.{environment}.json, user secrets or the environment, so the app stops at startup. izzy database set sets it.");
        }
        foreach (var file in new[] { "appsettings.json", $"appsettings.{environment}.json", "appsettings.Production.json" }.Distinct())
            if (project.ReadFile(project.Host + file) is { } json && Json.ConnectionStrings(json) is { } strings)
                foreach (var (key, value) in strings)
                    if (provider is not null && TryParse(provider, value) is { } parsed && HasSecret(parsed))
                        warnings.Add($"{project.Host}{file} has the database password in ConnectionStrings:{key}: anyone with the code has it. izzy database set{(named ? " --connection " + name : "")} --password-stdin moves it to user secrets (izzy database set{(named ? " --connection " + name : "")} with no other change does too), and in production the ConnectionStrings__{key} environment variable or Key Vault holds it. If the file was ever committed, change the password.");
        if (provider is not null && provider != "sqlite" && secretsId is null)
            warnings.Add($"{csproj} has no UserSecretsId, so a password has nowhere to go on this machine but appsettings.json. izzy database set adds one when it writes a password.");
        if (connection is not null && provider is not null && TryParse(provider, connection) is { } current)
        {
            if (current is SqlConnectionStringBuilder sql)
            {
                if (sql.DataSource.Contains("(localdb)", StringComparison.OrdinalIgnoreCase) && !OperatingSystem.IsWindows())
                    warnings.Add("The connection is SQL Server LocalDB, which runs only on Windows. On this machine, run SQL Server in a container and point the app at it: izzy database set --host localhost --auth sql --user sa --password-stdin --trust-server-certificate.");
                if (sql.TrustServerCertificate)
                    warnings.Add($"The connection trusts the server's certificate whatever it is (TrustServerCertificate): for development only. In production, give the server a certificate the machine trusts and take it out (izzy database set{(named ? " --connection " + name : "")} --trust-server-certificate false).");
            }
        }
        if (source == "environment")
            warnings.Add($"The ConnectionStrings__{name} environment variable is set here, so the app (and izzy's check) read it instead of the project's files.");
        if (snapshotProvider is not null && provider is not null && snapshotProvider != provider)
            warnings.Add($"The migrations of {registration!.Context} were made for {Title(snapshotProvider)}, and the app is on {Title(provider)}: they won't make the right tables. izzy database set --new-migrations replaces them with one for {Title(provider)}.");
        return state;
    }

    // The server project's .cs files, not the .Client project's.
    internal static List<(string Path, string Text)> ServerSources(ProjectInfo project) =>
        [.. AppTokens.Sources(project).Where(s => s.Path.EndsWith(".cs", StringComparison.Ordinal) && s.Path.StartsWith(project.Host, StringComparison.Ordinal)
            && (project.Client is null || !s.Path.StartsWith(project.Client, StringComparison.Ordinal)))];

    /// <summary>The AddDbContext calls in a file (AddDbContextFactory and the pooled ones too).</summary>
    static IEnumerable<Registration> Registrations(string path, string code)
    {
        if (!code.Contains("AddDbContext", StringComparison.Ordinal) && !code.Contains("DbContextFactory", StringComparison.Ordinal)) yield break;
        var root = CSharpSyntaxTree.ParseText(code).GetRoot();
        foreach (var call in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (call.Expression is not MemberAccessExpressionSyntax { Name: GenericNameSyntax { TypeArgumentList.Arguments: [var type] } generic }
                || generic.Identifier.Text is not ("AddDbContext" or "AddDbContextFactory" or "AddDbContextPool" or "AddPooledDbContextFactory")) continue;
            var context = type.ToString().Split('.')[^1];
            var use = call.ArgumentList.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(i => i.Expression is MemberAccessExpressionSyntax ma && MethodProviders.ContainsKey(ma.Name.Identifier.Text));
            var name = use is null ? null : ((MemberAccessExpressionSyntax)use.Expression).Name;
            var line = code[..call.SpanStart].Count(c => c == '\n') + 1;
            yield return new Registration(path, line, context, generic.Identifier.Text, name?.Identifier.Text, name?.Identifier.SpanStart ?? -1, name?.Identifier.Span.Length ?? 0,
                use?.ArgumentList.Arguments.Count ?? 0, ConnectionName(root, use));
        }
    }

    // The connection string a provider's call reads: GetConnectionString("X") in its argument, or in the variable it names.
    static string? ConnectionName(SyntaxNode root, InvocationExpressionSyntax? use)
    {
        static string? Named(SyntaxNode? node) => node?.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "GetConnectionString" } && i.ArgumentList.Arguments.Count == 1)
            .Select(i => i.ArgumentList.Arguments[0].Expression).OfType<LiteralExpressionSyntax>().Select(l => l.Token.ValueText).FirstOrDefault();
        if (use?.ArgumentList.Arguments.FirstOrDefault()?.Expression is not { } argument) return Named(root);
        if (Named(argument) is { } direct) return direct;
        if (argument is IdentifierNameSyntax id && root.DescendantNodes().OfType<VariableDeclaratorSyntax>().FirstOrDefault(v => v.Identifier.Text == id.Identifier.Text) is { Initializer: { } init })
            return Named(init);
        // A string written in place: a SQLite file, say. Not a connection by name.
        return argument is LiteralExpressionSyntax ? null : Named(root);
    }

    static List<ContextClass> ContextClasses(List<(string Path, string Text)> sources)
    {
        var found = new List<ContextClass>();
        foreach (var (path, text) in sources.Where(s => s.Text.Contains("DbContext", StringComparison.Ordinal) || s.Text.Contains("IdentityUserContext", StringComparison.Ordinal)))
            foreach (var c in CSharpSyntaxTree.ParseText(text).GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>())
                if (c.BaseList?.Types.FirstOrDefault()?.Type.ToString() is { } baseType && Regex.IsMatch(baseType, @"^(Microsoft\.EntityFrameworkCore\.)?(DbContext|IdentityDbContext|IdentityUserContext|ApiAuthorizationDbContext)\b")
                    && !c.Modifiers.Any(SyntaxKind.AbstractKeyword))
                    found.Add(new ContextClass(c.Identifier.Text, Namespace(c), path));
        return found;
    }

    static string Namespace(SyntaxNode node) =>
        string.Join('.', node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(n => n.Name.ToString()));

    static List<Migration> MigrationsIn(List<(string Path, string Text)> sources)
    {
        var found = new List<Migration>();
        foreach (var (path, text) in sources.Where(s => s.Text.Contains("[Migration(", StringComparison.Ordinal)))
            foreach (Match m in Regex.Matches(text, @"\[Migration\(""(?<id>[^""]+)""\)\]"))
            {
                var before = text[..m.Index];
                var context = Regex.Matches(before, @"\[DbContext\(typeof\((?<c>[\w.]+)\)\)\]") is { Count: > 0 } c ? c[^1].Groups["c"].Value.Split('.')[^1] : null;
                var ns = Regex.Matches(before, @"^\s*namespace\s+(?<n>[\w.]+)", RegexOptions.Multiline) is { Count: > 0 } n ? n[^1].Groups["n"].Value : null;
                found.Add(new Migration(m.Groups["id"].Value, context, path, ns));
            }
        return [.. found.OrderBy(m => m.Id, StringComparer.Ordinal)];
    }

    static Dictionary<string, string> PackageReferences(string csproj)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(csproj, @"<PackageReference\b[^>]*\bInclude=""(?<id>[^""]+)""[^>]*>"))
            found.TryAdd(m.Groups["id"].Value, Regex.Match(m.Value, @"\bVersion=""(?<v>[^""]*)""") is { Success: true } v ? v.Groups["v"].Value : "");
        return found;
    }

    /// <summary>Where a project's user secrets are, as dotnet user-secrets and the configuration builder find them.</summary>
    public static string SecretsPath(string id, string? root) =>
        root is null ? Microsoft.Extensions.Configuration.UserSecrets.PathHelper.GetSecretsPathFromSecretsId(id) : System.IO.Path.Combine(root, id, "secrets.json");

    /// <summary>
    /// The connection string as the app reads it in <paramref name="environment"/>, and where from: the standard
    /// configuration builder's sources in the app's order, the last one that has it winning.
    /// </summary>
    static (string? Value, string? Source) Resolve(ProjectInfo project, string name, string environment, string? secretsPath)
    {
        var (config, labels) = Configuration(project, environment, secretsPath);
        var providers = config.Providers.ToList();
        for (var i = providers.Count - 1; i >= 0; i--)
            if (providers[i].TryGet($"ConnectionStrings:{name}", out var value) && !string.IsNullOrWhiteSpace(value))
                return (value, labels[i]);
        return (null, null);
    }

    // The app's configuration as it reads it in an environment, and each source's label.
    static (IConfigurationRoot Config, List<string> Labels) Configuration(ProjectInfo project, string environment, string? secretsPath)
    {
        var folder = System.IO.Path.GetFullPath(System.IO.Path.Combine(project.Directory!, project.Host));
        var builder = new ConfigurationBuilder();
        var labels = new List<string>();
        void Json(string directory, string file, string label)
        {
            if (!Directory.Exists(directory)) return;
            builder.AddJsonFile(new PhysicalFileProvider(directory), file, optional: true, reloadOnChange: false);
            labels.Add(label);
        }
        Json(folder, "appsettings.json", "appsettings.json");
        Json(folder, $"appsettings.{environment}.json", $"appsettings.{environment}.json");
        if (environment == "Development" && secretsPath is not null) Json(System.IO.Path.GetDirectoryName(secretsPath)!, System.IO.Path.GetFileName(secretsPath), "user-secrets");
        builder.AddEnvironmentVariables();
        labels.Add("environment");
        IConfigurationRoot config;
        try { config = builder.Build(); }
        catch (Exception e) when (e is FormatException or InvalidDataException or System.Text.Json.JsonException)
        {
            throw new UsageException($"A settings file of the app's isn't valid JSON: {e.InnerException?.Message ?? e.Message} Fix it, then run izzy again.");
        }
        return (config, labels);
    }

    // ---------------------------------------------------------------- Connection strings

    static DbConnectionStringBuilder Builder(string provider) => provider switch
    {
        "sqlite" => new SqliteConnectionStringBuilder(),
        "sqlserver" => new SqlConnectionStringBuilder(),
        _ => new NpgsqlConnectionStringBuilder(),
    };

    /// <summary>A connection string read by its provider's own builder, as the app's would read it.</summary>
    public static DbConnectionStringBuilder Parse(string provider, string text)
    {
        var builder = Builder(provider);
        try { builder.ConnectionString = text; }
        catch (Exception e) when (e is ArgumentException or FormatException or KeyNotFoundException or InvalidOperationException)
        {
            throw new UsageException($"izzy can't read that as a {Title(provider)} connection string: {e.Message}");
        }
        return builder;
    }

    static DbConnectionStringBuilder? TryParse(string provider, string text)
    {
        try { return Parse(provider, text); }
        catch (UsageException) { return null; }
    }

    static string? Password(DbConnectionStringBuilder b) => b switch
    {
        SqlConnectionStringBuilder s => s.Password,
        NpgsqlConnectionStringBuilder n => n.Password,
        SqliteConnectionStringBuilder q => q.Password,
        _ => null,
    };

    // PostgreSQL's password for the client certificate's key (SSL Password), a secret as the password is.
    static string? SslPassword(DbConnectionStringBuilder b) => b is NpgsqlConnectionStringBuilder n ? n.SslPassword : null;

    /// <summary>Whether the string holds a secret: a password, an app registration's client secret, or PostgreSQL's SSL Password.</summary>
    public static bool HasSecret(DbConnectionStringBuilder b) => !string.IsNullOrEmpty(Password(b)) || !string.IsNullOrEmpty(SslPassword(b));

    static DbConnectionStringBuilder Copy(string provider, DbConnectionStringBuilder b) => Parse(provider, b.ConnectionString);

    /// <summary>The string without its password (and SSL Password), for appsettings.json.</summary>
    public static string WithoutSecret(string provider, DbConnectionStringBuilder b)
    {
        var copy = Copy(provider, b);
        copy.Remove("Password");
        if (copy is NpgsqlConnectionStringBuilder) copy.Remove("SSL Password");
        return copy.ConnectionString;
    }

    /// <summary>The string with its password shown as ********, for output.</summary>
    public static string Masked(string provider, string text)
    {
        if (TryParse(provider, text) is not { } b) return "(a string izzy can't read)";
        if (!HasSecret(b)) return b.ConnectionString;
        var copy = Copy(provider, b);
        if (!string.IsNullOrEmpty(Password(b))) copy["Password"] = "********";
        if (copy is NpgsqlConnectionStringBuilder n && !string.IsNullOrEmpty(n.SslPassword)) n.SslPassword = "********";
        return copy.ConnectionString;
    }

    /// <summary>The string's settings by the schema's names, with HasPassword in place of the password.</summary>
    public static JsonObject Values(string provider, DbConnectionStringBuilder b)
    {
        var o = new JsonObject();
        switch (b)
        {
            case SqliteConnectionStringBuilder q:
                o["File"] = q.DataSource;
                break;
            case SqlConnectionStringBuilder s:
                var (host, port) = SplitDataSource(s.DataSource);
                o["Host"] = host;
                o["Port"] = port;
                o["Name"] = s.InitialCatalog;
                o["Auth"] = AuthOf(s);
                o["User"] = s.UserID;
                o["Encrypt"] = s.Encrypt == SqlConnectionEncryptOption.Strict ? "strict" : s.Encrypt == SqlConnectionEncryptOption.Optional ? "false" : "true";
                o["TrustServerCertificate"] = s.TrustServerCertificate;
                break;
            case NpgsqlConnectionStringBuilder n:
                o["Host"] = n.Host;
                o["Port"] = n.ContainsKey("Port") && n.Port != NpgsqlConnection.DefaultPort ? n.Port : null;
                o["Name"] = n.Database;
                o["User"] = n.Username;
                o["SslMode"] = Kebab(n.SslMode.ToString());
                break;
        }
        o["HasPassword"] = !string.IsNullOrEmpty(Password(b));
        foreach (var (key, value) in o.ToList())
            if (value is JsonValue v && v.TryGetValue<string>(out var text) && text.Length == 0) o[key] = null;
        return o;
    }

    static string Kebab(string name) => Regex.Replace(name, @"(?<=[a-z])(?=[A-Z])", "-").ToLowerInvariant().Replace("verify-c-a", "verify-ca", StringComparison.Ordinal);

    // Data Source as host and port: tcp:db.example.com,1433 is db.example.com and 1433.
    static (string Host, int? Port) SplitDataSource(string dataSource)
    {
        var host = Regex.Replace(dataSource ?? "", @"^(tcp|np|lpc|admin):", "", RegexOptions.IgnoreCase);
        var comma = host.LastIndexOf(',');
        return comma > 0 && int.TryParse(host[(comma + 1)..].Trim(), out var port) ? (host[..comma].Trim(), port) : (host.Trim(), null);
    }

    static string AuthOf(SqlConnectionStringBuilder s) => s.Authentication switch
    {
        SqlAuthenticationMethod.ActiveDirectoryDefault => "entra-default",
        SqlAuthenticationMethod.ActiveDirectoryManagedIdentity or SqlAuthenticationMethod.ActiveDirectoryMSI => "entra-managed-identity",
        SqlAuthenticationMethod.ActiveDirectoryServicePrincipal => "entra-service-principal",
        SqlAuthenticationMethod.ActiveDirectoryIntegrated => "windows",
        _ when s.IntegratedSecurity => "windows",
        _ => "sql",
    };

    /// <summary>The string a database starts with when nothing is given: the starter's for each provider.</summary>
    static string Default(string provider, ProjectInfo project) => provider switch
    {
        "sqlite" => "DataSource=Data/app.db;Cache=Shared",
        "sqlserver" => $"Server=localhost;Database={project.RootNamespace};Trusted_Connection=True;MultipleActiveResultSets=true",
        _ => $"Host=localhost;Database={Names.HostName(project.Name)};Username=postgres",
    };

    /// <summary>
    /// The fields given (by schema name) written into the string, each checked as its client would: a host and a
    /// database for a server, a user for a SQL Server login. Empty takes a field out.
    /// </summary>
    static void Apply(string provider, DbConnectionStringBuilder b, IReadOnlyDictionary<string, string> given, List<string> warnings)
    {
        string? Given(string name) => given.TryGetValue(name, out var v) ? v : null;
        if (Given("Port") is { Length: > 0 } portText && !(int.TryParse(portText, out var portNumber) && portNumber is > 0 and < 65536))
            throw new UsageException($"--port is a port number from 1 to 65535, not \"{portText}\".");
        foreach (var (name, value) in given)
        {
            var field = Fields.First(f => f.Name == name);
            if (!field.For.Contains(provider))
                throw new UsageException($"--{field.Option} is for {string.Join(" and ", field.For.Select(Title))}, and the database is {Title(provider)}.");
            if (field.Choices is { } choices && value.Length > 0 && !choices.Contains(value.ToLowerInvariant()))
                throw new UsageException($"--{field.Option} is one of {string.Join(", ", choices)}, not \"{value}\".");
        }
        switch (b)
        {
            case SqliteConnectionStringBuilder q:
                if (Given("File") is { } file)
                {
                    if (file.Length == 0) throw new UsageException("--file needs the database file, such as Data/app.db.");
                    q.DataSource = file;
                }
                break;
            case SqlConnectionStringBuilder s:
                if (Given("Host") is not null || Given("Port") is not null)
                {
                    var (host, oldPort) = SplitDataSource(s.DataSource);
                    host = Given("Host") ?? host;
                    var newPort = Given("Port") is { } p ? (p.Length == 0 ? null : int.Parse(p, System.Globalization.CultureInfo.InvariantCulture)) : oldPort;
                    s.DataSource = newPort is null ? host : $"{host},{newPort}";
                }
                if (Given("Name") is { } name) s.InitialCatalog = name;
                if (Given("User") is { } user)
                {
                    if (user.Length == 0) s.Remove("User ID");
                    else s.UserID = user;
                }
                if (Given("Password") is { } password)
                {
                    if (password.Length == 0) s.Remove("Password");
                    else s.Password = password;
                }
                // A user or password is a SQL login's, as sqlcmd takes -U and -P: Windows login only when neither is
                // given, and never with them.
                var loginGiven = Given("User") is { Length: > 0 } || Given("Password") is { Length: > 0 };
                if (loginGiven && Given("Auth") is { } windows && windows.Equals("windows", StringComparison.OrdinalIgnoreCase))
                    throw new UsageException("--auth windows logs in as the Windows account the app runs as, with no user or password: leave out --user and --password, or use --auth sql.");
                if (loginGiven && Given("Auth") is null && AuthOf(s) == "windows")
                {
                    s.Remove("Integrated Security");
                    if (s.Authentication == SqlAuthenticationMethod.ActiveDirectoryIntegrated) s.Remove("Authentication");
                }
                if (Given("Auth") is { } auth)
                {
                    s.Remove("Authentication");
                    s.Remove("Integrated Security");
                    switch (auth.ToLowerInvariant())
                    {
                        case "windows":
                            s.IntegratedSecurity = true;
                            s.Remove("User ID");
                            s.Remove("Password");
                            break;
                        case "entra-default":
                            s.Authentication = SqlAuthenticationMethod.ActiveDirectoryDefault;
                            s.Remove("Password");
                            if (Given("User") is null) s.Remove("User ID");
                            break;
                        case "entra-managed-identity":
                            // A user given is a user-assigned identity's client id; a SQL login's name isn't one.
                            s.Authentication = SqlAuthenticationMethod.ActiveDirectoryManagedIdentity;
                            s.Remove("Password");
                            if (Given("User") is null) s.Remove("User ID");
                            break;
                        case "entra-service-principal":
                            s.Authentication = SqlAuthenticationMethod.ActiveDirectoryServicePrincipal;
                            break;
                    }
                }
                if (Given("Encrypt") is { } encrypt)
                    s.Encrypt = encrypt.ToLowerInvariant() switch { "strict" => SqlConnectionEncryptOption.Strict, "false" => SqlConnectionEncryptOption.Optional, _ => SqlConnectionEncryptOption.Mandatory };
                if (Given("TrustServerCertificate") is { } trust)
                {
                    s.TrustServerCertificate = trust.Length == 0 || trust.Equals("true", StringComparison.OrdinalIgnoreCase) ? true
                        : trust.Equals("false", StringComparison.OrdinalIgnoreCase) ? false
                        : throw new UsageException($"--trust-server-certificate is true or false, not \"{trust}\".");
                    if (!s.TrustServerCertificate) s.Remove("Trust Server Certificate");
                }
                if (s.TrustServerCertificate)
                    warnings.Add("The connection trusts the server's certificate whatever it is (TrustServerCertificate): for development only, as with a local SQL Server's own certificate. In production give the server a certificate the machine trusts, and take this out with --trust-server-certificate false.");
                var mode = AuthOf(s);
                if (mode == "sql" && string.IsNullOrEmpty(s.UserID))
                    throw new UsageException("Logging in to SQL Server with a SQL login needs --user (and --password), or choose another way to log in: --auth windows, entra-default, entra-managed-identity or entra-service-principal.");
                if (mode == "entra-service-principal" && (string.IsNullOrEmpty(s.UserID) || string.IsNullOrEmpty(s.Password)))
                    throw new UsageException("--auth entra-service-principal logs in as an app registration: give its client id as --user and its client secret as --password (or --password-stdin).");
                if (mode == "windows" && !OperatingSystem.IsWindows() && !s.DataSource.Contains("(localdb)", StringComparison.OrdinalIgnoreCase) && given.Count > 0)
                    warnings.Add("Windows login (Integrated Security) works where the app runs as a Windows account. On this machine, use --auth sql with a user and password, or entra-default.");
                if (string.IsNullOrWhiteSpace(s.DataSource)) throw new UsageException("Give the server: --host, such as --host localhost.");
                if (string.IsNullOrWhiteSpace(s.InitialCatalog)) throw new UsageException("Give the database's name: --name.");
                break;
            case NpgsqlConnectionStringBuilder n:
                if (Given("Host") is { } h) n.Host = h;
                if (Given("Port") is { } port)
                {
                    if (port.Length == 0) n.Remove("Port");
                    else n.Port = int.Parse(port, System.Globalization.CultureInfo.InvariantCulture);
                }
                if (Given("Name") is { } db) n.Database = db;
                if (Given("User") is { } u)
                {
                    if (u.Length == 0) n.Remove("Username");
                    else n.Username = u;
                }
                if (Given("Password") is { } pw)
                {
                    if (pw.Length == 0) n.Remove("Password");
                    else n.Password = pw;
                }
                if (Given("SslMode") is { } ssl)
                {
                    if (ssl.Length == 0) n.Remove("SSL Mode");
                    else n.SslMode = Enum.Parse<SslMode>(ssl.Replace("-", "", StringComparison.Ordinal), ignoreCase: true);
                }
                if (string.IsNullOrWhiteSpace(n.Host)) throw new UsageException("Give the server: --host, such as --host localhost.");
                if (string.IsNullOrWhiteSpace(n.Database)) throw new UsageException("Give the database's name: --name.");
                break;
        }
    }

    // ---------------------------------------------------------------- Changing it

    /// <summary>What database add or database set does: the changeset, and the user secrets to write after it.</summary>
    public sealed record Change
    {
        public required Changeset Changeset { get; init; }
        public required string Provider { get; init; }
        /// <summary>The connection as written, password masked.</summary>
        public required string Masked { get; init; }
        public required string ConnectionName { get; init; }
        /// <summary>The user secrets file, its id, and the whole string to put there (null takes the key out; nothing when no change).</summary>
        public string? SecretsPath { get; init; }
        public string? SecretsId { get; init; }
        public bool WritesSecret { get; init; }
        public bool RemovesSecret { get; init; }
        /// <summary>The whole connection string, secret and all, for the user secrets. Never printed.</summary>
        public string? Secret { get; init; }
        public required List<string> Notes { get; init; }
        /// <summary>The migrations --new-migrations replaced, or null.</summary>
        public Replacement? Replaced { get; init; }
    }

    /// <summary>
    /// The changes that give the app a database (<paramref name="add"/>) or change the one it has: the provider in
    /// Program.cs and the project file, the migrations when they're the starter's, the connection string in
    /// appsettings.json and, with a secret, in user secrets.
    /// </summary>
    /// <param name="starterFile">A file of the blazor starter by its catalog path, for its per-provider migrations and AppDbContext.</param>
    public static Change Set(State state, bool add, string? provider, string? connectionString, IReadOnlyDictionary<string, string> given, bool force, Func<string, byte[]?> starterFile, bool newMigrations = false)
    {
        var project = state.Project;
        var warnings = new List<string>();
        var notes = new List<string>();
        var creates = new List<FileCreate>();
        var texts = new Dictionary<string, (string Original, string Text)>(StringComparer.Ordinal);
        string? Text(string path)
        {
            if (texts.TryGetValue(path, out var t)) return t.Text;
            if (project.ReadFile(path) is not { } read) return null;
            texts[path] = (read, read);
            return read;
        }
        void Write(string path, string text) => texts[path] = (texts[path].Original, text);

        if (provider is not null && !Providers.Contains(provider = provider.ToLowerInvariant()))
            throw new UsageException($"--provider is sqlite, sqlserver or postgres, not \"{provider}\".");
        var registration = state.Registration;
        var named = state.Named;
        if (named)
        {
            // Another connection: a database to pull from, kept as the app's database is, with no context of its own until a pull.
            var exists = state.Connection is not null || RecordedConnections(project).ContainsKey(state.ConnectionName);
            if (add && exists)
                throw new UsageException($"{project.Name} has a connection {state.ConnectionName} already{(state.Source is { } from0 ? $" ({from0})" : "")}. izzy database set --connection {state.ConnectionName} changes it.");
            if (!add && !exists)
                throw new UsageException($"{project.Name} has no connection {state.ConnectionName}. izzy database add --connection {state.ConnectionName} --provider sqlite|sqlserver|postgres adds it.");
            if (provider is null && (add || state.Provider is null))
                throw new UsageException($"Say which database {state.ConnectionName} is: --provider sqlite, sqlserver or postgres.");
            if (registration is not null && registration.Method is null)
                throw new UsageException($"{registration.Path}:{registration.Line} registers {registration.Context} without UseSqlite, UseSqlServer or UseNpgsql in its options, so izzy can't change its provider. Change it there by hand.");
        }
        else
        {
            if (add && registration is not null)
                throw new UsageException($"{project.Name} has a database: {registration.Context}{(state.Provider is { } on ? " on " + Title(on) : "")} ({registration.Path}:{registration.Line}). izzy database set changes its provider or connection, and izzy database add --connection <Name> adds another connection to pull from.");
            if (!add && registration is null)
                throw new UsageException($"{project.Name} has no database to change. izzy database add --provider sqlite (or sqlserver, postgres) adds one.");
            if (!add && registration!.Method is null)
                throw new UsageException($"{registration.Path}:{registration.Line} registers {registration.Context} without UseSqlite, UseSqlServer or UseNpgsql in its options, so izzy can't change its provider. Change it there by hand.");
        }
        var from = add ? null : state.Provider;
        var to = provider ?? from ?? "sqlite";
        var switching = from is not null && to != from;

        // Migrations another provider made, left by --force or an edit by hand, can be replaced without a switch.
        if (newMigrations)
        {
            if (named) throw new UsageException("--new-migrations is for the app's own database: another connection's models are pulled from it (izzy database pull).");
            if (add) throw new UsageException("--new-migrations is izzy database set's: a new database has no migrations to replace.");
            if (force) throw new UsageException("Give --new-migrations, which replaces the migrations, or --force, which leaves them: not both.");
            if (!switching && (state.MigrationsProvider is null || state.MigrationsProvider == to))
                throw new UsageException($"{project.Name}'s migrations are {Title(to)}'s already, so there's nothing for --new-migrations to replace. Give it with --provider, as the app changes its database.");
        }

        // The string: the one given, else the app's (when the provider stays), else the provider's starting one
        // (another connection starts empty: its server and database are the user's to give).
        var start = connectionString ?? (!switching && state.Connection is { } existing ? existing : named ? "" : Default(to, project));
        // The app's own string that its client can't read is said, not replaced.
        if (connectionString is null && start != Default(to, project) && TryParse(to, start) is null)
            throw new UsageException($"The app's connection string {state.ConnectionName} ({state.Source}) isn't one {Title(to)}'s client can read, so izzy left it. Give the whole string with --connection-string.");
        var builder = Parse(to, start);
        Apply(to, builder, given, warnings);
        if (named && builder is SqliteConnectionStringBuilder { DataSource: null or "" })
            throw new UsageException($"Give {state.ConnectionName}'s database file: --file, such as --file Data/legacy.db.");
        var written = connectionString is null && given.Count == 0 && TryParse(to, start) is { } unchanged && unchanged.EquivalentTo(builder) ? start : builder.ConnectionString;
        var final = Parse(to, written);
        var secret = HasSecret(final);
        if (to == "sqlite" && secret) warnings.Add("A SQLite database with a password needs SQLCipher (SQLitePCLRaw.bundle_e_sqlcipher) in place of the usual SQLite library.");

        // Program.cs: the provider's method, or the registration and its usings.
        if (registration is not null && switching)
        {
            var code = Text(registration.Path)!;
            Write(registration.Path, code[..registration.MethodStart] + Method(to) + code[(registration.MethodStart + registration.MethodLength)..]);
            if (registration.MethodArguments > 1)
                warnings.Add($"{registration.Path}:{registration.Line}'s {registration.Method} has options of its own after the connection: they're {Title(from!)}'s, so check them for {Title(to)}.");
            // The pages it has already send times with no zone, which PostgreSQL refuses.
            if (to == "postgres" && Text(state.ProgramCs) is { } main)
                Write(state.ProgramCs, PostgresDates.AddTo(main, project, registration.Context, creates, warnings));
        }
        if (add && !named)
        {
            var context = state.Contexts.Count == 1 ? state.Contexts[0] : null;
            if (state.Contexts.Count > 1)
                throw new UsageException($"{project.Name} has more than one DbContext ({string.Join(", ", state.Contexts.Select(c => c.Name))}) and registers none: register the one to use in Program.cs (AddDbContext), then izzy database set.");
            if (context is null)
            {
                var path = project.Host + "Data/AppDbContext.cs";
                var template = starterFile("{{ProjectName}}/Data/AppDbContext.cs") is { } bytes ? System.Text.Encoding.UTF8.GetString(bytes) : null;
                var text = (template ?? "using Microsoft.EntityFrameworkCore;\n\nnamespace {{RootNamespace}}.Data;\n\npublic class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)\n{\n}\n")
                    .Replace("{{RootNamespace}}", project.RootNamespace, StringComparison.Ordinal);
                if (project.ReadFile(path) is { } there && there != text)
                    throw new UsageException($"{path} is there already and isn't a DbContext izzy can register. Register it in Program.cs, or move it.");
                if (project.ReadFile(path) is null) creates.Add(new FileCreate(path, text, null));
                context = new ContextClass("AppDbContext", project.RootNamespace + ".Data", path);
            }
            var program = Text(state.ProgramCs) ?? throw new UsageException($"{state.ProgramCs} isn't there, so izzy can't register the database.");
            Write(state.ProgramCs, Register(program, context, to, state.ProgramCs));
        }

        // The project file: the provider's package in place of the old one, EF Core's design-time package, a UserSecretsId.
        var csproj = Text(state.Csproj) ?? throw new UsageException($"{state.Csproj} isn't there, so izzy can't add the database's packages.");
        var efVersion = state.EfVersion is { Length: > 0 } v && v[0] != '$' ? v : null;
        var major = efVersion is not null && int.TryParse(efVersion.Split('.')[0], out var m) ? m : FrameworkMajor(csproj);
        var microsoftVersion = efVersion ?? MicrosoftVersion(major);
        string VersionOf(string p) => p == "postgres" ? NpgsqlVersion(major) : microsoftVersion;
        // Another connection's old package may be the app's database's too, so it's left.
        if (from is not null && switching && !named && state.Packages.ContainsKey(Package(from)))
            csproj = Csproj.Replace(csproj, Package(from), Package(to), VersionOf(to));
        else if (!state.Packages.ContainsKey(Package(to)))
            csproj = Csproj.Add(csproj, Package(to), VersionOf(to), privateAssets: false);
        if (add && !named && !state.Packages.ContainsKey("Microsoft.EntityFrameworkCore.Design"))
            csproj = Csproj.Add(csproj, "Microsoft.EntityFrameworkCore.Design", microsoftVersion, privateAssets: true);
        var secretsId = state.UserSecretsId;
        if (secret && secretsId is null)
        {
            // Made from the project's place, so a preview and the run after it write the same id.
            var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(Path.Combine(project.Directory!, state.Csproj))));
            secretsId = $"aspnet-{project.RootNamespace}-{new Guid(hash.AsSpan(0, 16))}";
            csproj = AppSettings.SetProperty(csproj, "UserSecretsId", secretsId);
        }
        Write(state.Csproj, csproj);

        // The migrations: the starter's Identity migration for the new provider in place of the old one's; the
        // app's own are refused (or left, with --force), since they're the old provider's. Another connection has
        // none: its models were pulled from the old database, and a pull brings them over.
        if (switching && named)
        {
            if (registration is not null)
                notes.Add($"The models of {registration.Context} were pulled from {Title(from!)}: izzy database pull --connection {state.ConnectionName} pulls them again from {Title(to)}.");
        }
        else if (switching)
        {
            var own = newMigrations ? [] : state.Own;
            var template = own.Count == 1 && own[0].Id == IdentityMigration && registration!.Context == "ApplicationDbContext";
            if (template)
            {
                var folder = own[0].Path[..(own[0].Path.LastIndexOf('/') + 1)];
                var shown = folder.TrimEnd('/');
                var ns = own[0].Namespace ?? project.RootNamespace + ".Migrations";
                var contextNs = state.Contexts.FirstOrDefault(c => c.Name == "ApplicationDbContext")?.Namespace ?? project.RootNamespace + ".Data";
                foreach (var file in new[] { IdentityMigration + ".cs", IdentityMigration + ".Designer.cs", "ApplicationDbContextModelSnapshot.cs" })
                {
                    if (starterFile($"{{{{ProjectName}}}}/Data/{TemplateFolder(to)}/{file}") is not { } bytes) throw new GenerationException($"The blazor starter has no {Title(to)} migration {file}.");
                    var text = System.Text.Encoding.UTF8.GetString(bytes)
                        .Replace("namespace {{RootNamespace}}.Migrations", "namespace " + ns, StringComparison.Ordinal)
                        .Replace("{{RootNamespace}}.Data", contextNs, StringComparison.Ordinal)
                        .Replace("{{RootNamespace}}", project.RootNamespace, StringComparison.Ordinal);
                    var path = folder + file;
                    if (Text(path) is { } old)
                    {
                        if (old.Contains("\r\n", StringComparison.Ordinal)) text = text.ReplaceLineEndings("\r\n");
                        Write(path, text);
                    }
                    else creates.Add(new FileCreate(path, text, null));
                }
                notes.Add($"{shown} has the starter's Identity migration for {Title(to)} now, in place of {Title(from!)}'s.");
                // SQLite's starting database, with the accounts' tables made, as a new app has it.
                if (to == "sqlite" && final is SqliteConnectionStringBuilder { DataSource: var file2 } && file2.Replace('\\', '/') == "Data/app.db"
                    && project.ReadFile(project.Host + "Data/app.db") is null && !File.Exists(Path.Combine(state.ContentRoot, "Data", "app.db")) && starterFile("{{ProjectName}}/Data/app.db") is { } db)
                {
                    creates.Add(new FileCreate(project.Host + "Data/app.db", null, db));
                    // Copied beside the app when it's built and published, as the starter has it.
                    var withDb = Text(state.Csproj)!;
                    if (!Regex.IsMatch(withDb, @"Data[\\/]app\.db"))
                    {
                        var nl = withDb.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
                        Write(state.Csproj, withDb.Replace("</Project>", $"  <ItemGroup>{nl}    <None Update=\"Data\\app.db\" CopyToOutputDirectory=\"PreserveNewest\" ExcludeFromSingleFile=\"true\" />{nl}  </ItemGroup>{nl}{nl}</Project>", StringComparison.Ordinal));
                    }
                }
            }
            else if (own.Count > 0)
            {
                var list = string.Join(", ", own.Take(5).Select(o => o.Id)) + (own.Count > 5 ? ", …" : "");
                if (!force)
                    throw new DatabaseRefusedException("own-migrations", $"{project.Name}'s migrations ({list}) were made for {Title(from!)}, and they can't make {Title(to)}'s tables. "
                        + $"Add --new-migrations to replace them with one for {Title(to)}, made from the app's models (--dry-run shows it first). --force switches and leaves them for you to replace. The data in the {Title(from!)} database isn't moved either way.")
                    { Migrations = [.. own.Select(o => o.Id)] };
                warnings.Add($"The migrations ({list}) are still {Title(from!)}'s: izzy database set --new-migrations replaces them with one for {Title(to)}. Then run {UpdateLine(state)}.");
            }
            // A SQLite file that was never made holds no data to leave behind.
            if (from == "sqlite" && state.Connection is { } old2 && TryParse("sqlite", old2) is SqliteConnectionStringBuilder { DataSource: { Length: > 0 } oldFile })
            {
                if (File.Exists(Path.Combine(state.ContentRoot, oldFile)))
                    warnings.Add($"{oldFile} is the SQLite database the app used: its data isn't moved to {Title(to)}. Once the new tables are made, izzy database copy --from \"{oldFile}\" --from-provider sqlite{(state.Named ? " --connection " + state.ConnectionName : "")} copies it.");
            }
            else warnings.Add($"The data in the {Title(from!)} database isn't moved: the {Title(to)} database starts empty. Once its tables are made, izzy database copy --from \"<the old connection string>\" --from-provider {from}{(state.Named ? " --connection " + state.ConnectionName : "")} copies it.");
            if (to != "sqlite") notes.Add($"Make the {Title(to)} database's tables with {UpdateLine(state)}.");
        }

        // appsettings.json, or the file the app reads the string from now: the whole string, or without its password.
        var name = state.ConnectionName;
        var target = state.Source is "appsettings.json" or "user-secrets" or "environment" or null || !state.Source.StartsWith("appsettings.", StringComparison.Ordinal) ? "appsettings.json" : state.Source;
        var settingsPath = project.Host + target;
        var inFile = secret ? WithoutSecret(to, final) : written;
        var settingsText = Text(settingsPath);
        if (settingsText is null)
        {
            creates.Add(new FileCreate(settingsPath, Json.SetConnectionString("{\n}\n", name, inFile)!, null));
        }
        else
        {
            var updated = Json.SetConnectionString(settingsText, name, inFile)
                ?? throw new UsageException($"{settingsPath} isn't JSON izzy can change. Set ConnectionStrings:{name} there by hand.");
            // The same string, as written, is left as it is.
            if (Json.ConnectionStrings(settingsText)?.FirstOrDefault(kv => kv.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value is { } current
                && TryParse(to, current) is { } currentBuilder && TryParse(to, inFile) is { } wanted && currentBuilder.EquivalentTo(wanted)) updated = settingsText;
            Write(settingsPath, updated);
        }
        if (state.Source == "environment")
            warnings.Add($"The ConnectionStrings__{name} environment variable is set here, and the app reads it instead of what izzy writes.");

        // User secrets: the whole string when it has a secret; a stale one taken out when it hasn't, since it would win.
        var secretsPath = secretsId is null ? null : state.SecretsPath ?? SecretsPath(secretsId, state.SecretsRoot);
        var hadSecret = state.SecretsPath is { } sp && File.Exists(sp) && Secrets.Get(sp, name) is not null;
        if (secret)
        {
            notes.Add($"The whole connection string, password and all, is in this machine's user secrets for {project.Name} (ConnectionStrings:{name}); appsettings.json has it without the password.");
            notes.Add($"In production, give the app the string in the ConnectionStrings__{name} environment variable, or from Azure Key Vault. On Azure, a managed identity needs no password at all (SQL Server: --auth entra-managed-identity). User secrets are for development on this machine: they aren't encrypted, and nothing deploys them.");
        }
        else if (hadSecret) notes.Add($"ConnectionStrings:{name} is taken out of this machine's user secrets, where it would win over appsettings.json.");

        var inserts = new List<TextInsert>();
        foreach (var (path, (original, text)) in texts.OrderBy(t => t.Key, StringComparer.Ordinal))
            if (text != original) inserts.Add(AppSettings.Replace(path, original, text));
        var settings = new Dictionary<string, string>(StringComparer.Ordinal) { ["Provider"] = to };
        if (named) settings["Connection"] = name;
        foreach (var (key, value) in given.Where(g => g.Key != "Password")) settings[key] = value;
        var changes = new Changeset { Creates = creates, Inserts = inserts, Packages = [], Conflicts = [], Warnings = warnings, Settings = settings };
        Replacement? replaced = null;
        if (newMigrations)
        {
            (changes, replaced) = WithNewMigration(state, changes, to, inFile);
            notes.Insert(0, replaced.Old.Count == 0 ? $"{replaced.New} makes {Title(to)}'s tables from the app's models."
                : $"{replaced.New} makes {Title(to)}'s tables from the app's models, in place of {replaced.Old.Count} {(replaced.Old.Count == 1 ? "migration" : "migrations")}.");
            if (!switching) notes.Add($"Make the {Title(to)} database's tables with {UpdateLine(state)}.");
            foreach (var step in replaced.Custom)
                warnings.Add($"{step.Path}:{step.Line} has a step of its own that the new migration doesn't: {(Regex.Replace(step.Text, @"\s+", " ") is { Length: > 90 } l ? l[..90] + "…" : Regex.Replace(step.Text, @"\s+", " "))} If the app needs it, add it to {replaced.New}, written for {Title(to)}.");
        }
        return new Change
        {
            Changeset = changes, Replaced = replaced,
            Provider = to, Masked = Masked(to, written), ConnectionName = name, SecretsId = secretsId,
            SecretsPath = secret || hadSecret ? secretsPath : null,
            WritesSecret = secret, RemovesSecret = !secret && hadSecret, Secret = secret ? written : null, Notes = notes,
        };
    }

    static int FrameworkMajor(string csproj) =>
        Regex.Match(csproj, @"<TargetFrameworks?>\s*net(?<m>\d+)\.") is { Success: true } m ? int.Parse(m.Groups["m"].Value, System.Globalization.CultureInfo.InvariantCulture) : 10;

    // EF Core's provider versions for an app with no EF Core package yet, by .NET's major version.
    static string MicrosoftVersion(int major) => major switch { 10 => "10.0.16", 11 => "11.0.0", _ => $"{major}.0.0" };

    // Npgsql's provider follows EF Core's major version with versions of its own.
    /// <summary>Npgsql's EF Core provider for an app on this EF Core (or ASP.NET Core) version.</summary>
    internal static string NpgsqlVersionOf(string version) => NpgsqlVersion(int.TryParse(version.Split('.')[0], out var major) ? major : 10);

    static string NpgsqlVersion(int major) => major switch { 10 => "10.0.4", 11 => "11.0.0", 9 => "9.0.4", _ => $"{major}.0.0" };

    /// <summary>Program.cs with the context registered before builder.Build(), and the usings it needs.</summary>
    static string Register(string code, ContextClass context, string provider, string path)
    {
        var nl = code.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var build = Regex.Match(code, @"^(?<indent>[ \t]*)var\s+app\s*=\s*builder\.Build\(\)\s*;", RegexOptions.Multiline);
        if (!build.Success) throw new UsageException($"{path} has no var app = builder.Build(); for izzy to register the database before. Register it by hand: builder.Services.AddDbContext<{context.Name}>(options => options.{Method(provider)}(builder.Configuration.GetConnectionString(\"{DefaultName}\")));");
        var indent = build.Groups["indent"].Value;
        var variable = Regex.IsMatch(code, @"\bconnectionString\b") ? "databaseConnection" : "connectionString";
        var lines = $"{indent}var {variable} = builder.Configuration.GetConnectionString(\"{DefaultName}\") ?? throw new InvalidOperationException(\"Connection string '{DefaultName}' not found.\");{nl}"
            + $"{indent}builder.Services.AddDbContext<{context.Name}>(options => options.{Method(provider)}({variable}));{nl}{nl}";
        code = code.Insert(build.Index, lines);
        // The usings, after the file's own.
        var root = (CompilationUnitSyntax)CSharpSyntaxTree.ParseText(code).GetRoot();
        var have = root.Usings.Select(u => u.Name?.ToString()).ToHashSet();
        var add = new[] { "Microsoft.EntityFrameworkCore", context.Namespace }.Where(n => n.Length > 0 && !have.Contains(n)).Distinct().Select(n => $"using {n};{nl}").ToList();
        if (add.Count == 0) return code;
        var at = root.Usings.Count > 0 ? code.IndexOf('\n', root.Usings[^1].Span.End - 1) + 1 : 0;
        if (at <= 0 && root.Usings.Count > 0) at = root.Usings[^1].Span.End;
        return code.Insert(at, string.Concat(add) + (root.Usings.Count == 0 ? nl : ""));
    }
}
