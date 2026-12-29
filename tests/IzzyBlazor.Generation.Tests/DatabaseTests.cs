using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;
using Microsoft.Data.Sqlite;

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

    (int Exit, string Out, string Error) Izzy(string? input, params string[] args) => IzzyIn(_work, input, args);

    (int Exit, string Out, string Error) IzzyIn(string folder, string? input, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), folder, output, error, access: ItemTier.Pro,
            input: input is null ? null : new StringReader(input), userSecrets: _secrets).Run(args);
        return (exit, output.ToString(), error.ToString());
    }

    [Fact]
    public void A_new_auto_apps_database_comes_with_its_first_migration()
    {
        // Without accounts, --database sqlite is an AppDbContext whose file comes with the first migration.
        Assert.Equal(0, Izzy(null, "new", "starter", "blazor", "-o", "Shop", "-n", "Shop", "--interactivity", "Auto", "--database", "sqlite", "--no-restore").Exit);
        Assert.Contains("builder.Services.AddDbContext<AppDbContext>(options =>\n    options.UseSqlite(connectionString));", File.ReadAllText(Path.Combine(_work, "Shop", "Shop", "Program.cs")).ReplaceLineEndings("\n"));
        JsonNode Missing(string folder) => JsonNode.Parse(IzzyIn(Path.Combine(_work, folder), null, "database", "check", "--json").Out)!["check"]!["error"]!;
        Assert.Equal(("database-missing", "File"), ((string)Missing("Shop")["kind"]!, (string)Missing("Shop")["field"]!));
        Assert.False(File.Exists(Path.Combine(_work, "Shop", "Shop", "Data", "app.db")));

        // The server project is Shop/Shop: the dotnet ef line takes --project from the solution's folder, none from
        // its own; izzy database update finds the app from either.
        Assert.Contains("make one with dotnet ef migrations add InitialCreate --project Shop, then izzy database update makes", (string)Missing("Shop")["message"]!);
        Assert.Contains("make one with dotnet ef migrations add InitialCreate, then izzy database update makes", (string)Missing(Path.Combine("Shop", "Shop"))["message"]!);
        Assert.False((bool)Missing("Shop")["migratesOnStart"]!);
    }

    [Fact]
    public void The_old_databases_rows_are_copied_into_the_new_one_or_none_are()
    {
        // Two SQLite files, with the tables a server's migration would link: a team has a lead, a person a team.
        Assert.Equal(0, Izzy(null, "new", "starter", "blazor", "-o", ".", "-n", "Shop", "--no-restore").Exit);
        Cli.Database.UseSystemSqlite();
        void Run(string file, string sql)
        {
            using var connection = new SqliteConnection($"Data Source={Path.Combine(_work, file)};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }
        string One(string file, string sql)
        {
            using var connection = new SqliteConnection($"Data Source={Path.Combine(_work, file)};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture)!;
        }
        const string tables = "CREATE TABLE Teams (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL, LeadId INTEGER REFERENCES People (Id)); CREATE TABLE People (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL, TeamId INTEGER REFERENCES Teams (Id)); ";
        Run("old.db", tables + "INSERT INTO Teams VALUES (3, 'Sales', 9); INSERT INTO People VALUES (9, 'Élise', 3), (10, 'Bob', 77);");
        Run("new.db", tables);
        Assert.Equal(0, Izzy(null, "database", "add", "--connection", "New", "--provider", "sqlite", "--file", "new.db").Exit);
        JsonNode Copy(int exit, params string[] more)
        {
            var copied = Izzy(null, ["database", "copy", "--from", "old.db", "--from-provider", "sqlite", "--connection", "New", "--json", .. more]);
            Assert.True(copied.Exit == exit, copied.Out + copied.Error);
            return JsonNode.Parse(copied.Out)!;
        }

        // Bob's team isn't there, so nothing is copied.
        var refused = Copy(1)["error"]!;
        Assert.Equal(("cannot-copy", "People.TeamId links to a row Teams doesn't have (1 row)."), ((string)refused["kind"]!, (string)refused["items"]![0]!));
        Run("old.db", "UPDATE People SET TeamId = NULL WHERE Id = 10");
        Assert.False((bool)Copy(0, "--dry-run")["written"]!);
        Assert.Equal("0", One("new.db", "SELECT count(*) FROM People"));

        Assert.Equal([("People", 2, 2), ("Teams", 1, 1)], Copy(0)["tables"]!.AsArray().Select(t => ((string)t!["name"]!, (int)t["read"]!, (int)t["written"]!)).Order());
        Assert.Equal("Élise", One("new.db", "SELECT p.Name FROM Teams t JOIN People p ON p.Id = t.LeadId"));
        Assert.Equal("11", One("new.db", "INSERT INTO People (Name) VALUES ('Cy') RETURNING Id"));

        // Again, and the rows there now are kept.
        Assert.Equal("target-rows", (string)Copy(1)["error"]!["kind"]!);
        Assert.Equal("3", One("new.db", "SELECT count(*) FROM People"));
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
        var set = Izzy(password, "database", "set", "--host", "127.0.0.1", "--port", "1", "--name", "shop", "--user", "shop_app", "--password-stdin", "--json");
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

        // izzy database reads it as the app does, user secrets last; the form's password is write-only.
        var described = Izzy(null, "database", "check", "--timeout", "5", "--json");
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
        Assert.Equal(0, Izzy(null, "database", "set", "--provider", "sqlserver", "--host", "localhost", "--name", "Shop", "--auth", "windows").Exit);
        Assert.Contains("options.UseSqlServer(connectionString)", File.ReadAllText(Path.Combine(_work, "Program.cs")));
        Assert.Contains("Include=\"Microsoft.EntityFrameworkCore.SqlServer\" Version=\"10.0.16\"", File.ReadAllText(Path.Combine(_work, "Shop.csproj")));
        Assert.Contains("SqlServerModelBuilderExtensions", File.ReadAllText(Path.Combine(_work, "Data", "Migrations", "ApplicationDbContextModelSnapshot.cs")));
        Assert.Null(JsonNode.Parse(File.ReadAllText(secrets))!["ConnectionStrings:DefaultConnection"]);
    }

    [Fact]
    public void A_sqlite_app_is_checked_against_its_file()
    {
        // With accounts, the starter's database file has the Identity migration applied.
        Assert.Equal(0, Izzy(null, "new", "starter", "blazor", "-o", ".", "-n", "Notes", "--auth", "Individual", "--no-restore").Exit);
        var check = Izzy(null, "database", "check", "--json");
        Assert.True(check.Exit == 0, check.Out + check.Error);
        var result = JsonNode.Parse(check.Out)!["check"]!;
        Assert.True((bool)result["ok"]!);
        Assert.Equal(["00000000000000_CreateIdentitySchema"], result["migrations"]!["applied"]!.AsArray().Select(i => (string)i!));
        Assert.Empty(result["migrations"]!["pending"]!.AsArray());

        // database tables reads what a team added beside them as pull would: the link and its delete rule, and
        // Identity's tables left to the app's migrations.
        Cli.Database.UseSystemSqlite();
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(_work, "Data", "app.db")};Pooling=False"))
        {
            db.Open();
            using var create = db.CreateCommand();
            create.CommandText = "CREATE TABLE Customers (CustomerId INTEGER PRIMARY KEY, CompanyName TEXT NOT NULL);"
                + "CREATE TABLE Orders (OrderId INTEGER PRIMARY KEY, CustomerId INTEGER NOT NULL REFERENCES Customers ON DELETE CASCADE, Placed TEXT NOT NULL);";
            create.ExecuteNonQuery();
        }
        var listed = Izzy(null, "database", "tables", "--json");
        Assert.True(listed.Exit == 0, listed.Out + listed.Error);
        var tables = JsonNode.Parse(listed.Out)!["tables"]!.AsArray().ToDictionary(t => (string)t!["name"]!);
        var orders = tables["Orders"]!;
        Assert.Equal(("Order", true), ((string)orders["class"]!, (bool)orders["pullable"]!));
        Assert.Equal(("Customers", "cascade"), ((string)orders["foreignKeys"]![0]!["principal"]!["table"]!, (string)orders["foreignKeys"]![0]!["onDelete"]!));
        Assert.Equal("on-add", (string)orders["columns"]![0]!["generated"]!);
        Assert.Equal("ApplicationDbContext", (string)tables["AspNetUsers"]!["migrations"]!);
        Assert.False((bool)tables["AspNetUsers"]!["pullable"]!);

        // database pull makes models of the two, registers their context, and brings them up to date when the
        // database changes; a generated file edited by hand is never written over unasked.
        var pulled = Izzy(null, "database", "pull", "--table", "Customers", "--table", "Orders");
        Assert.True(pulled.Exit == 0, pulled.Out + pulled.Error);
        var order = File.ReadAllText(Path.Combine(_work, "Data", "Generated", "Order.cs"));
        Assert.Contains("[ForeignKey(\"CustomerId\")]", order);
        Assert.DoesNotContain("ValueGeneratedNever", File.ReadAllText(Path.Combine(_work, "Data", "Generated", "AppDataContext.cs")));
        Assert.Contains("builder.Services.AddDbContextFactory<AppDataContext>(options => options.UseSqlite(builder.Configuration.GetConnectionString(\"DefaultConnection\")));", File.ReadAllText(Path.Combine(_work, "Program.cs")));
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(_work, "Data", "app.db")};Pooling=False"))
        {
            db.Open();
            using var alter = db.CreateCommand();
            alter.CommandText = "ALTER TABLE Customers ADD COLUMN Fax TEXT;";
            alter.ExecuteNonQuery();
        }
        Assert.Equal(0, Izzy(null, "database", "pull").Exit);
        Assert.Contains("public string? Fax { get; set; }", File.ReadAllText(Path.Combine(_work, "Data", "Generated", "Customer.cs")));
        File.AppendAllText(Path.Combine(_work, "Data", "Generated", "Order.cs"), "// mine\n");
        Assert.Equal(2, Izzy(null, "database", "pull", "--remove", "Orders").Exit);
        Assert.True(File.Exists(Path.Combine(_work, "Data", "Generated", "Order.cs")));

        // A second database beside the app's: database add --connection keeps its string, and pull makes its
        // models in a context of its own on that connection.
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(_work, "Data", "legacy.db")};Pooling=False"))
        {
            db.Open();
            using var create = db.CreateCommand();
            create.CommandText = "CREATE TABLE Shippers (ShipperId INTEGER PRIMARY KEY, CompanyName TEXT NOT NULL);";
            create.ExecuteNonQuery();
        }
        Assert.Equal(0, Izzy(null, "database", "add", "--connection", "Legacy", "--provider", "sqlite", "--file", "Data/legacy.db").Exit);
        var legacy = Izzy(null, "database", "pull", "--connection", "Legacy", "--table", "Shippers");
        Assert.True(legacy.Exit == 0, legacy.Out + legacy.Error);
        Assert.Contains("builder.Services.AddDbContextFactory<LegacyContext>(options => options.UseSqlite(builder.Configuration.GetConnectionString(\"Legacy\")));", File.ReadAllText(Path.Combine(_work, "Program.cs")));
        var connections = JsonNode.Parse(Izzy(null, "database", "--json").Out)!["connections"]!.AsArray();
        Assert.Equal(("Legacy", "LegacyContext"), ((string)connections[1]!["name"]!, (string)connections[1]!["context"]!));
    }

    public void Dispose()
    {
        foreach (var folder in new[] { _work, _secrets })
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
