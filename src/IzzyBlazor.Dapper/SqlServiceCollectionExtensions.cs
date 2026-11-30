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
    /// and Dapper's type handlers for SQLite (<see cref="SqlTypes.Register"/>).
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
        return services.AddKeyedSingleton<DbDataSource>(name, (_, _) => factory.CreateDataSource(connectionString));
    }
}
