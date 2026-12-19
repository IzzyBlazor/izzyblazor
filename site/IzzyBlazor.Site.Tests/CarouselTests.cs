using Microsoft.Playwright;

namespace IzzyBlazor.Site.Tests;

/// <summary>Carousels in Chromium: a mouse drag moves a fading one; a page reached by enhanced navigation starts its own on the first slide.</summary>
public sealed class CarouselTests(SiteFixture site) : IClassFixture<SiteFixture>
{
    [Fact]
    public async Task A_mouse_drag_moves_a_fading_carousel()
    {
        await using var browser = await TestBrowser.OpenAsync();
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1400, Height = 900 } });
        await page.GotoAsync(new Uri(site.Client.BaseAddress!, "docs/components/carousel?mode=static").ToString(), new() { WaitUntil = WaitUntilState.NetworkIdle });
        await page.WaitForFunctionAsync("() => customElements.get('ib-carousel')");
        var carousel = page.Locator("ib-carousel.ib-carousel-fade").First;
        var track = carousel.Locator(".ib-carousel-track");
        var box = (await track.BoundingBoxAsync())!;
        var (x, y) = (box.X + box.Width / 2, box.Y + box.Height / 2);

        // The pointer over it pauses the rotation, so only the drag moves it.
        await page.Mouse.MoveAsync(x, y);
        var shown = track.Locator(":scope > [data-ib-shown]");
        var before = await shown.GetAttributeAsync("aria-label");
        var after = await track.EvaluateAsync<string>(
            "t => { const s = [...t.children]; const i = s.findIndex(c => c.hasAttribute('data-ib-shown')); return s[(i + 1) % s.length].getAttribute('aria-label'); }");

        Assert.NotEqual(before, after);

        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync(x - 120, y, new() { Steps = 6 });
        await page.Mouse.UpAsync();

        await Assertions.Expect(shown).ToHaveAttributeAsync("aria-label", after);
    }

    [Fact]
    public async Task The_next_page_starts_its_carousel_on_the_first_slide()
    {
        await using var browser = await TestBrowser.OpenAsync();
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1400, Height = 900 } });
        await page.GotoAsync(new Uri(site.Client.BaseAddress!, "templates/starters/sidebar").ToString(), new() { WaitUntil = WaitUntilState.NetworkIdle });
        await page.WaitForFunctionAsync("() => customElements.get('ib-carousel')");
        var track = page.Locator(".site-template-screens .ib-carousel-track").First;
        await page.Locator(".site-template-screens > ib-carousel .ib-carousel-next").First.ClickAsync();
        // Landed on the second slide.
        await page.WaitForFunctionAsync("() => document.querySelector('.site-template-screens .ib-carousel-dots > :nth-child(2)')?.hasAttribute('aria-current')");

        // Enhanced navigation keeps the carousel element: the next starter's screens start on their first, not where this one was.
        await page.Locator("a[href$='templates/starters/topnav']").First.ClickAsync();
        await page.WaitForURLAsync("**/templates/starters/topnav");
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        // Once the carousel has set itself up again on the new page.
        await page.WaitForTimeoutAsync(1000);
        Assert.Equal(0, await track.EvaluateAsync<int>("t => Math.round(t.scrollLeft)"));
        Assert.Equal(0, await track.EvaluateAsync<int>("t => [...t.parentElement.querySelectorAll(':scope > .ib-carousel-dots > *')].findIndex(d => d.hasAttribute('aria-current'))"));
    }
}
