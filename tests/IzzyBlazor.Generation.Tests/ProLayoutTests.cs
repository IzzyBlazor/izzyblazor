using IzzyBlazor.Generation;

namespace IzzyBlazor.Generation.Tests;

/// <summary>
/// Every block's Pro layouts (cta Split, faq Split, features Rows, testimonials Cards, Logos and Stats, footer Columns) go on
/// a page with Pro, and the project builds; without Pro, a Pro layout is refused by name. Alpha.33 shipped the
/// choices without their files, so each one stopped with "isn't in its files".
/// </summary>
[Collection(ProjectBuild.Collection)]
public sealed class ProLayoutTests : IDisposable
{
    readonly string _work = Directory.CreateTempSubdirectory("izzy-pro-layouts-").FullName;

    [AccountFact]
    public async Task Every_Pro_layout_goes_on_a_page_and_the_app_builds()
    {
        var catalog = Catalog.Load(Path.Combine(ProjectBuild.RepoRoot, "catalog"), ProjectBuild.PrivateCatalog, ItemTier.Pro);
        ChangesetWriter.Apply(Generator.Generate(catalog["blazor"], ProjectBuild.StarterSettings(), ProjectInfo.ForNewProject("Acme")), _work);

        var layouts = catalog.Items.Values
            .Where(i => i.Manifest.Kind == ItemKind.Block)
            .SelectMany(i => i.Manifest.Parameters.Where(p => p.Name == "Layout").SelectMany(p => p.ProChoices).Select(c => (Id: i.Manifest.Id, Layout: c)))
            .ToList();
        Assert.Equal(["cta Split", "faq Split", "features Rows", "footer Columns", "testimonials Cards", "testimonials Logos", "testimonials Stats"],
            layouts.Select(l => $"{l.Id} {l.Layout}").Order(StringComparer.Ordinal));

        foreach (var (id, layout) in layouts)
        {
            var settings = new Dictionary<string, string> { ["Layout"] = layout };
            if (id == "footer") settings["Into"] = "Components/Layout/MainLayout.razor";
            var changes = Generator.Generate(catalog[id], settings, ProjectInfo.FromDirectory(_work));
            var markup = Assert.Single(changes.Inserts).Text;
            Assert.DoesNotContain("{{", markup);
            Assert.DoesNotContain("#if", markup);
            ChangesetWriter.Apply(changes, _work);
        }
        Assert.True(File.Exists(Path.Combine(_work, "wwwroot", "images", "feature-screenshot.svg")));
        Assert.True(File.Exists(Path.Combine(_work, "wwwroot", "images", "cta-screenshot.svg")));

        // Without Pro, the layout is refused by name before anything is looked for.
        var free = Catalog.Load(Path.Combine(ProjectBuild.RepoRoot, "catalog"), ProjectBuild.PrivateCatalog, ItemTier.Account);
        var refused = Assert.Throws<ProRequiredException>(() => Generator.Generate(free["faq"], new Dictionary<string, string> { ["Layout"] = "Split" }, ProjectInfo.FromDirectory(_work)));
        Assert.Contains("Layout Split is a Pro choice of faq", refused.Message);

        ProjectBuild.PointAtRepo(_work);
        await ProjectBuild.BuildAsync(_work, "Acme with every Pro layout");
    }

    public void Dispose()
    {
        try { Directory.Delete(_work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
