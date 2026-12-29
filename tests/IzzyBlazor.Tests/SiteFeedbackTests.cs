using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;

namespace IzzyBlazor.Tests;

public class SiteFeedbackTests : BunitContext
{
    public class Model
    {
        public string? Email { get; set; }
    }

    [Fact]
    public void HideLabel_keeps_the_label_for_screen_readers_only()
    {
        var model = new Model();
        var cut = Render<TextField>(p => p
            .AddCascadingValue(new EditContext(model))
            .Add(f => f.ValueExpression, () => model.Email)
            .Add(f => f.Value, model.Email)
            .Add(f => f.Label, "Email")
            .Add(f => f.HideLabel, true));

        var label = cut.Find("label");
        Assert.Equal("Email", label.TextContent.Trim());
        Assert.Contains("ib-visually-hidden", label.ClassName);
        Assert.Equal(cut.Find("input").Id, label.GetAttribute("for"));
    }

    [Fact]
    public void IzzyTheme_rejects_a_mono_font_that_escapes_the_declaration()
    {
        Assert.ThrowsAny<ArgumentException>(() => Render<IzzyTheme>(p => p.Add(t => t.MonoFont, "x; } body { color: red")));
    }

    [Theory]
    [InlineData("'Inter")]
    [InlineData("Inter,\nsans-serif")]
    public void IzzyTheme_rejects_a_font_list_with_an_open_string(string font)
    {
        Assert.ThrowsAny<ArgumentException>(() => Render<IzzyTheme>(p => p.Add(t => t.BodyFont, font)));
    }

    [Fact]
    public void VideoEmbed_rejects_anything_but_a_video_id()
    {
        Assert.ThrowsAny<ArgumentException>(() => Render<VideoEmbed>(p => p.Add(v => v.YouTubeId, "x\" onload=\"alert(1)").Add(v => v.Label, "X")));
    }

    [Fact]
    public void SiteNav_renders_a_row_and_a_drawer_toggled_by_native_popover_buttons()
    {
        var cut = Render<SiteNav>(p => p
            .Add(n => n.Label, "Site")
            .Add(n => n.Id, "site-nav")
            .Add(n => n.Breakpoint, Breakpoint.Sm)
            .Add(n => n.ChildContent, (RenderFragment)(b =>
            {
                b.OpenComponent<NavItem>(0);
                b.AddAttribute(1, nameof(NavItem.Href), "/articles");
                b.AddAttribute(2, nameof(NavItem.ChildContent), (RenderFragment)(t => t.AddContent(0, "Articles")));
                b.CloseComponent();
                b.OpenComponent<SiteNavFooter>(3);
                b.AddAttribute(4, nameof(SiteNavFooter.ChildContent), (RenderFragment)(f => f.AddContent(0, "Footer")));
                b.CloseComponent();
            })));

        var root = cut.Find("ib-site-nav");
        Assert.Contains("ib-site-nav-bp-sm", root.ClassName);
        // The menu button at the start (the drawer opens from that side), as an app's sidebar button is.
        Assert.Contains("ib-site-nav-start", root.ClassName);
        Assert.DoesNotContain("ib-site-nav-end", root.ClassName);
        Assert.DoesNotContain("ib-site-nav-line", root.ClassName);

        // The same links twice: the row and the drawer, each its own labeled nav.
        var navs = cut.FindAll("nav");
        Assert.Equal(2, navs.Count);
        Assert.All(navs, n => Assert.Equal("Site", n.GetAttribute("aria-label")));
        Assert.Equal(2, cut.FindAll("a[href='/articles']").Count);

        // The button opens the drawer and its close button closes it, with no script; the footer is
        // drawn once, in the drawer.
        var panel = cut.Find(".ib-site-nav-panel");
        Assert.Equal("site-nav", panel.Id);
        Assert.True(panel.HasAttribute("popover"));
        Assert.Equal("site-nav", cut.Find(".ib-site-nav-toggle").GetAttribute("popovertarget"));
        Assert.Equal("Menu", cut.Find(".ib-site-nav-toggle").GetAttribute("aria-label"));
        Assert.Null(cut.Find(".ib-site-nav-toggle").GetAttribute("popovertargetaction"));
        var close = cut.Find(".ib-site-nav-panel .ib-site-nav-close");
        Assert.Equal("site-nav", close.GetAttribute("popovertarget"));
        Assert.Equal("hide", close.GetAttribute("popovertargetaction"));
        Assert.Equal("Close menu", close.GetAttribute("aria-label"));
        Assert.Equal("Footer", cut.Find(".ib-site-nav-panel .ib-site-nav-foot").TextContent);
        Assert.Single(cut.FindAll(".ib-site-nav-foot"));

        cut.Render(p => p.Add(n => n.Variant, SiteNavVariant.Line));
        Assert.Contains("ib-site-nav-line", cut.Find("ib-site-nav").ClassName);
    }

    [Fact]
    public void SiteNavMenu_is_a_dropdown_in_the_row_and_a_heading_over_its_links_in_the_drawer()
    {
        var cut = Render<SiteNav>(p => p
            .Add(n => n.ChildContent, (RenderFragment)(b =>
            {
                b.OpenComponent<SiteNavMenu>(0);
                b.AddAttribute(1, nameof(SiteNavMenu.Label), "Products");
                b.AddAttribute(2, nameof(SiteNavMenu.Href), "/products");
                b.AddAttribute(3, nameof(SiteNavMenu.HrefLabel), "All products");
                b.AddAttribute(4, nameof(SiteNavMenu.ChildContent), (RenderFragment)(m =>
                {
                    m.OpenComponent<NavItem>(0);
                    m.AddAttribute(1, nameof(NavItem.Href), "/invoicing");
                    m.AddAttribute(2, nameof(NavItem.Description), "Send invoices.");
                    m.AddAttribute(3, nameof(NavItem.ChildContent), (RenderFragment)(t => t.AddContent(0, "Invoicing")));
                    m.CloseComponent();
                }));
                b.CloseComponent();
            })));

        // The row: a native button that shows a popover of plain links (a disclosure, not a menu), each link
        // described by its line, ending with the link to the group's page.
        var trigger = cut.Find(".ib-site-nav-bar .ib-site-nav-menu-trigger");
        Assert.Equal("Products", trigger.TextContent.Trim());
        var panel = cut.Find($".ib-site-nav-bar #{trigger.GetAttribute("popovertarget")}");
        Assert.True(panel.HasAttribute("popover"));
        Assert.Null(panel.GetAttribute("role"));
        var link = panel.QuerySelector("a.ib-nav-item[href='/invoicing']")!;
        Assert.Equal("Send invoices.", cut.Find($"#{link.GetAttribute("aria-describedby")}").TextContent);
        Assert.Equal("All products", panel.QuerySelector("a[href='/products']")!.TextContent.Trim());

        // The drawer: an expanding group in the header's place, closed off its pages, its links under it
        // and the link to the group's page last, with no description.
        var group = cut.Find(".ib-site-nav-panel .ib-nav-group > .ib-disclosure-trigger");
        Assert.Equal("Products", group.TextContent.Trim());
        Assert.Equal("false", group.GetAttribute("aria-expanded"));
        var links = cut.Find($"#{group.GetAttribute("aria-controls")}");
        Assert.Single(links.QuerySelectorAll(".ib-nav-sub a.ib-nav-item[href='/invoicing']"));
        Assert.Equal("All products", links.QuerySelector("a.ib-site-nav-menu-all[href='/products']")!.TextContent.Trim());
        Assert.Empty(cut.FindAll(".ib-site-nav-panel .ib-nav-description"));
    }
}
