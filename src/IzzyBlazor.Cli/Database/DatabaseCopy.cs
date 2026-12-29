using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Scaffolding;
using Microsoft.EntityFrameworkCore.Scaffolding.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace IzzyBlazor.Cli;

// izzy database copy: the rows of another database (the one the app used before database set) copied into the app's,
// whose tables the migrations have made and which has no rows yet. The new tables' columns say what each value becomes.
// One transaction, committed only when every table has as many rows as the old one.
static partial class Database
{
    /// <summary>A table to copy: its rows in the old database, and in the new one once they're copied.</summary>
    public sealed record CopiedTable(string? Schema, string Name, long Read, long Written);

    /// <summary>What database copy did or, for a dry run, would do; or why it did nothing (Kind and Message).</summary>
    public sealed record CopyResult
    {
        public string? Kind { get; init; }
        /// <summary>The database a failed connection is: from or to.</summary>
        public string? Side { get; init; }
        public string? Field { get; init; }
        public string? Message { get; init; }
        /// <summary>What a refusal names: the migrations to apply, the tables with rows, or what can't be copied.</summary>
        public List<string> Items { get; init; } = [];
        public List<CopiedTable> Tables { get; init; } = [];
        public List<string> Notes { get; init; } = [];
        public bool Ok => Kind is null;
    }

    sealed record CopyColumn(string From, string To, Type? FromKind, Type? ToKind, string FromType, string ToType, int? Length, bool Offset);

    sealed record CopyTable(DatabaseTable From, DatabaseTable To, List<CopyColumn> Columns)
    {
        public long Rows { get; set; }
        public string Name => To.Name;
    }

    // A value the new column can't take: the column and why, never the value, which can be someone's data.
    sealed class CopyValueException(string message) : Exception(message);

    /// <summary>The database copied from, as a state of its own: no context or migrations of the app's.</summary>
    public static State CopySource(State state, string provider, string text, string? password)
    {
        // A SQLite file alone is enough: --from Data/app.db.
        if (provider == "sqlite" && !text.Contains('=')) text = new SqliteConnectionStringBuilder { DataSource = text }.ConnectionString;
        var builder = Parse(provider, text);
        if (password is not null)
        {
            if (builder is SqliteConnectionStringBuilder) throw new UsageException("--password-stdin is for SQL Server and PostgreSQL: a SQLite file has no password.");
            builder["Password"] = password;
        }
        return state with { Provider = provider, Connection = builder.ConnectionString, Registration = null, Named = true };
    }

    public static CopyResult Copy(State from, State to, TimeSpan timeout, bool dryRun)
    {
        var seconds = Math.Max(1, (int)timeout.TotalSeconds);
        // The new database first: there, with the app's migrations.
        var check = Check(to, timeout);
        if (!(bool)check["ok"]!) return FailedCopy(check, "to");
        var pending = check["migrations"]!["pending"]!.AsArray().Select(p => (string)p!).ToList();
        if (pending.Count > 0)
            return new CopyResult { Kind = "migrations-pending", Items = pending, Message = $"{Label(to)} lacks {(pending.Count == 1 ? "a migration" : "migrations")} of the app's: {string.Join(", ", pending)}. Run {UpdateLine(to)} first." };

        var (source, sourceBuilder, failed) = Connect(from, seconds);
        if (failed is not null) return FailedCopy(failed, "from");
        using var sourceConnection = source!;
        var (target, targetBuilder, failedTo) = Connect(to, seconds);
        if (failedTo is not null) return FailedCopy(failedTo, "to");
        using var targetConnection = target!;
        if (from.Provider == to.Provider && sourceConnection.ConnectionString == targetConnection.ConnectionString)
            return new CopyResult { Kind = "same-database", Message = "--from is the app's own database. Give the one to copy from." };

        var side = "from";
        var where = "";
        var saving = false;
        DbConnection? reading = null;
        try
        {
            reading = OpenSource(sourceConnection);
            var old = ReadTables(from.Provider!, reading);
            side = "to";
            targetConnection.Open();
            var now = ReadTables(to.Provider!, targetConnection);
            var notes = new List<string>();
            var problems = new List<string>();
            var tables = Match(from, to, old, now, notes, problems);
            if (tables.Count == 0)
                return new CopyResult { Kind = "no-tables", Side = "from", Message = $"The database to copy from has none of the app's tables{(old.Tables.Count == 0 ? ": it's empty" : "")}. Check --from." };

            // One view of the old database for the whole copy, though the old app may still write to it.
            side = "from";
            using var snapshot = Snapshot(reading, from.Provider!);
            foreach (var table in tables) table.Rows = Scalar(reading, snapshot, $"SELECT count(*) FROM {Quoted(from.Provider!, table.From)}");
            notes.AddRange(LeftBehind(from, old, tables, reading, snapshot));

            side = "to";
            using var transaction = targetConnection.BeginTransaction();
            var full = now.Tables.Where(t => Scalar(targetConnection, transaction, $"SELECT CASE WHEN EXISTS (SELECT 1 FROM {Quoted(to.Provider!, t)}) THEN 1 ELSE 0 END") > 0).Select(t => t.Name).ToList();
            if (full.Count > 0)
                return new CopyResult
                {
                    Kind = "target-rows", Items = full,
                    Message = $"{Label(to)} already has rows, in {NameList(full)}, and izzy copies only into empty tables. An app can add rows the first time it runs. If you don't need them, delete that database, make it again with {UpdateLine(to)}, and copy before you run the app.",
                };
            foreach (var table in tables.Where(t => t.Rows > 0))
                foreach (var c in table.Columns)
                {
                    if (from.Provider != "sqlite" && c.FromKind is null) problems.Add($"{table.Name}.{c.From} is {c.FromType}, which izzy can't read.");
                    else if (to.Provider != "sqlite" && c.ToKind is null) problems.Add($"{table.Name}.{c.To} is {c.ToType}, which izzy can't write.");
                }
            side = "from";
            problems.AddRange(BrokenLinks(from.Provider!, tables, reading, snapshot));
            if (problems.Count > 0 && !dryRun) return CannotCopy(problems, tables, notes);

            var utc = new HashSet<string>(StringComparer.Ordinal);
            if (dryRun)
            {
                // Every value read and changed as the copy would, so what can't be copied is all said at once.
                var bad = new Dictionary<string, (string Why, long Rows)>(StringComparer.Ordinal);
                side = "from";
                foreach (var table in tables.Where(t => t.Rows > 0 && !t.Columns.Any(c => Untyped(from.Provider!, to.Provider!, c))))
                {
                    where = table.Name;
                    foreach (var _ in Rows(reading, snapshot, from.Provider!, to.Provider!, table, utc, (column, why) =>
                             bad[column] = (bad.TryGetValue(column, out var b) ? b.Why : why, b.Rows + 1))) { }
                }
                if (problems.Count + bad.Count > 0) return CannotCopy([.. problems, .. bad.Values.Select(b => b.Why + (b.Rows > 1 ? $" ({b.Rows} rows)" : ""))], tables, notes);
                AddUtcNote(notes, utc);
                return new CopyResult { Tables = [.. tables.Select(t => new CopiedTable(t.To.Schema, t.Name, t.Rows, 0))], Notes = notes };
            }

            side = "to";
            var done = new List<CopiedTable>();
            var late = to.Provider == "postgres" ? LateLinks(tables) : [];
            foreach (var (table, link) in late) Execute(targetConnection, transaction, $"ALTER TABLE {Quoted("postgres", table)} ALTER CONSTRAINT {Quote("postgres", link)} DEFERRABLE INITIALLY DEFERRED");
            foreach (var table in tables.Where(t => t.Rows > 0))
            {
                where = table.Name;
                Write(targetConnection, transaction, to.Provider!, table, Rows(reading, snapshot, from.Provider!, to.Provider!, table, utc, (_, why) => throw new CopyValueException(why)));
            }
            where = "";
            CheckLinks(targetConnection, transaction, to.Provider!, tables, late);
            foreach (var table in tables)
            {
                var written = Scalar(targetConnection, transaction, $"SELECT count(*) FROM {Quoted(to.Provider!, table.To)}");
                if (written != table.Rows)
                    return new CopyResult { Kind = "row-count", Message = $"{table.Name} has {table.Rows} rows in the old database and {written} in the new one, so nothing was copied. Stop anything else that uses the databases, then try again." };
                done.Add(new CopiedTable(table.To.Schema, table.Name, table.Rows, written));
            }
            if (to.Provider == "postgres") RestartSequences(targetConnection, transaction, tables);
            foreach (var sequence in now.Sequences) notes.Add($"The sequence {sequence.Name} still starts where the migrations put it: izzy moves on only the numbers of tables' own columns.");
            AddUtcNote(notes, utc);
            saving = true;
            transaction.Commit();
            return new CopyResult { Tables = done, Notes = notes };
        }
        catch (CopyValueException e)
        {
            return new CopyResult { Kind = "cannot-copy", Items = [e.Message], Message = $"{e.Message} Nothing was copied. --dry-run lists everything that can't be." };
        }
        catch (Exception e) when (e is DbException or SocketException or TimeoutException or InvalidOperationException or AuthenticationException or PlatformNotSupportedException or IOException or DllNotFoundException or EntryPointNotFoundException or FormatException or OverflowException or InvalidCastException or ArgumentException or NotSupportedException)
        {
            // The connection's own failures come before any table; after that the message is the database's, on a table.
            if (saving) return new CopyResult { Kind = "other", Side = "to", Message = $"The connection failed as the copy was saved ({e.Message.Trim()}), so look in {Label(to)} before you try again: it has all of the rows or none." };
            var (kind, field) = where.Length > 0 ? ("other", null) : Classify(side == "from" ? from.Provider! : to.Provider!, (side == "from" ? sourceBuilder : targetBuilder)!, e);
            return new CopyResult { Kind = kind, Side = side, Field = field, Message = (where.Length > 0 ? where + ": " : "") + (e is PostgresException p ? p.MessageText : (e.InnerException is DbException inner && e is not DbException ? inner : e).Message).Trim() };
        }
        finally
        {
            if (reading != sourceConnection) reading?.Dispose();
        }
    }

    static CopyResult FailedCopy(System.Text.Json.Nodes.JsonObject failed, string side)
    {
        var e = failed["error"]!;
        return new CopyResult { Kind = (string)e["kind"]!, Side = side, Field = (string?)e["field"], Message = (string)e["message"]! };
    }

    static CopyResult CannotCopy(List<string> problems, List<CopyTable> tables, List<string> notes) => new()
    {
        Kind = "cannot-copy", Items = problems, Notes = notes, Tables = [.. tables.Select(t => new CopiedTable(t.To.Schema, t.Name, t.Rows, 0))],
        Message = $"Some of the data doesn't fit the new tables, so nothing was copied: {string.Join(" ", problems)}",
    };

    static string NameList(IReadOnlyCollection<string> names) => string.Join(", ", names.Take(8)) + (names.Count > 8 ? $" and {names.Count - 8} more" : "");

    // A column of a type izzy can't read or can't write (see Kind).
    static bool Untyped(string from, string to, CopyColumn c) => from != "sqlite" && c.FromKind is null || to != "sqlite" && c.ToKind is null;

    static void AddUtcNote(List<string> notes, HashSet<string> columns)
    {
        if (columns.Count > 0) notes.Add($"The old database has no time zone for these dates, so izzy takes them as UTC: {NameList(columns)}. If the app saved local times there, they need changing.");
    }

    // ---------------------------------------------------------------- The two databases

    // SQLite opened read-only; a database in WAL mode with no -shm file beside it can't be (see Connect), so that one
    // is opened as usual and told to take no writes.
    static DbConnection OpenSource(DbConnection connection)
    {
        if (connection is SqliteConnection)
        {
            var only = new SqliteConnection(new SqliteConnectionStringBuilder(connection.ConnectionString) { Mode = SqliteOpenMode.ReadOnly }.ConnectionString);
            try
            {
                only.Open();
                Scalar(only, null, "SELECT count(*) FROM sqlite_master");
                return only;
            }
            catch (SqliteException) { only.Dispose(); }
        }
        connection.Open();
        if (connection is SqliteConnection) Execute(connection, null, "PRAGMA query_only = ON");
        return connection;
    }

    static DbTransaction Snapshot(DbConnection connection, string provider)
    {
        switch (provider)
        {
            case "postgres":
                var transaction = connection.BeginTransaction(IsolationLevel.RepeatableRead);
                Execute(connection, transaction, "SET TRANSACTION READ ONLY");
                return transaction;
            case "sqlserver":
                // Snapshot takes no locks, where the database allows it (Azure SQL does unless it's turned off).
                var allowed = Scalar(connection, null, "SELECT count(*) FROM sys.databases WHERE database_id = DB_ID() AND snapshot_isolation_state = 1") > 0;
                return connection.BeginTransaction(allowed ? IsolationLevel.Snapshot : IsolationLevel.Serializable);
            default:
                return ((SqliteConnection)connection).BeginTransaction(deferred: true);
        }
    }

    // The tables as EF Core reads them, without its own.
    static DatabaseModel ReadTables(string provider, DbConnection connection)
    {
        using var services = DesignTimeServices(provider);
        var model = services.GetRequiredService<IDatabaseModelFactory>().Create(connection, new DatabaseModelFactoryOptions([], []));
        foreach (var table in model.Tables.Where(t => t is DatabaseView || t.Name.StartsWith("__EFMigrations", StringComparison.Ordinal)).ToList()) model.Tables.Remove(table);
        return model;
    }

    static string Quote(string provider, string name) => provider == "sqlserver" ? $"[{name.Replace("]", "]]", StringComparison.Ordinal)}]" : $"\"{name.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    static string Quoted(string provider, DatabaseTable table) => (table.Schema is { Length: > 0 } schema ? Quote(provider, schema) + "." : "") + Quote(provider, table.Name);

    static DbCommand Command(DbConnection connection, DbTransaction? transaction, string sql)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        // Counting or checking a large table can take minutes.
        command.CommandTimeout = 0;
        return command;
    }

    static long Scalar(DbConnection connection, DbTransaction? transaction, string sql)
    {
        using var command = Command(connection, transaction, sql);
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    static void Execute(DbConnection connection, DbTransaction? transaction, string sql)
    {
        using var command = Command(connection, transaction, sql);
        command.ExecuteNonQuery();
    }

    // ---------------------------------------------------------------- Which rows go where

    // The app's tables, each with the old database's of the same name, in an order the foreign keys allow.
    static List<CopyTable> Match(State from, State to, DatabaseModel old, DatabaseModel now, List<string> notes, List<string> problems)
    {
        static string? Schema(DatabaseModel model, DatabaseTable t) => t.Schema == (model.DefaultSchema ?? (t.Schema is "dbo" or "public" ? t.Schema : null)) ? null : t.Schema;
        var offsets = from.Provider == "postgres" && to.Provider == "sqlite" ? OffsetColumns(to) : [];
        var tables = new List<CopyTable>();
        foreach (var table in InOrder(now.Tables))
        {
            var same = old.Tables.Where(t => t.Name.Equals(table.Name, StringComparison.OrdinalIgnoreCase)).ToList();
            // SQLite has no schemas, so there the name alone says which.
            var match = same.FirstOrDefault(t => string.Equals(Schema(old, t), Schema(now, table), StringComparison.OrdinalIgnoreCase)) ?? (same.Count == 1 ? same[0] : null);
            if (match is null)
            {
                notes.Add($"The old database has no table {table.Name}, so it stays empty.");
                continue;
            }
            var columns = new List<CopyColumn>();
            foreach (var c in table.Columns)
            {
                var type = c.StoreType ?? "";
                // What the database fills in itself.
                if (c.ComputedColumnSql is not null || to.Provider == "sqlserver" && type.ToLowerInvariant() is "rowversion" or "timestamp") continue;
                var was = match.Columns.FirstOrDefault(o => o.Name == c.Name) ?? match.Columns.FirstOrDefault(o => o.Name.Equals(c.Name, StringComparison.OrdinalIgnoreCase));
                if (was is null)
                {
                    if (c.IsNullable) notes.Add($"The old database has no column {table.Name}.{c.Name}, so it stays empty.");
                    else problems.Add($"{table.Name}.{c.Name} needs a value, and the old database has no such column.");
                    continue;
                }
                columns.Add(new CopyColumn(was.Name, c.Name, Kind(from.Provider!, was.StoreType ?? ""), Kind(to.Provider!, type), was.StoreType ?? "", type, TextLength(to.Provider!, type), offsets.Contains((table.Name, c.Name))));
            }
            foreach (var was in match.Columns.Where(o => !table.Columns.Any(c => c.Name.Equals(o.Name, StringComparison.OrdinalIgnoreCase))))
                notes.Add($"The app has no column {table.Name}.{was.Name}, so what the old database has there isn't copied.");
            tables.Add(new CopyTable(match, table, columns));
        }
        return tables;
    }

    // Rows that link to a row that isn't there, which SQLite allows unless it's told not to and the new database refuses.
    static IEnumerable<string> BrokenLinks(string provider, List<CopyTable> tables, DbConnection connection, DbTransaction transaction)
    {
        foreach (var table in tables.Where(t => t.Rows > 0))
            foreach (var link in table.To.ForeignKeys)
            {
                if (tables.FirstOrDefault(t => t.To == link.PrincipalTable) is not { } principal) continue;
                var columns = link.Columns.Select(c => table.Columns.FirstOrDefault(m => m.To == c.Name)?.From).ToList();
                var keys = link.PrincipalColumns.Select(c => principal.Columns.FirstOrDefault(m => m.To == c.Name)?.From).ToList();
                if (columns.Contains(null) || keys.Contains(null)) continue;
                var rows = Scalar(connection, transaction, $"SELECT count(*) FROM {Quoted(provider, table.From)} d WHERE {string.Join(" AND ", columns.Select(c => $"d.{Quote(provider, c!)} IS NOT NULL"))} "
                    + $"AND NOT EXISTS (SELECT 1 FROM {Quoted(provider, principal.From)} p WHERE {string.Join(" AND ", columns.Zip(keys, (c, k) => $"p.{Quote(provider, k!)} = d.{Quote(provider, c!)}"))})");
                if (rows > 0) yield return $"{table.Name}.{string.Join(", ", link.Columns.Select(c => c.Name))} links to a row {principal.Name} doesn't have ({rows} {(rows == 1 ? "row" : "rows")}).";
            }
    }

    // Tables of the old database the app hasn't, when they have rows.
    static IEnumerable<string> LeftBehind(State from, DatabaseModel old, List<CopyTable> tables, DbConnection connection, DbTransaction transaction)
    {
        var left = old.Tables.Where(t => tables.All(c => c.From != t)).Select(t => (t.Name, Rows: Scalar(connection, transaction, $"SELECT count(*) FROM {Quoted(from.Provider!, t)}"))).Where(t => t.Rows > 0).ToList();
        if (left.Count > 0) yield return $"The app has no table for these, so they aren't copied: {NameList([.. left.Select(t => $"{t.Name} ({t.Rows})")])}.";
    }

    // A table after the ones it links to; where tables link in a circle, by name.
    static List<DatabaseTable> InOrder(IEnumerable<DatabaseTable> tables)
    {
        var ordered = new List<DatabaseTable>();
        var seen = new HashSet<DatabaseTable>();
        void Visit(DatabaseTable table)
        {
            if (!seen.Add(table)) return;
            foreach (var link in table.ForeignKeys.OrderBy(f => f.PrincipalTable.Name, StringComparer.Ordinal)) Visit(link.PrincipalTable);
            ordered.Add(table);
        }
        foreach (var table in tables.OrderBy(t => t.Schema, StringComparer.Ordinal).ThenBy(t => t.Name, StringComparer.Ordinal)) Visit(table);
        return ordered;
    }

    // The links of a circle: to a table that's copied later.
    static List<(DatabaseTable Table, string Link)> LateLinks(List<CopyTable> tables)
    {
        var order = tables.Select((t, i) => (t.To, i)).ToDictionary(t => t.To, t => t.i);
        return [.. tables.SelectMany(t => t.To.ForeignKeys.Where(f => f.Name is not null && order.TryGetValue(f.PrincipalTable, out var at) && at > order[t.To]).Select(f => (t.To, f.Name!)))];
    }

    // The columns the migrations make for a DateTimeOffset. PostgreSQL has one type for it and DateTime, and SQLite's
    // text for the two differs, so the migrations have to say.
    static HashSet<(string Table, string Column)> OffsetColumns(State state)
    {
        var columns = new HashSet<(string, string)>();
        foreach (var migration in state.Own.OrderBy(m => m.Id, StringComparer.Ordinal))
        {
            // The [Migration] is in the .Designer.cs, and what it does in the file beside it.
            var up = new[] { migration.Path.Replace(".Designer.cs", ".cs", StringComparison.Ordinal), migration.Path }.Distinct().Select(state.Project.ReadFile).OfType<string>()
                .SelectMany(code => CSharpSyntaxTree.ParseText(code).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()).FirstOrDefault(m => m.Identifier.Text == "Up");
            foreach (var call in up?.DescendantNodes().OfType<InvocationExpressionSyntax>() ?? [])
            {
                if (call.Expression is not MemberAccessExpressionSyntax member) continue;
                string? Text(InvocationExpressionSyntax c, string name) => (c.ArgumentList.Arguments.FirstOrDefault(a => a.NameColon?.Name.Identifier.Text == name)?.Expression as LiteralExpressionSyntax)?.Token.ValueText;
                var offset = member.Name is GenericNameSyntax { TypeArgumentList.Arguments: [var type] } && type.ToString().TrimEnd('?') == "DateTimeOffset";
                switch (member.Name.Identifier.Text)
                {
                    case "Column" when offset && call.FirstAncestorOrSelf<InvocationExpressionSyntax>(c => c.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "CreateTable" }) is { } create && Text(create, "name") is { } made:
                        if ((Text(call, "name") ?? (call.Parent as AnonymousObjectMemberDeclaratorSyntax)?.NameEquals?.Name.Identifier.ValueText) is { } column) columns.Add((made, column));
                        break;
                    case "AddColumn" or "AlterColumn" when Text(call, "table") is { } table && Text(call, "name") is { } name:
                        if (offset) columns.Add((table, name));
                        else columns.Remove((table, name));
                        break;
                    case "RenameColumn" when Text(call, "table") is { } table && Text(call, "name") is { } name && Text(call, "newName") is { } newName:
                        if (columns.Remove((table, name))) columns.Add((table, newName));
                        break;
                    case "RenameTable" when Text(call, "name") is { } name && Text(call, "newName") is { } newName:
                        foreach (var c in columns.Where(c => c.Item1 == name).ToList()) { columns.Remove(c); columns.Add((newName, c.Item2)); }
                        break;
                }
            }
        }
        return columns;
    }

    // ---------------------------------------------------------------- The values

    /// <summary>
    /// What a server's column holds in C#, null for a type izzy doesn't copy; for SQLite always null, whose columns
    /// hold whatever was put in them. DateTimeOffset is a moment: SQL Server's datetimeoffset, PostgreSQL's timestamptz.
    /// </summary>
    static Type? Kind(string provider, string storeType)
    {
        var type = Regex.Replace(Regex.Replace(storeType.ToLowerInvariant(), @"\([^)]*\)", ""), @"\s+", " ").Trim();
        if (provider == "sqlserver")
            return type switch
            {
                "bit" => typeof(bool), "tinyint" => typeof(byte), "smallint" => typeof(short), "int" => typeof(int), "bigint" => typeof(long),
                "decimal" or "numeric" or "money" or "smallmoney" => typeof(decimal), "float" => typeof(double), "real" => typeof(float),
                "date" => typeof(DateOnly), "datetime" or "datetime2" or "smalldatetime" => typeof(DateTime), "datetimeoffset" => typeof(DateTimeOffset),
                "time" => typeof(TimeSpan), "uniqueidentifier" => typeof(Guid), "binary" or "varbinary" or "image" or "rowversion" or "timestamp" => typeof(byte[]),
                "char" or "nchar" or "varchar" or "nvarchar" or "text" or "ntext" or "xml" or "json" => typeof(string),
                _ => null,
            };
        if (provider != "postgres") return null;
        if (type.EndsWith("[]", StringComparison.Ordinal))
            return Kind(provider, type[..^2]) is { } element && (element == typeof(string) || element == typeof(int) || element == typeof(long) || element == typeof(short) || element == typeof(bool)
                || element == typeof(double) || element == typeof(float) || element == typeof(decimal) || element == typeof(Guid) || element == typeof(DateOnly)) ? element.MakeArrayType() : null;
        return type switch
        {
            "boolean" => typeof(bool), "smallint" => typeof(short), "integer" => typeof(int), "bigint" => typeof(long),
            "numeric" or "money" => typeof(decimal), "double precision" => typeof(double), "real" => typeof(float),
            "date" => typeof(DateOnly), "timestamp without time zone" => typeof(DateTime), "timestamp with time zone" => typeof(DateTimeOffset),
            "time without time zone" or "time" or "interval" => typeof(TimeSpan), "uuid" => typeof(Guid), "bytea" => typeof(byte[]),
            "text" or "character varying" or "character" or "citext" or "json" or "jsonb" or "xml" => typeof(string),
            _ => null,
        };
    }

    // How many characters a text column takes; null when it has no limit (or is SQLite's, which keeps to none).
    static int? TextLength(string provider, string storeType) =>
        provider != "sqlite" && Kind(provider, storeType) == typeof(string) && Regex.Match(storeType, @"\((\d+)\)") is { Success: true } m ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;

    // The old table's rows, each value as the new column takes it. A value it can't take goes to bad, with its column.
    static IEnumerable<object[]> Rows(DbConnection connection, DbTransaction transaction, string from, string to, CopyTable table, HashSet<string> utc, Action<string, string> bad)
    {
        using var command = Command(connection, transaction, $"SELECT {string.Join(", ", table.Columns.Select(c => Quote(from, c.From)))} FROM {Quoted(from, table.From)}");
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var row = new object[table.Columns.Count];
            for (var i = 0; i < row.Length; i++)
            {
                var column = table.Columns[i];
                row[i] = DBNull.Value;
                if (reader.IsDBNull(i)) continue;
                var name = $"{table.Name}.{column.To}";
                var value = reader.GetValue(i);
                try { row[i] = to == "sqlite" ? ForSqlite(value, column) : ForServer(value, column.ToKind!, to, () => utc.Add(name)); }
                catch (Exception e) when (e is FormatException or OverflowException or InvalidCastException or ArgumentException or JsonException)
                {
                    bad(name, $"{name} is {column.ToType}, and the old database has a value there that isn't.");
                    continue;
                }
                if (column.Length is { } most && row[i] is string text && (to == "postgres" ? text.EnumerateRunes().Count() : text.Length) > most)
                    bad(name, $"{name} takes {most} characters, and the old database has a longer text there.");
            }
            yield return row;
        }
    }

    // Microsoft.Data.Sqlite writes a value as EF Core does, so it only has to be the C# type the app has.
    static object ForSqlite(object value, CopyColumn column) => value switch
    {
        DateTime d when column.FromKind == typeof(DateOnly) => DateOnly.FromDateTime(d),
        DateTime d when column.Offset => new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)),
        // A list, which EF Core keeps as JSON where the database has no arrays.
        Array a and not byte[] => JsonSerializer.Serialize(a, a.GetType()),
        _ => value,
    };

    static object ForServer(object value, Type kind, string to, Action assumedUtc)
    {
        var invariant = CultureInfo.InvariantCulture;
        if (kind == typeof(string))
            return value switch
            {
                string s => s,
                Array a and not byte[] => JsonSerializer.Serialize(a, a.GetType()),
                long or int or short or byte or double or float or decimal => Convert.ToString(value, invariant)!,
                Guid g => g.ToString(),
                _ => throw new InvalidCastException(),
            };
        if (kind == typeof(bool)) return value switch { bool b => b, string s when bool.TryParse(s, out var b) => b, string s => long.Parse(s, invariant) != 0, _ => Convert.ToInt64(value, invariant) != 0 };
        if (kind == typeof(byte) || kind == typeof(short) || kind == typeof(int) || kind == typeof(long))
        {
            // Convert rounds, and a column of whole numbers that had 1.5 in it should say so.
            var whole = value is string s ? decimal.Parse(s, NumberStyles.Float, invariant) : Convert.ToDecimal(value, invariant);
            return whole == decimal.Truncate(whole) ? Convert.ChangeType(whole, kind, invariant) : throw new FormatException();
        }
        if (kind == typeof(decimal)) return value is string s2 ? decimal.Parse(s2, NumberStyles.Float, invariant) : Convert.ToDecimal(value, invariant);
        if (kind == typeof(double)) return Convert.ToDouble(value, invariant);
        if (kind == typeof(float)) return Convert.ToSingle(value, invariant);
        if (kind == typeof(Guid)) return value switch { Guid g => g, byte[] b => new Guid(b), string s => Guid.Parse(s), _ => throw new InvalidCastException() };
        if (kind == typeof(byte[])) return value as byte[] ?? throw new InvalidCastException();
        if (kind == typeof(TimeSpan)) return value switch { TimeSpan t => t, TimeOnly t => t.ToTimeSpan(), string s => TimeSpan.Parse(s, invariant), _ => throw new InvalidCastException() };
        if (kind == typeof(DateOnly))
        {
            var date = value switch { DateOnly d => d.ToDateTime(TimeOnly.MinValue), DateTime d => d, string s => DateTime.Parse(s, invariant, DateTimeStyles.RoundtripKind), _ => throw new InvalidCastException() };
            // SQL Server's bulk copy takes a DateTime for a date.
            return to == "sqlserver" ? date.Date : DateOnly.FromDateTime(date);
        }
        if (kind == typeof(DateTime))
            return DateTime.SpecifyKind(value switch
            {
                DateTime d => d, DateOnly d => d.ToDateTime(TimeOnly.MinValue), DateTimeOffset d => d.UtcDateTime,
                string s => HasOffset(s) ? DateTimeOffset.Parse(s, invariant).UtcDateTime : DateTime.Parse(s, invariant), _ => throw new InvalidCastException(),
            }, DateTimeKind.Unspecified);
        if (kind == typeof(DateTimeOffset))
        {
            // PostgreSQL's come as UTC; SQL Server's datetime2 and SQLite's text have no zone.
            if (value is DateTime { Kind: not DateTimeKind.Utc } || value is string text && !HasOffset(text)) assumedUtc();
            var moment = value switch
            {
                DateTimeOffset d => d, DateTime d => new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)),
                string s => DateTimeOffset.Parse(s, invariant, DateTimeStyles.AssumeUniversal), _ => throw new InvalidCastException(),
            };
            return to == "postgres" ? moment.UtcDateTime : moment;
        }
        if (kind.IsArray) return value is string json ? JsonSerializer.Deserialize(json, kind) ?? throw new FormatException() : value.GetType() == kind ? value : throw new InvalidCastException();
        throw new InvalidCastException();
    }

    static bool HasOffset(string text) => Regex.IsMatch(text, @"(Z|[+-]\d{2}:?\d{2})$") && text.Contains(':');

    // ---------------------------------------------------------------- The writing

    static void Write(DbConnection connection, DbTransaction transaction, string provider, CopyTable table, IEnumerable<object[]> rows)
    {
        var names = string.Join(", ", table.Columns.Select(c => Quote(provider, c.To)));
        switch (provider)
        {
            case "sqlserver":
                // The rows' own numbers and nulls, kept. The links are checked once every table is in (CheckLinks).
                using (var bulk = new SqlBulkCopy((SqlConnection)connection, SqlBulkCopyOptions.KeepIdentity | SqlBulkCopyOptions.KeepNulls, (SqlTransaction)transaction) { DestinationTableName = Quoted(provider, table.To), BulkCopyTimeout = 0 })
                {
                    using var batch = new DataTable { Locale = CultureInfo.InvariantCulture };
                    foreach (var c in table.Columns)
                    {
                        batch.Columns.Add(c.To, c.ToKind == typeof(DateOnly) ? typeof(DateTime) : c.ToKind!);
                        bulk.ColumnMappings.Add(c.To, c.To);
                    }
                    foreach (var row in rows)
                    {
                        batch.Rows.Add(row);
                        if (batch.Rows.Count < 2000) continue;
                        bulk.WriteToServer(batch);
                        batch.Clear();
                    }
                    if (batch.Rows.Count > 0) bulk.WriteToServer(batch);
                }
                break;
            case "postgres":
                using (var import = ((NpgsqlConnection)connection).BeginBinaryImport($"COPY {Quoted(provider, table.To)} ({names}) FROM STDIN (FORMAT BINARY)"))
                {
                    import.Timeout = TimeSpan.Zero;
                    var types = table.Columns.Select(c => Regex.Replace(c.ToType, @"\([^)]*\)", "")).ToArray();
                    foreach (var row in rows)
                    {
                        import.StartRow();
                        for (var i = 0; i < row.Length; i++)
                            if (row[i] is DBNull) import.WriteNull();
                            else import.Write(row[i], types[i]);
                    }
                    import.Complete();
                }
                break;
            default:
                using (var insert = Command(connection, transaction, $"INSERT INTO {Quoted(provider, table.To)} ({names}) VALUES ({string.Join(", ", table.Columns.Select((_, i) => "$p" + i))})"))
                {
                    var parameters = table.Columns.Select((_, i) => ((SqliteCommand)insert).Parameters.AddWithValue("$p" + i, DBNull.Value)).ToArray();
                    foreach (var row in rows)
                    {
                        for (var i = 0; i < row.Length; i++) parameters[i].Value = row[i];
                        insert.ExecuteNonQuery();
                    }
                }
                break;
        }
    }

    // Every link of every row, before anything is saved.
    static void CheckLinks(DbConnection connection, DbTransaction transaction, string provider, List<CopyTable> tables, List<(DatabaseTable Table, string Link)> late)
    {
        switch (provider)
        {
            case "sqlserver":
                // Bulk copy leaves the constraints it didn't check untrusted: this checks them, and they're trusted again.
                var unchecked_ = new List<(string Table, string Name)>();
                using (var command = Command(connection, transaction, """
                    SELECT QUOTENAME(OBJECT_SCHEMA_NAME(parent_object_id)) + '.' + QUOTENAME(OBJECT_NAME(parent_object_id)), QUOTENAME(name) FROM sys.foreign_keys WHERE is_not_trusted = 1 AND is_disabled = 0
                    UNION ALL
                    SELECT QUOTENAME(OBJECT_SCHEMA_NAME(parent_object_id)) + '.' + QUOTENAME(OBJECT_NAME(parent_object_id)), QUOTENAME(name) FROM sys.check_constraints WHERE is_not_trusted = 1 AND is_disabled = 0
                    """))
                using (var reader = command.ExecuteReader())
                    while (reader.Read()) unchecked_.Add((reader.GetString(0), reader.GetString(1)));
                foreach (var (table, name) in unchecked_) Execute(connection, transaction, $"ALTER TABLE {table} WITH CHECK CHECK CONSTRAINT {name}");
                break;
            case "postgres" when late.Count > 0:
                Execute(connection, transaction, "SET CONSTRAINTS ALL IMMEDIATE");
                foreach (var (table, link) in late) Execute(connection, transaction, $"ALTER TABLE {Quoted(provider, table)} ALTER CONSTRAINT {Quote(provider, link)} NOT DEFERRABLE");
                break;
            case "sqlite":
                using (var command = Command(connection, transaction, "PRAGMA foreign_key_check"))
                using (var reader = command.ExecuteReader())
                    if (reader.Read()) throw new CopyValueException($"{reader.GetString(0)} has a row that links to a row {reader.GetString(2)} doesn't have.");
                break;
        }
    }

    // PostgreSQL numbers new rows from a sequence, which rows that bring their own numbers leave at 1. (SQL Server and
    // SQLite go on from the highest by themselves.)
    static void RestartSequences(DbConnection connection, DbTransaction transaction, List<CopyTable> tables)
    {
        foreach (var table in tables.Where(t => t.Rows > 0))
            foreach (var c in table.Columns.Where(c => c.ToKind == typeof(int) || c.ToKind == typeof(long) || c.ToKind == typeof(short)))
            {
                using var command = Command(connection, transaction, $"SELECT setval(s::regclass, m) FROM (SELECT pg_get_serial_sequence(@table, @column) AS s, (SELECT max({Quote("postgres", c.To)}) FROM {Quoted("postgres", table.To)}) AS m) x WHERE s IS NOT NULL AND m > 0");
                foreach (var (name, value) in new[] { ("table", Quoted("postgres", table.To)), ("column", c.To) })
                {
                    var parameter = command.CreateParameter();
                    (parameter.ParameterName, parameter.Value) = (name, value);
                    command.Parameters.Add(parameter);
                }
                command.ExecuteNonQuery();
            }
    }
}
