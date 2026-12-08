using IzzyBlazor.Generation;

namespace IzzyBlazor.Generation.Tests;

/// <summary>
/// izzy add page notes as a Pro developer uses it, in a static app with notifications: refused without Pro, then the
/// table in the accounts' context, the services, the ManageNotes policy and the Mentioned kind; a record page izzy add
/// crud makes after it has its notes, and the app builds. A second run changes nothing.
/// </summary>
[Collection(ProjectBuild.Collection)]
public sealed class NotesTests : IDisposable
{
    readonly string _work = Directory.CreateTempSubdirectory("izzy-notes-").FullName;

    (int Exit, string Out, string Error) Izzy(string directory, ItemTier plan, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), directory, output, error, proRoot: ProjectBuild.PrivateCatalog, access: plan).Run(args);
        return (exit, output.ToString(), error.ToString());
    }

    string Read(string app, params string[] path) => File.ReadAllText(Path.Combine([app, .. path])).ReplaceLineEndings("\n");

    [AccountFact]
    public async Task A_Pro_app_gets_notes_on_its_record_pages()
    {
        Assert.Equal(0, Izzy(_work, ItemTier.Pro, "new", "starter", "blazor", "-n", "Acme", "--auth", "Individual", "--no-restore").Exit);
        var app = Path.Combine(_work, "Acme");
        Assert.Equal(0, Izzy(app, ItemTier.Pro, "email", "add", "smtp").Exit);
        Assert.Equal(0, Izzy(app, ItemTier.Pro, "add", "page", "notifications").Exit);

        Assert.Equal(3, Izzy(app, ItemTier.Account, "add", "page", "notes").Exit);
        var added = Izzy(app, ItemTier.Pro, "add", "page", "notes");
        Assert.True(added.Exit == 0, added.Error);
        Assert.Contains("migrations add Notes", added.Out);

        Assert.Contains("public DbSet<Note> Notes => Set<Note>();", Read(app, "Data", "ApplicationDbContext.cs"));
        var program = Read(app, "Program.cs");
        Assert.Contains("builder.Services.AddScoped<NotePeople>();", program);
        Assert.Contains("builder.Services.AddScoped<NoteMentions>();", program);
        Assert.Contains("ManageNotes", Read(app, "Security", "Policies.cs"));
        Assert.Contains("new(Mentioned, ", Read(app, "Notifications", "NotificationTypes.cs"));
        Assert.Contains("NotificationTypes.Mentioned", Read(app, "Notes", "NoteMentions.cs"));
        Assert.Contains("Nothing to change", Izzy(app, ItemTier.Pro, "add", "page", "notes").Out);

        File.WriteAllText(Path.Combine(app, "Data", "Customer.cs"), """
            namespace Acme.Data;

            public class Customer
            {
                public int Id { get; set; }
                public string Name { get; set; } = "";
            }
            """);
        var crud = Izzy(app, ItemTier.Pro, "add", "crud", "Customer", "--mode", "Pages");
        Assert.True(crud.Exit == 0, crud.Error);
        Assert.Contains("<RecordNotes Type=\"Customer\"", Read(app, "Components", "Pages", "Customers", "Details.razor"));

        ProjectBuild.PointAtRepo(_work);
        await ProjectBuild.BuildAsync(app, "Acme with notes");
    }

    public void Dispose()
    {
        try { Directory.Delete(_work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
