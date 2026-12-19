using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace IzzyBlazor.Tests;

// Headers over the columns inside them.
public class ColumnBandTests : BunitContext
{
    public ColumnBandTests()
    {
        Services.AddSingleton<IRequestCookies>(new NoCookies());
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));
    }

    // A colspan can't change with the screen: where Margin is left out, Q1's other header spans Revenue alone.
    [Fact]
    public void A_band_over_a_column_shown_from_a_width_spans_the_columns_that_show()
    {
        var cut = Render<ColumnBandProbe>(p => p.Add(x => x.MarginFrom, Breakpoint.Md));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("tbody > tr")), TimeSpan.FromSeconds(5));

        var q1 = cut.FindAll("thead th.ib-table-band").Where(th => th.TextContent.Trim() == "Q1").ToList();
        Assert.Equal(2, q1.Count);
        Assert.Contains("ib-hidden-from-md", q1[0].ClassName);
        Assert.Null(q1[0].GetAttribute("colspan"));
        Assert.Contains("ib-visible-from-md", q1[1].ClassName);
        Assert.Equal("2", q1[1].GetAttribute("colspan"));
    }

    // A band's columns join after the columns beside it: they still come in page order, and the
    // address can sort by one on the first load.
    [Fact]
    public void Bands_draw_a_header_row_per_level_over_columns_in_page_order()
    {
        Services.GetRequiredService<BunitNavigationManager>().NavigateTo("http://localhost/?sort=-q1");
        var cut = Render<ColumnBandProbe>();
        cut.WaitForAssertion(() => Assert.Contains(cut.FindAll("tbody > tr > td:first-child"), c => c.TextContent.Trim() == "North"), TimeSpan.FromSeconds(5));
        var head = cut.FindAll("thead > tr");

        // Each band right above its columns: the shallower Q1 has a gap above it.
        Assert.Equal(3, head.Count);
        // Year holds H2 and a column of its own: one cell over both, above H2's row.
        Assert.Equal(["", "", "", "Year"], head[0].Children.Select(c => c.TextContent.Trim()));
        Assert.Equal("2", head[0].Children[3].GetAttribute("colspan"));
        Assert.Equal(["", "Q1", "H2", ""], head[1].Children.Select(c => c.TextContent.Trim()));
        Assert.Equal("2", head[1].QuerySelector("th")!.GetAttribute("colspan"));
        // The outermost bands name their column groups; a band inside one covers its columns.
        Assert.Equal(["colgroup", "colgroup", "col"], head.SelectMany(r => r.QuerySelectorAll("th")).Take(3).Select(c => c.GetAttribute("scope")));
        Assert.Equal(["Region", "Revenue", "Margin", "Q3", "Total"], head[2].Children.Select(c => c.QuerySelector(".ib-table-title")!.TextContent.Trim()));
        // A sort control under a band is named in full, so two "Revenue" links by Tab aren't the same.
        Assert.Equal("Q1 Revenue", head[2].Children[1].QuerySelector(".ib-table-sort .ib-visually-hidden")!.TextContent);

        // A column group per band, which scope="colgroup" names, and one per column with none.
        Assert.Equal([1, 2, 2], cut.FindAll("table > colgroup").Select(g => g.Children.Length));

        Assert.Equal(["South", "West", "North"], cut.FindAll("tbody > tr > td:first-child").Select(c => c.TextContent.Trim()));
    }

    private sealed class NoCookies : IRequestCookies
    {
        public string? Get(string name) => null;
    }
}
