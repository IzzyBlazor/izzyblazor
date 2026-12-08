using IzzyBlazor.Generation;

namespace IzzyBlazor.Generation.Tests;

/// <summary>
/// izzy add page notifications as a Pro developer uses it, in an app whose layout runs in the browser (WebAssembly,
/// interactive everywhere), where the bell asks the server for its count: refused without Pro and without email,
/// then the tables in the accounts' context, the server's lines, the client's count over HTTP, the bell before the
/// account menu, and an app that builds. A second run changes nothing.
/// </summary>
[Collection(ProjectBuild.Collection)]
public sealed class NotificationsTests : IDisposable
{
    readonly string _work = Directory.CreateTempSubdirectory("izzy-notify-").FullName;

    (int Exit, string Out, string Error) Izzy(string directory, ItemTier plan, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), directory, output, error, proRoot: ProjectBuild.PrivateCatalog, access: plan).Run(args);
        return (exit, output.ToString(), error.ToString());
    }

    string Read(string app, params string[] path) => File.ReadAllText(Path.Combine([app, .. path])).ReplaceLineEndings("\n");

    [AccountFact]
    public async Task A_Pro_app_with_its_layout_in_the_browser_gets_notifications_and_a_bell()
    {
        Assert.Equal(0, Izzy(_work, ItemTier.Pro, "new", "starter", "blazor", "-n", "Acme", "--interactivity", "WebAssembly", "--all-interactive", "true",
            "--auth", "Individual", "--no-restore").Exit);
        var app = Path.Combine(_work, "Acme");
        var server = Path.Combine(app, "Acme");
        var client = Path.Combine(app, "Acme.Client");

        Assert.Equal(3, Izzy(app, ItemTier.Account, "add", "page", "notifications").Exit);
        Assert.Contains("izzy email add smtp", Izzy(app, ItemTier.Pro, "add", "page", "notifications").Error);
        Assert.Equal(0, Izzy(app, ItemTier.Pro, "email", "add", "smtp").Exit);
        var added = Izzy(app, ItemTier.Pro, "add", "page", "notifications");
        Assert.True(added.Exit == 0, added.Error);
        Assert.Contains("migrations add Notifications", added.Out);

        Assert.Contains("public DbSet<Notification> Notifications => Set<Notification>();", Read(server, "Data", "ApplicationDbContext.cs"));
        var program = Read(server, "Program.cs");
        Assert.Contains("builder.Services.AddScoped<INotificationService, NotificationService>();", program);
        Assert.Contains("builder.Services.AddHostedService<NotificationWorker>();", program);
        Assert.Contains("app.MapUnreadNotifications();", program);
        Assert.Contains("HttpUnreadNotifications>();", Read(client, "Program.cs"));
        Assert.True(File.Exists(Path.Combine(client, "Notifications", "HttpUnreadNotifications.cs")));
        Assert.Contains("<NotificationBell />\n", Read(client, "Layout", "MainLayout.razor"));
        Assert.True(File.Exists(Path.Combine(server, "Components", "Pages", "Notifications", "NotificationList.razor")));
        Assert.Contains("Nothing to change", Izzy(app, ItemTier.Pro, "add", "page", "notifications").Out);

        ProjectBuild.PointAtRepo(_work);
        await ProjectBuild.BuildAsync(app, "Acme with notifications");
    }

    public void Dispose()
    {
        try { Directory.Delete(_work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
