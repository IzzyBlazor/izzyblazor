using System.Data.Common;
using Microsoft.Extensions.DependencyInjection;

namespace IzzyBlazor.Tests;

public class SqlDataSourceTests
{
    [Theory]
    [InlineData("Host=localhost;Database=shop", "UTC")]
    [InlineData("Host=localhost;Database=shop;Timezone=Europe/Paris", "Europe/Paris")]
    public void A_PostgreSQL_connection_is_in_UTC_unless_its_string_names_a_zone(string connectionString, string zone)
    {
        using var services = new ServiceCollection().AddSqlDataSource("Shop", Npgsql.NpgsqlFactory.Instance, connectionString).BuildServiceProvider();
        var source = services.GetRequiredKeyedService<DbDataSource>("Shop");
        Assert.Equal(zone, new Npgsql.NpgsqlConnectionStringBuilder(source.ConnectionString).Timezone);
    }
}
