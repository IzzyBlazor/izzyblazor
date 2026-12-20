using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace IzzyBlazor.Site.Tests;

/// <summary>A grid's filter bar, in Chromium on a static page: the toolbar's Status filter (FilterSelect) sets the column's filter, and on a phone the sheet (ToolbarCollapseBelow) does.</summary>
public sealed class DataGridToolbarFilterTests(SiteFixture site) : IClassFixture<SiteFixture>
{
    [Fact]
    public async Task The_toolbar_filter_sets_the_columns_filter()
    {
        await using var browser = await TestBrowser.OpenAsync();
        var page = await browser.NewPageAsync();
        await page.GotoAsync(new Uri(site.Client.BaseAddress!, "frame/data-grid-toolbar-filter?mode=static").ToString());
        var grid = page.GetByRole(AriaRole.Grid, new() { Name = "Orders with a status filter" });

        // The toolbar filters Status, so its header has no funnel; the others keep theirs.
        await Assertions.Expect(page.GetByRole(AriaRole.Columnheader, new() { Name = "Status" }).Locator(".ib-table-filter-button:not([data-ib-menu])")).ToHaveCountAsync(0);

        // A click on a choice applies it.
        await page.GetByRole(AriaRole.Button, new() { Name = "All statuses", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Radio, new() { Name = "Paid", Exact = true }).CheckAsync();

        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Status: Paid" })).ToBeVisibleAsync();
        await Assertions.Expect(page).ToHaveURLAsync(new Regex("status=Paid", RegexOptions.IgnoreCase));
        foreach (var status in new[] { "Pending", "Refunded", "Failed" })
            await Assertions.Expect(grid.GetByRole(AriaRole.Cell, new() { Name = status, Exact = true })).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task On_a_phone_the_filter_sheet_filters()
    {
        await using var browser = await TestBrowser.OpenAsync();
        var page = await browser.NewPageAsync();
        await page.SetViewportSizeAsync(375, 800);
        await page.GotoAsync(new Uri(site.Client.BaseAddress!, "frame/data-grid-filter-sheet?mode=static").ToString());
        var grid = page.GetByRole(AriaRole.Grid, new() { Name = "Recent orders" });

        // The toolbar's filters are one icon button, named for its sheet (the grid sorts, so the sort is in it too),
        // whose sheet has each filter; they apply on Show results.
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "All statuses", Exact = true })).ToBeHiddenAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Filter and sort", Exact = true }).ClickAsync();
        var sheet = page.GetByRole(AriaRole.Dialog, new() { Name = "Filter and sort" });
        await sheet.GetByRole(AriaRole.Radio, new() { Name = "Paid", Exact = true }).CheckAsync();
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Show results" }).ClickAsync();

        await Assertions.Expect(page).ToHaveURLAsync(new Regex("status=Paid", RegexOptions.IgnoreCase));
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Filter and sort 1" })).ToBeVisibleAsync();
        foreach (var status in new[] { "Pending", "Refunded", "Failed" })
            await Assertions.Expect(grid.GetByRole(AriaRole.Cell, new() { Name = status, Exact = true })).ToHaveCountAsync(0);
    }
}
