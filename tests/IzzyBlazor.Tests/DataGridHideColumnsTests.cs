using System.Linq.Expressions;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace IzzyBlazor.Tests;

// Columns that hide when the grid is narrow, by container queries the server works out, and show
// their values in the row's detail.
public class DataGridHideColumnsTests : BunitContext
{
    public sealed record Order(int Id, string Status, string Customer, decimal Total);

    private static readonly Order[] Orders = [new(1, "Paid", "Ada", 10), new(2, "Open", "Bo", 20)];

    public DataGridHideColumnsTests() => SetRendererInfo(new RendererInfo("Static", isInteractive: false));

    private static void Column<TValue>(Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder builder, Expression<Func<Order, TValue>> property, double width, int priority = 0)
    {
        builder.OpenComponent<PropertyColumn<Order, TValue>>(0);
        builder.AddComponentParameter(1, "Property", property);
        builder.AddComponentParameter(2, "Width", Length.Rem(width));
        builder.AddComponentParameter(3, "Priority", priority);
        builder.CloseComponent();
    }

    // Id 6rem, Status 8rem, Customer 10rem (stays longest), Total 8rem: all 32rem.
    private static RenderFragment Columns => builder =>
    {
        Column(builder, o => o.Id, 6);
        Column(builder, o => o.Status, 8);
        Column(builder, o => o.Customer, 10, priority: 1);
        Column(builder, o => o.Total, 8);
    };

    private IRenderedComponent<DataGrid<Order>> Grid(string address, Action<ComponentParameterCollectionBuilder<DataGrid<Order>>>? more = null, RenderFragment? columns = null, DataGridSmallScreen mode = DataGridSmallScreen.HideColumns)
    {
        Services.GetRequiredService<BunitNavigationManager>().NavigateTo(address);
        return Render<DataGrid<Order>>(p =>
        {
            p.Add(x => x.Items, Orders);
            p.Add(x => x.ItemKey, o => o.Id.ToString());
            p.Add(x => x.RowLabel, o => $"Order {o.Id}");
            p.Add(x => x.SmallScreen, mode);
            p.Add(x => x.Columns, columns ?? Columns);
            more?.Invoke(p);
        });
    }

    [Fact]
    public void Columns_hide_at_any_width_but_a_wide_list_scrolls_for_a_frozen_or_resizable_column_or_values_with_nowhere_to_show()
    {
        // 48rem in all, so wider than a phone.
        RenderFragment Wide(bool frozen = false) => builder =>
        {
            Column(builder, o => o.Id, 12);
            Column(builder, o => o.Status, 12);
            Column(builder, o => o.Customer, 12, priority: 1);
            builder.OpenComponent<PropertyColumn<Order, decimal>>(1);
            builder.AddComponentParameter(1, "Property", (Expression<Func<Order, decimal>>)(o => o.Total));
            builder.AddComponentParameter(2, "Width", Length.Rem(12));
            if (frozen) builder.AddComponentParameter(3, "Frozen", ColumnFrozen.End);
            builder.CloseComponent();
        };
        string List(Action<ComponentParameterCollectionBuilder<DataGrid<Order>>>? more = null, bool frozen = false) =>
            Grid("/orders", more, Wide(frozen), DataGridSmallScreen.List).Find("style").TextContent;

        Assert.Contains("@container (width < 48rem)", List());
        // The row link's chevron takes 2.5rem.
        Assert.Contains("@container (width < 50.5rem)", List(p => p.Add(x => x.ShowHiddenValues, false).Add(x => x.RowHref, o => $"orders/{o.Id}")));
        foreach (var scrolls in new[] { List(frozen: true), List(p => p.Add(x => x.ResizableColumns, true)), List(p => p.Add(x => x.ShowHiddenValues, false)) })
        {
            Assert.Contains("@container (width < 40rem)", scrolls);
            Assert.DoesNotContain("48rem", scrolls);
        }
    }

    [Fact]
    public void An_open_rows_detail_lists_the_columns_that_can_hide_before_its_template()
    {
        var cut = Grid("/orders?detail=2", p => p.Add(x => x.DetailTemplate, o => b => b.AddContent(0, $"Lines of {o.Id}")));

        var detail = cut.Find("tr.ib-grid-detail");
        // In the columns' order; the grid's style shows only those hidden at its width.
        var entries = detail.QuerySelectorAll("dl.ib-grid-hidden > div")
            .Select(d => (d.QuerySelector("dt")!.TextContent, d.QuerySelector("dd")!.TextContent.Trim()))
            .ToList();
        Assert.Equal([("Status", "Open"), ("Customer", "Bo"), ("Total", "20")], entries);
        Assert.EndsWith("Lines of 2", detail.TextContent.Trim());
    }

    [Fact]
    public void Without_hidden_values_rows_have_no_detail_button_and_the_columns_keep_its_room()
    {
        var cut = Grid("/orders", p => p.Add(x => x.ShowHiddenValues, false));

        Assert.Empty(cut.FindAll(".ib-grid-expand"));
        // With Total (8rem) hidden the grid needs 24rem: no 2.25rem column for a button.
        var style = cut.Find("style").TextContent;
        Assert.Contains("{width:24rem!important}", style);
        Assert.DoesNotContain("26.25rem", style);
    }

    [Fact]
    public void Rows_that_open_a_record_have_no_detail_button_and_one_column_has_no_header_row()
    {
        var cut = Grid("/orders", p => p.Add(x => x.RowHref, o => $"/orders/{o.Id}"));

        Assert.Empty(cut.FindAll(".ib-grid-expand"));
        Assert.Equal(2, cut.FindAll("a.ib-table-row-link").Count);
        // With every column but Id hidden (below Id and Customer's 16rem and the row link's 2.5rem chevron), the
        // header row goes from sight, kept for screen readers.
        Assert.Matches(@"@container \(width < 18.5rem\)\{[^@]*>thead>tr>\*>\*\{position:absolute", cut.Find("style").TextContent);
    }

    [Fact]
    public void A_column_that_shows_from_a_breakpoint_hides_to_fit_where_it_shows()
    {
        // Total shows from 640px up: in a grid narrower than its columns there (a panel), it hides first, as
        // its Priority says; on a phone it's left out, its value in the detail too.
        var cut = Grid("/orders", columns: builder =>
        {
            Column(builder, o => o.Id, 6);
            Column(builder, o => o.Status, 8);
            Column(builder, o => o.Customer, 10, priority: 1);
            builder.OpenComponent<PropertyColumn<Order, decimal>>(0);
            builder.AddComponentParameter(1, "Property", (Expression<Func<Order, decimal>>)(o => o.Total));
            builder.AddComponentParameter(2, "Width", Length.Rem(8));
            builder.AddComponentParameter(3, "VisibleFrom", Breakpoint.Sm);
            builder.CloseComponent();
        });

        var style = cut.Find("style").TextContent;
        Assert.Contains("ib-h1", cut.FindAll("thead th").First(th => th.TextContent.Trim() == "Total").ClassName);
        // From 640px up, all 32rem count: below that, Total goes and the grid needs 26.25rem (its detail button too).
        Assert.Matches(@"@media \(width >= 40rem\)\{.*?@container \(width < 32rem\)\{[^@]*>colgroup>\.ib-h1\{width:0!important\}[^@]*\{width:26\.25rem!important\}", style);
        Assert.Matches(@"@media \(width < 40rem\)\{#[\w-]+>\*>tr>\*>\*>dl>\.ib-h1\{display:none\}", style);
    }
}
