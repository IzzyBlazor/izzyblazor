using System.Linq.Expressions;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace IzzyBlazor.Tests;

// ToolbarCollapseBelow on a grid with @bind-Sort on an interactive page: the Filters sheet's Sort sets the grid's sort.
public class DataGridFilterSheetSortTests : BunitContext
{
    public sealed record Order(string Customer, int Total, string Status);

    private static readonly Order[] Orders = [new("Bo", 20, "Paid"), new("Ada", 30, "Open"), new("Cy", 10, "Paid")];

    public DataGridFilterSheetSortTests()
    {
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private BunitNavigationManager Nav => Services.GetRequiredService<BunitNavigationManager>();

    private static RenderFragment Columns => builder =>
    {
        builder.OpenComponent<PropertyColumn<Order, string>>(0);
        builder.AddComponentParameter(1, "Property", (Expression<Func<Order, string>>)(o => o.Customer));
        builder.AddComponentParameter(2, "Sortable", true);
        builder.CloseComponent();
        builder.OpenComponent<PropertyColumn<Order, int>>(3);
        builder.AddComponentParameter(4, "Property", (Expression<Func<Order, int>>)(o => o.Total));
        builder.AddComponentParameter(5, "Sortable", true);
        builder.CloseComponent();
        builder.OpenComponent<PropertyColumn<Order, string>>(6);
        builder.AddComponentParameter(7, "Property", (Expression<Func<Order, string>>)(o => o.Status));
        builder.AddComponentParameter(8, "Filterable", true);
        builder.CloseComponent();
    };

    private static RenderFragment Toolbar => builder =>
    {
        builder.OpenComponent<DataGridFilter>(0);
        builder.AddComponentParameter(1, "Column", "Status");
        builder.CloseComponent();
    };

    [Fact]
    public void A_bound_grid_sorts_from_the_sheet()
    {
        var reported = new List<string?>();
        var cut = Render<DataGrid<Order>>(p => p
            .Add(g => g.Items, Orders)
            .Add(g => g.SortChanged, (string? s) => reported.Add(s))
            .Add(g => g.ToolbarCollapseBelow, Breakpoint.Sm)
            .Add(g => g.ToolbarContent, Toolbar)
            .Add(g => g.Columns, Columns));
        var urlBefore = Nav.Uri;

        cut.Find(".ib-grid-filter-sheet .ib-grid-sheet-sort input[value='-total']").Change(true);

        Assert.Equal(new[] { "Ada", "Bo", "Cy" }, cut.FindAll("tbody tr").Select(r => r.Children[0].TextContent.Trim()).ToArray());
        Assert.Equal(new[] { "-total" }, reported);
        Assert.True(cut.Find(".ib-grid-filter-sheet .ib-grid-sheet-sort input[value='-total']").HasAttribute("checked"));
        Assert.Equal(urlBefore, Nav.Uri);
    }

    // Filters only in the headers: below the width they go in the sheet, which the toolbar's Filters button opens,
    // and the count line names what it counts.
    [Fact]
    public void Header_filters_go_in_the_sheet()
    {
        var cut = Render<DataGrid<Order>>(p => p
            .Add(g => g.Items, Orders)
            .Add(g => g.ToolbarCollapseBelow, Breakpoint.Sm)
            .Add(g => g.ResultText, n => $"{n} orders")
            .Add(g => g.Columns, Columns));

        Assert.Equal("sm", cut.Find("ib-table").GetAttribute("data-ib-toolbar-collapse"));
        Assert.Single(cut.FindAll(".ib-grid-toolbar .ib-grid-filters-button"));
        Assert.Equal("Status", cut.Find("th .ib-grid-filter-body").GetAttribute("data-ib-sheet-label"));
        Assert.Equal("3 orders", cut.Find(".ib-grid-filter-chips .ib-filter-result-count").TextContent);
    }
}
