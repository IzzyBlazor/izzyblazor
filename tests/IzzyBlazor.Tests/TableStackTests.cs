using System.Linq.Expressions;
using Microsoft.AspNetCore.Components;

namespace IzzyBlazor.Tests;

// A table that stacks its rows into cards when narrow, by a container query the server writes.
public class TableStackTests : BunitContext
{
    public sealed record Order(int Id, string Customer);

    public TableStackTests() => SetRendererInfo(new RendererInfo("Static", isInteractive: false));

    [Fact]
    public void A_stacking_tables_titles_stay_inside_its_style_and_its_parts_keep_their_roles()
    {
        var cut = Render<Table<Order>>(p => p
            .Add(x => x.Items, [new Order(1, "Ada \"A\" <b>")])
            .Add(x => x.SmallScreen, TableSmallScreen.Stack)
            .Add(x => x.Columns, (RenderFragment)(builder =>
            {
                builder.OpenComponent<PropertyColumn<Order, int>>(0);
                builder.AddComponentParameter(1, "Property", (Expression<Func<Order, int>>)(o => o.Id));
                builder.AddComponentParameter(2, "Width", Length.Rem(6));
                builder.CloseComponent();
                builder.OpenComponent<PropertyColumn<Order, string>>(3);
                builder.AddComponentParameter(4, "Property", (Expression<Func<Order, string>>)(o => o.Customer));
                builder.AddComponentParameter(5, "Title", "Who \"is\" </style>");
                builder.CloseComponent();
            })));

        // A title can't end the style element it's written into.
        Assert.DoesNotContain("</style", cut.Find("style").TextContent);
        Assert.Equal("table", cut.Find("table").GetAttribute("role"));
        Assert.Equal(["row", "row"], cut.FindAll("tr").Select(r => r.GetAttribute("role")));
        Assert.Equal(["cell", "cell"], cut.FindAll("tbody td").Select(c => c.GetAttribute("role")));
    }

    [Fact]
    public void A_columns_Wrap_breaks_long_words_or_keeps_its_cells_to_one_line()
    {
        var cut = Render<Table<Change>>(p => p
            .Add(x => x.Items, [new Change("Email", "orders@northwind.example", "ap@northwind.example", false)])
            .Add(x => x.Columns, (RenderFragment)(builder =>
            {
                builder.OpenComponent<PropertyColumn<Change, string>>(0);
                builder.AddComponentParameter(1, "Property", (Expression<Func<Change, string>>)(c => c.Field));
                builder.CloseComponent();
                builder.OpenComponent<PropertyColumn<Change, string>>(2);
                builder.AddComponentParameter(3, "Property", (Expression<Func<Change, string>>)(c => c.Before));
                builder.AddComponentParameter(4, "Wrap", (bool?)true);
                builder.CloseComponent();
                builder.OpenComponent<PropertyColumn<Change, string>>(5);
                builder.AddComponentParameter(6, "Property", (Expression<Func<Change, string>>)(c => c.After));
                builder.AddComponentParameter(7, "Wrap", (bool?)false);
                builder.CloseComponent();
            })));

        var cells = cut.FindAll("tbody td");
        Assert.False(cells[0].ClassList.Contains("ib-cell-wrap") || cells[0].ClassList.Contains("ib-cell-nowrap"));
        Assert.Contains("ib-cell-wrap", cells[1].ClassList);
        Assert.Contains("ib-cell-nowrap", cells[2].ClassList);
    }

    // A long text's change across Before and After, as the audit log's event page draws it.
    public sealed record Change(string Field, string Before, string After, bool Long);

    [Fact]
    public void A_cell_spans_the_columns_its_ColSpan_gives_and_the_stacked_titles_follow_the_columns()
    {
        var cut = Render<Table<Change>>(p => p
            .Add(x => x.Items, [new Change("Plan", "Starter", "Team", false), new Change("Notes", "a", "b", true), new Change("Phone", "1", "2", false)])
            .Add(x => x.SmallScreen, TableSmallScreen.Stack)
            .Add(x => x.Columns, (RenderFragment)(builder =>
            {
                builder.OpenComponent<PropertyColumn<Change, string>>(0);
                builder.AddComponentParameter(1, "Property", (Expression<Func<Change, string>>)(c => c.Field));
                builder.CloseComponent();
                builder.OpenComponent<PropertyColumn<Change, string>>(2);
                builder.AddComponentParameter(3, "Property", (Expression<Func<Change, string>>)(c => c.Before));
                builder.AddComponentParameter(4, "ColSpan", (Func<Change, int>)(c => c.Long ? 2 : 1));
                builder.CloseComponent();
                builder.OpenComponent<PropertyColumn<Change, string>>(5);
                builder.AddComponentParameter(6, "Property", (Expression<Func<Change, string>>)(c => c.After));
                builder.CloseComponent();
            })));

        var rows = cut.FindAll("tbody tr");
        Assert.Equal([3, 2, 3], rows.Select(r => r.QuerySelectorAll("td").Length));
        var spanned = rows[1].QuerySelectorAll("td")[1];
        Assert.Equal("2", spanned.GetAttribute("colspan"));
        Assert.Equal("a", spanned.TextContent.Trim());
        // The row after it keeps its After cell's title: the titles go by column, not by place in the row.
        Assert.Equal("2", rows[2].QuerySelectorAll("td")[2].GetAttribute("data-ib-col"));
        Assert.Contains("[data-ib-col=\"2\"]", cut.Find("style").TextContent);
    }
}
