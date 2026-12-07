using IzzyBlazor.Generation;

namespace IzzyBlazor.Generation.Tests;

/// <summary>
/// The other half of the phase 1 gate: what blazor makes builds. Five projects cover its layouts: the
/// default (Server, pages static by default); the default with Individual accounts; static with a Main method
/// and accounts, whose Counter answers by request; Auto with every page interactive (the layout and pages in
/// the .Client project) and accounts in LocalDB, under a name that needs a safe namespace; and a top bar with
/// a preset, a hex brand, a shell, a column width and no samples. The
/// IzzyBlazor packages are swapped for this repo's projects, so it builds against the code here, not a release.
/// </summary>
[Collection(ProjectBuild.Collection)]
public sealed class StarterBuildTests : IDisposable
{
    readonly string _work = Directory.CreateTempSubdirectory("izzy-starter-build-").FullName;

    public static TheoryData<string, string> Cases() => new()
    {
        { "MyApp", "" },
        { "MyApp", "Auth=Individual" },
        { "MyApp", "Interactivity=None;UseProgramMain=true;Auth=Individual" },
        { "My-App.2", "Interactivity=Auto;AllInteractive=true;Auth=Individual;UseLocalDB=true" },
        { "MyApp", "Interactivity=Auto;Auth=Individual;Passwords=false;Registration=false" },
        { "MyApp", "Nav=Top;Preset=Compact;Brand=#0a7d5a;Shell=Inset;ContentWidth=64;Empty=true" },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task The_starter_builds(string name, string settings)
    {
        var changes = Generator.Generate(ProjectBuild.Item("blazor"), ProjectBuild.StarterSettings(settings), ProjectInfo.ForNewProject(name));
        ChangesetWriter.Apply(changes, _work);
        ProjectBuild.PointAtRepo(_work);
        await ProjectBuild.BuildAsync(_work, $"{name} {settings}");
    }

    /// <summary>
    /// The shells with files of their own, each in the settings that reach the most of them: accounts for the
    /// sidebar's foot and the inbox's prompt, and every page interactive in WebAssembly for the pages that
    /// move to the .Client project. rail also without accounts, the default.
    /// The sidebar and top navigation shells are blazor's own layouts.
    /// </summary>
    public static TheoryData<string, string> Shells() => new()
    {
        { "rail", "" },
        { "rail", "Auth=Individual" },
        { "site", "" },
        { "docs", "Interactivity=WebAssembly;AllInteractive=true;Auth=Individual" },
        { "inbox", "Interactivity=WebAssembly;AllInteractive=true;Auth=Individual" },
    };

    [AccountTheory]
    [MemberData(nameof(Shells))]
    public async Task The_shell_starter_builds(string id, string settings)
    {
        var changes = Generator.Generate(ProjectBuild.Item(id), ProjectBuild.StarterSettings(settings), ProjectInfo.ForNewProject("MyApp"));
        ChangesetWriter.Apply(changes, _work);
        ProjectBuild.PointAtRepo(_work);
        await ProjectBuild.BuildAsync(_work, $"{id} {settings}");
    }

    // izzy new kit crm runs its step, email add smtp, so the kit's mail goes through izzy's sender: izzy email
    // reads it, a second email add smtp is refused, and the app builds.
    [AccountFact]
    public async Task The_crm_kit_builds_and_izzy_email_reads_its_email()
    {
        (int Exit, string Out, string Error) Izzy(string folder, params string[] args)
        {
            var output = new StringWriter();
            var error = new StringWriter();
            var exit = new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), folder, output, error, proRoot: ProjectBuild.PrivateCatalog, access: ItemTier.Account).Run(args);
            return (exit, output.ToString(), error.ToString());
        }
        var made = Izzy(_work, "new", "kit", "crm", "-n", "Acme", "--no-restore");
        Assert.True(made.Exit == 0, made.Error);
        var app = Path.Combine(_work, "Acme");
        var email = System.Text.Json.Nodes.JsonNode.Parse(Izzy(app, "email", "--json").Out)!;
        Assert.Equal("smtp", (string?)email["provider"]);
        Assert.True((bool)email["identity"]!["throughEmailSender"]!);
        Assert.Contains("already sends email", Izzy(app, "email", "add", "smtp").Error);
        ProjectBuild.PointAtRepo(app);
        await ProjectBuild.BuildAsync(app, "crm");
    }

    public void Dispose()
    {
        try { Directory.Delete(_work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
