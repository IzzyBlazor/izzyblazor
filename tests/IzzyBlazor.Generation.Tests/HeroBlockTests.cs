using IzzyBlazor.Generation;

namespace IzzyBlazor.Generation.Tests;

/// <summary>
/// The phase 1 gate for blocks: izzy add block hero into a project the blazor starter made. Its markup goes at
/// the end of Home with the settings filled in, the placeholder image beside it, and the page's own heading
/// untouched; added again, it's a second copy with ids of its own, and as an h1 it gets the warning; and the
/// project builds.
/// </summary>
[Collection(ProjectBuild.Collection)]
public sealed class HeroBlockTests : IDisposable
{
    readonly string _work = Directory.CreateTempSubdirectory("izzy-hero-").FullName;

    [AccountFact]
    public async Task The_hero_goes_on_the_page_as_markup_each_time_and_it_builds()
    {
        ChangesetWriter.Apply(Generator.Generate(ProjectBuild.Item("blazor"), ProjectBuild.StarterSettings(), ProjectInfo.ForNewProject("Acme")), _work);
        var hero = ProjectBuild.Item("hero");
        var settings = new Dictionary<string, string> { ["Layout"] = "Split", ["Eyebrow"] = "New in 2.0" };

        var changes = Generator.Generate(hero, settings, ProjectInfo.FromDirectory(_work));
        Assert.Equal(["wwwroot/images/hero-screenshot.svg"], changes.Creates.Select(c => c.Path));
        Assert.Equal(["Components/Pages/Home.razor"], changes.Inserts.Select(i => i.Path));
        Assert.Empty(changes.Warnings);

        var markup = changes.Inserts[0].Text;
        Assert.StartsWith("@* Hero, from izzy add block hero.", markup.TrimStart());
        Assert.Contains("<Grid Columns=", markup);
        Assert.Contains("Eyebrow=\"New in 2.0\"", markup);
        Assert.Contains("TitleId=\"hero-title\" TitleLevel=\"2\"", markup);
        Assert.Contains("aria-labelledby=\"hero-title\"", markup);
        Assert.DoesNotContain("#if", markup);
        Assert.DoesNotContain("{{", markup);

        ChangesetWriter.Apply(changes, _work);
        var home = File.ReadAllText(Path.Combine(_work, "Components", "Pages", "Home.razor"));
        // At the end of the page's markup, under the welcome page's own h1, which stays as it was.
        Assert.Contains("<Heading Level=\"1\" id=\"welcome-title\"", home);
        Assert.True(home.IndexOf("@* Hero, from izzy add block hero.", StringComparison.Ordinal) > home.IndexOf("To replace this page", StringComparison.Ordinal));

        // Again, with other words: a copy of its own, whose ids don't repeat the first's, and the image is shared.
        var again = Generator.Generate(hero, new Dictionary<string, string>(settings) { ["Headline"] = "Sales at a glance", ["HeadingLevel"] = "1", ["EyebrowVariant"] = "Text", ["EyebrowHref"] = "news" }, ProjectInfo.FromDirectory(_work));
        Assert.Empty(again.Creates);
        Assert.Empty(again.Conflicts);
        Assert.Contains("aria-labelledby=\"hero-2-title\"", again.Inserts[0].Text);
        Assert.Contains("<SectionHeader Title=\"Sales at a glance\" TitleId=\"hero-2-title\" TitleLevel=\"1\"", again.Inserts[0].Text);
        Assert.DoesNotContain("<Tag", again.Inserts[0].Text);
        Assert.Contains("<TextBlock Size=\"TextSize.Sm\" Weight=\"FontWeight.Semibold\"><Anchor Href=\"news\">New in 2.0</Anchor></TextBlock>", again.Inserts[0].Text);
        Assert.Contains(again.Warnings, w => w.Contains("already has a level-1 heading", StringComparison.Ordinal));
        ChangesetWriter.Apply(again, _work);

        ProjectBuild.PointAtRepo(_work);
        await ProjectBuild.BuildAsync(_work, "Acme with a hero");
    }

    public void Dispose()
    {
        try { Directory.Delete(_work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
