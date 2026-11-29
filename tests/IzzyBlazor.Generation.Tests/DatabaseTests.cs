using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Generation.Tests;

/// <summary>
/// izzy's database commands as a developer uses them: a new app on PostgreSQL connected to a server with a password
/// (which lands in user secrets, never in the project), and a SQLite app tested against its real file. No build:
/// the files are read as written, and the check opens the database itself.
/// </summary>
public sealed class DatabaseTests : IDisposable
{
    readonly string _work = Directory.CreateTempSubdirectory("izzy-database-").FullName;
    readonly string _secrets = Directory.CreateTempSubdirectory("izzy-secrets-").FullName;

    (int Exit, string Out, string Error) Izzy(string? input, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), _work, output, error, access: ItemTier.Pro,
            input: input is null ? null : new StringReader(input), userSecrets: _secrets).Run(args);
        return (exit, output.ToString(), error.ToString());
    }

    [Fact]
    public void A_postgres_app_is_connected_with_its_password_in_user_secrets()
    {
        Assert.Equal(0, Izzy(null, "new", "starter", "blazor", "-o", ".", "-n", "Shop", "--auth", "Individual", "--database", "postgres", "--no-restore").Exit);
        Assert.Contains("options.UseNpgsql(connectionString)", File.ReadAllText(Path.Combine(_work, "Program.cs")));
        Assert.Contains("<PackageReference Include=\"Npgsql.EntityFrameworkCore.PostgreSQL\" Version=\"10.0.4\" />", File.ReadAllText(Path.Combine(_work, "Shop.csproj")));
        Assert.Contains("NpgsqlModelBuilderExtensions", File.ReadAllText(Path.Combine(_work, "Data", "Migrations", "ApplicationDbContextModelSnapshot.cs")));

        // The password from standard input: never on the command line, in the JSON or in the project's files.
        const string password = "pa$$-w0rd;x";
        var set = Izzy(password, "set", "database", "--host", "127.0.0.1", "--port", "1", "--name", "shop", "--user", "shop_app", "--password-stdin", "--json");
        Assert.True(set.Exit == 0, set.Error);
        Assert.DoesNotContain(password, set.Out);
        Assert.Equal("set", (string)JsonNode.Parse(set.Out)!["secrets"]!["action"]!);
        var settings = File.ReadAllText(Path.Combine(_work, "appsettings.json"));
        Assert.Contains("\"DefaultConnection\": \"Host=127.0.0.1;Database=shop;Username=shop_app;Port=1\"", settings);
        Assert.DoesNotContain("pa$$", settings);
        var secrets = Directory.GetFiles(_secrets, "secrets.json", SearchOption.AllDirectories).Single();
        Assert.Contains(Regex.Match(File.ReadAllText(Path.Combine(_work, "Shop.csproj")), "<UserSecretsId>(.+)</UserSecretsId>").Groups[1].Value, secrets);
        Assert.Equal("Host=127.0.0.1;Database=shop;Username=shop_app;Port=1;Password=\"pa$$-w0rd;x\"",
            (string)JsonNode.Parse(File.ReadAllText(secrets))!["ConnectionStrings:DefaultConnection"]!);

        // describe database reads it as the app does, user secrets last; the form's password is write-only.
        var described = Izzy(null, "describe", "database", "--check", "--timeout", "5", "--json");
        Assert.Equal(1, described.Exit);
        Assert.DoesNotContain("pa$$", described.Out);
        var json = JsonNode.Parse(described.Out)!;
        Assert.Equal("postgres", (string)json["provider"]!);
        Assert.Equal(("ApplicationDbContext", "UseNpgsql"), ((string)json["context"]!["name"]!, (string)json["context"]!["method"]!));
        Assert.Equal("user-secrets", (string)json["connection"]!["source"]!);
        Assert.Equal("Host=127.0.0.1;Database=shop;Username=shop_app;Port=1;Password=********", (string)json["connection"]!["value"]!);
        Assert.True((bool)json["connection"]!["fields"]!["HasPassword"]!);
        Assert.Equal(["00000000000000_CreateIdentitySchema"], json["migrations"]!["ids"]!.AsArray().Select(i => (string)i!));
        var password2 = json["settings"]!["properties"]!["Password"]!;
        Assert.True((bool)password2["writeOnly"]! && (bool)password2["x-has-value"]!);
        Assert.Null(password2["default"]);
        Assert.Equal("shop", (string)json["settings"]!["properties"]!["Name"]!["default"]!);
        // Nothing listens on port 1: the form shows the failure on the server's field.
        Assert.Equal(("network", "Host"), ((string)json["check"]!["error"]!["kind"]!, (string)json["check"]!["error"]!["field"]!));

        // To SQL Server: its call and package, its Identity migration, and the old password out of the way.
        Assert.Equal(0, Izzy(null, "set", "database", "--provider", "sqlserver", "--host", "localhost", "--name", "Shop", "--auth", "windows").Exit);
        Assert.Contains("options.UseSqlServer(connectionString)", File.ReadAllText(Path.Combine(_work, "Program.cs")));
        Assert.Contains("Include=\"Microsoft.EntityFrameworkCore.SqlServer\" Version=\"10.0.15\"", File.ReadAllText(Path.Combine(_work, "Shop.csproj")));
        Assert.Contains("SqlServerModelBuilderExtensions", File.ReadAllText(Path.Combine(_work, "Data", "Migrations", "ApplicationDbContextModelSnapshot.cs")));
        Assert.Null(JsonNode.Parse(File.ReadAllText(secrets))!["ConnectionStrings:DefaultConnection"]);
    }

    [Fact]
    public void A_sqlite_app_is_checked_against_its_file()
    {
        // With accounts, the starter's database file has the Identity migration applied.
        Assert.Equal(0, Izzy(null, "new", "starter", "blazor", "-o", ".", "-n", "Notes", "--auth", "Individual", "--no-restore").Exit);
        var check = Izzy(null, "describe", "database", "--check", "--json");
        Assert.True(check.Exit == 0, check.Out + check.Error);
        var result = JsonNode.Parse(check.Out)!["check"]!;
        Assert.True((bool)result["ok"]!);
        Assert.Equal(["00000000000000_CreateIdentitySchema"], result["migrations"]!["applied"]!.AsArray().Select(i => (string)i!));
        Assert.Empty(result["migrations"]!["pending"]!.AsArray());

        // Without accounts, --database sqlite is an AppDbContext whose file comes with the first migration.
        var plain = Path.Combine(_work, "Plain");
        Directory.CreateDirectory(plain);
        Assert.Equal(0, Izzy(null, "new", "starter", "blazor", "-o", "Plain", "--database", "sqlite", "--no-restore").Exit);
        Assert.Contains("builder.Services.AddDbContext<AppDbContext>(options =>\n    options.UseSqlite(connectionString));", File.ReadAllText(Path.Combine(plain, "Program.cs")).ReplaceLineEndings("\n"));
        var missing = JsonNode.Parse(Izzy(null, "describe", "database", "--check", "--project", "Plain", "--json").Out)!["check"]!["error"]!;
        Assert.Equal(("database-missing", "File"), ((string)missing["kind"]!, (string)missing["field"]!));
        Assert.False(File.Exists(Path.Combine(plain, "Data", "app.db")));
    }

    public void Dispose()
    {
        foreach (var folder in new[] { _work, _secrets })
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
