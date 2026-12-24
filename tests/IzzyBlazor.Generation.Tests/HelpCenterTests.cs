using IzzyBlazor.Generation;

namespace IzzyBlazor.Generation.Tests;

/// <summary>
/// izzy add page help-center as a Pro developer uses it: tried with --sample in an app with no login, given its editor
/// once the app has accounts, then moved to the database with a page of theirs left alone. The Help desk kit is made
/// with it as a step, at its own addresses, and builds.
/// </summary>
[Collection(ProjectBuild.Collection)]
public sealed class HelpCenterTests : IDisposable
{
    readonly string _work = Directory.CreateTempSubdirectory("izzy-help-center-").FullName;

    (int Exit, string Out, string Error) Izzy(string directory, ItemTier plan, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), directory, output, error, proRoot: ProjectBuild.PrivateCatalog, access: plan).Run(args);
        return (exit, output.ToString(), error.ToString());
    }

    static string Read(string app, params string[] path) => File.ReadAllText(Path.Combine([app, .. path])).ReplaceLineEndings("\n");

    [AccountFact]
    public async Task A_help_center_starts_with_samples_and_moves_to_the_database()
    {
        Assert.Equal(0, Izzy(_work, ItemTier.Pro, "new", "starter", "blazor", "-n", "Acme", "--auth", "None", "--no-restore").Exit);
        var app = Path.Combine(_work, "Acme");
        Assert.Equal(3, Izzy(app, ItemTier.Account, "add", "page", "help-center", "--sample").Exit);
        Assert.Contains("--sample", Izzy(app, ItemTier.Pro, "add", "page", "help-center").Error);

        // No login: the public pages alone, so nobody can write without one.
        var sample = Izzy(app, ItemTier.Pro, "add", "page", "help-center", "--sample", "--route", "support", "--contact", "help@example.com");
        Assert.True(sample.Exit == 0, sample.Error);
        Assert.Contains("@page \"/support/articles/{Slug}\"", Read(app, "Components", "HelpCenter", "ArticlePage.razor"));
        Assert.False(File.Exists(Path.Combine(app, "Components", "Pages", "Admin", "ArticleList.razor")));
        Assert.Contains("Nothing to change", Izzy(app, ItemTier.Pro, "add", "page", "help-center").Out);

        // With accounts, a run again adds the editor and the draft's preview, and keeps the settings.
        Assert.Equal(0, Izzy(app, ItemTier.Pro, "auth", "add", "individual").Exit);
        Assert.Equal(0, Izzy(app, ItemTier.Pro, "add", "page", "help-center").Exit);
        Assert.Contains("Policies.ManageArticles", Read(app, "Components", "Pages", "Admin", "ArticleEditor.razor"));
        Assert.Contains("Policies.ManageArticles", Read(app, "Components", "HelpCenter", "ArticlePage.razor"));

        // To the database: the store changes, and a page the developer edited stays as it is.
        var topic = Path.Combine(app, "Components", "HelpCenter", "TopicPage.razor");
        File.AppendAllText(topic, "@* ours *@\n");
        var moved = Izzy(app, ItemTier.Pro, "add", "page", "help-center", "--sample", "false");
        Assert.True(moved.Exit == 0, moved.Error);
        Assert.Contains("migrations add HelpCenter", moved.Out);
        Assert.EndsWith("@* ours *@\n", File.ReadAllText(topic));
        var program = Read(app, "Program.cs");
        Assert.Contains("AddScoped<IArticleStore, EfArticleStore>();", program);
        Assert.DoesNotContain("MemoryArticleStore", program);
        Assert.Contains("[Index(nameof(Slug), IsUnique = true)]", Read(app, "Articles", "Article.cs"));

        // Votes are in several files that have to agree: they change together, the samples left behind too, or not at all.
        var article = Path.Combine(app, "Components", "HelpCenter", "ArticlePage.razor");
        var asMade = File.ReadAllText(article);
        File.AppendAllText(article, "@* ours *@\n");
        var blocked = Izzy(app, ItemTier.Pro, "add", "page", "help-center", "--votes", "false");
        Assert.NotEqual(0, blocked.Exit);
        Assert.Contains("ArticlePage.razor", blocked.Error);
        File.WriteAllText(article, asMade);
        var votes = Izzy(app, ItemTier.Pro, "add", "page", "help-center", "--votes", "false", "--route", "help");
        Assert.True(votes.Exit == 0, votes.Error);
        Assert.Contains("migrations add HelpCenterVotes", votes.Out);
        var menu = Read(app, "Components", "Layout", "MainLayout.razor");
        Assert.Contains("Href=\"help\"", menu);
        Assert.DoesNotContain("Href=\"support\"", menu);

        ProjectBuild.PointAtRepo(app);
        await ProjectBuild.BuildAsync(app, "help center");
    }

    [AccountFact]
    public async Task The_help_desk_kit_is_made_with_it()
    {
        var (exit, _, error) = Izzy(_work, ItemTier.Pro, "new", "kit", "helpdesk", "-n", "Acme", "--no-restore");
        Assert.True(exit == 0, error);
        var app = Path.Combine(_work, "Acme");
        Assert.Contains("@page \"/\"", Read(app, "Components", "HelpCenter", "HelpHome.razor"));
        Assert.Contains("@layout HelpCenterLayout", Read(app, "Components", "HelpCenter", "_Imports.razor"));
        var editor = Read(app, "Components", "Pages", "Admin", "ArticleList.razor");
        Assert.Contains("@page \"/desk/articles\"", editor);
        Assert.Contains("Policies.WorkTickets", editor);

        ProjectBuild.PointAtRepo(app);
        await ProjectBuild.BuildAsync(app, "help desk kit");
    }

    public void Dispose()
    {
        try { Directory.Delete(_work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
