using System.Text.Json.Nodes;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Generation.Tests;

/// <summary>
/// izzy new kit admin, Pro: the kit runs its steps (the audit log, Roles, Users in pages mode and, with
/// --SampleRecords, crud's Customers pages) over the new app, so it has those commands' pages, recorded as they
/// record them, with the admin links together under Admin; its own Home and sample data go beside them, and the
/// app builds. A free account is told the kit is Pro.
/// </summary>
[Collection(ProjectBuild.Collection)]
public sealed class AdminKitTests : IDisposable
{
    readonly string _work = Directory.CreateTempSubdirectory("izzy-admin-kit-").FullName;

    (int Exit, string Out, string Error) Izzy(ItemTier plan, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), _work, output, error, proRoot: ProjectBuild.PrivateCatalog, access: plan).Run(args);
        return (exit, output.ToString(), error.ToString());
    }

    [AccountFact]
    public async Task The_admin_kit_runs_its_steps_and_builds()
    {
        Assert.Equal(3, Izzy(ItemTier.Account, "new", "kit", "admin", "-n", "Acme", "--no-restore").Exit);

        var (exit, output, error) = Izzy(ItemTier.Pro, "new", "kit", "admin", "-n", "Acme", "--SampleRecords", "true", "--no-restore");
        Assert.True(exit == 0, error);
        var app = Path.Combine(_work, "Acme");
        foreach (var page in new[] { "Home.razor", "Admin/UserList.razor", "Admin/User.razor", "Admin/RoleList.razor", "Admin/AuditLog.razor", "Customers/Index.razor" })
            Assert.True(File.Exists(Path.Combine(app, "Components", "Pages", page)) || Directory.GetFiles(Path.Combine(app, "Components", "Pages"), Path.GetFileName(page), SearchOption.AllDirectories).Length > 0, page);

        var nav = File.ReadAllText(Path.Combine(app, "Components", "Layout", "MainLayout.razor"));
        Assert.DoesNotContain("Href=\"counter\"", nav);
        Assert.Matches(@"(?s)Href=""customers"".*<NavLabel>Admin</NavLabel>.*Href=""admin/users"".*Href=""admin/roles"".*Href=""admin/audit""", nav);

        var recorded = ((JsonArray)JsonNode.Parse(File.ReadAllText(Path.Combine(app, ".izzy", "items.json")))!["items"]!).Select(i => (string)i!["id"]!).ToList();
        Assert.Equal(["admin", "audit-log", "crud", "roles", "users"], recorded.Order());
        // Not run with --no-restore: the note says what to run instead.
        Assert.Contains("Then, in the app's folder: dotnet ef migrations add AdminPages", output);

        ProjectBuild.PointAtRepo(app);
        await ProjectBuild.BuildAsync(app, "admin kit");
    }

    public void Dispose()
    {
        try { Directory.Delete(_work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
