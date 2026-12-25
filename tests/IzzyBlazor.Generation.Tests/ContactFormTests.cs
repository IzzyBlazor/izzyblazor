using IzzyBlazor.Generation;

namespace IzzyBlazor.Generation.Tests;

/// <summary>
/// izzy add page contact-form as a Pro developer uses it: tried with --sample beside the starter's own Contact page,
/// then moved to the database once the app has accounts and email, with a page of theirs left alone.
/// </summary>
[Collection(ProjectBuild.Collection)]
public sealed class ContactFormTests : IDisposable
{
    readonly string _work = Directory.CreateTempSubdirectory("izzy-contact-form-").FullName;

    (int Exit, string Out, string Error) Izzy(string directory, ItemTier plan, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), directory, output, error, proRoot: ProjectBuild.PrivateCatalog, access: plan).Run(args);
        return (exit, output.ToString(), error.ToString());
    }

    static string Read(string app, params string[] path) => File.ReadAllText(Path.Combine([app, .. path])).ReplaceLineEndings("\n");

    [AccountFact]
    public async Task A_contact_form_starts_in_memory_and_moves_to_the_database()
    {
        Assert.Equal(0, Izzy(_work, ItemTier.Pro, "new", "starter", "blazor", "-n", "Acme", "--auth", "None", "--no-restore").Exit);
        var app = Path.Combine(_work, "Acme");
        Assert.Equal(3, Izzy(app, ItemTier.Account, "add", "page", "contact-form", "--sample").Exit);
        Assert.Contains("izzy email add smtp", Izzy(app, ItemTier.Pro, "add", "page", "contact-form").Error);
        // The starter's own Contact page has the default address.
        Assert.Contains("Components/Pages/Contact.razor", Izzy(app, ItemTier.Pro, "add", "page", "contact-form", "--sample").Error);

        var sample = Izzy(app, ItemTier.Pro, "add", "page", "contact-form", "--sample", "--route", "contact-us", "--topics", "Sales,Support");
        Assert.True(sample.Exit == 0, sample.Error);
        Assert.Contains("@page \"/contact-us/confirm\"", Read(app, "Components", "ContactUs", "ConfirmMessage.razor"));
        Assert.Contains("\"Topics\": \"Sales, Support\"", Read(app, "appsettings.json"));
        Assert.Contains("Nothing to change", Izzy(app, ItemTier.Pro, "add", "page", "contact-form").Out);

        // With accounts and email, a run again moves it to the database and keeps the settings, one changed by hand too.
        Assert.Equal(0, Izzy(app, ItemTier.Pro, "auth", "add", "individual").Exit);
        Assert.Equal(0, Izzy(app, ItemTier.Pro, "email", "add", "smtp").Exit);
        var settings = Path.Combine(app, "appsettings.json");
        File.WriteAllText(settings, File.ReadAllText(settings).Replace("Sales, Support", "Sales, Billing", StringComparison.Ordinal));
        var confirm = Path.Combine(app, "Components", "ContactUs", "ConfirmMessage.razor");
        File.AppendAllText(confirm, "@* ours *@\n");
        var moved = Izzy(app, ItemTier.Pro, "add", "page", "contact-form", "--sample", "false", "--to", "support@example.com");
        Assert.True(moved.Exit == 0, moved.Error);
        Assert.Contains("migrations add ContactForm", moved.Out);
        Assert.EndsWith("@* ours *@\n", File.ReadAllText(confirm));
        Assert.Contains("\"Topics\": \"Sales, Billing\"", Read(app, "appsettings.json"));
        Assert.Contains("\"To\": \"support@example.com\"", Read(app, "appsettings.json"));
        Assert.Contains("AddScoped<IContactStore, EfContactStore>();", Read(app, "Program.cs"));
        Assert.Contains("DbSet<PendingContactMessage>", Read(app, "Data", "ApplicationDbContext.cs"));
        Assert.Contains("UserManager<ApplicationUser>", Read(app, "Components", "ContactUs", "ContactPage.razor"));
        Assert.Contains("EmailSender email", Read(app, "ContactMessages", "ContactMail.cs"));

        // Its two pages link to each other, so one that's theirs keeps the form where it is.
        var kept = Izzy(app, ItemTier.Pro, "add", "page", "contact-form", "--route", "support");
        Assert.NotEqual(0, kept.Exit);
        Assert.Contains("ConfirmMessage.razor", kept.Error);
        Assert.Contains("Href=\"contact-us\"", Read(app, "Components", "Layout", "MainLayout.razor"));

        ProjectBuild.PointAtRepo(app);
        await ProjectBuild.BuildAsync(app, "contact form");
    }

    public void Dispose()
    {
        try { Directory.Delete(_work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
