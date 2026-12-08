using Microsoft.AspNetCore.Components.Forms;

namespace IzzyBlazor.Tests;

public class CheckboxGridTests : BunitContext
{
    private sealed record Kind(string Name, string[] Actions);

    private sealed class Role
    {
        public List<string> Granted { get; set; } = [];
    }

    private static readonly Kind[] Kinds = [new("Customers", ["View", "Add", "Edit", "Delete"]), new("Payments", ["View", "Add"]), new("Reports", ["View"])];
    private static readonly string[] Actions = ["View", "Add", "Edit", "Delete"];

    private readonly Role _role = new();

    private IRenderedComponent<CheckboxGrid<List<string>, string, Kind, string>> Grid(FormOptions? options = null, Func<Kind, string, bool>? cellDisabled = null) =>
        Render<CheckboxGrid<List<string>, string, Kind, string>>(p =>
        {
            p.AddCascadingValue(new EditContext(_role));
            if (options is not null) p.AddCascadingValue(options);
            p.Add(c => c.Value, _role.Granted)
                .Add(c => c.ValueChanged, (List<string> v) => _role.Granted = v)
                .Add(c => c.ValueExpression, () => _role.Granted)
                .Add(c => c.Rows, Kinds)
                .Add(c => c.RowText, k => k.Name)
                .Add(c => c.Columns, Actions)
                .Add(c => c.CellValue, (k, a) => $"{k.Name}.{a}")
                .Add(c => c.HasCell, (k, a) => k.Actions.Contains(a))
                .Add(c => c.SelectAll, true)
                .Add(c => c.ImpliedColumn, a => a == "View")
                .Add(c => c.CellDisabled, cellDisabled);
        });

    private static AngleSharp.Dom.IElement Box(IRenderedComponent<CheckboxGrid<List<string>, string, Kind, string>> cut, string value) =>
        cut.Find($"input[value='{value}']");

    private static List<string> Posted(IRenderedComponent<CheckboxGrid<List<string>, string, Kind, string>> cut) =>
        cut.FindAll("input[name]").Where(e => !e.HasAttribute("disabled") && (e.GetAttribute("type") == "hidden" || e.HasAttribute("checked")))
            .Select(e => e.GetAttribute("value")!).ToList();

    [Fact]
    public void Each_checked_box_posts_its_cell_value_and_a_blank_cell_has_no_box()
    {
        _role.Granted = ["Customers.View", "Payments.Add"];
        var cut = Grid();

        // A box for each action a row has: 4 + 2 + 1, all under the field's one name, named by column and row.
        var boxes = cut.FindAll("td.ib-checkgrid-cell input");
        Assert.Equal(7, boxes.Count);
        Assert.Single(boxes.Select(b => b.GetAttribute("name")).Distinct());
        Assert.Equal(5, cut.FindAll("td.ib-checkgrid-blank").Count);
        Assert.Equal("View Customers", System.Text.RegularExpressions.Regex.Replace(Box(cut, "Customers.View").ParentElement!.TextContent, @"\s+", " ").Trim());
        Assert.Equal("table", cut.Find("table").GetAttribute("role"));
        Assert.Equal(cut.Find("legend").Id, cut.Find("table").GetAttribute("aria-labelledby"));

        // Payments' Add holds its View, which posts with it.
        Assert.Equal(["Customers.View", "Payments.View", "Payments.Add"], Posted(cut));

        // Ticking Customers' Edit adds it, in the grid's order.
        Box(cut, "Customers.Edit").Change(true);
        Assert.Equal(["Customers.View", "Customers.Edit", "Payments.Add"], _role.Granted);

        // A read-only form: every box disabled, the value posts from hidden inputs.
        cut = Grid(new FormOptions(Disabled: false, ReadOnly: true, RequiredMark.Required));
        Assert.All(cut.FindAll("input[type=checkbox]"), b => Assert.True(b.HasAttribute("disabled")));
        Assert.Equal(["Customers.View", "Customers.Edit", "Payments.View", "Payments.Add"], Posted(cut));
    }

    [Fact]
    public void A_disabled_cell_keeps_its_value_and_the_rows_all_box_leaves_it()
    {
        // Payments' Add can't change, as an email that's always sent.
        _role.Granted = ["Payments.Add"];
        var cut = Grid(cellDisabled: (k, a) => k.Name == "Payments" && a == "Add");

        var add = Box(cut, "Payments.Add");
        Assert.True(add.HasAttribute("disabled"));
        Assert.True(add.HasAttribute("checked"));
        // It still posts (from a hidden input), with the View it holds.
        Assert.Equal(["Payments.View", "Payments.Add"], Posted(cut));
        // The row's All box controls only View.
        var all = cut.FindAll("input[data-ib-select-all]")[1];
        Assert.Equal(Box(cut, "Payments.View").Id, all.GetAttribute("aria-controls"));
    }

    [Fact]
    public void A_rows_all_box_starts_from_its_boxes_and_the_implied_box_is_held_by_the_others()
    {
        _role.Granted = ["Customers.View", "Customers.Add", "Payments.View", "Payments.Add"];
        var cut = Grid();
        var all = cut.FindAll("input[data-ib-select-all]");

        // Some of Customers: a dash. All of Payments: checked. None of Reports: neither. None posts.
        Assert.Equal([false, true, false], all.Select(a => a.HasAttribute("checked")));
        Assert.Equal([true, false, false], all.Select(a => a.HasAttribute("data-indeterminate")));
        Assert.All(all, a => Assert.False(a.HasAttribute("name")));
        Assert.Equal("All Customers", cut.Find($"#{all[0].GetAttribute("aria-labelledby")}").TextContent);
        Assert.Equal(4, all[0].GetAttribute("aria-controls")!.Split(' ').Length);

        // Add holds View: checked, aria-disabled (not disabled, so it posts); Reports' View has nothing to hold it.
        var view = Box(cut, "Customers.View");
        Assert.True(view.HasAttribute("checked"));
        Assert.Equal("true", view.GetAttribute("aria-disabled"));
        Assert.False(view.HasAttribute("disabled"));
        Assert.Equal(view.Id, Box(cut, "Customers.Delete").GetAttribute("data-ib-implies"));
        Assert.False(Box(cut, "Reports.View").HasAttribute("data-ib-implied"));

        // Clearing Add lets it go.
        Box(cut, "Customers.Add").Change(false);
        Assert.Null(Box(cut, "Customers.View").GetAttribute("aria-disabled"));
        Assert.Equal(["Customers.View", "Payments.View", "Payments.Add"], _role.Granted);
    }
}
