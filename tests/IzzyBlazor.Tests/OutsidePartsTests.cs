using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace IzzyBlazor.Tests;

// A DataGrid's or Scheduler's toolbar parts placed outside it: in a tile's header, or anywhere by For.
public class OutsidePartsTests : BunitContext
{
    public OutsidePartsTests()
    {
        Services.AddIzzyBlazorCore();
        Services.AddSingleton<IRequestCookies>(new NoCookies());
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));
    }

    [Fact]
    public void A_search_in_a_tiles_header_posts_the_grids_form_and_the_grid_leaves_its_own_toolbar_out()
    {
        var cut = Render<PartsProbe>(p => p.Add(c => c.Kind, "grid-in-tile"));

        var search = cut.Find(".ib-tile-end input[type=search]");
        var grid = cut.Find("ib-table");
        // Drawn before the grid, it still posts the grid's form and names the grid for its script.
        Assert.NotNull(cut.Find($"form#{search.GetAttribute("form")}"));
        Assert.Equal(grid.GetAttribute("data-ib-grid-id"), search.Closest(".ib-part")!.GetAttribute("data-ib-grid"));
        // Only the export is left in the grid's toolbar.
        Assert.Empty(grid.QuerySelectorAll("input[type=search]"));
        Assert.Single(grid.QuerySelectorAll(".ib-grid-toolbar"));
        Assert.NotNull(grid.QuerySelector(".ib-grid-toolbar a[href^='/orders.csv']"));
    }

    [Fact]
    public void A_filter_form_for_a_grid_sorts_it_in_its_sheet_and_counts_its_rows()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/people?team=Design");
        var cut = Render<PartsProbe>(p => p.Add(c => c.Kind, "filter-form-for"));

        // The grid's sorts are first among the sheet's fields, under its sort key, with InitialSort chosen;
        // they're the form's own field now, not a value it carries over.
        var sorts = cut.FindAll(".ib-filter-more-fields > .ib-filter-grid-sort input[type=radio][name=sort]");
        Assert.Equal(["Name, ascending", "Name, descending", "Started, ascending", "Started, descending"], sorts.Select(o => o.ParentElement!.TextContent.Trim()));
        Assert.Equal("-start", sorts.Single(o => o.HasAttribute("checked")).GetAttribute("value"));
        // Applied from the row, the headers' sort stays: only the sheet sends it.
        Assert.All(sorts, o => Assert.True(o.HasAttribute("data-ib-sheet-only")));
        Assert.Empty(cut.FindAll("input[type=hidden][name=sort]"));

        // The grid's count, then the team it's filtered to.
        Assert.Equal("· Design", cut.Find(".ib-filter-chips .ib-filter-names").TextContent);
        Assert.Equal("2 results", cut.Find(".ib-filter-result-count").TextContent);

        // Below the form's width the grid's headers leave sorting and filtering to the sheet.
        Assert.Equal("sm", cut.Find("ib-table").GetAttribute("data-ib-sheet-tools"));
    }

    [Fact]
    public void A_filter_select_named_for_a_tables_column_filters_by_it()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/crew?f-team=Design");
        var cut = Render<PartsProbe>(p => p.Add(c => c.Kind, "filter-form-column"));

        // It posts under the column's own key, with the column's choices and title, and says what's set.
        var choices = cut.FindAll(".ib-filter-form .ib-filter-select input[type=radio]");
        Assert.All(choices, c => Assert.Equal("f-team", c.GetAttribute("name")));
        Assert.Equal(["All teams", "Design", "Sales", "Support"], cut.FindAll(".ib-filter-select .ib-filter-option").Select(o => o.TextContent.Trim()));
        Assert.Equal(["Design"], choices.Where(c => c.HasAttribute("checked")).Select(c => c.GetAttribute("value")));
        Assert.Equal("Team: Design", cut.Find(".ib-filter-select .ib-filter-trigger").TextContent.Trim());

        // The table filters by it, though the column has no filter of its own in its header.
        Assert.Equal(["Ada", "Linus"], cut.FindAll("ib-table tbody tr td:first-child").Select(c => c.TextContent.Trim()));
        Assert.Empty(cut.FindAll("ib-table thead .ib-table-filter-button"));
    }

    [Fact]
    public void Filter_controls_in_a_grids_toolbar_are_its_items_and_filter_its_columns()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/crew?f-team=Design");
        var cut = Render<PartsProbe>(p => p.Add(c => c.Kind, "grid-toolbar-filters"));

        // Beside the page's own button in the one toolbar, posting with a form of its own outside the
        // toolbar (a grid can be in a form of the page's), under the column's key.
        var toolbar = cut.Find(".ib-grid-toolbar ib-toolbar");
        var choice = toolbar.QuerySelector(".ib-filter-select input[type=radio][value=Design]")!;
        Assert.NotNull(toolbar.QuerySelector(".ib-toolbar-unit > button"));
        Assert.Equal("f-team", choice.GetAttribute("name"));
        Assert.Equal(cut.Find("ib-filter-form > form").Id, choice.GetAttribute("form"));
        Assert.Equal(["Ada", "Linus"], cut.FindAll("ib-table tbody tr td:first-child").Select(c => c.TextContent.Trim()));

        // A filter's set, so the toolbar has Clear filters, which goes back to every row.
        Assert.Equal("http://localhost/crew", toolbar.QuerySelector(".ib-filter-clear-inline")!.GetAttribute("href"));
    }

    [Fact]
    public void A_search_in_a_grids_toolbar_searches_it_and_a_filter_that_leaves_no_rows_says_so()
    {
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/crew?search=gra");
        var cut = Render<PartsProbe>(p => p.Add(c => c.Kind, "grid-toolbar-filters"));
        Assert.Equal(["Grace"], cut.FindAll("ib-table tbody tr td:first-child").Select(c => c.TextContent.Trim()));

        // No column is filterable in its header: the toolbar's filter still left no rows, not an empty grid.
        navigation.NavigateTo("/crew?f-team=Support");
        cut = Render<PartsProbe>(p => p.Add(c => c.Kind, "grid-toolbar-filters"));
        Assert.Contains("No matches", cut.Find(".ib-table-empty").TextContent);
    }

    [Fact]
    public void A_toolbar_filter_the_page_applies_that_leaves_no_rows_is_no_match_with_one_way_back()
    {
        // The grid has no column for it, yet nothing matches: not "No crew yet", and Clear filters takes the search too.
        Services.GetRequiredService<NavigationManager>().NavigateTo("/crew?search=a&level=Senior");
        var cut = Render<PartsProbe>(p => p.Add(c => c.Kind, "grid-toolbar-own-filter"));

        var empty = cut.Find(".ib-table-empty");
        Assert.Contains("No one matches", empty.TextContent);
        Assert.DoesNotContain("No crew yet", empty.TextContent);
        var clear = Assert.Single(empty.QuerySelectorAll("a, button"));
        Assert.Equal("Clear filters", clear.TextContent);
        Assert.Equal("http://localhost/crew", clear.GetAttribute("href"));
    }

[Fact]
    public void A_filter_date_range_keeps_a_period_in_the_address_and_the_view_counts_it_from_today()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/crew?f-seen=last-30-days");
        var cut = Render<PartsProbe>(p => p.Add(c => c.Kind, "filter-form-period"));

        // The period is chosen and named on the button; the table keeps the rows seen in the last 30 days.
        Assert.Equal("Seen: Last 30 days", cut.Find(".ib-filter-daterange .ib-filter-trigger").TextContent.Trim());
        Assert.True(cut.Find(".ib-filter-daterange input[type=radio][value=last-30-days]").HasAttribute("checked"));
        Assert.Equal(["Ada", "Grace"], cut.FindAll("ib-table tbody tr td:first-child").Select(c => c.TextContent.Trim()));
    }

    [Fact]
    public void A_filter_multi_select_for_a_text_column_keeps_the_rows_with_any_value_ticked()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/crew?f-name=Ada&f-name=Linus&f-name-op=in");
        var cut = Render<PartsProbe>(p => p.Add(c => c.Kind, "filter-form-multi"));

        // Named for the column with what's ticked; each tick posts the column's key, with "in".
        Assert.Equal("Name: Ada, Linus", cut.Find(".ib-filter-multiselect .ib-filter-trigger").TextContent.Trim());
        Assert.Equal(["Ada", "Linus"], cut.FindAll(".ib-filter-multiselect input[name=f-name]:checked").Select(i => i.GetAttribute("value")));
        Assert.Equal("in", cut.Find(".ib-filter-multiselect input[name=f-name-op]").GetAttribute("value"));
        Assert.Equal(["Ada", "Linus"], cut.FindAll("ib-table tbody tr td:first-child").Select(c => c.TextContent.Trim()));
    }

    [Fact]
    public void A_filter_search_with_no_name_searches_a_tables_text_columns()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/crew?search=ada");
        var cut = Render<PartsProbe>(p => p.Add(c => c.Kind, "filter-form-column"));

        // The table's own search, under its key; Grace's note names Ada, but the note isn't searched.
        var box = cut.Find(".ib-filter-form input[type=search]");
        Assert.Equal(("search", "ada"), (box.GetAttribute("name"), box.GetAttribute("value")));
        Assert.Equal(["Ada"], cut.FindAll("ib-table tbody tr td:first-child").Select(c => c.TextContent.Trim()));
    }

    [Fact]
    public void Parts_that_name_a_scheduler_by_For_draw_its_navigation_and_it_draws_no_toolbar_of_its_own()
    {
        var cut = Render<PartsProbe>(p => p.Add(c => c.Kind, "scheduler-for"));

        var bar = cut.Find(".page-bar");
        // The Scheduler's own Today link, by what it is, not what it reads.
        Assert.NotNull(bar.QuerySelector("a.ib-sched-today-btn"));
        Assert.Equal(3, bar.QuerySelectorAll(".ib-part").Length);
        Assert.Empty(cut.FindAll("ib-scheduler .ib-sched-bar"));
    }

    [Fact]
    public void A_page_headers_main_action_floats_with_its_label_and_the_other_moves_into_more_on_a_phone()
    {
        var cut = Render<PartsProbe>(p => p.Add(c => c.Kind, "header-float"));

        // From Sm up, the header's own buttons; below it, the last (the main action) floats, the other is in More.
        Assert.All(cut.FindAll(".ib-page-header-actions > a.ib-btn"), b => Assert.Contains("ib-visible-from-sm", b.ClassName));
        Assert.Empty(cut.FindComponents<SpeedDial>());
        var floating = cut.FindComponent<FloatingButton>().Instance;
        Assert.Equal(("New deal", "/deals/new", true), (floating.Label, floating.Href, floating.ShowLabel));
        var more = cut.FindAll(".ib-page-header-actions [popover] .ib-menu-item");
        Assert.Equal([("Log activity", "/activities/new")], more.Select(i => (i.TextContent.Trim(), i.GetAttribute("href"))));
    }

    [Fact]
    public void Add_in_a_page_header_is_the_pages_main_button_and_floats_on_a_phone()
    {
        var cut = Render<PartsProbe>(p => p.Add(c => c.Kind, "grid-add-in-header"));

        // The page's button size from Sm up, and the floating button below it, both opening the grid's add dialog.
        var button = cut.Find(".ib-page-header-actions .ib-visible-from-sm a");
        Assert.Equal("Add customer", button.TextContent.Trim());
        Assert.DoesNotContain("ib-btn-sm", button.ClassName);
        var floating = cut.Find(".ib-page-header-floats .ib-part a.ib-hidden-from-sm");
        Assert.Equal(button.GetAttribute("href"), floating.GetAttribute("href"));
        Assert.Contains("add=1", button.GetAttribute("href"));
        Assert.DoesNotContain("Add customer", cut.Find("ib-table").TextContent);
    }

    [Fact]
    public void A_grids_Columns_and_Export_in_a_page_header_are_in_its_more_menu_after_its_buttons()
    {
        var cut = Render<PartsProbe>(p => p.Add(c => c.Kind, "grid-tools-in-header-more"));

        // In the header's ⋯ (shown at every width), not as buttons of their own beside Add, nor in the grid's toolbar.
        var more = cut.FindAll(".ib-page-header-actions [popover] .ib-menu-item");
        Assert.Equal(["Columns", "Export Excel"], more.Select(a => a.TextContent.Trim()));
        Assert.Contains("/customers/export.xlsx", more[1].GetAttribute("href"));
        Assert.Empty(cut.FindAll(".ib-page-header-actions > .ib-part .ib-btn:not([href*='add=1'])"));
        Assert.Empty(cut.FindAll("ib-table .ib-toolbar"));
    }

    [Fact]
    public void Add_and_a_button_floating_in_one_page_header_float_the_add_and_put_the_button_in_more()
    {
        var cut = Render<PartsProbe>(p => p.Add(c => c.Kind, "grid-add-and-button-in-header"));

        // One floating button, not two on each other: the header's last action, with its label. The
        // other moves into the header's More menu on a phone.
        Assert.Empty(cut.FindAll(".ib-sd-action"));
        var floating = cut.Find(".ib-page-header-floats a.ib-btn-float");
        Assert.Equal("Add customer", floating.TextContent.Trim());
        Assert.Contains("add=1", floating.GetAttribute("href"));
        var more = cut.FindAll(".ib-page-header-actions [popover] .ib-menu-item");
        Assert.Equal(["Import customers"], more.Select(a => a.TextContent.Trim()));
    }

    [Fact]
    public void On_a_phone_a_headers_confirm_delete_moves_into_more_and_its_item_opens_the_same_dialog()
    {
        var cut = Render<PartsProbe>(p => p.Add(c => c.Kind, "header-confirm"));

        // Edit stays; Delete is hidden below Sm, and its copy in More opens its confirm dialog.
        Assert.DoesNotContain("ib-visible-from-sm", cut.Find(".ib-page-header-actions > a.ib-btn").ClassName);
        Assert.Contains("ib-visible-from-sm", cut.Find("button#delete").ClassName);
        var more = cut.FindAll(".ib-page-header-actions [popover] .ib-menu-item");
        Assert.Equal(["Delete"], more.Select(i => i.TextContent.Trim()));
        Assert.Contains("ib-menu-item-danger", more[0].ClassList);
        Assert.Equal("delete-dialog", more[0].GetAttribute("commandfor"));

        // The dialog's own buttons aren't the header's: shown at every width, with no copies in More.
        Assert.All(cut.FindAll("#delete-dialog .ib-btn"), b => Assert.DoesNotContain("ib-visible-from", b.ClassName));
    }

    [Fact]
    public void A_headers_only_button_with_overflow_always_is_a_button_and_in_more_on_a_phone_only()
    {
        var cut = Render<PartsProbe>(p => p.Add(c => c.Kind, "header-lone"));

        // A menu of one would only hide it: the button shows from Sm up, and the menu holds it below Sm.
        var button = cut.Find(".ib-page-header-actions > a.ib-btn");
        Assert.Contains("ib-visible-from-sm", button.ClassList);
        Assert.DoesNotContain("ib-page-header-more-only", button.ClassList);
        var more = cut.FindAll(".ib-page-header-actions [popover] .ib-menu-item");
        Assert.Equal(["Export CSV"], more.Select(i => i.TextContent.Trim()));
        Assert.Contains("ib-hidden-from-sm", cut.Find(".ib-page-header-actions > .ib-pop-root").ClassName);
    }

    [Fact]
    public void A_headers_only_grid_export_is_a_labeled_outline_button_on_wide_screens()
    {
        var cut = Render<PartsProbe>(p => p.Add(c => c.Kind, "header-lone-export"));

        // Drawn as the header's buttons are, shown from Sm up; its link is in the More menu below that.
        var button = cut.Find(".ib-page-header-actions .ib-part a.ib-btn");
        Assert.Equal("Export CSV", button.TextContent.Trim());
        Assert.Contains("ib-btn-outline", button.ClassList);
        Assert.Contains("ib-visible-from-sm", button.ParentElement!.ClassList);
        Assert.Contains("ib-hidden-from-sm", cut.Find(".ib-page-header-actions > .ib-pop-root").ClassName);
    }

    [Fact]
    public void On_a_phone_a_header_keeps_its_last_two_buttons_and_moves_the_rest_and_delete_into_more()
    {
        var cut = Render<PartsProbe>(p => p.Add(c => c.Kind, "header-more"));

        // Hidden below Sm: Delete (danger) and Duplicate; History is only ever in the menu.
        var bar = cut.FindAll(".ib-page-header-actions > a.ib-btn");
        Assert.Equal(["Delete", "Duplicate", "Download PDF", "Edit", "History"], bar.Select(b => b.TextContent.Trim()));
        Assert.Equal([true, true, false, false], bar.Take(4).Select(b => b.ClassList.Contains("ib-visible-from-sm")));
        Assert.Contains("ib-page-header-more-only", bar[4].ClassList);

        // The menu holds their copies, the phone-only ones hidden from Sm up; it shows at every width for History.
        var more = cut.FindAll(".ib-page-header-actions [popover] .ib-menu-item");
        Assert.Equal(["Delete", "Duplicate", "History"], more.Select(i => i.TextContent.Trim()));
        Assert.Equal([true, true, false], more.Select(i => i.ClassList.Contains("ib-hidden-from-sm")));
        Assert.Contains("ib-menu-item-danger", more[0].ClassList);
        Assert.Equal("/invoices/1042/delete", more[0].GetAttribute("href"));
    }

    [Fact]
    public void A_breadcrumb_in_a_page_header_heads_it_and_on_a_phone_its_back_row_takes_the_first_button_as_a_word()
    {
        var cut = Render<PartsProbe>(p => p.Add(c => c.Kind, "header-back"));

        // The trail comes first, above the title; the header is marked for its back row.
        var header = cut.Find(".ib-page-header");
        Assert.Contains("ib-page-header-back", header.ClassList);
        Assert.Equal("NAV", header.FirstElementChild!.TagName);
        Assert.Equal("Breadcrumb", header.FirstElementChild!.GetAttribute("aria-label"));
        // A second Breadcrumb sent from the header through a SectionContent draws in its outlet.
        Assert.Equal("Top bar", cut.Find("#top-bar > nav").GetAttribute("aria-label"));

        // Edit is the back row's word; Email (Never) and New deal (the main action) stay under the title;
        // Archive and Delete (danger) move into More on a phone.
        var bar = cut.FindAll(".ib-page-header-actions > a.ib-btn");
        Assert.Equal(["Edit", "Email", "Archive", "New deal", "Delete"], bar.Select(b => b.TextContent.Trim()));
        Assert.Equal([true, false, false, false, false], bar.Select(b => b.ClassList.Contains("ib-page-header-word")));
        Assert.Equal([false, false, true, false, true], bar.Select(b => b.ClassList.Contains("ib-visible-from-sm")));
        var more = cut.FindAll(".ib-page-header-actions [popover] .ib-menu-item");
        Assert.Equal(["Archive", "Delete"], more.Select(i => i.TextContent.Trim()));
    }

    [Fact]
    public void A_button_whose_overflow_is_always_on_a_phone_only_is_in_more_there_and_in_the_row_above()
    {
        var cut = Render<PartsProbe>(p => p.Add(c => c.Kind, "header-phone-more"));

        // Email and Call stay on a phone; New deal is in the row from Sm up and in More below it, though it's last.
        var bar = cut.FindAll(".ib-page-header-actions > a.ib-btn");
        Assert.Equal([false, false, true], bar.Select(b => b.ClassList.Contains("ib-visible-from-sm")));
        var more = Assert.Single(cut.FindAll(".ib-page-header-actions [popover] .ib-menu-item"));
        Assert.Equal("New deal", more.TextContent.Trim());
        Assert.Contains("ib-hidden-from-sm", more.ClassList);

        // On a phone the buttons share the row, and the sheet is headed by the page's title.
        Assert.Contains("ib-page-header-fill-sm", cut.Find(".ib-page-header-actions").ClassList);
        Assert.Equal("Olivia Chen", cut.Find(".ib-page-header-actions [data-ib-menu-sheet] h2, .ib-page-header-actions [data-ib-menu-sheet] [class*=title]").TextContent.Trim());
    }

    [Fact]
    public void A_grid_replaced_by_a_new_key_takes_over_the_search_in_its_tiles_header()
    {
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        var cut = Render<PartsProbe>(p => p.Add(c => c.Kind, "grid-keyed"));

        // The new grid draws before the old one is gone.
        cut.Render(p => p.Add(c => c.Version, 1));

        var search = cut.Find(".ib-tile-end input[type=search]");
        Assert.Equal(cut.Find("ib-table").GetAttribute("data-ib-grid-id"), search.Closest(".ib-part")!.GetAttribute("data-ib-grid"));
        Assert.Empty(cut.FindAll("ib-table input[type=search]"));
    }

    private sealed class NoCookies : IRequestCookies
    {
        public string? Get(string name) => null;
    }
}
