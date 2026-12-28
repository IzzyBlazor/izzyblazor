using System.Text.Json.Nodes;

namespace IzzyBlazor.Generation.Tests;

/// <summary>
/// A kit's own migration (Data/Migrations/00000000000001_…) has every table its steps and its classes add, so izzy
/// database update alone makes a new app's database. When this fails because "the models have changes no migration
/// has", a page template, a step or a class of the kit's changed: make its migration again (CONTRIBUTING, "A kit's
/// migration").
/// </summary>
[Collection(ProjectBuild.Collection)]
public sealed class KitMigrationTests : IDisposable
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

    public void Dispose()
    {
        try { Directory.Delete(_work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
