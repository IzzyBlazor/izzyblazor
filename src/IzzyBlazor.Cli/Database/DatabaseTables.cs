using System.Data.Common;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Scaffolding;
using Microsoft.EntityFrameworkCore.Scaffolding.Internal;
using Microsoft.EntityFrameworkCore.Scaffolding.Metadata;
using Microsoft.Extensions.DependencyInjection;

namespace IzzyBlazor.Cli;

// izzy database tables: the database's tables as EF Core's reverse engineering reads them, which is what
// database pull writes models from. EF's design-time services are .Internal in places (EF1001).
#pragma warning disable EF1001
static partial class Database
{
    /// <summary>
    /// EF Core's design-time services with the provider's: the schema reader (IDatabaseModelFactory) and the type
    /// mapper the scaffolder uses (IScaffoldingTypeMapper), as dotnet ef dbcontext scaffold sets them up.
    /// </summary>
    internal static ServiceProvider DesignTimeServices(string provider)
    {
        var services = new ServiceCollection().AddEntityFrameworkDesignTimeServices();
        IDesignTimeServices own = provider switch
        {
            "sqlite" => new Microsoft.EntityFrameworkCore.Sqlite.Design.Internal.SqliteDesignTimeServices(),
            "sqlserver" => new Microsoft.EntityFrameworkCore.SqlServer.Design.Internal.SqlServerDesignTimeServices(),
            _ => new Npgsql.EntityFrameworkCore.PostgreSQL.Design.Internal.NpgsqlDesignTimeServices(),
        };
        own.ConfigureDesignTimeServices(services);
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// The database's tables and views (the schemas given, or every one), each with its columns, key and foreign
    /// keys, whether database pull can make a model of it and why not, and the tables the app's migrations own;
    /// or { ok: false, error } as Check reports a connection that fails.
    /// </summary>
    public static JsonObject Tables(State state, IReadOnlyList<string> schemas, TimeSpan timeout)
    {
        var seconds = Math.Max(1, (int)timeout.TotalSeconds);
        var (opened, parsed, failed) = Connect(state, seconds);
        if (failed is not null) return failed;
        var provider = state.Provider!;
        using var connection = opened!;
        using var services = DesignTimeServices(provider);
        DatabaseModel model;
        try
        {
            model = services.GetRequiredService<IDatabaseModelFactory>().Create(connection, new DatabaseModelFactoryOptions([], schemas));
        }
        catch (Exception e) when (e is DbException or SocketException or TimeoutException or InvalidOperationException or AuthenticationException or PlatformNotSupportedException or IOException or DllNotFoundException or EntryPointNotFoundException)
        {
            var (kind, field) = Classify(provider, parsed!, e);
            return kind == "database-missing"
                ? Missing(state, field!, e.Message.Trim() + (MakeIt(state) is { Length: > 0 } make ? " " + make : ""))
                : Failed(kind, field, e.Message.Trim());
        }
        // The model EF would write: each column's class and property, and its C# type (SQLite's inferred from the
        // data where the declared type doesn't say); a column it can't map has none.
        var scaffolded = services.GetRequiredService<IScaffoldingModelFactory>().Create(model, new ModelReverseEngineerOptions());
        var classes = new Dictionary<(string?, string), Scaffolded>();
        foreach (var et in scaffolded.GetEntityTypes())
        {
            var (name, schema, type) = et.GetTableName() is { } tn ? (tn, et.GetSchema(), StoreObjectType.Table) : (et.GetViewName()!, et.GetViewSchema(), StoreObjectType.View);
            if (name is null) continue;
            var store = StoreObjectIdentifier.Create(et, type)!.Value;
            var properties = new Dictionary<string, (string, Type)>(StringComparer.Ordinal);
            foreach (var p in et.GetProperties())
                if (p.GetColumnName(store) is { } column) properties[column] = (p.Name, p.ClrType);
            classes[(schema, name)] = new Scaffolded(et.Name, properties);
        }
        var owned = MigrationTables(state);
        var defaultSchema = model.DefaultSchema ?? provider switch { "sqlserver" => "dbo", "postgres" => "public", _ => null };
        var tables = new JsonArray();
        // The context each table is pulled into, as .izzy/items.json records it.
        var pulled = PullRecords(state.Project).Where(r => string.Equals((string?)r["settings"]?["Connection"] ?? DefaultName, state.ConnectionName, StringComparison.OrdinalIgnoreCase)).SelectMany(r => RecordedTables(r).Select(t => (Table: t, Context: (string?)r["settings"]?["Context"] ?? StoreOf(r)))).ToList();
        foreach (var table in model.Tables.OrderBy(t => t.Schema, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
        {
            var json = TableJson(table, provider, classes.GetValueOrDefault((table.Schema, table.Name)), owned, defaultSchema);
            json["pulled"] = pulled.FirstOrDefault(p => p.Table.Name.Equals(table.Name, StringComparison.OrdinalIgnoreCase)
                && (p.Table.Schema ?? defaultSchema ?? "").Equals(table.Schema ?? defaultSchema ?? "", StringComparison.OrdinalIgnoreCase)).Context;
            tables.Add(json);
        }
        return new JsonObject
        {
            ["ok"] = true,
            ["database"] = model.DatabaseName ?? connection.Database,
            ["defaultSchema"] = defaultSchema,
            ["tables"] = tables,
        };
    }

    sealed record Scaffolded(string? Class, Dictionary<string, (string Name, Type Type)> Properties);

    static JsonObject TableJson(DatabaseTable table, string provider, Scaffolded? scaffolded, List<(string? Schema, string Name, string Context)> owned, string? defaultSchema)
    {
        var view = table is DatabaseView;
        var key = table.PrimaryKey?.Columns.Select(c => c.Name).ToList() ?? [];
        var inForeignKey = table.ForeignKeys.SelectMany(f => f.Columns).Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        // SQLite's INTEGER PRIMARY KEY is the rowid: the database numbers it, though EF reads it as not generated.
        var rowid = provider == "sqlite" && key.Count == 1 && table.Columns.First(c => c.Name == key[0]).StoreType?.Equals("INTEGER", StringComparison.OrdinalIgnoreCase) == true;
        var notes = new JsonArray();
        var columns = new JsonArray();
        foreach (var c in table.Columns)
        {
            var isKey = key.Contains(c.Name);
            (string Name, Type Type)? mapping = scaffolded?.Properties.TryGetValue(c.Name, out var m) == true ? m : null;
            var generated = c.ComputedColumnSql is not null ? "computed"
                : rowid && isKey ? "on-add"
                : c.ValueGenerated switch { ValueGenerated.OnAdd => "on-add", ValueGenerated.OnAddOrUpdate => "on-add-or-update", ValueGenerated.OnUpdate => "on-update", _ => null };
            columns.Add(new JsonObject
            {
                ["name"] = c.Name,
                ["type"] = c.StoreType,
                ["property"] = mapping?.Name,
                ["clrType"] = mapping is { } mm ? ClrName(mm.Type) : null,
                ["nullable"] = c.IsNullable,
                ["key"] = isKey,
                ["default"] = c.DefaultValueSql,
                ["computed"] = c.ComputedColumnSql,
                ["generated"] = generated,
            });
            if (mapping is null && scaffolded is not null && !view)
                notes.Add($"{c.Name} is {c.StoreType ?? "a type the database doesn't name"}, which EF Core can't map: the model leaves it out.");
        }
        var foreignKeys = new JsonArray([.. table.ForeignKeys.Select(f => (JsonNode)new JsonObject
        {
            ["name"] = f.Name,
            ["columns"] = new JsonArray([.. f.Columns.Select(c => (JsonNode)c.Name)]),
            ["principal"] = new JsonObject
            {
                ["schema"] = f.PrincipalTable.Schema, ["table"] = f.PrincipalTable.Name,
                ["columns"] = new JsonArray([.. f.PrincipalColumns.Select(c => (JsonNode)c.Name)]),
            },
            ["onDelete"] = f.OnDelete switch
            {
                ReferentialAction.Cascade => "cascade", ReferentialAction.SetNull => "set-null", ReferentialAction.SetDefault => "set-default",
                ReferentialAction.Restrict => "restrict", _ => "no-action",
            },
        })]);
        // A …Id column with no foreign key: EF makes no link from it.
        foreach (var c in table.Columns)
            if (!view && !key.Contains(c.Name) && !inForeignKey.Contains(c.Name) && Regex.IsMatch(c.Name, @"[a-z_](Id|ID|_id)$"))
                notes.Add($"{c.Name} has no foreign key, so its model gets no link to another table; a FOREIGN KEY constraint in the database makes one.");
        // Two foreign keys that make up the whole key and nothing else: EF's many-to-many, with no class of its own.
        var join = !view && key.Count >= 2 && table.Columns.Count == key.Count && table.ForeignKeys.Count == 2
            && table.ForeignKeys.SelectMany(f => f.Columns).Select(c => c.Name).ToHashSet().SetEquals(key);
        if (join)
            notes.Add($"A join table: pulled, it's a many-to-many between {table.ForeignKeys[0].PrincipalTable.Name} and {table.ForeignKeys[1].PrincipalTable.Name}, with no model of its own.");

        var (notPulled, owner) = Pullable(table, owned, defaultSchema);
        return new JsonObject
        {
            ["schema"] = table.Schema,
            ["name"] = table.Name,
            ["kind"] = view ? "view" : "table",
            ["class"] = join ? null : scaffolded?.Class,
            ["comment"] = table.Comment,
            ["key"] = new JsonArray([.. key.Select(k => (JsonNode)k)]),
            ["columns"] = columns,
            ["foreignKeys"] = foreignKeys,
            ["joinTable"] = join,
            ["migrations"] = owner.Name is null ? null : owner.Context.Length == 0 ? "history" : owner.Context,
            ["pullable"] = notPulled is null,
            ["notPulled"] = notPulled,
            // What pull would do with a table it won't pull doesn't matter.
            ["notes"] = owner.Name is null ? notes : new JsonArray(),
        };
    }

    // Why database pull won't make a model of the table (null: it will), and the migrations' context that owns it.
    static (string? Why, (string? Schema, string Name, string Context) Owner) Pullable(DatabaseTable table, List<(string? Schema, string Name, string Context)> owned, string? defaultSchema)
    {
        string SchemaOf(string? s) => s ?? defaultSchema ?? "";
        var owner = owned.FirstOrDefault(o => o.Name.Equals(table.Name, StringComparison.OrdinalIgnoreCase) && SchemaOf(o.Schema).Equals(SchemaOf(table.Schema), StringComparison.OrdinalIgnoreCase));
        var why = owner.Name is not null
            ? owner.Context.Length == 0 ? "EF Core's own, for migrations." : $"The app's migrations make it ({owner.Context}), so the app has its model."
            : table is DatabaseView ? "A view: database pull makes models of tables."
            : table.PrimaryKey is null ? "It has no primary key, and a model needs one to update or delete a row."
            : null;
        return (why, owner);
    }

    // A CLR type as C# writes it: int, string, DateTime, byte[], List<string>.
    static string ClrName(Type t)
    {
        if (Nullable.GetUnderlyingType(t) is { } inner) return ClrName(inner) + "?";
        if (t.IsArray) return ClrName(t.GetElementType()!) + "[]";
        if (t.IsGenericType) return $"{t.Name[..t.Name.IndexOf('`')]}<{string.Join(", ", t.GetGenericArguments().Select(ClrName))}>";
        return Type.GetTypeCode(t) switch
        {
            TypeCode.Int32 => "int", TypeCode.Int64 => "long", TypeCode.Int16 => "short", TypeCode.Byte => "byte", TypeCode.SByte => "sbyte",
            TypeCode.UInt16 => "ushort", TypeCode.UInt32 => "uint", TypeCode.UInt64 => "ulong",
            TypeCode.Boolean => "bool", TypeCode.String => "string", TypeCode.Decimal => "decimal", TypeCode.Double => "double", TypeCode.Single => "float", TypeCode.Char => "char",
            _ => t.Name,
        };
    }

    // The tables the app's migrations make, from every context's snapshot (each ToTable), and EF's history table.
    static List<(string? Schema, string Name, string Context)> MigrationTables(State state)
    {
        var list = new List<(string?, string, string)> { (null, "__EFMigrationsHistory", ""), (null, "__EFMigrationsLock", "") };
        // Another connection's database isn't the one the app's migrations make.
        foreach (var (_, text) in state.Named ? [] : ServerSources(state.Project))
        {
            if (!Regex.IsMatch(text, @":\s*ModelSnapshot\b")) continue;
            var context = Regex.Match(text, @"\[DbContext\(typeof\((?:[\w.]+\.)?(?<c>\w+)\)\)\]").Groups["c"].Value;
            var schema = Regex.Match(text, @"\.HasDefaultSchema\(""(?<s>[^""]+)""\)") is { Success: true } d ? d.Groups["s"].Value : null;
            foreach (Match m in Regex.Matches(text, @"\bb\.ToTable\(""(?<t>[^""]+)""(?:\s*,\s*(?:\(string\)null|""(?<s>[^""]+)""))?"))
                list.Add((m.Groups["s"].Success ? m.Groups["s"].Value : schema, m.Groups["t"].Value, context));
        }
        return list;
    }
}
#pragma warning restore EF1001
