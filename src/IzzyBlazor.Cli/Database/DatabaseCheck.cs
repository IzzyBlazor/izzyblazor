using System.Data.Common;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Npgsql;

namespace IzzyBlazor.Cli;

static partial class Database
{
    // ---------------------------------------------------------------- The settings as JSON Schema

    /// <summary>
    /// database add's and database set's settings as JSON Schema, each default the app's value: every field with
    /// x-providers (the providers it's for), and allOf's if/then saying which fields don't apply to a provider
    /// (false), so a form shows each provider's own. The password is writeOnly and never has a default.
    /// </summary>
    public static JsonObject Schema(State state)
    {
        var current = state.Provider is { } p && state.Connection is { } c && TryParse(p, c) is { } b ? Values(p, b) : new JsonObject();
        var properties = new JsonObject
        {
            ["Provider"] = new JsonObject
            {
                ["type"] = "string", ["title"] = "Database", ["enum"] = new JsonArray([.. Providers.Select(x => (JsonNode)x)]),
                ["x-enum-titles"] = new JsonArray([.. Providers.Select(x => (JsonNode)Title(x))]),
                ["description"] = "The database the app keeps its data in: SQLite (a file beside the app, no server), SQL Server or Azure SQL, or PostgreSQL. Another provider changes Program.cs's Use… call, the project's package and, when they're the starter's, the migrations; the data isn't moved.",
                ["x-option"] = "provider", ["x-priority"] = "important", ["default"] = state.Provider ?? "sqlite",
            },
            ["ConnectionString"] = new JsonObject
            {
                ["type"] = "string", ["title"] = "Connection string", ["writeOnly"] = true, ["x-format"] = "connection-string",
                ["description"] = "A whole connection string, in place of the fields: izzy reads it into them with the provider's own client, so it's checked the same way. Its password goes to user secrets.",
                ["x-option"] = "connection-string",
            },
        };
        foreach (var f in Fields)
        {
            var o = new JsonObject
            {
                ["type"] = f.Type, ["title"] = f.Title, ["description"] = f.Description, ["x-option"] = f.Option,
                ["x-providers"] = new JsonArray([.. f.For.Select(x => (JsonNode)x)]),
            };
            if (f.Choices is { } choices) o["enum"] = new JsonArray([.. choices.Select(x => (JsonNode)x)]);
            if (f.Type == "integer") { o["minimum"] = 1; o["maximum"] = 65535; }
            if (f.Name == "File") { o["x-format"] = "file"; o["x-relative"] = true; }
            if (f.Name is "Host" or "Name") o["x-priority"] = "important";
            // What a connection of the kind can't do without, when it isn't given whole (ConnectionString).
            if (f.Name is "Host" or "Name" or "File") o["x-required-for"] = new JsonArray([.. f.For.Select(x => (JsonNode)x)]);
            if (f.Name is "User" or "Password") o["x-auth"] = new JsonArray("sql", "entra-service-principal");
            if (f.Name == "Password")
            {
                // Never the value: whether there is one.
                o["writeOnly"] = true;
                o["x-format"] = "password";
                o["x-has-value"] = (bool?)current["HasPassword"] ?? false;
                o["x-secret"] = true;
            }
            else if (current[f.Name] is { } value) o["default"] = value.DeepClone();
            if (f.Name == "TrustServerCertificate") o["x-dev-only"] = true;
            properties[f.Name] = o;
        }
        var allOf = new JsonArray();
        foreach (var provider in Providers)
        {
            var off = new JsonObject();
            foreach (var f in Fields.Where(f => !f.For.Contains(provider))) off[f.Name] = false;
            allOf.Add(new JsonObject
            {
                ["if"] = new JsonObject { ["properties"] = new JsonObject { ["Provider"] = new JsonObject { ["const"] = provider } }, ["required"] = new JsonArray("Provider") },
                ["then"] = new JsonObject { ["properties"] = off },
            });
        }
        return new JsonObject { ["type"] = "object", ["properties"] = properties, ["allOf"] = allOf };
    }

    // ---------------------------------------------------------------- The connection test

    static bool _sqliteReady;

    static readonly Lock SqliteSetup = new();

    // SQLite through the machine's own library: libsqlite3 (macOS, Linux), winsqlite3 (Windows 10 and later).
    // Once per process, under a lock: two checks at once (the MCP server, parallel tests) would set the resolver
    // twice, which throws.
    internal static void UseSystemSqlite()
    {
        lock (SqliteSetup) SetUpSqlite();
    }

    static void SetUpSqlite()
    {
        if (_sqliteReady) return;
        if (OperatingSystem.IsWindows()) SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
        else
        {
            // Linux often has only libsqlite3.so.0, not the development package's libsqlite3.so.
            NativeLibrary.SetDllImportResolver(typeof(SQLitePCL.SQLite3Provider_sqlite3).Assembly, (name, assembly, path) =>
            {
                if (name != "sqlite3") return IntPtr.Zero;
                foreach (var candidate in new[] { "libsqlite3.so.0", "libsqlite3.so", "libsqlite3.dylib", "/usr/lib/libsqlite3.dylib" })
                    if (NativeLibrary.TryLoad(candidate, out var handle)) return handle;
                return IntPtr.Zero;
            });
            SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());
        }
        // A lock on each connection, which the systems' builds can leave out (macOS's does). EF Core's schema reader leaves
        // commands for the garbage collector, whose thread then frees them while the connection is in use: without the
        // lock that corrupts SQLite's memory and the process crashes. It has to be set before SQLite is first used.
        SQLitePCL.raw.sqlite3_config(SQLitePCL.raw.SQLITE_CONFIG_SERIALIZED);
        _sqliteReady = true;
    }

    /// <summary>
    /// Opens the app's connection as it would (the resolved string, a SQLite file from the server project's
    /// folder and only read), runs SELECT 1, and compares the app's migrations with __EFMigrationsHistory:
    /// { ok, serverVersion, migrations: { applied, pending, notInApp } }, or { ok: false, error: { kind, field, message } }
    /// with kind auth, network, tls, database-missing or other and the form field it belongs to; a missing database
    /// says whether the app makes it when it starts (migratesOnStart).
    /// </summary>
    public static JsonObject Check(State state, TimeSpan timeout)
    {
        var seconds = Math.Max(1, (int)timeout.TotalSeconds);
        var (opened, parsed, failed) = Connect(state, seconds);
        if (failed is not null) return failed;
        var (connection, builder, provider) = (opened!, parsed!, state.Provider!);
        using (connection)
        {
            try
            {
                connection.Open();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "SELECT 1";
                    command.CommandTimeout = seconds;
                    command.ExecuteScalar();
                }
                var applied = History(connection, provider, seconds);
                var ids = state.Own.Select(m => m.Id).ToList();
                return new JsonObject
                {
                    ["ok"] = true,
                    ["serverVersion"] = connection.ServerVersion,
                    ["database"] = connection.Database,
                    ["migrations"] = new JsonObject
                    {
                        ["applied"] = new JsonArray([.. applied.Where(ids.Contains).Select(a => (JsonNode)a)]),
                        ["pending"] = new JsonArray([.. ids.Where(i => !applied.Contains(i)).Select(i => (JsonNode)i)]),
                        ["notInApp"] = new JsonArray([.. applied.Where(a => !ids.Contains(a)).Select(a => (JsonNode)a)]),
                    },
                };
            }
            catch (Exception e) when (e is DbException or SocketException or TimeoutException or InvalidOperationException or AuthenticationException or PlatformNotSupportedException or IOException or DllNotFoundException or EntryPointNotFoundException)
            {
                var (kind, field) = Classify(provider, builder, e);
                return kind == "database-missing"
                    ? Missing(state, field!, e.Message.Trim() + (MakeIt(state) is { Length: > 0 } make ? " " + make : ""))
                    : Failed(kind, field, e.Message.Trim());
            }
        }
    }

    // How a missing database is made: by the app when it migrates on start, else from the app's migrations, after a
    // first one when it has none. A connection no context of the app's reads (a database to pull from) has no
    // migrations: nothing to say.
    static string MakeIt(State state) => state.Own.Count > 0
        ? MigratesOnStart(state) is { } where
            ? $"The app makes it the first time it runs (in {where}), or {UpdateLine(state)} makes it now, with its tables."
            : $"{UpdateLine(state)} makes it, with its tables."
        : state.Named && state.Registration is null ? ""
        : $"The app has no migrations yet: make one with {state.Ef("migrations add InitialCreate")}, then {UpdateLine(state)} makes the database with its tables.";

    /// <summary>
    /// The app's connection as it would open it, not yet open: the resolved string, a SQLite file from the server
    /// project's folder; or, when izzy can't, why, as Check reports it.
    /// </summary>
    public static (DbConnection? Connection, DbConnectionStringBuilder? Builder, JsonObject? Failed) Connect(State state, int seconds)
    {
        if (state.Provider is not { } provider)
            return (null, null, Failed("other", "Provider", "The app has no database: izzy database add adds one."));
        if (state.Connection is not { } text)
            return (null, null, Failed("other", "Host", $"The app has no connection string {state.ConnectionName}: izzy database set sets it."));
        DbConnectionStringBuilder builder;
        try { builder = Parse(provider, text); }
        catch (UsageException e) { return (null, null, Failed("other", "ConnectionString", e.Message)); }
        switch (builder)
        {
            case SqliteConnectionStringBuilder q:
                if (q.DataSource is ":memory:" or "") return (null, builder, Failed("other", "File", "The database is in memory, so there's nothing to open before the app runs."));
                var file = Path.GetFullPath(q.DataSource, state.ContentRoot);
                if (!File.Exists(file)) return (null, builder, Missing(state, "File", $"{q.DataSource} isn't there ({file}). {MakeIt(state)}".TrimEnd()));
                UseSystemSqlite();
                // Read-write even for a test, which only reads: a database in WAL mode (the .NET template's app.db) with no
                // -shm file beside it can't be opened read-only (SQLite error 14). ReadWrite never makes the file.
                return (new SqliteConnection(new SqliteConnectionStringBuilder(q.ConnectionString) { DataSource = file, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ConnectionString), builder, null);
            case SqlConnectionStringBuilder s:
                if (AuthOf(s).StartsWith("entra", StringComparison.Ordinal))
                    return (null, builder, Failed("other", "Auth", "izzy can't log in with Microsoft Entra ID to the database (its client is left out of izzy to keep it small). Run the app to test it."));
                return (new SqlConnection(new SqlConnectionStringBuilder(s.ConnectionString) { ConnectTimeout = seconds, ConnectRetryCount = 0, Pooling = false }.ConnectionString), builder, null);
            case NpgsqlConnectionStringBuilder n:
                return (new NpgsqlConnection(new NpgsqlConnectionStringBuilder(n.ConnectionString) { Timeout = seconds, Pooling = false }.ConnectionString), builder, null);
            default:
                return (null, builder, Failed("other", null, "izzy can't open this provider's database."));
        }
    }

    /// <summary>An open connection's error, as Check reports it: what kind, and the form field it belongs to.</summary>
    public static (string Kind, string? Field) ClassifyError(State state, DbConnectionStringBuilder builder, Exception e) => Classify(state.Provider!, builder, e);

    static JsonObject Failed(string kind, string? field, string message) => new()
    {
        ["ok"] = false,
        ["error"] = new JsonObject { ["kind"] = kind, ["field"] = field, ["message"] = message },
    };

    // The migrations the database has applied: none when it has no history table yet.
    static List<string> History(DbConnection connection, string provider, int seconds)
    {
        string Scalar(string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.CommandTimeout = seconds;
            return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) ?? "";
        }
        var (exists, select) = provider switch
        {
            "sqlite" => ("SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = '__EFMigrationsHistory'", "SELECT \"MigrationId\" FROM \"__EFMigrationsHistory\""),
            "sqlserver" => ("SELECT CASE WHEN OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL THEN 0 ELSE 1 END", "SELECT [MigrationId] FROM [__EFMigrationsHistory]"),
            _ => ("SELECT CASE WHEN to_regclass('\"__EFMigrationsHistory\"') IS NULL THEN 0 ELSE 1 END", "SELECT \"MigrationId\" FROM \"__EFMigrationsHistory\""),
        };
        if (Scalar(exists) is "0" or "") return [];
        var ids = new List<string>();
        using var read = connection.CreateCommand();
        read.CommandText = select;
        read.CommandTimeout = seconds;
        using var reader = read.ExecuteReader();
        while (reader.Read()) ids.Add(reader.GetString(0));
        return ids;
    }

    // What went wrong, and the field a form shows it on.
    static (string Kind, string? Field) Classify(string provider, DbConnectionStringBuilder builder, Exception e)
    {
        var all = new List<Exception>();
        for (var x = e; x is not null; x = x.InnerException) all.Add(x);
        bool Tls() => all.Any(x => x is AuthenticationException) || all.Any(x => x.Message.Contains("certificate", StringComparison.OrdinalIgnoreCase) || x.Message.Contains("SSL", StringComparison.Ordinal) || x.Message.Contains("TLS", StringComparison.Ordinal));
        var network = all.Any(x => x is SocketException or TimeoutException) || all.OfType<IOException>().Any();
        switch (e)
        {
            case SqliteException q:
                return q.SqliteErrorCode switch
                {
                    14 => ("database-missing", "File"),
                    26 => ("other", "File"),
                    23 => ("auth", "Password"),
                    _ => ("other", "File"),
                };
            case SqlException s:
                if (s.Number is 18456 or 18452 or 18470 or 18486 or 18487 or 18488)
                    return ("auth", builder is SqlConnectionStringBuilder { UserID.Length: > 0 } ? "Password" : "User");
                if (s.Number is 4060 or 4063 or 40532 or 911) return ("database-missing", "Name");
                if (Tls()) return ("tls", "TrustServerCertificate");
                if (s.Number is 53 or 2 or 40 or -1 or -2 or 11001 or 10060 or 10061 or 258 or 26 or 35 || network) return ("network", "Host");
                return ("other", null);
            case PostgresException p:
                return p.SqlState switch
                {
                    "28P01" => ("auth", "Password"),
                    "28000" => ("auth", "User"),
                    "3D000" => ("database-missing", "Name"),
                    _ => ("other", null),
                };
            case PlatformNotSupportedException:
                return ("network", "Host");
        }
        if (Tls()) return ("tls", provider == "postgres" ? "SslMode" : "TrustServerCertificate");
        if (network) return ("network", provider == "sqlite" ? "File" : "Host");
        if (e.Message.Contains("password", StringComparison.OrdinalIgnoreCase)) return ("auth", "Password");
        return ("other", null);
    }
}
