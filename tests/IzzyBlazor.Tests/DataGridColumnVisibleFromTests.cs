using Microsoft.AspNetCore.Components;

namespace IzzyBlazor.Tests;

// A column shown only from a breakpoint up (VisibleFrom), such as a Time column a phone's list leaves out.
public class DataGridColumnVisibleFromTests : BunitContext
{
    public sealed record Entry(int Id, string Time, string Event);

    public DataGridColumnVisibleFromTests() => SetRendererInfo(new RendererInfo("Static", isInteractive: false));

    [Fact]
    public void A_column_from_a_breakpoint_leaves_the_phone_list_and_the_next_column_starts_the_row()
    {
        var cut = Render<DataGrid<Entry>>(p => p
            .Add(x => x.Items, [new Entry(1, "Now", "Logged in"), new Entry(2, "1h", "Key used")])
            .Add(x => x.ItemKey, e => e.Id.ToString())
            .Add(x => x.SmallScreen, DataGridSmallScreen.HideColumns)
            .Add(x => x.Columns, (RenderFragment)(b =>
            {
                b.OpenComponent<PropertyColumn<Entry, string>>(0);
                b.AddComponentParameter(1, "Property", (System.Linq.Expressions.Expression<Func<Entry, string>>)(e => e.Time));
                b.AddComponentParameter(2, "Width", Length.Rem(9));
                b.AddComponentParameter(3, "VisibleFrom", (Breakpoint?)Breakpoint.Sm);
                b.CloseComponent();
                b.OpenComponent<PropertyColumn<Entry, string>>(4);
                b.AddComponentParameter(5, "Property", (System.Linq.Expressions.Expression<Func<Entry, string>>)(e => e.Event));
                b.CloseComponent();
                b.OpenComponent<PropertyColumn<Entry, int>>(6);
                b.AddComponentParameter(7, "Property", (System.Linq.Expressions.Expression<Func<Entry, int>>)(e => e.Id));
                b.AddComponentParameter(8, "Width", Length.Rem(6));
                b.CloseComponent();
            })));

        // The Time column's header, cells and col carry the class that hides them under 640px.
        Assert.Equal("Time", cut.Find("thead th.ib-visible-from-sm").TextContent.Trim());
        Assert.Equal(["Now", "1h"], cut.FindAll("tbody tr > td.ib-visible-from-sm").Select(td => td.TextContent.Trim()));
        // The columns' cols, after the one for the button that shows hidden values.
        var cols = cut.FindAll("colgroup > col:not(.ib-grid-lead-col)");
        Assert.Contains("ib-visible-from-sm", cols[0].ClassName);

        // On a phone, Event is the first column, the one that takes the room and never hides; Id can.
        Assert.Contains("ib-grow", cols[1].ClassName);
        Assert.Contains("ib-h1", cols[2].ClassName);

        // Under 640px the table's width leaves Time out.
        var style = cut.Find("style").TextContent;
        Assert.Contains("@media (width < 40rem)", style);
        var phone = style.Split("@media (width < 40rem)")[1].Split('}')[0];
        Assert.DoesNotContain("var(--ib-col-0)", phone);
        // ...and has no width there, so a frozen column's offset skips it.
        Assert.Contains("--ib-col-0:0px!important", phone);

        // A spare column of no width shows where Time is left out, so a full-width row's colspan still fits.
        Assert.Contains("ib-hidden-from-sm", cut.Find("col.ib-datagrid-spare-col").ClassName);
    }

    [Fact]
    public void Columns_with_widths_fill_the_phone_when_the_one_that_grows_is_left_out()
    {
        var cut = Render<DataGrid<Entry>>(p => p
            .Add(x => x.Items, [new Entry(1, "Now", "Logged in")])
            .Add(x => x.ItemKey, e => e.Id.ToString())
            .Add(x => x.Columns, (RenderFragment)(b =>
            {
                b.OpenComponent<PropertyColumn<Entry, string>>(0);
                b.AddComponentParameter(1, "Property", (System.Linq.Expressions.Expression<Func<Entry, string>>)(e => e.Time));
                b.AddComponentParameter(2, "Width", Length.Rem(9));
                b.CloseComponent();
                b.OpenComponent<PropertyColumn<Entry, string>>(3);
                b.AddComponentParameter(4, "Property", (System.Linq.Expressions.Expression<Func<Entry, string>>)(e => e.Event));
                b.AddComponentParameter(5, "VisibleFrom", (Breakpoint?)Breakpoint.Sm);
                b.CloseComponent();
                b.OpenComponent<PropertyColumn<Entry, int>>(6);
                b.AddComponentParameter(7, "Property", (System.Linq.Expressions.Expression<Func<Entry, int>>)(e => e.Id));
                b.AddComponentParameter(8, "Width", Length.Rem(6));
                b.CloseComponent();
            })));

        Assert.Contains("width:max(100%, calc(", cut.Find("style").TextContent.Split("@media (width < 40rem)")[1].Split('}')[0]);
    }
}
