using System.Data.Common;
using IzzyBlazor.Dapper;

// In the DI namespace, as AddDbContextFactory is, so Program.cs needs no using.
namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registers a connection's data source for Dapper.</summary>
public static class SqlServiceCollectionExtensions
{
    /// <summary>
    /// Registers a <see cref="DbDataSource"/> for the connection string, keyed by the connection's
    /// <paramref name="name"/> (a store takes it as <c>[FromKeyedServices("DefaultConnection")] DbDataSource</c>),
    /// and Dapper's type handlers (<see cref="SqlTypes.Register"/>). A PostgreSQL connection's time zone is UTC unless
    /// the string names one, so a <see cref="DateTime"/> with no zone, as a form posts it, is saved as UTC.
    /// </summary>
    /// <param name="services">The app's services.</param>
    /// <param name="name">The connection's name in ConnectionStrings.</param>
    /// <param name="factory">The provider's factory: <c>SqliteFactory.Instance</c>, <c>SqlClientFactory.Instance</c> or <c>NpgsqlFactory.Instance</c>.</param>
    /// <param name="connectionString">The connection string, read by name: <c>builder.Configuration.GetConnectionString(name)</c>.</param>
    /// <exception cref="InvalidOperationException">The connection string is missing.</exception>
    public static IServiceCollection AddSqlDataSource(this IServiceCollection services, string name, DbProviderFactory factory, string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException($"ConnectionStrings:{name} is missing. Set it in appsettings.json, or its password in user secrets (izzy database show --connection {name}).");
        }

        SqlTypes.Register();
        // Made by the container, so it's disposed with it.
        return services.AddKeyedSingleton<DbDataSource>(name, (_, _) => factory.CreateDataSource(InUtc(factory, connectionString)));
    }

    // PostgreSQL turns a time with no zone into a timestamptz in the connection's time zone, which is the server's own
    // unless it's asked for: on a server in New York, 14:30 would be saved as 19:30 UTC.
    private static string InUtc(DbProviderFactory factory, string connectionString)
    {
        if (factory.GetType().Name != "NpgsqlFactory" || factory.CreateConnectionStringBuilder() is not { } builder)
        {
            return connectionString;
        }

        builder.ConnectionString = connectionString;
        if (builder.TryGetValue("Timezone", out var zone) && zone is string { Length: > 0 })
        {
            return connectionString;
        }

        builder["Timezone"] = "UTC";
        return builder.ConnectionString;
    }
}
