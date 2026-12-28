using System.Text.Json.Nodes;

namespace IzzyBlazor.Generation.Tests;

/// <summary>
/// izzy database set --new-migrations (#12): an app with migrations of its own moves to another provider, with one
/// migration EF Core makes from its models; one that doesn't build is left as it was.
/// </summary>
[Collection(ProjectBuild.Collection)]
public sealed class NewMigrationsTests : IDisposable
{
    readonly string _work = Directory.CreateTempSubdirectory("izzy-new-migrations-").FullName is var temp && OperatingSystem.IsMacOS() && temp.StartsWith("/var/", StringComparison.Ordinal) ? "/private" + temp : temp;

    (int Exit, string Out, string Error) Izzy(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), _work, output, error, access: ItemTier.Pro, userSecrets: Path.Combine(_work, ".secrets")).Run(args);
        return (exit, output.ToString(), error.ToString());
    }

    [Fact]
    public void An_apps_own_migrations_are_replaced_when_its_provider_changes()
    {
        Environment.SetEnvironmentVariable("SkipAssetBuild", "true");
        Assert.Equal(0, Izzy("new", "starter", "blazor", "-o", ".", "-n", "Shop", "--auth", "Individual", "--no-restore").Exit);
        ProjectBuild.PointAtRepo(_work);
        var migrations = Path.Combine(_work, "Data", "Migrations");
        File.WriteAllText(Path.Combine(migrations, "20260101000000_AddView.cs"), """
            using Microsoft.EntityFrameworkCore.Infrastructure;
            using Microsoft.EntityFrameworkCore.Migrations;
            using Shop.Data;

            namespace Shop.Migrations;

            [DbContext(typeof(ApplicationDbContext))]
            [Migration("20260101000000_AddView")]
            public class AddView : Migration
            {
                protected override void Up(MigrationBuilder migrationBuilder)
                {
                    migrationBuilder.Sql("CREATE VIEW Names AS SELECT UserName FROM AspNetUsers");
                }
            }
            """);
        string[] Files() => [.. Directory.GetFiles(migrations).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal)];
        var before = Files();

        var refused = Izzy("database", "set", "--provider", "postgres", "--json");
        Assert.Equal((1, "own-migrations"), (refused.Exit, (string)JsonNode.Parse(refused.Out)!["error"]!["kind"]!));

        // An app that doesn't build is left as it was.
        var broken = Path.Combine(_work, "Broken.cs");
        File.WriteAllText(broken, "class Broken : NoSuchThing;");
        var program = File.ReadAllText(Path.Combine(_work, "Program.cs"));
        var failed = Izzy("database", "set", "--provider", "postgres", "--new-migrations", "--json");
        Assert.Equal((1, "new-migration"), (failed.Exit, (string)JsonNode.Parse(failed.Out)!["error"]!["kind"]!));
        Assert.Contains("NoSuchThing", failed.Error);
        Assert.Equal(before, Files());
        Assert.Equal(program, File.ReadAllText(Path.Combine(_work, "Program.cs")));
        File.Delete(broken);

        var preview = Izzy("database", "set", "--provider", "postgres", "--new-migrations", "--dry-run", "--json");
        Assert.True(preview.Exit == 0, preview.Error);
        Assert.Equal(before, Files());
        var json = JsonNode.Parse(preview.Out)!;
        var step = Assert.Single(json["replaced"]!["custom"]!.AsArray())!;
        Assert.Equal(("Data/Migrations/20260101000000_AddView.cs", 13, "Sql"), ((string)step["path"]!, (int)step["line"]!, (string)step["call"]!));

        // The run writes what was previewed, and leaves nothing of the copy it built.
        var set = Izzy("database", "set", "--provider", "postgres", "--new-migrations", "--expect", (string)json["hash"]!);
        Assert.True(set.Exit == 0, set.Error);
        var id = (string)json["replaced"]!["migration"]!;
        Assert.Equal([id + ".Designer.cs", id + ".cs", "ApplicationDbContextModelSnapshot.cs"], Files());
        Assert.Contains("NpgsqlModelBuilderExtensions", File.ReadAllText(Path.Combine(migrations, "ApplicationDbContextModelSnapshot.cs")));
        Assert.Contains("name: \"AspNetUsers\"", File.ReadAllText(Path.Combine(migrations, id + ".cs")));
        Assert.Empty(Directory.GetDirectories(Path.Combine(_work, "obj"), "izzy-*"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
