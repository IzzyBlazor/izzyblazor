using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;

namespace IzzyBlazor;

/// <summary>What a <c>DataGrid</c> does when its columns don't fit.</summary>
public enum DataGridSmallScreen
{
    /// <summary>
    /// A list on a phone. The default. Columns hide as with <see cref="HideColumns"/>, and on a screen under
    /// 640px the header row hides and the rows run edge to edge, unless <c>ShowHeader</c> or <c>FullBleed</c>
    /// says otherwise. A grid with no <c>ItemKey</c>, or with <c>Virtualize</c>, hides columns with no detail
    /// to open them in. From 640px up it scrolls sideways instead if it has a <c>Frozen</c> column or
    /// <c>ResizableColumns</c>, or if a row has neither a detail nor a <c>RowHref</c> to show the hidden values.
    /// </summary>
    List,

    /// <summary>
    /// Columns hide at any width where they don't fit, lowest <c>Priority</c> first, and their values show in
    /// the row's detail, opened by the button at the row's start. The header row stays.
    /// </summary>
    HideColumns,

    /// <summary>It scrolls sideways, at any width: every column keeps its place, as in a spreadsheet.</summary>
    Scroll,
}

// Hiding columns when the grid is narrow. The grid's columns have fixed widths, so the server knows
// the width each set of columns needs, and writes container queries for them into the grid's own
// style: right at the first paint, with or without script. A hidden column keeps its place at no
// width, so cells that span columns (group labels, details) still line up.
public abstract partial class GridViewBase<TItem>
{
    /// <summary>
    /// What it does when its columns don't fit its width. <see cref="DataGridSmallScreen.List"/> (the
    /// default) hides columns by their <c>Priority</c> and shows their values in the row's detail; on a screen
    /// under 640px it also hides the header row and runs the rows edge to edge, so the grid reads as a list.
    /// A <c>List</c> grid 640px or wider scrolls instead if it has a <c>Frozen</c> column or <c>ResizableColumns</c>,
    /// or if a row has neither a detail nor a <c>RowHref</c>. <see cref="DataGridSmallScreen.HideColumns"/>
    /// hides columns and keeps the header, and <see cref="DataGridSmallScreen.Scroll"/> scrolls sideways at
    /// any width. Hiding makes the grid as wide as its space. With <c>HideColumns</c> it needs an <c>ItemKey</c>
    /// and can't be used with <c>Virtualize</c>; a <c>List</c> grid without them hides columns with no detail.
    /// A hidden column's header is hidden with it, so sort or filter it from the column picker or the filter
    /// chips. Widths dragged by <c>ResizableColumns</c> count from the next time the server draws the grid.
    /// A TreeList scrolls by default.
    /// </summary>
    [Parameter] public DataGridSmallScreen SmallScreen { get; set; }

    /// <summary>
    /// Whether the header row shows, at each breakpoint. With <see cref="DataGridSmallScreen.List"/> (the
    /// default) it hides below 640px, where rows explain themselves (a name and a status badge), and shows
    /// from 640px up; otherwise it always shows. Set <c>true</c> to keep it on a phone, where a column needs its
    /// name to be read, such as a number with a unit. Hidden, the row leaves the screen but stays for screen readers, which still
    /// name each cell by its column; its sorting, select-all and filters go from sight with it, so give the
    /// grid another way to sort and filter there, such as a filter sheet. With no header to line up under,
    /// the columns fit their content: the first takes the room left, the others are as wide as their widest
    /// cell, and their <c>Width</c> waits until the header is back. Columns still frozen keep their widths.
    /// The row then reads as a list item: the columns after the first sit at its end, beside the row's menu,
    /// and the first ends 12px before them (<c>--ib-table-list-gap</c>), where a table puts 32px between
    /// columns. A column that sets <c>Align</c> keeps it; <c>CellAlign.Start</c> leaves it at the start.
    /// </summary>
    [Parameter] public Responsive<bool> ShowHeader { get; set; }

    /// <summary>
    /// Where columns hide, whether a button at the row's start opens the hidden columns' values. Defaults to
    /// true, or false with a <c>RowHref</c>: a row that opens its record has one meaning for a tap, and the
    /// record page has those values. With <see cref="DataGridSmallScreen.List"/> it's also false with no
    /// <c>ItemKey</c> or with <c>Virtualize</c>, as an open row is kept by its key; true then throws. False leaves out the button and its column, so
    /// the columns that stay get the room. A row being edited still shows its hidden columns' fields under it,
    /// and a <c>DetailTemplate</c> keeps its button.
    /// </summary>
    [Parameter] public bool? ShowHiddenValues { get; set; }

    // Below this a list always hides columns; wider, one that ScrollsWide scrolls.
    private const double PhoneRem = 40;

    // Where a list scrolls from a phone's width up: a frozen column is for scrolling beside, widening a column
    // mustn't hide another, and a value that hides must have somewhere to be read (the row's detail or its page).
    private bool ScrollsWide => SmallScreen == DataGridSmallScreen.List
        && (ResizableColumns || Shown.Any(c => FrozenOf(c) != ColumnFrozen.None) || (!ValuesInDetail && RowHref is null));

    private bool HidesColumns => SmallScreen != DataGridSmallScreen.Scroll;

    // The list form's header and edge-to-edge rows on a phone, unless set. A filter row keeps its header.
    private Responsive<bool> HeaderShown => SmallScreen == DataGridSmallScreen.List && ShowHeader.IsEmpty && !ShowsFilterRow ? new() { Base = false, Sm = true } : ShowHeader;

    /// <inheritdoc />
    private protected override Responsive<bool> Bleed => SmallScreen == DataGridSmallScreen.List && FullBleed.IsEmpty ? new() { Base = true, Sm = false } : FullBleed;

    // A list that can't keep a row open (no ItemKey, or rows drawn as they scroll) hides columns with no
    // detail: a default mustn't throw. Asking for the values (ShowHiddenValues) or HideColumns still does.
    private bool NoDetail => SmallScreen == DataGridSmallScreen.List && ShowHiddenValues != true && (ItemKey is null || Virtualize);

    /// <summary>
    /// A CSP nonce for the style element that holds the widths where columns hide. Defaults to the
    /// <see cref="IzzyTheme"/>'s <c>Nonce</c> on the page; set it on interactive pages, which don't
    /// see the theme's.
    /// </summary>
    [Parameter] public string? Nonce { get; set; }

    private string? _tableId;
    private HidePlan? _hidePlan;
    private string? _hidePlanFor;

    // Not with nothing that can hide: the first column and frozen ones stay.
    internal bool Hiding => HidesColumns && HideOrder.Count > 0;

    // The columns that show on a phone. Their first takes the room left as columns hide.
    private List<ColumnBase<TItem>> PhoneColumns => Shown.Where(c => c.ShowsAt(null)).ToList();

    // The screen bands where the same columns show: one, unless a column's VisibleFrom or HiddenFrom
    // leaves it out of some. Each gets its own widths for hiding, so the columns it shows are the ones counted.
    private List<(string? Media, List<ColumnBase<TItem>> Columns)> ScreenBands
    {
        get
        {
            double[] bounds = [0, 40, 48, 64, 80, 96];
            var bands = new List<(int From, int To, List<ColumnBase<TItem>> Columns)>();
            for (var i = 0; i < WidthBands.Length; i++)
            {
                var columns = Shown.Where(c => c.ShowsAt(WidthBands[i].From)).ToList();
                if (bands.Count > 0 && bands[^1].Columns.SequenceEqual(columns))
                {
                    bands[^1] = (bands[^1].From, i, bands[^1].Columns);
                }
                else
                {
                    bands.Add((i, i, columns));
                }
            }

            static string Rem(double rem) => rem.ToString(CultureInfo.InvariantCulture) + "rem";
            return bands.Select(b => (
                bands.Count == 1 ? null
                : b.From == 0 ? $"width < {Rem(bounds[b.To + 1])}"
                : b.To == bounds.Length - 1 ? $"width >= {Rem(bounds[b.From])}"
                : $"{Rem(bounds[b.From])} <= width < {Rem(bounds[b.To + 1])}",
                b.Columns)).ToList();
        }
    }

    // The columns that can hide, first to hide first: not one that starts the row at some width (it names
    // the row), nor a frozen one (kept in view on purpose).
    private List<ColumnBase<TItem>> HideOrder
    {
        get
        {
            var firsts = ScreenBands.Select(b => b.Columns.FirstOrDefault()).ToHashSet();
            return Shown.Select((column, index) => (column, index))
                .Where(c => !firsts.Contains(c.column) && FrozenOf(c.column) == ColumnFrozen.None)
                .OrderBy(c => c.column.Priority)
                .ThenByDescending(c => c.index)
                .Select(c => c.column)
                .ToList();
        }
    }

    // Hidden columns' values in a row's detail that the row's button opens (ShowHiddenValues).
    private bool ValuesInDetail => Hiding && !NoDetail && (ShowHiddenValues ?? RowHref is null);

    // A detail button for each row: for a DetailTemplate, or for the values of hidden columns.
    private bool HasExpander => HasDetails || ValuesInDetail;

    /// <summary>
    /// Whether the button for hidden columns' values goes at the row's end, before its actions: a
    /// TreeList's, whose rows start with the tree's own chevron. A DataGrid's leads the row.
    /// </summary>
    internal virtual bool ExpanderAtEnd => false;

    // At the end: only with no DetailTemplate, whose button leads the row, hidden values and all.
    private bool TrailExpander => ExpanderAtEnd && ValuesInDetail && !HasDetails;

    // The button column at the row's start.
    private bool LeadExpander => HasExpander && !TrailExpander;

    // The column at the row's end: its actions, its button for hidden values, or both.
    private bool HasLastCell => HasActionCell || TrailExpander || TrailChevron;

    // A link row's chevron, in the last column, when nothing else ends the row.
    // A row link's chevron column, as data.css's --ib-datagrid-chevron.
    private const double ChevronRem = 2.5;

    private bool TrailChevron => RowHref is not null && !HideRowChevron && !HasActionCell && !TrailExpander;

    // That column's width; the button's part is 0 while nothing is hidden.
    // Alone, as wide as one action's column (its padding included); beside actions, a lead column's more.
    private string LastWidth =>
        TrailChevron ? "var(--ib-datagrid-chevron)"
        : !TrailExpander ? "var(--ib-datagrid-menu)"
        : HasActionCell ? "var(--ib-datagrid-menu) + var(--ib-grid-expander, var(--ib-datagrid-group))"
        : "var(--ib-grid-expander, 3rem)";

    // Hiding with no template: the button column shows only while a column is hidden.
    private bool ExpanderComesAndGoes => ValuesInDetail && !HasDetails && !TrailExpander;

    /// <inheritdoc />
    internal override string? GridId => Hiding || ColumnsByWidth ? _tableId ??= IdGenerator.Next("ib-grid") : null;

    /// <summary>The order columns hide in, and the grid's width with each one gone, in each band of screens.</summary>
    /// <param name="Levels">Each column that can hide, by its level: 1 hides first.</param>
    /// <param name="Bands">The widths in each band of screens that shows other columns.</param>
    private sealed record HidePlan(Dictionary<ColumnBase<TItem>, int> Levels, List<BandPlan> Bands);

    /// <summary>The grid's widths in one band of screens.</summary>
    /// <param name="Media">The band's media query; null when every band shows the same columns.</param>
    /// <param name="Columns">The columns that show there.</param>
    /// <param name="Widths">The grid's width in rem with that many levels hidden; [0] with none.</param>
    /// <param name="AllSet">With that many hidden, whether every column left has a width.</param>
    private sealed record BandPlan(string? Media, List<ColumnBase<TItem>> Columns, double[] Widths, bool[] AllSet);

    private HidePlan Plan
    {
        get
        {
            // Asked for at every cell, so cheap: the rows' actions (the action column's width) are
            // read only when the rows or the edit change.
            var signature = string.Join('|', Shown.Select(c => $"{KeyOf(c)}:{c.Priority}:{WidthOf(c)}:{c.MinWidth}:{FrozenOf(c)}:{c.VisibleFrom}:{c.HiddenFrom}"))
                + $"|{SelectColumn}|{GripColumn}|{Grouping.Levels.Count}|{HasDetails}|{HasActionCell}|{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_items)}:{_items.Count}|{RowEditKey}";
            if (_hidePlan is null || _hidePlanFor != signature)
            {
                (_hidePlanFor, _hidePlan) = (signature, MakePlan());
            }

            return _hidePlan;
        }
    }

    private HidePlan MakePlan()
    {
        var order = HideOrder;
        var levels = new Dictionary<ColumnBase<TItem>, int>();
        for (var i = 0; i < order.Count; i++)
        {
            levels[order[i]] = i + 1;
        }

        return new HidePlan(levels, ScreenBands.Select(band => MakeBand(band.Media, band.Columns, order)).ToList());
    }

    private BandPlan MakeBand(string? media, List<ColumnBase<TItem>> shows, List<ColumnBase<TItem>> order)
    {
        var widths = new double[order.Count + 1];
        var allSet = new bool[order.Count + 1];
        for (var hidden = 0; hidden <= order.Count; hidden++)
        {
            // A column this band leaves out is gone already: hiding it takes no room and opens no detail.
            var gone = order.Take(hidden).Where(shows.Contains).ToHashSet();
            double set = 0;
            var unset = new List<double>();
            foreach (var column in shows.Where(c => !gone.Contains(c)))
            {
                if (WidthOf(column) is { } width)
                {
                    set += Rem(width) ?? DefaultMinRem;
                }
                else
                {
                    // As the stylesheet's least: its MinWidth, else wide enough for its header (GridStyle).
                    unset.Add(Rem(column.MinWidth is { } min ? StyleValues.Length(min) : HeaderMinWidth(column)) ?? DefaultMinRem);
                }
            }

            // As the grid's own width is worked out (GridStyle): the columns without a width share
            // the rest equally, so each needs the largest of their minimums.
            allSet[hidden] = unset.Count == 0;
            var leads = Grouping.Levels.Count + (HasDetails || (ExpanderComesAndGoes && gone.Count > 0) ? 1 : 0);
            widths[hidden] = set
                + (unset.Count > 0 ? unset.Count * unset.Max() : 0)
                + (SelectColumn ? SelectRem : 0)
                + (GripColumn ? GripRem : 0)
                + leads * LeadRem
                + (HasActionCell ? ActionWidth(gone.Count > 0) : 0)
                + (TrailExpander && gone.Count > 0 ? (HasActionCell ? LeadRem : ActionWidth(false)) : 0)
                + (TrailChevron ? ChevronRem : 0);
        }

        return new BandPlan(media, shows, widths, allSet);
    }

    // Widths the stylesheet gives these columns (data.css). A container query can't read a variable.
    private const double SelectRem = 2.75;
    private const double GripRem = 2.5;
    private const double LeadRem = 2.25;
    private const double DefaultMinRem = 8;

    // The action column's width in rem, as GridStyle sets it; folded, once a column is hidden.
    private double ActionWidth(bool folded) => Math.Max(1, folded ? FoldedActionButtons : ActionButtons) switch
    {
        1 => 3,
        var buttons => 0.75 + 2.25 * buttons,
    };

    private static double? Rem(string css) => RemLength.Of(css);

    /// <summary>The level class of a column that can hide, for its cells and its col.</summary>
    private string? HideClass(ColumnBase<TItem> column) =>
        Hiding && Plan.Levels.TryGetValue(column, out var level) ? $"ib-h{level}" : null;

    /// <summary>The class of a column's col: its level, or for the first, the one that takes the room left.</summary>
    private string? ColClass(ColumnBase<TItem> column) =>
        Hiding && column == PhoneColumns.FirstOrDefault() ? "ib-grow" : HideClass(column);

    // How a hidden cell goes: it keeps its place, at no width, and nothing in it shows or takes focus.
    private const string GoneCell = "visibility:hidden;padding:0;border:0;font-size:0;line-height:0";

    private string HideCss()
    {
        var plan = Plan;
        var css = new StringBuilder("@layer izzy.components{");
        foreach (var band in plan.Bands)
        {
            var rules = BandCss(plan, band);
            css.Append(band.Media is null ? rules : $"@media ({band.Media}){{{rules}}}");
        }

        return css.Append('}').ToString();
    }

    private string BandCss(HidePlan plan, BandPlan band)
    {
        static string Rems(double rem) => rem.ToString("0.###", CultureInfo.InvariantCulture) + "rem";

        var t = "#" + GridId;
        var widths = band.Widths;
        var width = band.Columns.Any(c => WidthOf(c) is null) ? "min-width" : "width";
        var css = new StringBuilder();
        var wide = ScrollsWide;

        // A column this band leaves out has no value in the detail either.
        foreach (var (column, level) in plan.Levels.Where(l => !band.Columns.Contains(l.Key)))
        {
            css.Append(CultureInfo.InvariantCulture, $"{t}>*>tr>*>*>dl>.ib-h{level}{{display:none}}");
        }

        // Wide enough for every column: nothing is hidden, so neither are the detail's values, nor,
        // with no template, the buttons, their column and the details.
        var none = new StringBuilder();
        if (ExpanderComesAndGoes)
        {
            none.Append(CultureInfo.InvariantCulture, $"{t}{{--ib-grid-expander:0px}}{t}>*>tr>.ib-hx{{{GoneCell}}}{t}>*>tr>.ib-hx>*,{t}>tbody>.ib-hx{{display:none}}");
        }
        else
        {
            none.Append(CultureInfo.InvariantCulture, $"{t}>*>tr>*>.ib-hx,{t}>tbody>.ib-hx,{t}>*>tr>*>*>.ib-grid-hidden{{display:none}}");
            if (TrailExpander)
            {
                // The end button, in the actions' cell, and its room.
                none.Append(CultureInfo.InvariantCulture, $"{t}{{--ib-grid-expander:0px}}{t}>*>tr>td>.ib-grid-actions>.ib-hx{{display:none}}");
            }
        }

        if (HasActionCell)
        {
            none.Append(CultureInfo.InvariantCulture, $"{t}>*>tr>td>.ib-grid-actions .ib-fold-off{{display:none}}");
        }

        for (var level = 1; level < widths.Length; level++)
        {
            // A column's value in a detail shows only while its column is hidden.
            css.Append(CultureInfo.InvariantCulture, $"@container (width >= {Rems(Fits(widths[level - 1]))}){{{t}>*>tr>*>*>dl>.ib-h{level}{{display:none}}}}");
            // Once one is hidden, buttons that fold are in the row's menu, and the column narrows.
            var fold = level == 1 && HasActionCell
                ? $"{t}>*>tr>td>.ib-grid-actions .ib-fold-on{{display:none}}{t}{{--ib-datagrid-menu:{Rems(ActionWidth(true))}!important}}"
                : "";
            css.Append(CultureInfo.InvariantCulture,
                $"@container (width < {Rems(Fits(widths[level - 1]))}){{{fold}{Grow(level)}{t}>colgroup>.ib-h{level}{{width:0!important}}{t}>*>tr>.ib-h{level}{{{GoneCell}}}{t}>*>tr>.ib-h{level}>*{{display:none}}{t}{{{width}:{Rems(widths[level])}!important}}}}");
        }

        // Every column but the first hidden: one column needs no header row (a phone list), so it goes from
        // sight, kept for screen readers. Not with select-all or a filter row in it.
        var hides = band.Columns.Where(plan.Levels.ContainsKey).Select(c => plan.Levels[c]).ToList();
        if (hides.Count > 0 && hides.Count == band.Columns.Count - 1 && !SelectColumn && !ShowsFilterRow)
        {
            css.Append(CultureInfo.InvariantCulture,
                $"@container (width < {Rems(Fits(widths[hides.Max() - 1]))}){{{t}>thead>tr>*{{height:0;padding-block:0!important;border-block-width:0!important;line-height:0}}{t}>thead>tr>*>*{{position:absolute;width:1px;height:1px;overflow:hidden;clip-path:inset(50%);white-space:nowrap}}}}");
        }

        css.Append(CultureInfo.InvariantCulture, $"@container (width >= {Rems(Fits(widths[0]))}){{{none}}}");
        // The widths fall, so below 40rem a grid that scrolls when wide has the same rules, and from there up hides nothing.
        double Fits(double width) => wide ? Math.Min(width, PhoneRem) : width;

        // Once only columns with widths are left, the room they don't need goes to the first, not
        // to all of them (the buttons' columns among them), as fixed layout would share it.
        string Grow(int level) => band.AllSet[level] && !band.AllSet[level - 1] ? $"{t}>colgroup>.ib-grow{{width:auto!important}}" : "";
        return css.ToString();
    }

    /// <inheritdoc />
    internal override RenderFragment? GridStyleSheet => !Hiding && !ColumnsByWidth ? null : builder =>
    {
        builder.OpenElement(0, "style");
        builder.AddAttribute(1, "nonce", Nonce ?? Services.GetService<StyleNonce>()?.Value);
        // The widths by screen first, so the widths where columns hide to fit, later, win.
        builder.AddMarkupContent(2, (ColumnsByWidth ? $"@layer izzy.components{{{ByWidthCss("#" + GridId)}}}" : "") + (Hiding ? HideCss() : ""));
        builder.CloseElement();
    };

    /// <summary>
    /// The hidden columns' values, at the start of an open row's detail; their fields, for a row being
    /// edited. A field is then in its cell too: the script posts only the one that shows. With no
    /// script, the detail shows the value instead (data.css), and the cell's field posts it unchanged.
    /// </summary>
    private RenderFragment HiddenValues(TItem item) => builder =>
    {
        var levels = Plan.Levels;
        var editing = IsEditingRow(item) || (RowEditKey == NewRowKey && ReferenceEquals(item, NewRowItem));
        builder.OpenElement(0, "dl");
        builder.AddAttribute(1, "class", "ib-grid-hidden");
        foreach (var column in Shown.Where(levels.ContainsKey))
        {
            builder.OpenElement(2, "div");
            builder.AddAttribute(3, "class", $"ib-h{levels[column]}");
            builder.OpenElement(4, "dt");
            builder.AddContent(5, column.FullName);
            builder.CloseElement();
            builder.OpenElement(6, "dd");
            if (editing && EditCell(column) is { } field)
            {
                builder.OpenElement(7, "div");
                builder.AddAttribute(8, "class", "ib-grid-hidden-field");
                builder.AddContent(9, field);
                builder.CloseElement();
                builder.OpenElement(10, "div");
                builder.AddAttribute(11, "class", "ib-grid-hidden-value");
                builder.AddContent(12, column.Cell(item));
                // A failed save's message, which would be beside the field.
                var edited = new Microsoft.AspNetCore.Components.Forms.FieldIdentifier(_editModel!, column.EditProperty!.Name);
                foreach (var raw in _editContext?.GetValidationMessages(edited) ?? [])
                {
                    var message = ValidationText.Show(edited, raw, column.FullName, false, TextDefaults);
                    builder.OpenElement(14, "div");
                    builder.AddAttribute(15, "class", "ib-field-error");
                    builder.AddContent(16, message);
                    builder.CloseElement();
                }

                builder.CloseElement();
            }
            else
            {
                builder.AddContent(13, column.Cell(item));
            }

            builder.CloseElement();
            builder.CloseElement();
        }

        builder.CloseElement();
    };
}
