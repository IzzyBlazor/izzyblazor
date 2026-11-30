using System.Data.Common;

namespace IzzyBlazor.Dapper;

/// <summary>The SQL a database takes, where the three differ: paging, text matching and dates.</summary>
public enum SqlDialect
{
    /// <summary>SQLite (Microsoft.Data.Sqlite).</summary>
    Sqlite,

    /// <summary>SQL Server and Azure SQL (Microsoft.Data.SqlClient).</summary>
    SqlServer,

    /// <summary>PostgreSQL (Npgsql).</summary>
    PostgreSql,
}

/// <summary>Reads a connection's dialect.</summary>
public static class SqlDialects
{
    /// <summary>The dialect of this connection, by its provider.</summary>
    /// <exception cref="NotSupportedException">A provider other than SQLite, SQL Server or PostgreSQL.</exception>
    public static SqlDialect Of(DbConnection connection) => connection.GetType().FullName switch
    {
        "Microsoft.Data.Sqlite.SqliteConnection" or "System.Data.SQLite.SQLiteConnection" => SqlDialect.Sqlite,
        "Microsoft.Data.SqlClient.SqlConnection" or "System.Data.SqlClient.SqlConnection" => SqlDialect.SqlServer,
        "Npgsql.NpgsqlConnection" => SqlDialect.PostgreSql,
        var other => throw new NotSupportedException($"IzzyBlazor.Dapper writes SQL for SQLite, SQL Server and PostgreSQL, not {other}."),
    };
}
