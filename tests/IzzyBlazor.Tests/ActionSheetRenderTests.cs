using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace IzzyBlazor.Tests;

public class ActionSheetRenderTests : BunitContext
{
    // OnClick runs on interactive pages.
    public ActionSheetRenderTests() => SetRendererInfo(new RendererInfo("Server", isInteractive: true));

    [Fact]
    public void Choosing_an_item_runs_it_and_closes_the_sheet()
    {
        string? chosen = null;
        bool? reported = null;
        var cut = Render<ActionSheet>(p => p
            .Add(s => s.Id, "photo")
            .Add(s => s.Title, "IMG_2041.jpg")
            .Add(s => s.Open, true)
            .Add(s => s.OpenChanged, EventCallback.Factory.Create<bool>(this, v => reported = v))
            .AddChildContent<MenuItem>(i => i
                .Add(x => x.OnClick, EventCallback.Factory.Create<MouseEventArgs>(this, () => chosen = "share"))
                .AddChildContent("Share")));

        // A bottom sheet named by its title; its one way out is Cancel, an outlined button at the foot (MP6), so no X.
        var dialog = cut.Find("dialog.ib-dialog-bottom");
        Assert.Equal("photo-title", dialog.GetAttribute("aria-labelledby"));
        // Cancel is a DialogClose, so the dialog's CSS leaves out the X beside the title.
        Assert.Equal("Cancel", cut.Find(".ib-action-sheet-foot .ib-dialog-dismiss").TextContent.Trim());
        var rows = cut.FindAll("dialog .ib-action-sheet-list button.ib-menu-item");
        Assert.Equal(["Share"], rows.Select(b => b.TextContent.Trim()));
        // A dialog's buttons, not a menu's items.
        Assert.False(rows[0].HasAttribute("role"));

        rows[0].Click();

        Assert.Equal("share", chosen);
        Assert.False(reported);
        Assert.False(cut.Find("ib-dialog").HasAttribute("data-open"));
    }

    [Fact]
    public void A_header_is_drawn_in_the_titles_place_and_the_title_still_names_the_sheet()
    {
        var cut = Render<ActionSheet>(p => p
            .Add(s => s.Title, "Noor Haddad")
            .Add(s => s.Header, b => b.AddMarkupContent(0, "<span class=\"who\">NH Noor Haddad</span>"))
            .Add(s => s.Open, true)
            .AddChildContent<MenuItem>(i => i.AddChildContent("Edit")));

        var dialog = cut.Find("dialog");
        Assert.Equal("Noor Haddad", dialog.GetAttribute("aria-label"));
        Assert.Empty(cut.FindAll("dialog h2"));
        Assert.NotNull(cut.Find(".ib-action-sheet-head .who"));
    }

    [Fact]
    public void A_menus_header_heads_its_phone_sheet_which_its_title_names()
    {
        var cut = Render<Menu>(p => p
            .Add(m => m.Label, "Actions for Noor Haddad")
            .Add(m => m.Title, "Noor Haddad")
            .Add(m => m.Header, b => b.AddMarkupContent(0, "<span class=\"who\">NH Noor Haddad</span>"))
            .AddChildContent<MenuItem>(i => i.AddChildContent("Edit")));

        var sheet = cut.Find("dialog.ib-dialog-bottom");
        Assert.Equal("Noor Haddad", sheet.GetAttribute("aria-label"));
        Assert.NotNull(sheet.QuerySelector(".ib-action-sheet-head .who"));
    }
}
