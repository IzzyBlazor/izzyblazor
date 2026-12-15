using Microsoft.Playwright;

namespace IzzyBlazor.Site.Tests;

/// <summary>A dialog's form on a phone, on an interactive page: its stacked buttons read in the order they're drawn, main action first.</summary>
public sealed class DialogPhoneTests(SiteFixture site) : IClassFixture<SiteFixture>
{
    [Fact]
    public async Task On_a_phone_the_stacked_buttons_read_as_drawn()
    {
        await using var browser = await TestBrowser.OpenAsync();
        var page = await browser.NewPageAsync();
        await page.SetViewportSizeAsync(375, 800);
        await page.GotoAsync(new Uri(site.Client.BaseAddress!, "frame/dialog-phone?mode=interactive").ToString(), new() { WaitUntil = WaitUntilState.NetworkIdle });
        await page.GetByRole(AriaRole.Button, new() { Name = "New contact" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "New contact" });
        var add = dialog.GetByRole(AriaRole.Button, new() { Name = "Create contact" });
        var cancel = dialog.GetByRole(AriaRole.Button, new() { Name = "Cancel" });

        // Tab and a screen reader reach Create contact first, and it's drawn on top.
        Assert.Equal(["Create contact", "Cancel"], await dialog.EvaluateAsync<string[]>(
            "d => [...d.querySelectorAll('button')].map(b => b.textContent.trim()).filter(t => t === 'Create contact' || t === 'Cancel')"));
        Assert.True((await add.BoundingBoxAsync())!.Y < (await cancel.BoundingBoxAsync())!.Y, "Create contact is drawn above Cancel");
    }
}
