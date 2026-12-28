using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace IzzyBlazor.Generation.Tests;

/// <summary>
/// A kit's own migration (Data/Migrations/00000000000001_…) has every table its steps and its classes add, so izzy
/// database update alone makes a new app's database. When this fails because "the models have changes no migration
/// has", a page template, a step or a class of the kit's changed: make its migration again (CONTRIBUTING, "A kit's
/// migration").
/// </summary>
[Collection(ProjectBuild.Collection)]
public sealed partial class KitMigrationTests : IDisposable
{
    readonly string _work = RealPath(Directory.CreateTempSubdirectory("izzy-kit-migration-").FullName);

    // A Mac's temp folder is under /var, a link to /private/var: MSBuild gets the way from there to this repo's projects wrong.
    static string RealPath(string path) => OperatingSystem.IsMacOS() && path.StartsWith("/var/", StringComparison.Ordinal) ? "/private" + path : path;

    (int Exit, string Out, string Error) Izzy(string folder, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), folder, output, error, proRoot: ProjectBuild.PrivateCatalog, access: ItemTier.Pro).Run(args);
        return (exit, output.ToString(), error.ToString());
    }

    [AccountTheory]
    [InlineData("helpdesk", "00000000000001_HelpDesk")]
    [InlineData("requests", "00000000000001_Requests")]
    [InlineData("admin", "00000000000001_AdminPages")]
    [InlineData("admin", "00000000000001_AdminPages", "--SampleRecords", "true")]
    public void A_new_kits_database_is_made_by_database_update_alone(string kit, string migration, params string[] settings)
    {
        // The builds izzy starts reference this repo's projects, whose assets stay as they are.
        Environment.SetEnvironmentVariable("SkipAssetBuild", "true");
        var made = Izzy(_work, ["new", "kit", kit, "-n", "Acme", "--no-restore", .. settings]);
        Assert.True(made.Exit == 0, made.Error);
        Assert.Contains("Then, in the app's folder: izzy database update.", made.Out);
        Assert.DoesNotContain("migrations add", made.Out);
        var app = Path.Combine(_work, "Acme");
        ProjectBuild.PointAtRepo(app);

        var updated = Izzy(app, "database", "update", "--json");
        Assert.True(updated.Exit == 0, updated.Out + updated.Error);
        Assert.Equal([migration], JsonNode.Parse(updated.Out)!["applied"]!.AsArray().Select(i => (string)i!));
        var check = JsonNode.Parse(Izzy(app, "database", "check", "--json").Out)!["check"]!["migrations"]!;
        Assert.Empty(check["pending"]!.AsArray());
        Assert.False((bool?)check["modelChanges"] ?? true, (string?)check["modelChangesNote"]);
    }

    // The CRM app moves off SQLite with no changes by hand, to tables SQL Server takes: of a table's links to
    // another, only one may act on a delete (cascade or set null), or it refuses the table.
    [AccountFact]
    public void The_CRM_kit_moves_to_SQL_Server()
    {
        Environment.SetEnvironmentVariable("SkipAssetBuild", "true");
        var made = Izzy(_work, ["new", "kit", "crm", "-n", "Acme", "--no-restore"]);
        Assert.True(made.Exit == 0, made.Error);
        var app = Path.Combine(_work, "Acme");
        ProjectBuild.PointAtRepo(app);

        var set = Izzy(app, "database", "set", "--provider", "sqlserver", "--host", "localhost", "--name", "acme", "--auth", "windows", "--new-migrations");
        Assert.True(set.Exit == 0, set.Out + set.Error);
        var migration = File.ReadAllText(Directory.EnumerateFiles(Path.Combine(app, "Data", "Migrations"), "*_InitialCreate.cs").Single());
        var tables = migration.Split("migrationBuilder.CreateTable(")[1..];
        Assert.Contains(tables, t => t.Contains("name: \"Activities\"", StringComparison.Ordinal));
        foreach (var table in tables)
            Assert.DoesNotContain(ActingLink().Matches(table).GroupBy(m => m.Groups[1].Value), links => links.Count() > 1);
    }

    [GeneratedRegex(@"principalTable: ""(\w+)"",\s*principalColumn: ""\w+"",\s*onDelete: ReferentialAction\.(?:Cascade|SetNull)")] private static partial Regex ActingLink();

    public void Dispose()
    {
        try { Directory.Delete(_work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
