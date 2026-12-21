using Microsoft.AspNetCore.Components;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;

namespace IzzyBlazor.Tests;

/// <summary>The sidebar below its breakpoint: the drawer's top row and links that stay on the page.</summary>
public class ShellSmallScreenTests : BunitContext
{
    [Theory]
    [InlineData("docs/install?tab=cli")]
    // A route that echoes the request mustn't turn the links into script or another site.
    [InlineData("javascript:alert(1)//")]
    [InlineData("//evil.example/x")]
    public void Shell_links_to_places_on_the_page_stay_on_the_page_under_a_base_href(string path)
    {
        var navigation = Services.GetRequiredService<BunitNavigationManager>();
        navigation.NavigateTo(navigation.BaseUri + path);
        var page = new Uri(navigation.Uri);
        var cut = Render<ShellProbe>();

        Uri Resolve(string selector) => new(new Uri(navigation.BaseUri), cut.Find(selector).GetAttribute("href"));
        foreach (var (selector, id) in new[] { (".ib-skip-link", "ib-main"), ("[data-ib-shell-toggle]", "ib-sidebar"), ("[data-ib-shell-close]", "ib-shell-closed"), (".ib-shell-backdrop", "ib-shell-closed") })
        {
            var target = Resolve(selector);
            Assert.Equal(page.GetLeftPart(UriPartial.Query), target.GetLeftPart(UriPartial.Query));
            Assert.Equal("#" + id, target.Fragment);
        }
    }

    [Theory]
    [InlineData(true, ".ib-shell-sidebar-head > .ib-shell-sidebar-scheme")]
    [InlineData(false, ".ib-site-nav-top > .ib-site-nav-scheme")]
    public void The_headers_color_scheme_switch_sits_before_the_drawers_close_button(bool sidebar, string row)
    {
        SetRendererInfo(new RendererInfo("Static", false));
        var cut = Render<SchemeShellProbe>(p => p.Add(x => x.Sidebar, sidebar));

        // The header's own is marked so CSS hides it below the drawer's breakpoint.
        var header = cut.Find("header ib-scheme-switch.ib-scheme-switch-header");
        Assert.Contains("ib-scheme-switch-menu", header.ClassName);

        // The drawer's copy: the same icon button and menu, named as the header's, just before Close at the top row's end, not marked itself.
        var copy = cut.Find($"{row} > ib-scheme-switch");
        Assert.Contains("ib-scheme-switch-menu", copy.ClassName);
        Assert.DoesNotContain("ib-scheme-switch-header", copy.ClassName);
        Assert.Equal("Theme", copy.QuerySelector("button")!.GetAttribute("aria-label"));
        Assert.Equal("Close menu", cut.Find(row).NextElementSibling!.QuerySelector("[aria-label]")?.GetAttribute("aria-label") ?? cut.Find(row).NextElementSibling!.GetAttribute("aria-label"));
        Assert.Equal(2, cut.FindAll("ib-scheme-switch").Count);
    }
}
