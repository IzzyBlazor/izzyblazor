using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;

namespace IzzyBlazor;

/// <summary>What a DataGrid's toolbar items draw, from the grid they're in. Its cascade isn't fixed, so they follow the grid's parameters.</summary>
internal interface IDataGridToolbar
{
    bool HasSearch { get; }

    bool HasColumnPicker { get; }

    bool HasFilterBuilder { get; }

    string FilterBuilderLabel { get; }

    bool HasColumnFilter(string column);

    string ColumnFilterText(string column);

    RenderFragment ColumnFilterBar(string column);

    /// <summary>With ToolbarCollapseBelow and filters only in the headers: the sheet takes them below the width.</summary>
    bool HasHeaderSheet { get; }

    /// <summary>The Filters button for <see cref="HasHeaderSheet"/>'s sheet.</summary>
    RenderFragment HeaderSheetButton { get; }

    RenderFragment FilterBuilderBar(bool showText);

    bool HasAdd { get; }

    string AddLabel { get; }

    RenderFragment AddBar(bool showText);

    RenderFragment ColumnPickerMenu { get; }

    /// <summary>Below this screen width the menu's Columns dialog is a sheet at the screen's foot (DataGridColumnPicker.SheetBelow).</summary>
    Breakpoint? PickerSheetBelow { set; }

    RenderFragment AddMenu { get; }

    ToolbarFloat? AddFloat { get; }

    bool HasExport { get; }

    /// <summary>Whether export opens a menu of its formats, with a chevron beside its icon: a little wider.</summary>
    bool ExportHasMenu { get; }

    bool ToolbarLabels { get; }

    string ColumnPickerLabel { get; }

    string ExportLabel { get; }

    RenderFragment SearchBar { get; }

    RenderFragment ColumnPickerBar(bool showText);

    RenderFragment ExportBar(bool showText);

    RenderFragment ExportMenu { get; }

    /// <summary>An id for the grid's element, which its parts outside it carry so its script finds them.</summary>
    string PartsId { get; }

    /// <summary>
    /// The sorts a linked FilterForm's sheet offers: each sortable column both ways, under the grid's
    /// sort key. Null when the grid keeps its sort in the component, not the address.
    /// </summary>
    GridSortChoices? SortChoices { get; }

    /// <summary>How many rows the grid's filters leave, when it knows.</summary>
    int? Total { get; }

    /// <summary>Whether its pager shows the total ("1–12 of 22"): numbered pages, more than one. A count line above would say it twice.</summary>
    bool PagerTotal { get; }
}

/// <summary>A grid's sorts for a FilterForm: its sort's query key, each choice's value and text, and the one in effect.</summary>
internal sealed record GridSortChoices(string Key, IReadOnlyList<(string Value, string Text)> Options, string? Current);

/// <summary>
/// One of a <c>DataGrid</c>'s own tools, written in its <c>ToolbarContent</c> to put it among your
/// items, in the order they're written, or outside the grid, such as in a <c>Tile</c>'s
/// <c>HeaderEnd</c>. The grid's parameter still turns the tool on; without it this draws nothing. A
/// tool you don't write keeps its usual place. Write them directly in <c>ToolbarContent</c>, as inside
/// a component of your own the grid can't see them and draws its own as well. One turned on later (its
/// grid parameter set) keeps its place among the others.
/// </summary>
/// <remarks>
/// Outside the grid it acts on the grid whose <c>id</c> is <see cref="For"/>, or else the one grid in
/// its <c>Tile</c> or <c>Card</c>, and the grid leaves its own out. With every tool outside and no
/// <c>ToolbarContent</c>, the grid has no toolbar.
/// </remarks>
public abstract class DataGridToolbarItem : IzzyPartBase, IToolbarItem, IDisposable
{
    private readonly ToolbarSlot _slot;

    private protected DataGridToolbarItem() => _slot = new ToolbarSlot(this, GetType().Name);

    /// <summary>Where it sits, among the items of that position in the order they're written.</summary>
    [Parameter] public ToolbarPosition Position { get; set; }

    [CascadingParameter] private ToolbarContext? Toolbar { get; set; }

    /// <summary>
    /// The <c>id</c> of the grid it acts on, when it's outside the grid. Leave it out in the grid's
    /// <c>ToolbarContent</c>, or in a <c>Tile</c> or <c>Card</c> with one grid: it acts on that one.
    /// </summary>
    [Parameter] public string? For { get; set; }

    [CascadingParameter] private IDataGridToolbar? GridValue { get; set; }

    [CascadingParameter] private HeaderHost? Host { get; set; }

    [Inject] private IServiceProvider Services { get; set; } = default!;

    private PartLink? _link;
    private Action? _redraw;
    private bool _joined;

    // Outside the grid, the grid it draws from once that grid has drawn.
    private IDataGridToolbar? Target => _link is not null ? _link.Target as IDataGridToolbar : GridValue;

    // What an item tells its grid each time it draws with one, such as the column picker's SheetBelow.
    private protected virtual void Tell()
    {
    }

    private protected IDataGridToolbar Grid => Target ?? throw new InvalidOperationException($"{GetType().Name} must be in a DataGrid's ToolbarContent.");

    private protected abstract bool On { get; }

    private protected virtual int ItemPriority => 0;

    private protected virtual Responsive<ToolbarOverflow> ItemOverflow => ToolbarOverflow.Never;

    private protected abstract RenderFragment ItemBar { get; }

    private protected virtual RenderFragment? ItemMenu => null;

    private protected virtual Breakpoint? ItemFloatBelow => null;

    private protected virtual ToolbarFloat? ItemFloat => null;

    private protected abstract double? ItemWidth { get; }

    /// <summary>Whether it's in a Tile's or Card's header rather than on the page.</summary>
    private protected bool InHeader => Host is not null;

    /// <summary>Whether it's in a <see cref="PageHeader"/>'s actions: drawn as the header's buttons are.</summary>
    private protected bool InPageHeader => HeaderFloats is not null && !InHeader;

    /// <summary>Its text beside its icon: as <paramref name="show"/> says, or in a page header always, or as the grid's <c>ToolbarLabels</c>.</summary>
    private protected bool Labeled(bool? show) => show ?? (InPageHeader || Grid.ToolbarLabels);

    /// <summary>Its buttons' size outside the grid's toolbar: a page header's in one, small elsewhere.</summary>
    private protected virtual ControlSize OutsideSize => InPageHeader ? ControlSize.Md : ControlSize.Sm;

    /// <summary>What it draws outside the grid's toolbar.</summary>
    private protected virtual RenderFragment OutsideBar => ItemBar;

    /// <summary>Its floating button outside the grid's toolbar, where no toolbar floats it.</summary>
    private protected virtual RenderFragment? OutsideFloat => null;

    /// <summary>
    /// Whether, in a <see cref="PageHeader"/>'s actions, its menu items join the header's More menu (⋯) where its
    /// <c>Overflow</c> is <see cref="ToolbarOverflow.Always"/>, as they would the grid's own.
    /// </summary>
    private protected virtual bool JoinsHeaderMenu => false;

    /// <summary>The <see cref="PageHeader"/> whose actions it's in, whose More menu can take its menu items.</summary>
    [CascadingParameter] private PageFloats? HeaderFloats { get; set; }

    private bool _inHeaderMenu;

    // Whether it was the header's only item when it last drew (with Always, a button from Sm up then), and whether
    // it listens for the header's other buttons coming and going, to draw again when that changes.
    private bool _lone;
    private bool _listening;

    /// <summary>What the toolbar reckons for it on the first paint.</summary>
    internal double? EstimatedWidth => Target is null ? null : ItemWidth;

    int IToolbarItem.Priority => ItemPriority;

    Responsive<ToolbarOverflow> IToolbarItem.Overflow => ItemOverflow;

    bool IToolbarItem.Separator => false;

    // Off, it keeps its place, so turned on later it comes back where it was.
    bool IToolbarItem.Hidden => Target is null || !On;

    RenderFragment IToolbarItem.Bar => Target is null ? _ => { } : OutsideParts.Wrap(_link is null ? null : Grid.PartsId, "data-ib-grid", null, ItemBar);

    RenderFragment? IToolbarItem.Menu => Target is null ? null : ItemMenu;

    Breakpoint? IToolbarItem.FloatBelow => Target is null ? null : ItemFloatBelow;

    ToolbarFloat? IToolbarItem.Float => Target is null ? null : ItemFloat;

    double? IToolbarItem.Width => EstimatedWidth;

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (For is null && GridValue is not null)
        {
            Leave();
            _joined = true;
            _slot.Join(Toolbar);
            return;
        }

        var link = For is { Length: > 0 } ? PartLinks.For(Services, typeof(IDataGridToolbar), ForTarget.Id(For, GetType().Name), GetType().Name)
            : Host?.Parts(typeof(IDataGridToolbar))
            ?? throw new InvalidOperationException($"{GetType().Name} must be in a DataGrid's ToolbarContent, in a Tile or Card with a DataGrid, or name its grid with For.");
        if (!ReferenceEquals(link, _link))
        {
            Leave();
            _link = link;
            link.Place(GetType(), _redraw ??= StateHasChanged);
        }

        // In a toolbar of the page's, it's one of its items.
        _joined = Toolbar is not null && !ReferenceEquals(Toolbar, ToolbarContext.Outside);
        if (_joined)
        {
            _slot.Join(Toolbar);
        }
    }

    /// <inheritdoc />
    protected override void BuildRenderTree(Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder builder)
    {
        // Here, not in OnParametersSet: a linked item can draw before its grid, which then only redraws it.
        if (Target is not null)
        {
            Tell();
        }

        if (_joined)
        {
            _slot.Rendered();
        }
        else if (Target is not null && On)
        {
            Outside(true);
            var bar = OutsideBar;
            if (HeaderFloats is not null && JoinsHeaderMenu && ItemMenu is { } menu
                && (ToolbarOverflows.Always(ItemOverflow) || ToolbarOverflows.MenuBelow(ItemOverflow) is not null))
            {
                // In the page header's More menu where its Overflow says the menu: at every width, or below one
                // and its button from there up. Always, as the header's only item, is below Sm only: a menu of one
                // item hides it for nothing (as PageFloats places a lone Button).
                if (!_listening)
                {
                    HeaderFloats.Changed += HeaderChanged;
                    _listening = true;
                }

                _lone = HeaderFloats.Lone(this);
                var below = ToolbarOverflows.Always(ItemOverflow) ? (_lone ? Breakpoint.Sm : null) : ToolbarOverflows.MenuBelow(ItemOverflow);
                HeaderFloats.SetMenu(this, menu, below);
                _inHeaderMenu = true;
                if (below is null)
                {
                    return;
                }

                var shown = bar;
                bar = b =>
                {
                    b.OpenElement(0, "div");
                    b.AddAttribute(1, "class", LayoutItemProps.VisibilityClasses(null, below));
                    b.AddContent(2, shown);
                    b.CloseElement();
                };
            }
            else
            {
                LeaveHeaderMenu();
            }

            if (HeaderFloats is not null)
            {
                // The part is the header's item (SetMenu), not the buttons it draws: they don't join its places too.
                var own = bar;
                bar = b =>
                {
                    b.OpenComponent<CascadingValue<PageFloats?>>(0);
                    b.AddComponentParameter(1, nameof(CascadingValue<PageFloats?>.Value), null);
                    b.AddComponentParameter(2, nameof(CascadingValue<PageFloats?>.IsFixed), true);
                    b.AddComponentParameter(3, nameof(CascadingValue<PageFloats?>.ChildContent), own);
                    b.CloseComponent();
                };
            }

            // As in the grid's own toolbar: neutral, ghost buttons, small unless the item says otherwise. In a page
            // header, as the header's own buttons: outlined, at the page's size, with their labels.
            builder.AddContent(0, OutsideParts.Wrap(Grid.PartsId, "data-ib-grid", ButtonGroup.Defaults(Accent.Neutral, InPageHeader ? ButtonVariant.Outline : ButtonVariant.Ghost, OutsideSize), bar));
            if (OutsideFloat is { } floating)
            {
                // Out of the buttons' cascade: a floating button leaves the flow, so it's in no group.
                builder.AddContent(1, OutsideParts.Wrap(Grid.PartsId, "data-ib-grid", null, floating));
            }
        }
        else if (!_joined)
        {
            Outside(false);
            LeaveHeaderMenu();
        }
    }

    private void LeaveHeaderMenu()
    {
        if (_inHeaderMenu)
        {
            _inHeaderMenu = false;
            HeaderFloats?.Remove(this);
        }
    }

    /// <summary>Runs as it draws outside the grid's toolbar, shown or not, and with false as it goes.</summary>
    private protected virtual void Outside(bool shown)
    {
    }

    private void Leave()
    {
        if (_link is not null)
        {
            _link.Unplace(GetType(), _redraw!);
            _link = null;
        }
    }

    // Draws again only when being alone changed: its own SetMenu raises Changed each time it draws.
    private void HeaderChanged()
    {
        if (_inHeaderMenu && HeaderFloats is not null && HeaderFloats.Lone(this) != _lone)
        {
            StateHasChanged();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_listening && HeaderFloats is not null)
        {
            HeaderFloats.Changed -= HeaderChanged;
        }

        Outside(false);
        LeaveHeaderMenu();
        Leave();
        _slot.Dispose();
    }

    // Which of these a grid's ToolbarContent writes, so the rest go in their usual places on the first
    // render, with or without script. Run here only to read it, as Code reads its text.
    internal static HashSet<Type> Placed(RenderFragment? content)
    {
        var placed = new HashSet<Type>();
        if (content is null)
        {
            return placed;
        }

#pragma warning disable BL0006
        using var builder = new Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder();
        content(builder);
        var frames = builder.GetFrames();
        for (var i = 0; i < frames.Count; i++)
        {
            ref var frame = ref frames.Array[i];
            if (frame.FrameType == RenderTreeFrameType.Component && frame.ComponentType.IsAssignableTo(typeof(DataGridToolbarItem)))
            {
                placed.Add(frame.ComponentType);
            }
        }
#pragma warning restore BL0006
        return placed;
    }

    /// <summary>The columns whose filter a <see cref="DataGridFilter"/> in <paramref name="content"/> has, by its <c>Column</c>, in the order they're written.</summary>
    internal static List<string> FilterColumns(RenderFragment? content)
    {
        var columns = new List<string>();
        if (content is null)
        {
            return columns;
        }

#pragma warning disable BL0006
        using var builder = new Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder();
        content(builder);
        var frames = builder.GetFrames();
        for (var i = 0; i < frames.Count; i++)
        {
            ref var frame = ref frames.Array[i];
            if (frame.FrameType != RenderTreeFrameType.Component || frame.ComponentType != typeof(DataGridFilter))
            {
                continue;
            }

            // Its parameters are the attribute frames that follow it.
            for (var a = i + 1; a < frames.Count && frames.Array[a].FrameType == RenderTreeFrameType.Attribute; a++)
            {
                if (frames.Array[a].AttributeName == nameof(DataGridFilter.Column) && frames.Array[a].AttributeValue is string column && !columns.Contains(column, StringComparer.OrdinalIgnoreCase))
                {
                    columns.Add(column);
                }
            }
        }
#pragma warning restore BL0006
        return columns;
    }

    /// <summary>Whether <paramref name="content"/> has filter controls (<see cref="FilterFieldBase"/>) directly in it; with <paramref name="besidesSearch"/>, ones other than <see cref="FilterSearch"/>.</summary>
    internal static bool HasFilterFields(RenderFragment? content, bool besidesSearch = false)
    {
        if (content is null)
        {
            return false;
        }

#pragma warning disable BL0006
        using var builder = new Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder();
        content(builder);
        var frames = builder.GetFrames();
        for (var i = 0; i < frames.Count; i++)
        {
            if (frames.Array[i].FrameType == RenderTreeFrameType.Component && frames.Array[i].ComponentType.IsAssignableTo(typeof(FilterFieldBase))
                && !(besidesSearch && frames.Array[i].ComponentType.IsAssignableTo(typeof(FilterSearch))))
            {
                return true;
            }
        }
#pragma warning restore BL0006
        return false;
    }

    /// <summary>Whether it's in a grid's <c>ToolbarContent</c>, not outside the grid.</summary>
    private protected bool InGrid => GridValue is not null;
}

/// <summary>
/// The Filters button of a grid whose filters are only in its headers (ToolbarCollapseBelow): the grid puts
/// it in its own toolbar after <c>ToolbarContent</c>, so it joins the toolbar after a search there.
/// </summary>
internal sealed class DataGridHeaderSheetButton : DataGridToolbarItem
{
    private protected override bool On => Grid.HasHeaderSheet;

    private protected override RenderFragment ItemBar => Grid.HeaderSheetButton;

    private protected override double? ItemWidth => ButtonWidth.Estimate(ControlSize.Sm, false, true, "Filters", startIcon: true, endIcon: false);
}

/// <summary>
/// A column's own filter panel in a <c>DataGrid</c>'s toolbar: a button named for the column that opens the
/// panel and says what it's set to ("Status: Locked"). Its filter is the column's, kept in the address under the
/// same keys, so the column's header has no funnel of its own. For a toolbar's filters, use the filter bar
/// (<c>FilterSearch</c> and <c>FilterSelect</c> in <c>ToolbarContent</c>); use this one when people need the
/// panel's operators or several values.
/// </summary>
/// <example>
/// <code>
/// &lt;ToolbarContent&gt;
///     &lt;DataGridSearch /&gt;
///     &lt;DataGridFilter Column="Status" /&gt;
///     &lt;DataGridFilter Column="Role" /&gt;
/// &lt;/ToolbarContent&gt;
/// </code>
/// </example>
[ModeSupport(NoScriptNotes = "With JavaScript off, the panel opens in browsers with popovers, and its Apply posts the filter.")]
[ImportantParameters(nameof(Position))]
public sealed class DataGridFilter : DataGridToolbarItem
{
    /// <summary>Creates it, at the toolbar's start.</summary>
    public DataGridFilter() => Position = ToolbarPosition.Start;

    /// <summary>
    /// The column whose filter it has, by its key: its <c>SortKey</c>, or for a <c>PropertyColumn</c> the
    /// property's path, as the address names it ("Status"). The column must be <c>Filterable</c>.
    /// </summary>
    [Parameter, EditorRequired] public string Column { get; set; } = "";

    private protected override bool On => Grid.HasColumnFilter(Column);

    private protected override RenderFragment ItemBar => InGrid
        ? Grid.ColumnFilterBar(Column)
        : throw new InvalidOperationException("DataGridFilter goes in its grid's ToolbarContent: the column's header gives its filter to it there.");

    private protected override double? ItemWidth => ButtonWidth.Estimate(ControlSize.Sm, false, true, Grid.ColumnFilterText(Column), startIcon: true, endIcon: false);
}

/// <summary>
/// Puts a <c>DataGrid</c>'s own search box, from <c>Searchable</c>, among your toolbar items. It stays in the bar,
/// as a box. With a filter bar in the toolbar, use <c>FilterSearch</c> instead.
/// </summary>
/// <example>
/// <code>
/// &lt;ToolbarContent&gt;
///     &lt;ToolbarButton&gt;New order&lt;/ToolbarButton&gt;
///     &lt;DataGridSearch /&gt;
/// &lt;/ToolbarContent&gt;
/// </code>
/// </example>
[ModeSupport(NoScriptNotes = "With JavaScript off, the search applies on Enter.")]
[ImportantParameters(nameof(Position))]
public sealed class DataGridSearch : DataGridToolbarItem
{
    private protected override bool On => Grid.HasSearch;

    private protected override RenderFragment ItemBar => Grid.SearchBar;

    // What it can shrink to (data.css), so that the widths without script match the script's.
    private protected override double? ItemWidth => 96;
}

/// <summary>
/// Puts a <c>DataGrid</c>'s Filter builder button, from <c>FilterBuilder</c>, among your toolbar items.
/// It stays in the bar, at the start unless <see cref="DataGridToolbarItem.Position"/> says otherwise.
/// </summary>
[ModeSupport(NoScript = ModeLevel.None, NoScriptNotes = "With JavaScript off it isn't shown: the builder's rows need script.")]
[ImportantParameters(nameof(Position), nameof(ShowLabel))]
public sealed class DataGridFilterBuilder : DataGridToolbarItem
{
    /// <summary>Its text beside its icon, or only its icon. Defaults to shown in a <c>PageHeader</c>, and elsewhere to the grid's <c>ToolbarLabels</c>.</summary>
    [Parameter] public bool? ShowLabel { get; set; }

    private bool Text => Labeled(ShowLabel);

    private protected override bool On => Grid.HasFilterBuilder;

    private protected override RenderFragment ItemBar => Grid.FilterBuilderBar(Text);

    private protected override double? ItemWidth => ButtonWidth.Estimate(ControlSize.Sm, !Text, Text, Grid.FilterBuilderLabel, startIcon: true, endIcon: false);
}

/// <summary>
/// Puts a <c>DataGrid</c>'s Columns button, from <c>ColumnPicker</c>, among your toolbar items. It
/// stays in the bar, at the start with the other tools that shape the view (search, filters) unless
/// <see cref="DataGridToolbarItem.Position"/> says otherwise; what acts on the data (export, add) is at the end.
/// </summary>
[ModeSupport(NoScript = ModeLevel.None, NoScriptNotes = "With JavaScript off it isn't shown: its checkboxes need script.")]
[ImportantParameters(nameof(Position), nameof(ShowLabel))]
public sealed class DataGridColumnPicker : DataGridToolbarItem
{
    /// <summary>Creates it, at the toolbar's start.</summary>
    public DataGridColumnPicker() => Position = ToolbarPosition.Start;

    /// <summary>Which items stay longest when there's no room: higher stays longer. Defaults to 0.</summary>
    [Parameter] public int Priority { get; set; }

    /// <summary>
    /// When it moves into the "…" menu, where Columns opens the list in a dialog. Defaults to
    /// <see cref="ToolbarOverflow.Auto"/>: in the bar while there's room. <c>new() { Base = ToolbarOverflow.Always, Sm = ToolbarOverflow.Auto }</c>
    /// puts it in the menu on a phone only. In a <c>PageHeader</c>'s actions, the menu is the header's ⋯: <c>Always</c> puts Columns there at every width.
    /// </summary>
    [Parameter] public Responsive<ToolbarOverflow> Overflow { get; set; }

    /// <summary>Its text beside its icon, or only its icon. Defaults to shown in a <c>PageHeader</c>, and elsewhere to the grid's <c>ToolbarLabels</c>.</summary>
    [Parameter] public bool? ShowLabel { get; set; }

    /// <summary>
    /// Below this screen width, the list it opens from the "…" menu is a sheet at the foot of the
    /// screen; wider, a dialog in the middle. Defaults to <c>Breakpoint.Sm</c>, phones; null keeps the
    /// dialog in the middle at every width.
    /// </summary>
    [Parameter] public Breakpoint? SheetBelow { get; set; } = Breakpoint.Sm;

    private bool Text => Labeled(ShowLabel);

    private protected override void Tell() => Grid.PickerSheetBelow = SheetBelow;

    private protected override bool On => Grid.HasColumnPicker;

    private protected override int ItemPriority => Priority;

    private protected override Responsive<ToolbarOverflow> ItemOverflow => Overflow;

    private protected override RenderFragment ItemBar => Grid.ColumnPickerBar(Text);

    private protected override RenderFragment ItemMenu => Grid.ColumnPickerMenu;

    private protected override bool JoinsHeaderMenu => true;

    private protected override double? ItemWidth => ButtonWidth.Estimate(ControlSize.Sm, !Text, Text, Grid.ColumnPickerLabel, startIcon: true, endIcon: false);
}

/// <summary>
/// Puts a <c>DataGrid</c>'s Add button, from <c>NewItem</c>, among your toolbar items. It stays in the
/// bar, at the end unless <see cref="DataGridToolbarItem.Position"/> says otherwise.
/// </summary>
[ModeSupport]
[ImportantParameters(nameof(Position), nameof(FloatBelow), nameof(ShowLabel))]
public sealed class DataGridAdd : DataGridToolbarItem
{
    /// <summary>Creates it, at the toolbar's end.</summary>
    public DataGridAdd() => Position = ToolbarPosition.End;

    /// <summary>
    /// Which items stay longest when there's no room: higher stays longer. Defaults to 1, so the grid's main
    /// action outlasts its other tools (0).
    /// </summary>
    [Parameter] public int Priority { get; set; } = 1;

    /// <summary>When it moves into the "…" menu, as a link there. Defaults to <see cref="ToolbarOverflow.Auto"/>; it can change by breakpoint.</summary>
    [Parameter] public Responsive<ToolbarOverflow> Overflow { get; set; }

    /// <summary>
    /// Below this width it's a floating button at the screen's bottom corner, under the thumb, instead of
    /// a toolbar button: <c>Breakpoint.Sm</c> on a phone. Off by default; for a page's one main action. It
    /// floats outside the grid too, such as from a <c>PageHeader</c>'s actions with <c>For</c>, where it
    /// shares a speed dial with any <c>Button</c> that floats there too.
    /// </summary>
    [Parameter] public Breakpoint? FloatBelow { get; set; }

    /// <summary>Its text beside its icon, or only its icon. Defaults to shown in a <c>PageHeader</c>, and elsewhere to the grid's <c>ToolbarLabels</c>.</summary>
    [Parameter] public bool? ShowLabel { get; set; }

    private bool Text => Labeled(ShowLabel);

    private protected override bool On => Grid.HasAdd;

    private protected override int ItemPriority => Priority;

    private protected override Responsive<ToolbarOverflow> ItemOverflow => Overflow;

    private protected override RenderFragment ItemBar => Grid.AddBar(Text);

    private protected override RenderFragment ItemMenu => Grid.AddMenu;

    private protected override Breakpoint? ItemFloatBelow => FloatBelow;

    private protected override ToolbarFloat? ItemFloat => FloatBelow is null ? null : Grid.AddFloat;

    private protected override double? ItemWidth => ButtonWidth.Estimate(ControlSize.Sm, !Text, Text, Grid.AddLabel, startIcon: true, endIcon: false);

    // On the page, such as in a PageHeader's actions, it's the page's main action: the page's button
    // size. In a Tile's or Card's header, the header's small one.
    private protected override ControlSize OutsideSize => InHeader ? ControlSize.Sm : ControlSize.Md;

    // With FloatBelow, the floating button the toolbar would draw: below that width the button gives way to
    // it, or over an empty list, where there's no float, to the empty state's action.
    private protected override RenderFragment OutsideBar => FloatBelow is not { } below
        ? ItemBar
        : builder =>
        {
            builder.OpenElement(0, "div");
            builder.AddAttribute(1, "class", LayoutItemProps.VisibilityClasses(null, below));
            builder.AddContent(2, ItemBar);
            builder.CloseElement();
        };

    /// <summary>The <see cref="PageHeader"/> whose actions it's in, which draws its floating button with its other buttons'.</summary>
    [CascadingParameter] internal PageFloats? PageFloats { get; set; }

    // In a PageHeader's actions the header floats it; with another button floating there, the last of them
    // floats, so they never sit on each other.
    private protected override void Outside(bool shown)
    {
        if (PageFloats is null)
        {
            return;
        }

        if (shown && FloatBelow is { } below && Grid.AddFloat is { } a)
        {
            PageFloats.Set(this, below, a with { GridPart = Grid.PartsId }, null);
        }
        else
        {
            PageFloats.Remove(this);
        }
    }

    private protected override RenderFragment? OutsideFloat => PageFloats is not null || FloatBelow is not { } below || Grid.AddFloat is not { } a
        ? null
        : builder =>
        {
            builder.OpenComponent<FloatingButton>(0);
            builder.AddComponentParameter(1, nameof(FloatingButton.Icon), a.Icon);
            builder.AddComponentParameter(2, nameof(FloatingButton.Label), a.Label);
            builder.AddComponentParameter(3, nameof(FloatingButton.Href), a.Href);
            builder.AddComponentParameter(4, nameof(FloatingButton.HiddenFrom), below);
            if (a.OnClick.HasDelegate)
            {
                builder.AddComponentParameter(5, nameof(FloatingButton.OnClick), a.OnClick);
            }

            if (a.Attributes is not null)
            {
                builder.AddMultipleAttributes(6, a.Attributes);
            }

            builder.CloseComponent();
        };
}

/// <summary>
/// Puts a <c>DataGrid</c>'s export, from <c>ExportExcelHref</c>, <c>ExportCsvHref</c> and any
/// <see cref="DataGridExportFormat"/>, among your toolbar items: a link with one format, or with more a
/// button with a chevron that opens a menu of links. At the end unless <see cref="DataGridToolbarItem.Position"/> says otherwise.
/// </summary>
[ModeSupport(NoScript = ModeLevel.Partial, NoScriptNotes = "With JavaScript off, the links download. A menu of them opens and closes, but arrow keys don't move between items.")]
[ImportantParameters(nameof(Position), nameof(ShowLabel))]
public sealed class DataGridExport : DataGridToolbarItem
{
    /// <summary>Creates it, at the toolbar's end.</summary>
    public DataGridExport() => Position = ToolbarPosition.End;

    /// <summary>Which items stay longest when there's no room: higher stays longer. Defaults to 0.</summary>
    [Parameter] public int Priority { get; set; }

    /// <summary>
    /// When it moves into the "…" menu. Defaults to <see cref="ToolbarOverflow.Auto"/>: in the bar while there's
    /// room. <c>new() { Base = ToolbarOverflow.Always, Sm = ToolbarOverflow.Auto }</c> puts it in the menu on a phone
    /// only. In a <c>PageHeader</c>'s actions, the menu is the header's ⋯: <c>Always</c> puts Export there at every width.
    /// </summary>
    [Parameter] public Responsive<ToolbarOverflow> Overflow { get; set; }

    /// <summary>Its text beside its icon, or only its icon. Defaults to shown in a <c>PageHeader</c>, and elsewhere to the grid's <c>ToolbarLabels</c>.</summary>
    [Parameter] public bool? ShowLabel { get; set; }

    private bool Text => Labeled(ShowLabel);

    private protected override bool On => Grid.HasExport;

    private protected override int ItemPriority => Priority;

    private protected override Responsive<ToolbarOverflow> ItemOverflow => Overflow;

    private protected override RenderFragment ItemBar => Grid.ExportBar(Text);

    private protected override RenderFragment ItemMenu => Grid.ExportMenu;

    private protected override bool JoinsHeaderMenu => true;

    // With a menu: a 16px icon, a 2px gap and a 14px chevron (data.css), in 8px of padding and a border; or
    // with text, the usual button with two icons.
    private protected override double? ItemWidth => !Grid.ExportHasMenu ? ButtonWidth.Estimate(ControlSize.Sm, !Text, Text, Grid.ExportLabel, startIcon: true, endIcon: false)
        : Text ? ButtonWidth.Estimate(ControlSize.Sm, false, true, Grid.ExportLabel, startIcon: true, endIcon: true)
        : 50;
}

/// <summary>The grid an export format joins, whatever its rows' type.</summary>
internal interface IDataGridExportFormats
{
    void AddExportFormat(DataGridExportFormat format);

    void RemoveExportFormat(DataGridExportFormat format);

    void ExportFormatChanged();
}

/// <summary>
/// One more format in a <c>DataGrid</c>'s export, after <c>ExportExcelHref</c> and <c>ExportCsvHref</c>:
/// a link to an endpoint of yours, such as one that writes a PDF. Like theirs, it adds the current
/// <c>filter</c>, <c>sort</c>, <c>search</c> and <c>columns</c> to the address; the endpoint applies
/// them with <c>DataRequest&lt;TItem&gt;.Parse(query).Apply(source, fields)</c> and writes the rows.
/// Write it among the grid's columns. With more than one format, export is a menu of them.
/// </summary>
/// <example><code>&lt;DataGrid TItem="Order" ExportExcelHref="/orders/export.xlsx" ...&gt;
///     &lt;PropertyColumn Property="o =&gt; o.Number" /&gt;
///     &lt;DataGridExportFormat Label="Export PDF"
///                           Href="/orders/export.pdf" /&gt;
/// &lt;/DataGrid&gt;</code></example>
[ModeSupport(NoScript = ModeLevel.Partial, NoScriptNotes = "With JavaScript off, the link downloads. A menu of formats opens and closes, but arrow keys don't move between items.")]
[ImportantParameters]
public sealed class DataGridExportFormat : IzzyPartBase, IDisposable
{
    private (string?, string?) _shown;

    /// <summary>Its text: the menu item's, or the button's when it's the grid's only format, such as "Export PDF".</summary>
    [Parameter, EditorRequired] public string Label { get; set; } = default!;

    /// <summary>The endpoint that writes the file. The grid adds the query; a <c>#fragment</c> is dropped.</summary>
    [Parameter, EditorRequired] public string Href { get; set; } = default!;

    [CascadingParameter] private IDataGridExportFormats? Grid { get; set; }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        if (Grid is null)
        {
            throw new InvalidOperationException("A DataGridExportFormat must be inside a DataGrid, among its columns.");
        }
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (string.IsNullOrEmpty(Label) || string.IsNullOrEmpty(Href))
        {
            throw new InvalidOperationException("A DataGridExportFormat needs a Label and an Href.");
        }

        if (_shown == default)
        {
            _shown = (Label, Href);
            Grid!.AddExportFormat(this);
        }
        else if (_shown != (Label, Href))
        {
            _shown = (Label, Href);
            Grid!.ExportFormatChanged();
        }
    }

    /// <inheritdoc />
    protected override bool ShouldRender() => false;

    /// <inheritdoc />
    public void Dispose() => Grid?.RemoveExportFormat(this);
}
