using Microsoft.Playwright;

namespace IzzyBlazor.Site.Tests;

/// <summary>A Table that stacks its rows on a phone, in Chromium.</summary>
public sealed class TableStackTests(SiteFixture site) : IClassFixture<SiteFixture>
{
    [Fact]
    public async Task On_a_phone_each_row_is_a_card_of_titles_and_values_under_no_header()
    {
        await using var browser = await TestBrowser.OpenAsync();
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 390, Height = 844 } });
        await page.GotoAsync(new Uri(site.Client.BaseAddress!, "frame/table-stacked?mode=static").ToString());
        var box = page.Locator(".ib-table-scroll[aria-label='Shipping rates']");

        Assert.True(await box.EvaluateAsync<bool>("b => b.scrollWidth <= b.clientWidth"));
        var cell = box.Locator("tbody tr").First.Locator("td").Nth(1);
        Assert.Equal("\"Delivery\"", await cell.EvaluateAsync<string>("td => getComputedStyle(td, '::before').content.split(' / ')[0]"));
        // The header row only repeats the titles on the values, so it's hidden (kept for screen readers).
        Assert.Equal(1, await box.Locator("thead").EvaluateAsync<double>("h => h.getBoundingClientRect().height"));
        await Assertions.Expect(page.GetByRole(AriaRole.Table, new() { Name = "Shipping rates" })).ToBeVisibleAsync();
    }
}
