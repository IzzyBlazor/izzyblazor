using Microsoft.Playwright;

namespace IzzyBlazor.Site.Tests;

/// <summary>Clearing a static page's search box takes its results away too, not only its words (#9).</summary>
public sealed class SearchClearTests(SiteFixture site) : IClassFixture<SiteFixture>
{
    [Fact]
    public async Task Clearing_the_box_clears_the_search()
    {
        await using var browser = await TestBrowser.OpenAsync();
        var page = await browser.NewPageAsync();
        await page.GotoAsync(new Uri(site.Client.BaseAddress!, "docs/components/kanban?bugs-q=login").ToString());
        var board = page.Locator("ib-kanban:has(form.ib-kanban-search)");
        await Assertions.Expect(board.GetByText("Login loops after a password reset")).ToBeVisibleAsync();
        await Assertions.Expect(board.GetByText("Checkout fails with a saved card")).ToHaveCountAsync(0);

        // Escape clears a search box as its ✕ does.
        await board.Locator("input[type=search]").PressAsync("Escape");

        await Assertions.Expect(board.GetByText("Checkout fails with a saved card")).ToBeVisibleAsync();
        Assert.DoesNotContain("bugs-q", page.Url);
    }
}
