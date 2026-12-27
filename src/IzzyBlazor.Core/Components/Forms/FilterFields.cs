using System.ComponentModel.DataAnnotations;
using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Routing;

namespace IzzyBlazor;

/// <summary>What a <see cref="FilterForm"/> shares with its fields: their names.</summary>
internal sealed class FilterFormContext
{
    public HashSet<string> Names { get; } = new(StringComparer.OrdinalIgnoreCase);

    // A field with two keys (a date range's from and to) counts once among the filters set.
    private readonly Dictionary<string, string> _owners = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The field a query key belongs to: its own name, or the range it's one end of.</summary>
    public string Owner(string key) => _owners.GetValueOrDefault(key, key);

    public Action? Changed { get; set; }

    /// <summary>The Table, DataGrid or TreeList the form is for, once it has drawn: a field whose name is one of its columns sets that column's filter.</summary>
    public Func<IFilterTarget?>? Target { get; set; }

    /// <summary>Whether the form names a view (<c>For</c>) that hasn't drawn yet: its fields can't tell their columns until it has.</summary>
    public bool Waiting => Linked && Target?.Invoke() is not { FilterColumnsReady: true };

    /// <summary>Whether the form names a view (<c>For</c>).</summary>
    public bool Linked { get; set; }

    /// <summary>
    /// The id of the form's <c>form</c> element when its fields aren't inside it: a toolbar's, as a grid's
    /// toolbar may be in a form of the page's, and forms can't nest. The fields name it (<c>form=</c>).
    /// </summary>
    public string? FormId { get; set; }

    /// <summary>The button that opens the sheet, which a toolbar's first field in it draws after itself.</summary>
    public RenderFragment? SheetButton { get; set; }

    /// <summary>"Clear filters", while one is set: a toolbar's last field draws it after itself.</summary>
    public RenderFragment? ClearLink { get; set; }

    /// <summary>The first of the toolbar's fields that go in the sheet, in the order they joined.</summary>
    public FilterFieldBase? FirstInSheet() => Fields.FirstOrDefault(f => f.SheetItem);

    /// <summary>Whether the form folds its fields into a panel below a width; the searches and chips stay in its row.</summary>
    public bool Collapses { get; set; }

    /// <summary>The fields that stay in the form's row when it collapses, which it draws there itself: its searches, and a FilterSelect's chips.</summary>
    public List<FilterFieldBase> RowFields { get; } = [];

    public void AddToRow(FilterFieldBase field)
    {
        RowFields.Add(field);
        Changed?.Invoke();
    }

    public void RemoveFromRow(FilterFieldBase field)
    {
        if (RowFields.Remove(field))
        {
            Changed?.Invoke();
        }
    }

    /// <summary>The form's fields, for the chips of the filters that are set.</summary>
    public List<FilterFieldBase> Fields { get; } = [];

    /// <summary>Columns' operator keys (<c>f-owner-op</c>): what a value means, not a value, so not counted as a filter set.</summary>
    public HashSet<string> OperatorKeys { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The names of the sorts (FilterSort): fields, but not filters, so not counted, chipped or cleared.</summary>
    public HashSet<string> SortNames { get; } = new(StringComparer.OrdinalIgnoreCase);

    public void Add(FilterFieldBase field)
    {
        Fields.Add(field);
        Changed?.Invoke();
    }

    public void Remove(FilterFieldBase field)
    {
        if (Fields.Remove(field))
        {
            Changed?.Invoke();
        }
    }

    public void Register(string name, string? owner = null, bool sort = false)
    {
        if (sort)
        {
            SortNames.Add(name);
        }

        if (owner is not null)
        {
            _owners[name] = owner;
        }

        if (Names.Add(name))
        {
            Changed?.Invoke();
        }
    }
}

/// <summary>
/// Shared plumbing for filter fields: each reads its value from the URL, re-reads it when the URL
/// changes, and tells its <see cref="FilterForm"/> its name.
/// </summary>
public abstract class FilterFieldBase : IzzyPartBase, IToolbarItem, IDisposable
{
    private string? _id;
    private ToolbarSlot? _slot;
    private bool _joined;

    // In a toolbar (a DataGrid's or TreeList's ToolbarContent), it's one of the toolbar's items: the
    // toolbar draws it, at the start, and it never moves into the "…" menu.
    [CascadingParameter] private ToolbarContext? Toolbar { get; set; }

    /// <summary>Whether it's one of a toolbar's items, which the toolbar draws.</summary>
    private protected bool InToolbar => _joined;

    /// <summary>Whether it's a toolbar's item that goes in its form's sheet below the form's width.</summary>
    internal bool SheetItem => _joined && InSheet;

    /// <summary>What it draws: in its form, or in a toolbar, the bar's copy.</summary>
    private protected abstract void Draw(RenderTreeBuilder builder);

    /// <summary>The estimated width in pixels at a 16px root in a toolbar, or null when unknown.</summary>
    private protected virtual double? ToolbarWidth => null;

    /// <summary>Whether it goes in its form's sheet below the form's width: not a search or chips, which stay in the row.</summary>
    private protected virtual bool InSheet => true;

    /// <summary>Whether a form that collapses has something to put in its sheet for it.</summary>
    internal bool GoesInSheet => InSheet;

    /// <summary>A field that stays in the row (<see cref="FilterFormContext.RowFields"/>), drawn by a form that collapses.</summary>
    internal RenderFragment Hoisted => builder =>
    {
        // The form draws before this field's own parameters are set: read the address now.
        Read();
        DrawInRow(builder);
    };

    /// <summary>What a form that collapses draws in its row for a field that stays there.</summary>
    private protected virtual void DrawInRow(RenderTreeBuilder builder)
    {
    }

    /// <inheritdoc />
    protected sealed override void BuildRenderTree(RenderTreeBuilder builder)
    {
        if (_joined)
        {
            _slot!.Rendered();
        }
        else
        {
            Draw(builder);
        }
    }

    ToolbarPosition IToolbarItem.Position => ToolbarPosition.Start;

    int IToolbarItem.Priority => 0;

    Responsive<ToolbarOverflow> IToolbarItem.Overflow => ToolbarOverflow.Never;

    bool IToolbarItem.Separator => false;

    double? IToolbarItem.Width => ToolbarWidth;

    RenderFragment? IToolbarItem.Menu => null;

    // Its control in a toolbar item's box. In a form that collapses, the box goes in the sheet below the
    // form's width (the script moves it there while the sheet is open), and the first such box has the
    // button that opens the sheet after it.
    RenderFragment IToolbarItem.Bar => builder =>
    {
        var sheet = InSheet && Form is { Collapses: true };
        builder.OpenElement(0, "div");
        // A search has a search's width; chips, which stay in the row too, have their own.
        builder.AddAttribute(1, "class", sheet ? "ib-toolbar-item ib-filter-tool ib-filter-sheet-field" : this is FilterSearch ? "ib-toolbar-item ib-filter-tool ib-filter-tool-search" : "ib-toolbar-item ib-filter-tool");
        builder.AddContent(2, Draw);
        builder.CloseElement();
        if (sheet && Form!.FirstInSheet() == this)
        {
            builder.AddContent(3, Form.SheetButton);
        }

        if (Form?.ClearLink is { } clear && Form.Fields.LastOrDefault() == this)
        {
            builder.AddContent(4, clear);
        }
    };

    /// <summary>
    /// The query-string name, such as <c>status</c>, which the page reads. In a form for a Table,
    /// DataGrid or TreeList (<see cref="FilterForm.For"/>), a name that's one of its columns' keys
    /// sets that column's filter instead: the view filters its own rows, and the field takes its
    /// label and choices from the column.
    /// </summary>
    [Parameter] public string Name { get; set; } = "";

    /// <summary>
    /// The field's name for screen readers, shown beside a <see cref="FilterCheckbox"/> and before a
    /// <see cref="FilterDate"/>. Filter bars are compact, so a search box's and a select's isn't shown. Required on
    /// <see cref="FilterSelect"/>, <see cref="FilterDate"/> and <see cref="FilterCheckbox"/>, unless the field sets a
    /// column's filter, whose title it defaults to; <see cref="FilterSearch"/>'s defaults to "Search".
    /// </summary>
    [Parameter] public string? Label { get; set; }

    /// <summary>Whether the field needs a <see cref="Label"/>: the query key is no name for people.</summary>
    private protected virtual bool RequiresLabel => false;

    /// <summary>Control height and text size. Defaults to <see cref="ControlSize.Md"/>, or in a toolbar its <see cref="ControlSize.Sm"/>.</summary>
    [Parameter] public ControlSize? Size { get; set; }

    /// <summary>The size it draws at: <see cref="Size"/>, or the default where it is.</summary>
    private protected ControlSize SizeShown => Size ?? (_joined ? ControlSize.Sm : ControlSize.Md);

    /// <summary>Extra attributes for the control.</summary>
    [Parameter(CaptureUnmatchedValues = true)] public IReadOnlyDictionary<string, object>? AdditionalAttributes { get; set; }

    /// <summary>
    /// The control's attributes: <see cref="AdditionalAttributes"/>, and the id of its form's <c>form</c>
    /// when its fields aren't inside it (a toolbar's, which may be in a form of the page's).
    /// </summary>
    private protected IReadOnlyDictionary<string, object>? InputAttributes => Form?.FormId is not { } id ? AdditionalAttributes
        : new Dictionary<string, object>(AdditionalAttributes ?? new Dictionary<string, object>()) { ["form"] = id };

    [Inject] private NavigationManager Navigation { get; set; } = default!;

    [Inject] private IServiceProvider Services { get; set; } = default!;

    /// <summary>The app's <see cref="IzzyText"/>, or English.</summary>
    protected IzzyText TextDefaults => IzzyText.From(Services);

    [CascadingParameter] internal FilterFormContext? Form { get; set; }

    /// <summary>The control's id.</summary>
    protected string ControlId => _id ??= IdGenerator.Next("ib-filter");

    /// <summary>The value in the URL, or null.</summary>
    protected string? CurrentValue { get; private set; }

    /// <summary>
    /// The column its name means, when its form is for a Table, DataGrid or TreeList that has one:
    /// then it sets the column's filter, under the column's keys, and takes its label and choices
    /// from it. Null for a value the page reads itself.
    /// </summary>
    private protected FilterColumnInfo? Column { get; private set; }

    /// <summary>The name its value posts under: the column's key (<c>f-status</c>), or its <see cref="Name"/>.</summary>
    private protected virtual string PostName => Column?.QueryKey ?? Name;

    /// <summary>Its label: <see cref="Label"/>, or its column's title.</summary>
    private protected string? LabelText => Label ?? Column?.Title ?? (IsSort ? TextDefaults.Sort : null);

    /// <summary>
    /// The operator its value means on its column: equals for one value, which a list of choices
    /// takes as its own. Null for a page's value.
    /// </summary>
    private protected virtual FilterOperator? Operator => Column is null ? null : FilterOperator.Equals;

    /// <summary>The operator's word for the address, where the column's default is another; null otherwise.</summary>
    private protected string? OperatorWord =>
        Column is { Kind: not ColumnFilterKind.Choice } column && Operator is { } op && op != column.DefaultOperator ? ColumnFilter.WordOf(op) : null;

    /// <summary>The operator its value means, as a hidden field, where the column's default is another; nothing otherwise.</summary>
    private protected RenderFragment OperatorInput => builder =>
    {
        if (OperatorWord is { } word)
        {
            builder.OpenElement(0, "input");
            builder.AddAttribute(1, "type", "hidden");
            builder.AddAttribute(2, "name", Column!.OperatorKey);
            builder.AddAttribute(3, "value", word);
            // Not a value carried over: the script sends it with its column's value, and only then.
            builder.AddAttribute(4, "data-ib-op-for", Column.QueryKey);
            if (Form?.FormId is { } form)
            {
                builder.AddAttribute(5, "form", form);
            }
            builder.CloseElement();
        }
    };

    /// <summary>Throws when its column doesn't allow its operator: it would match nothing.</summary>
    private protected void CheckOperator()
    {
        if (Column is { Kind: not ColumnFilterKind.Choice } column && Operator is { } op && !column.Operators.Contains(op))
        {
            throw new InvalidOperationException(
                $"{GetType().Name} \"{Name}\" filters by {op}, which the \"{column.Title}\" column doesn't allow ({string.Join(", ", column.Operators)}). Add it to the column's FilterOperators, or use another filter control.");
        }
    }

    private Dictionary<string, Microsoft.Extensions.Primitives.StringValues> _query = [];

    /// <summary>The query keys the field writes: its <see cref="Name"/>, a range's two, or its column's.</summary>
    private protected virtual IEnumerable<string> Keys => Column?.QueryKeys ?? [PostName];

    /// <summary>The name its value posts under, for the form.</summary>
    internal string QueryName => PostName;

    /// <summary>The query keys the field writes, for the link that removes its filter.</summary>
    internal IEnumerable<string> QueryKeys => Keys;

    /// <summary>Whether it needs a <see cref="Name"/>: a search box without one is its view's search.</summary>
    private protected virtual bool NeedsName => true;

    /// <summary>A sort, not a filter: <see cref="FilterSort"/>.</summary>
    private protected virtual bool IsSort => false;

    /// <summary>
    /// The text of the chip a collapsed <see cref="FilterForm"/> shows for this filter when it's set,
    /// such as "Status: Paid", from the address's values (<paramref name="valueOf"/>); null when it isn't set
    /// or has no chip (a search, which stays in sight, and a sort).
    /// </summary>
    internal virtual string? Chip(Func<string, string?> valueOf) => null;

    /// <summary>
    /// The chips of this filter, each with the query keys its remove link sets (null drops a key): by
    /// default its one <see cref="Chip"/>, which clears the whole filter.
    /// </summary>
    internal virtual IEnumerable<(string Text, IReadOnlyDictionary<string, object?> Remove)> SetChips(Func<string, string?> valueOf) =>
        Chip(valueOf) is { Length: > 0 } text ? [(text, Keys.ToDictionary(k => k, _ => (object?)null))] : [];

    /// <summary>
    /// How the line under the row names this filter while it's set, after the count ("In review"): a choice's
    /// text, a toggle's label, and by default its chips' words, where a value alone wouldn't say what it
    /// filters ("Filed: Dec 1 to Dec 5").
    /// </summary>
    internal virtual IEnumerable<string> Names(Func<string, string?> valueOf) => SetChips(valueOf).Select(c => c.Text);

    /// <summary>"{Label}: {value}".</summary>
    private protected string ChipOf(string value) =>
        string.Format(System.Globalization.CultureInfo.CurrentCulture, TextDefaults.FilterChip, LabelText, value);

    /// <summary>A range as a button says it: both ends, or the one that's set; null with neither.</summary>
    private protected string? RangeText(string? from, string? to)
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        return (string.IsNullOrEmpty(from), string.IsNullOrEmpty(to)) switch
        {
            (false, false) => string.Format(culture, TextDefaults.FilterChipRange, from, to),
            (false, true) => string.Format(culture, TextDefaults.FilterChipFrom, from),
            (true, false) => string.Format(culture, TextDefaults.FilterChipTo, to),
            _ => null,
        };
    }

    /// <summary>A day as a button says it: its month and day ("Dec 6"), with the year when it isn't this one; a time as the culture writes it.</summary>
    private protected static string? ShortDay(string? text)
    {
        if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day))
        {
            return DayText(text);
        }

        var format = CalendarGrid.Gregorian(System.Globalization.CultureInfo.CurrentCulture);
        var pattern = format.DateTimeFormat.MonthDayPattern.Replace("MMMM", "MMM", StringComparison.Ordinal);
        return day.Year == DateTime.Now.Year ? day.ToString(pattern, format) : day.ToString("d", format);
    }

    /// <summary>A range's chip: both ends, or the one that's set; null with neither.</summary>
    private protected string? RangeChip(string? from, string? to)
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        var said = (string.IsNullOrEmpty(from), string.IsNullOrEmpty(to)) switch
        {
            (false, false) => string.Format(culture, TextDefaults.FilterChipRange, from, to),
            (false, true) => string.Format(culture, TextDefaults.FilterChipFrom, from),
            (true, false) => string.Format(culture, TextDefaults.FilterChipTo, to),
            _ => null,
        };
        return said is null ? null : ChipOf(said);
    }

    /// <summary>A day in the address (<c>2026-10-27</c>, or with a time) as the culture writes it, or the text as it is.</summary>
    private protected static string? DayText(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var culture = System.Globalization.CultureInfo.CurrentCulture;
        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day))
        {
            return day.ToString("d", CalendarGrid.Gregorian(culture));
        }

        return DateTime.TryParseExact(text, ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var time)
            ? time.ToString("g", CalendarGrid.Gregorian(culture))
            : text;
    }

    /// <summary>
    /// A select: its label before it (<paramref name="showLabel"/>, as an add-on) or hidden, an optional
    /// first option meaning none, then the options, with <paramref name="value"/> chosen.
    /// </summary>
    private protected void DrawSelect(RenderTreeBuilder builder, string kind, bool showLabel, string label, string? noneText, IEnumerable<(string Value, string Text)> options, string? value)
    {
        builder.OpenElement(0, "div");
        builder.AddAttribute(1, "class", FieldClass(kind));
        if (showLabel)
        {
            // Shown before the select, as an add-on, as a date's label is.
            builder.OpenElement(2, "div");
            builder.AddAttribute(3, "class", "ib-field-group");
            builder.OpenElement(4, "label");
            builder.AddAttribute(5, "class", "ib-field-addon ib-field-addon-start");
            builder.AddAttribute(6, "for", ControlId);
            builder.AddContent(7, label);
            builder.CloseElement();
        }
        else
        {
            builder.AddContent(8, HiddenLabel(label));
        }

        builder.OpenElement(10, "div");
        builder.AddAttribute(11, "class", "ib-field-control ib-has-end");
        builder.OpenElement(12, "select");
        builder.AddMultipleAttributes(13, InputAttributes);
        builder.AddAttribute(14, "id", ControlId);
        builder.AddAttribute(15, "name", PostName);
        builder.AddAttribute(16, "class", "ib-field-input ib-field-select");
        builder.AddAttribute(17, "value", value ?? "");
        if (noneText is not null)
        {
            builder.OpenElement(18, "option");
            builder.AddAttribute(19, "value", "");
            builder.AddContent(20, noneText);
            builder.CloseElement();
        }

        foreach (var (optionValue, text) in options)
        {
            builder.OpenElement(30, "option");
            builder.AddAttribute(31, "value", optionValue);
            builder.AddContent(33, text);
            builder.CloseElement();
        }

        builder.CloseElement();
        builder.AddContent(35, OperatorInput);

        builder.OpenComponent<OwnIcon>(40);
        builder.AddComponentParameter(41, nameof(Icon.Purpose), IconPurpose.ChevronDown);
        builder.AddComponentParameter(42, nameof(Icon.Class), "ib-field-icon ib-field-icon-end");
        builder.CloseComponent();
        builder.CloseElement();
        if (showLabel)
        {
            builder.CloseElement();
        }

        builder.CloseElement();
    }

    /// <summary>What the button reads with nothing set, such as "All roles": the label when null.</summary>
    private protected virtual string? UnsetText => null;

    /// <summary>
    /// The button look every choice shares: a button that reads <see cref="UnsetText"/> or the label,
    /// or once set "Label: what's set" in a light primary fill, which opens <paramref name="panel"/> (no heading: the button names it). In
    /// a form's sheet the panel shows open under the label instead. Without script the panel has an
    /// Apply button, as nothing applies on its own.
    /// </summary>
    private protected void DrawButton(RenderTreeBuilder builder, string kind, string? summary, RenderFragment panel)
    {
        var label = LabelText!;
        var unset = UnsetText ?? label;
        var set = summary is not null;
        // A sort says its order but isn't a filter, so it isn't drawn as one that's set.
        var marked = set && !IsSort;
        builder.OpenElement(0, "div");
        builder.AddAttribute(1, "class", FieldClass(kind) + " ib-filter-choice");
        // Its name in the sheet, where the panel shows open under it.
        builder.OpenElement(2, "div");
        builder.AddAttribute(3, "class", "ib-field-label ib-filter-label ib-filter-choice-label");
        builder.AddAttribute(4, "aria-hidden", "true");
        builder.AddContent(5, label);
        builder.CloseElement();
        builder.OpenComponent<Popover>(10);
        builder.AddComponentParameter(11, nameof(Popover.Placement), Placement.BottomStart);
        builder.AddComponentParameter(12, nameof(Popover.Class), "ib-filter-panel");
        builder.AddComponentParameter(13, nameof(Popover.Trigger), (RenderFragment<IReadOnlyDictionary<string, object>>)(attributes => b =>
        {
            b.OpenComponent<OwnButton>(0);
            b.AddComponentParameter(1, nameof(Button.Accent), marked ? Accent.Primary : Accent.Neutral);
            b.AddComponentParameter(2, nameof(Button.Variant), ButtonVariant.Outline);
            b.AddComponentParameter(3, nameof(Button.Size), SizeShown);
            b.AddComponentParameter(4, nameof(Button.EndIcon), Lucide.ChevronDown);
            b.AddComponentParameter(5, nameof(Button.Class), marked ? "ib-filter-trigger ib-filter-trigger-set" : "ib-filter-trigger");
            b.AddMultipleAttributes(6, attributes);
            // Its name says the filter and what it's set to.
            b.AddComponentParameter(7, nameof(Button.ChildContent), (RenderFragment)(c =>
            {
                c.OpenElement(0, "span");
                c.AddAttribute(1, "class", "ib-filter-trigger-text");
                c.AddContent(2, set ? ChipOf(summary!) : unset);
                c.CloseElement();
            }));
            b.CloseComponent();
        }));
        builder.AddComponentParameter(14, nameof(Popover.ChildContent), (RenderFragment)(b =>
        {
            b.AddContent(0, panel);
            b.OpenElement(1, "div");
            b.AddAttribute(2, "class", "ib-filter-panel-apply");
            b.OpenElement(3, "button");
            b.AddAttribute(4, "type", "submit");
            if (Form?.FormId is { } form)
            {
                b.AddAttribute(5, "form", form);
            }

            b.AddAttribute(6, "class", "ib-btn ib-btn-primary ib-btn-solid ib-btn-sm ib-filter-apply");
            b.AddContent(7, TextDefaults.Apply);
            b.CloseElement();
            b.CloseElement();
        }));
        builder.CloseComponent();
        builder.CloseElement();
    }

    /// <summary>
    /// The choices in a panel: radios (one) or checkboxes (several), a group named for the filter, each
    /// posting its value under <see cref="PostName"/>.
    /// </summary>
    private protected void DrawChoices(RenderTreeBuilder builder, bool several, IEnumerable<(string Value, string Text)> options, Func<string, bool> chosen, RenderFragment? after = null)
    {
        builder.OpenElement(0, "div");
        builder.AddAttribute(1, "class", "ib-filter-choices");
        builder.AddAttribute(2, "role", several ? "group" : "radiogroup");
        builder.AddAttribute(3, "aria-label", LabelText);
        foreach (var (value, text) in options)
        {
            builder.OpenElement(10, "label");
            builder.SetKey(value);
            builder.AddAttribute(11, "class", "ib-check ib-filter-option");
            builder.OpenElement(12, "input");
            builder.AddMultipleAttributes(13, InputAttributes);
            builder.AddAttribute(14, "type", several ? "checkbox" : "radio");
            builder.AddAttribute(15, "name", PostName);
            builder.AddAttribute(16, "value", value);
            builder.AddAttribute(17, "class", "ib-check-input");
            builder.AddAttribute(18, "checked", chosen(value));
            builder.CloseElement();
            builder.OpenElement(19, "span");
            builder.AddAttribute(20, "class", "ib-check-label");
            builder.AddContent(21, text);
            builder.CloseElement();
            builder.CloseElement();
        }

        builder.AddContent(29, after);
        builder.AddContent(30, OperatorInput);
        builder.CloseElement();
    }

    /// <summary>Another key's value in the URL, or null.</summary>
    private protected string? ValueOf(string key) => _query.TryGetValue(key, out var value) ? value.ToString() : null;

    /// <summary>Every value of a key in the URL, for one repeated.</summary>
    private protected IEnumerable<string?> ValuesOf(string key) => _query.TryGetValue(key, out var value) ? value : [];

    /// <summary>The wrapper's classes.</summary>
    protected string FieldClass(string kind) => SizeShown switch
    {
        ControlSize.Sm => $"ib-field ib-field-sm ib-filter-field ib-filter-{kind}{SetClass}",
        ControlSize.Lg => $"ib-field ib-field-lg ib-filter-field ib-filter-{kind}{SetClass}",
        _ => $"ib-field ib-filter-field ib-filter-{kind}{SetClass}",
    };

    /// <summary>Whether the field shows that it's set: a filter with a value, drawn in the primary color. Not a search's text.</summary>
    private protected virtual bool ShowsSet => true;

    /// <summary>The class of a field whose filter is set, with its leading space; empty otherwise.</summary>
    private protected string SetClass => ShowsSet && Keys.Any(k => !string.IsNullOrEmpty(ValueOf(k))) ? " ib-filter-set" : "";

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        if (NeedsName && string.IsNullOrWhiteSpace(Name))
        {
            throw new InvalidOperationException($"{GetType().Name} needs a {nameof(Name)}.");
        }

        Form?.Add(this);
        Navigation.LocationChanged += OnLocationChanged;
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        _joined = Toolbar is not null && !ReferenceEquals(Toolbar, ToolbarContext.Outside);
        if (_joined)
        {
            (_slot ??= new ToolbarSlot(this, GetType().Name)).Join(Toolbar);
        }

        Read();
        CheckOperator();
        if (RequiresLabel && string.IsNullOrWhiteSpace(LabelText) && Form is not { Waiting: true })
        {
            throw new InvalidOperationException($"{GetType().Name} needs a {nameof(Label)}: it names the field for screen readers.");
        }
    }

    private protected void Read()
    {
        _query = QueryString.Of(Navigation.Uri);
        Column = Name.Length > 0 ? Form?.Target?.Invoke()?.FilterColumn(Name) : null;
        OnResolve();
        CurrentValue = ValueOf(PostName);
        OnRead();
        // Its keys, which the form treats as its own: a column's once its view has drawn.
        foreach (var key in Keys)
        {
            Form?.Register(key, key == PostName ? null : PostName, IsSort);
        }

        if (Column is { } column)
        {
            Form?.OperatorKeys.Add(column.OperatorKey);
        }
    }

    /// <summary>Once its column is known, before its value is read: a search finds its view's key here.</summary>
    private protected virtual void OnResolve()
    {
    }

    /// <summary>After the URL is read: a field that holds a typed value parses it here.</summary>
    private protected virtual void OnRead()
    {
    }

    /// <summary>Reads again and draws, when the view its form is for has drawn.</summary>
    internal void Refresh() => _ = InvokeAsync(() =>
    {
        var before = (Column, PostName);
        Read();
        if (before != (Column, PostName))
        {
            StateHasChanged();
        }
    });

    private void OnLocationChanged(object? sender, LocationChangedEventArgs e) => _ = InvokeAsync(() =>
    {
        Read();
        StateHasChanged();
    });

    /// <summary>The visually hidden label.</summary>
    protected RenderFragment HiddenLabel(string text) => builder =>
    {
        builder.OpenElement(0, "label");
        builder.AddAttribute(1, "class", "ib-field-label ib-filter-label ib-visually-hidden");
        builder.AddAttribute(2, "for", ControlId);
        builder.AddContent(3, text);
        builder.CloseElement();
    };

    /// <inheritdoc />
    public void Dispose()
    {
        Navigation.LocationChanged -= OnLocationChanged;
        Form?.Remove(this);
        _slot?.Dispose();
        OnDispose();
    }

    private protected virtual void OnDispose()
    {
    }
}

/// <summary>
/// A search box for a <see cref="FilterForm"/>. With no <c>Name</c>, in a form for a Table, DataGrid or
/// TreeList (<see cref="FilterForm.For"/>), it's the view's search across its text columns
/// (<c>?search=</c>); in any other form its value is <c>?q=</c>, which the page reads. With a
/// <c>Name</c> that's a column's key, it keeps the rows whose column contains the words.
/// </summary>
[ImportantParameters(nameof(Placeholder), nameof(Name))]
public sealed class FilterSearch : FilterFieldBase
{
    private string? _searchKey;

    /// <summary>Hint text inside the box. Defaults to "Search".</summary>
    [Parameter] public string? Placeholder { get; set; }

    /// <summary>
    /// The box's width beside the other fields, such as <c>Length.Rem(14)</c>, a grid toolbar's search. It narrows when the
    /// row is tight, and takes the row on a phone. By default it grows into the row, up to 24rem. In a toolbar, the toolbar sets it.
    /// </summary>
    [Parameter] public Length? Width { get; set; }

    private protected override bool ShowsSet => false;

    private protected override bool NeedsName => false;

    // Contains, a text column's own.
    private protected override FilterOperator? Operator => Column is null ? null : FilterOperator.Contains;

    private protected override string PostName => Column?.QueryKey ?? (Name.Length > 0 ? Name : _searchKey ?? "q");

    // With no name, its view's search once the view has drawn.
    private protected override void OnResolve() =>
        _searchKey = Name.Length == 0 && Form?.Target?.Invoke() is { FilterColumnsReady: true } view ? view.SearchKey : null;

    // The search, drawn by a form that collapses: it stays in the form's row, out of the panel.
    private protected override void DrawInRow(RenderTreeBuilder builder) => DrawBox(builder);

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        base.OnInitialized();
        Form?.AddToRow(this);
    }

    private protected override void OnDispose() => Form?.RemoveFromRow(this);

    /// <inheritdoc />
    private protected override void Draw(RenderTreeBuilder builder)
    {
        // A form that collapses draws its searches in its row itself (Hoisted); a toolbar's is its own item.
        if (Form is not { Collapses: true } || InToolbar)
        {
            DrawBox(builder);
        }
    }

    // Stays in the row: in a toolbar, it's never in the sheet.
    private protected override bool InSheet => false;

    // What it can shrink to (data.css), so the widths without script match the script's.
    private protected override double? ToolbarWidth => 96;

    private void DrawBox(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "div");
        builder.SetKey(this);
        builder.AddAttribute(1, "class", FieldClass("search"));
        if (Width is { } width && !InToolbar)
        {
            builder.AddAttribute(3, "style", $"--ib-filter-search-width:{StyleValues.Length(width)}");
        }

        builder.AddContent(4, HiddenLabel(Label ?? TextDefaults.Search));
        builder.OpenElement(10, "div");
        builder.AddAttribute(11, "class", "ib-field-control ib-has-start");
        builder.OpenComponent<OwnIcon>(12);
        builder.AddComponentParameter(13, nameof(Icon.Purpose), IconPurpose.Search);
        builder.AddComponentParameter(14, nameof(Icon.Class), "ib-field-icon ib-field-icon-start");
        builder.CloseComponent();
        builder.OpenElement(20, "input");
        builder.AddMultipleAttributes(21, InputAttributes);
        builder.AddAttribute(22, "type", "search");
        builder.AddAttribute(23, "id", ControlId);
        builder.AddAttribute(24, "name", PostName);
        builder.AddAttribute(25, "value", CurrentValue);
        builder.AddAttribute(26, "placeholder", Placeholder ?? Label ?? TextDefaults.Search);
        builder.AddAttribute(27, "autocomplete", "off");
        builder.AddAttribute(28, "class", "ib-field-input");
        builder.CloseElement();
        builder.CloseElement();
        builder.CloseElement();
    }
}

/// <summary>
/// One value of a filter for a <see cref="FilterForm"/>, such as an owner: a button that reads its
/// <c>Label</c>, or once set "Owner: Me", and opens the choices, with "All" first for none. Options come
/// from <see cref="Items"/> or an enum (<see cref="EnumType"/>, each value by its [Display(Name)] or its name in words); for a column's
/// filter they default to the column's enum or boolean values, and it keeps the rows that equal the
/// chosen one. With script a click applies the choice and closes the list; arrow keys move the choice,
/// and Enter or closing the list applies it.
/// </summary>
[ImportantParameters(nameof(Name), nameof(Label), nameof(Items), nameof(EnumType), nameof(AllText))]
public sealed class FilterSelect : FilterFieldBase
{
    /// <summary>The values to choose from.</summary>
    [Parameter] public IEnumerable<string>? Items { get; set; }

    /// <summary>An enum whose names are the values.</summary>
    [Parameter] public Type? EnumType { get; set; }

    /// <summary>Display text for a value, when it differs from the value.</summary>
    [Parameter] public Func<string, string>? ItemText { get; set; }

    /// <summary>
    /// What the button reads with nothing chosen, and the first choice, meaning no filter, such as
    /// "All roles". Without it the button reads the label and the first choice "All".
    /// </summary>
    [Parameter] public string? AllText { get; set; }

    /// <summary>
    /// Show the choices as chips in the row, in place of a button that opens them: for a filter with a few
    /// choices, often a list's only one. A tap on a chip filters by it, and on the chosen one clears the filter,
    /// so there's no "All" chip (<see cref="AllText"/> isn't shown). The chips stay in the row below a form's
    /// <c>CollapseBelow</c>, on one line that scrolls sideways, rather than going in the sheet. They're
    /// checkboxes, at most one checked, in a group named by <see cref="FilterFieldBase.Label"/>.
    /// </summary>
    [Parameter] public bool Chips { get; set; }

    private protected override bool RequiresLabel => true;

    private protected override bool ShowsSet => false;

    private protected override string? UnsetText => AllText;

    private protected override bool InSheet => !Chips;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        base.OnInitialized();
        if (Chips)
        {
            Form?.AddToRow(this);
        }
    }

    private protected override void OnDispose() => Form?.RemoveFromRow(this);

    private protected override void DrawInRow(RenderTreeBuilder builder) => DrawChips(builder);

    // The choices as chips: checkboxes in a row, each a pill, the chosen one filled and checked (RadioGroup's Chips
    // look). Checkboxes, so the chosen one unchecks; the script unchecks the rest when one is checked.
    private void DrawChips(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "div");
        builder.AddAttribute(1, "class", FieldClass("chipset"));
        builder.OpenElement(2, "div");
        builder.AddAttribute(3, "class", "ib-chips ib-filter-chip-options");
        builder.AddAttribute(4, "role", "group");
        builder.AddAttribute(5, "aria-label", LabelText);
        foreach (var (value, text) in Options())
        {
            builder.OpenElement(10, "label");
            builder.SetKey(value);
            builder.AddAttribute(11, "class", "ib-check");
            builder.OpenElement(12, "input");
            builder.AddMultipleAttributes(13, InputAttributes);
            builder.AddAttribute(14, "type", "checkbox");
            builder.AddAttribute(15, "name", PostName);
            builder.AddAttribute(16, "value", value);
            builder.AddAttribute(17, "class", "ib-check-input");
            builder.AddAttribute(18, "checked", string.Equals(value, CurrentValue ?? "", StringComparison.OrdinalIgnoreCase));
            builder.AddAttribute(19, "data-ib-one-of", "");
            builder.CloseElement();
            builder.OpenComponent<OwnIcon>(19);
            builder.AddComponentParameter(20, nameof(OwnIcon.Purpose), IconPurpose.Check);
            builder.CloseComponent();
            builder.OpenElement(21, "span");
            builder.AddAttribute(22, "class", "ib-check-label");
            builder.AddContent(23, text);
            builder.CloseElement();
            builder.CloseElement();
        }

        builder.AddContent(30, OperatorInput);
        builder.CloseElement();
        builder.CloseElement();
    }

    // Each value once: a repeated value would only confuse (and Items plus EnumType can overlap).
    private IEnumerable<(string Value, string Text)> Options() =>
        FilterOptions.Of(Column, Items, EnumType, ItemText).DistinctBy(o => o.Value, StringComparer.OrdinalIgnoreCase);

    private string? Shown => CurrentValue is { Length: > 0 } value
        ? Options().FirstOrDefault(o => string.Equals(o.Value, value, StringComparison.OrdinalIgnoreCase)).Text ?? value
        : null;

    /// <inheritdoc />
    private protected override void Draw(RenderTreeBuilder builder)
    {
        if (Chips)
        {
            // A form that collapses draws them in its row itself (Hoisted); a toolbar's are its own item.
            if (Form is not { Collapses: true } || InToolbar)
            {
                DrawChips(builder);
            }

            return;
        }

        DrawButton(builder, "select", Shown, b => DrawChoices(b, false, Options().Prepend(("", AllText ?? TextDefaults.FilterAll)),
            v => string.Equals(v, CurrentValue ?? "", StringComparison.OrdinalIgnoreCase)));
    }

    internal override string? Chip(Func<string, string?> valueOf) => Shown is { } shown ? ChipOf(shown) : null;

    internal override IEnumerable<string> Names(Func<string, string?> valueOf) => Shown is { } shown ? [shown] : [];
}

/// <summary>
/// Several values of one filter for a <see cref="FilterForm"/>, such as two statuses: it looks as a
/// <see cref="FilterSelect"/> does, and reads "Status: Lead, Customer", or "Status: 3 selected" with
/// more, and its choices are checkboxes. Below a form's <c>CollapseBelow</c> each value chosen is a chip
/// of its own. A row matches any value chosen. The address repeats the name
/// for each (<c>?status=Lead&amp;status=Customer</c>), which the page reads as a <c>string[]</c>; for a
/// column's filter, the view filters by it. Options come from <see cref="Items"/>, an enum
/// (<see cref="EnumType"/>), or the column's own values. With script each tick applies at once.
/// </summary>
[ImportantParameters(nameof(Name), nameof(Label), nameof(Items), nameof(EnumType), nameof(AllText))]
public sealed class FilterMultiSelect : FilterFieldBase
{
    private HashSet<string> _chosen = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What the button reads with nothing chosen, such as "All statuses". Defaults to the label.</summary>
    [Parameter] public string? AllText { get; set; }

    private protected override string? UnsetText => AllText;

    /// <summary>The values to choose from.</summary>
    [Parameter] public IEnumerable<string>? Items { get; set; }

    /// <summary>An enum whose names are the values.</summary>
    [Parameter] public Type? EnumType { get; set; }

    /// <summary>Display text for a value, when it differs from the value.</summary>
    [Parameter] public Func<string, string>? ItemText { get; set; }

    private protected override bool RequiresLabel => true;

    private protected override bool ShowsSet => false;

    // Any of them: a list of choices takes it as its own.
    private protected override FilterOperator? Operator => Column is null ? null : FilterOperator.In;

    private IEnumerable<(string Value, string Text)> Options() =>
        FilterOptions.Of(Column, Items, EnumType, ItemText).DistinctBy(o => o.Value, StringComparer.OrdinalIgnoreCase);

    private protected override void OnRead() =>
        _chosen = new(ValuesOf(PostName).OfType<string>().Where(v => v.Length > 0), StringComparer.OrdinalIgnoreCase);

    // One or two by name; more by how many.
    private string? Shown
    {
        get
        {
            var texts = Options().Where(o => _chosen.Contains(o.Value)).Select(o => o.Text).ToList();
            return texts.Count switch
            {
                0 => null,
                <= 2 => string.Join(", ", texts),
                _ => string.Format(System.Globalization.CultureInfo.CurrentCulture, TextDefaults.FilterSelected, texts.Count),
            };
        }
    }

    internal override string? Chip(Func<string, string?> valueOf) => Shown is { } shown ? ChipOf(shown) : null;

    internal override IEnumerable<string> Names(Func<string, string?> valueOf) =>
        Options().Where(o => _chosen.Contains(o.Value)).Select(o => o.Text);

    // A chip for each value chosen ("Status: Active", "Status: Invited"), each removing only its own.
    internal override IEnumerable<(string Text, IReadOnlyDictionary<string, object?> Remove)> SetChips(Func<string, string?> valueOf)
    {
        var chosen = Options().Where(o => _chosen.Contains(o.Value)).ToList();
        return chosen.Select(o => (ChipOf(o.Text), (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
        {
            [PostName] = chosen.Count == 1 ? null : chosen.Where(c => c.Value != o.Value).Select(c => c.Value).ToArray(),
        }));
    }

    /// <inheritdoc />
    private protected override void Draw(RenderTreeBuilder builder) =>
        DrawButton(builder, "multiselect", Shown, b => DrawChoices(b, true, Options(), _chosen.Contains));
}

/// <summary>
/// The order of a list for a <see cref="FilterForm"/>, such as newest first: a button that says the
/// order, whose choices are radios, with its value in <c>?sort=</c> by default, from <see cref="Items"/>
/// (such as <c>name</c> and <c>-placed</c>) and <see cref="ItemText"/>. The page reads it with
/// <c>[SupplyParameterFromQuery]</c> and sorts its own items. The button reads "Label: order", and it's
/// never drawn as a filter that's set. A sort isn't a filter: Clear leaves it, and it isn't counted. In a
/// form that collapses, put it first: on a narrow screen it's first in the sheet. A form linked to a
/// DataGrid (<see cref="FilterForm.For"/>) has the grid's sorts in its sheet without one.
/// </summary>
[ImportantParameters(nameof(Items), nameof(ItemText), nameof(Default))]
public sealed class FilterSort : FilterFieldBase
{
    /// <summary>Creates the field with the name <c>sort</c>.</summary>
    public FilterSort() => Name = "sort";

    /// <summary>The sorts to choose from, as the address writes them, such as <c>name</c> and <c>-placed</c>.</summary>
    [Parameter, EditorRequired] public IEnumerable<string> Items { get; set; } = [];

    /// <summary>The text for each sort, such as "Newest first" for <c>-placed</c>. Defaults to the value.</summary>
    [Parameter] public Func<string, string>? ItemText { get; set; }

    /// <summary>The sort the page uses when the address has none, chosen then. Defaults to the first of <see cref="Items"/>.</summary>
    [Parameter] public string? Default { get; set; }

    private protected override bool IsSort => true;

    private protected override bool ShowsSet => false;

    /// <inheritdoc />
    private protected override void Draw(RenderTreeBuilder builder)
    {
        var options = Items.Distinct(StringComparer.OrdinalIgnoreCase).Select(v => (v, ItemText?.Invoke(v) ?? v)).ToList();
        var current = string.IsNullOrEmpty(CurrentValue) ? Default ?? Items.FirstOrDefault() : CurrentValue;
        var shown = options.FirstOrDefault(o => string.Equals(o.v, current, StringComparison.OrdinalIgnoreCase)).Item2 ?? current;
        // A button that says the order, as a filter's does; its choices are radios, open under its label in a sheet.
        DrawButton(builder, "select ib-filter-sort", shown,
            b => DrawChoices(b, false, options, v => string.Equals(v, current, StringComparison.OrdinalIgnoreCase)));
    }
}

/// <summary>
/// A yes-or-no filter for a <see cref="FilterForm"/>, such as "Assigned to me": a button that's on or
/// off, drawn in the primary color while it's on (as soon as it's clicked), with nothing to open. On, the URL has
/// <c>name=true</c>. It's a checkbox underneath, so it says it's checked and posts without script.
/// </summary>
[ImportantParameters(nameof(Name), nameof(Label))]
public sealed class FilterCheckbox : FilterFieldBase
{
    private protected override bool RequiresLabel => true;

    private protected override bool ShowsSet => false;

    internal override string? Chip(Func<string, string?> valueOf) =>
        string.Equals(valueOf(PostName), "true", StringComparison.OrdinalIgnoreCase) ? LabelText : null;

    /// <inheritdoc />
    private protected override void Draw(RenderTreeBuilder builder)
    {
        var on = string.Equals(CurrentValue, "true", StringComparison.OrdinalIgnoreCase);
        var size = SizeShown switch { ControlSize.Sm => " ib-btn-sm", ControlSize.Lg => " ib-btn-lg", _ => "" };
        builder.OpenElement(0, "div");
        builder.AddAttribute(1, "class", FieldClass("checkbox"));
        builder.OpenElement(2, "label");
        builder.AddAttribute(3, "class", $"ib-btn ib-btn-neutral ib-btn-outline{size} ib-filter-toggle");
        builder.AddAttribute(4, "for", ControlId);
        builder.OpenElement(5, "input");
        builder.AddMultipleAttributes(6, InputAttributes);
        builder.AddAttribute(7, "type", "checkbox");
        builder.AddAttribute(8, "id", ControlId);
        builder.AddAttribute(9, "name", PostName);
        builder.AddAttribute(10, "value", "true");
        builder.AddAttribute(11, "class", "ib-filter-toggle-input");
        builder.AddAttribute(12, "checked", on);
        builder.CloseElement();
        builder.OpenElement(13, "span");
        builder.AddAttribute(14, "class", "ib-filter-trigger-text");
        builder.AddContent(15, LabelText);
        builder.CloseElement();
        builder.CloseElement();
        builder.CloseElement();
    }
}

/// <summary>
/// A date for a <see cref="FilterForm"/>, or a date and time: a button that reads "Due: Dec 9" once
/// set, opening the browser's own date input; clearing it clears the filter. The URL holds what the
/// browser posts (<c>2026-10-27</c>, or <c>2026-10-27T14:30</c>), which
/// <c>[SupplyParameterFromQuery]</c> reads as a <c>DateOnly?</c> or <c>DateTime?</c>. A time has no
/// zone, so the page decides which zone it's in (UTC, say, and the label says so).
/// </summary>
[ImportantParameters(nameof(Name), nameof(Label), nameof(Type), nameof(Min), nameof(Max))]
public sealed class FilterDate : FilterFieldBase
{
    /// <summary>A date (the default), or a date and time.</summary>
    [Parameter] public DateFieldType Type { get; set; } = DateFieldType.Date;

    /// <summary>The earliest date.</summary>
    [Parameter] public DateOnly? Min { get; set; }

    /// <summary>The latest date (until the end of that day, for a date and time).</summary>
    [Parameter] public DateOnly? Max { get; set; }

    private protected override bool RequiresLabel => true;

    internal override string? Chip(Func<string, string?> valueOf) =>
        valueOf(PostName) is { Length: > 0 } value ? ChipOf(DayText(value)!) : null;

    private string? Limit(DateOnly? date, string time) =>
        date?.ToString(Type == DateFieldType.Date ? "yyyy-MM-dd" : $"yyyy-MM-dd'T'{time}", System.Globalization.CultureInfo.InvariantCulture);

    private protected override bool ShowsSet => false;

    /// <inheritdoc />
    private protected override void Draw(RenderTreeBuilder builder) =>
        DrawButton(builder, "date", CurrentValue is { Length: > 0 } value ? ShortDay(value) : null, b =>
        {
            // Clearing the day clears the filter.
            b.OpenElement(0, "div");
            b.AddAttribute(1, "class", "ib-field ib-field-sm ib-filter-day");
            b.AddContent(2, HiddenLabel(LabelText!));
            b.OpenElement(3, "input");
            b.AddMultipleAttributes(4, InputAttributes);
            b.AddAttribute(5, "type", Type == DateFieldType.Date ? "date" : "datetime-local");
            b.AddAttribute(6, "id", ControlId);
            b.AddAttribute(7, "name", PostName);
            b.AddAttribute(8, "value", CurrentValue);
            b.AddAttribute(9, "min", Limit(Min, "00:00"));
            b.AddAttribute(10, "max", Limit(Max, "23:59"));
            b.AddAttribute(11, "class", "ib-field-input");
            b.CloseElement();
            b.AddContent(12, OperatorInput);
            b.CloseElement();
        });
}

/// <summary>
/// A searchable record picker for a <see cref="FilterForm"/>, such as a customer: a button that reads
/// "Customer: Fabrikam" once set, opening a <see cref="Combobox{TValue}"/> whose value is
/// <c>?{Name}=</c>, empty for all; a pick applies it and closes. Options come from
/// <see cref="Items"/> or <see cref="Search"/>, which finds them as the user types (on a static page
/// too). The page reads the value with <c>[SupplyParameterFromQuery]</c> as the key's type.
/// </summary>
/// <typeparam name="TValue">The value's type, such as <c>int?</c> for a record's key.</typeparam>
[ImportantParameters(nameof(Name), nameof(Label), nameof(Search), nameof(ItemText), nameof(Items))]
[ModeSupport(NoScript = ModeLevel.Partial, NoScriptNotes = "With JavaScript off, it's a plain dropdown of the first results of Search, or of Items, and it applies when you press Apply.")]
public sealed class FilterCombobox<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All)] TValue> : FilterFieldBase
{
    private TValue? _value;

    /// <summary>The options, for a short list. For records, use <see cref="Search"/>.</summary>
    [Parameter] public IEnumerable<TValue>? Items { get; set; }

    /// <summary>
    /// Finds options for the typed text, such as the first 20 customers whose name contains it. Called
    /// with "" for the first list. On a static page each pause in typing fetches the page with the text.
    /// </summary>
    [Parameter] public Func<string, CancellationToken, Task<IEnumerable<TValue>>>? Search { get; set; }

    /// <summary>
    /// The text for each option, and what the field shows once one is chosen: for a key, look up its
    /// record's name. Defaults to an enum's <c>[Display(Name)]</c> or name in words, or the value's string form.
    /// </summary>
    [Parameter] public Func<TValue, string>? ItemText { get; set; }

    /// <summary>Markup for each option in the list, such as an avatar. The field shows <see cref="ItemText"/>.</summary>
    [Parameter] public RenderFragment<TValue>? ItemTemplate { get; set; }

    /// <summary>What the button reads with nothing chosen, such as "All customers". Defaults to the label.</summary>
    [Parameter] public string? AllText { get; set; }

    private protected override string? UnsetText => AllText;

    private protected override bool RequiresLabel => true;

    private protected override void OnRead() =>
        _value = BindConverter.TryConvertTo<TValue>(CurrentValue, System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : default;

    internal override string? Chip(Func<string, string?> valueOf) => Chosen(valueOf) is { } chosen ? ChipOf(chosen) : null;

    internal override IEnumerable<string> Names(Func<string, string?> valueOf) => Chosen(valueOf) is { } chosen ? [chosen] : [];

    // The chosen record's text, from the address.
    private string? Chosen(Func<string, string?> valueOf) =>
        valueOf(PostName) is { Length: > 0 } text
            ? BindConverter.TryConvertTo<TValue>(text, System.Globalization.CultureInfo.InvariantCulture, out var value) && value is not null && ItemText is { } name ? name(value) : text
            : null;

    private protected override bool ShowsSet => false;

    // The chosen record's text.
    private string? Shown => CurrentValue is { Length: > 0 } text
        ? _value is not null && ItemText is { } name ? name(_value) : text
        : null;

    /// <inheritdoc />
    private protected override void Draw(RenderTreeBuilder builder) => DrawButton(builder, "combobox", Shown, b =>
    {
        b.OpenComponent<Combobox<TValue>>(0);
        b.AddComponentParameter(1, nameof(Combobox<TValue>.Value), _value);
        b.AddComponentParameter(2, nameof(Combobox<TValue>.ValueChanged), EventCallback.Factory.Create<TValue>(this, value => _value = value));
        b.AddComponentParameter(3, nameof(Combobox<TValue>.ValueExpression), (System.Linq.Expressions.Expression<Func<TValue?>>)(() => _value));
        b.AddComponentParameter(4, nameof(Combobox<TValue>.Label), LabelText);
        b.AddComponentParameter(5, nameof(Combobox<TValue>.HideLabel), true);
        b.AddComponentParameter(6, nameof(Combobox<TValue>.Class), "ib-filter-pick");
        b.AddComponentParameter(7, nameof(Combobox<TValue>.Size), ControlSize.Sm);
        b.AddComponentParameter(8, nameof(Combobox<TValue>.Items), Items);
        b.AddComponentParameter(9, nameof(Combobox<TValue>.Search), Search);
        b.AddComponentParameter(10, nameof(Combobox<TValue>.ItemText), ItemText);
        b.AddComponentParameter(11, nameof(Combobox<TValue>.ItemTemplate), ItemTemplate);
        b.AddComponentParameter(12, nameof(Combobox<TValue>.Placeholder), TextDefaults.Search);
        b.AddComponentParameter(13, nameof(Combobox<TValue>.Clearable), true);
        b.AddMultipleAttributes(14, InputAttributes);
        b.AddAttribute(15, "name", PostName);
        b.CloseComponent();
        b.AddContent(16, OperatorInput);
    });
}

/// <summary>
/// A span of days for a <see cref="FilterForm"/>, such as when a contact was last active: a button that
/// reads "Last activity: Last 7 days" once set, opening "Any time", periods that move with today
/// (<see cref="Periods"/>) and "Custom range", which shows a first and a last day, either left empty
/// for no limit. A period stays a period in the address (<c>?{Name}=last-7-days</c>), so a saved link
/// keeps meaning the last 7 days; a custom range is <c>?{Name}=2026-11-01&amp;{Name}-to=2026-11-30</c>.
/// The page reads both with <see cref="DateFilter.Read(string?, string?, DateOnly)"/>; for a column's
/// filter, the view does, and keeps the rows from the first day to the end of the last.
/// </summary>
[ImportantParameters(nameof(Name), nameof(Label), nameof(Periods), nameof(CustomRange))]
[ModeSupport(NoScriptNotes = "With JavaScript off, the custom range's days show at all times under the periods, and the choice applies with Apply.")]
public sealed class FilterDateRange : FilterFieldBase
{
    private string? _from;
    private string? _to;
    private DatePeriod? _period;

    /// <summary>
    /// The periods to choose from, in order. Defaults to <see cref="DateFilter.Common"/>: today,
    /// yesterday, the last 7, 30 and 90 days, this and last month, and this year. An empty list leaves
    /// only the custom range.
    /// </summary>
    [Parameter] public IReadOnlyList<DatePeriod>? Periods { get; set; }

    /// <summary>Offers "Custom range", a first and a last day. Defaults to true.</summary>
    [Parameter] public bool CustomRange { get; set; } = true;

    /// <summary>The earliest day a custom range can start.</summary>
    [Parameter] public DateOnly? Min { get; set; }

    /// <summary>The latest day a custom range can end.</summary>
    [Parameter] public DateOnly? Max { get; set; }

    /// <summary>The query key of the period or the first day: its <c>Name</c>, or a column's own.</summary>
    public string FromKey => Column?.QueryKey ?? Name;

    /// <summary>The query key of a custom range's last day: <c>{Name}-to</c>, or a column's own.</summary>
    public string ToKey => $"{FromKey}-to";

    private protected override bool RequiresLabel => true;

    private protected override bool ShowsSet => false;

    private protected override IEnumerable<string> Keys => Column?.QueryKeys ?? [FromKey, ToKey];

    // Between, a range's own; either end may be empty. A period is read as its days.
    private protected override FilterOperator? Operator => Column is null ? null : FilterOperator.Between;

    private protected override void OnRead()
    {
        // The first value that says something: without script a form posts the empty choices too.
        _from = ValuesOf(FromKey).FirstOrDefault(v => !string.IsNullOrEmpty(v));
        _to = ValueOf(ToKey) is { Length: > 0 } to ? to : null;
        _period = DateFilter.PeriodOf(_from);
    }

    private bool Custom => _period is null && (_from is not null || _to is not null);

    // What's set: the period's name, or the custom range's days.
    private string? Shown
    {
        get
        {
            if (_period is { } period)
            {
                return DateFilter.NameOf(period, TextDefaults);
            }

            return RangeText(ShortDay(_from), ShortDay(_to));
        }
    }

    internal override string? Chip(Func<string, string?> valueOf) => Shown is { } shown ? ChipOf(shown) : null;

    /// <inheritdoc />
    private protected override void Draw(RenderTreeBuilder builder) => DrawButton(builder, "daterange", Shown, b =>
    {
        b.OpenElement(0, "div");
        b.AddAttribute(1, "class", "ib-filter-period");
        var periods = (Periods ?? DateFilter.Common).Select(p => (DateFilter.Token(p), DateFilter.NameOf(p, TextDefaults)));
        var options = periods.Prepend(("", TextDefaults.FilterAnyTime));
        b.AddContent(2, c => DrawChoices(c, false, options, v => v.Length == 0 ? _from is null && _to is null : _period is { } p && DateFilter.Token(p) == v, CustomRange ? DrawCustom : null));
        b.CloseElement();
    });

    // The last choice: a custom range, whose days show under it once it's chosen.
    private void DrawCustom(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "label");
        builder.AddAttribute(1, "class", "ib-check ib-filter-option");
        builder.OpenElement(2, "input");
        builder.AddMultipleAttributes(3, InputAttributes);
        builder.AddAttribute(4, "type", "radio");
        builder.AddAttribute(5, "name", FromKey);
        builder.AddAttribute(6, "value", "");
        builder.AddAttribute(7, "class", "ib-check-input");
        builder.AddAttribute(8, "checked", Custom);
        builder.AddAttribute(9, "data-ib-custom", "");
        builder.CloseElement();
        builder.OpenElement(10, "span");
        builder.AddAttribute(11, "class", "ib-check-label");
        builder.AddContent(12, TextDefaults.FilterCustomRange);
        builder.CloseElement();
        builder.CloseElement();

        builder.OpenElement(20, "div");
        builder.AddAttribute(21, "class", "ib-filter-dates");
        DrawDay(builder, 30, "from", TextDefaults.FilterFrom, FromKey, Custom ? _from : null);
        DrawDay(builder, 40, "to", TextDefaults.FilterTo, ToKey, Custom ? _to : null);
        builder.CloseElement();
    }

    private void DrawDay(RenderTreeBuilder builder, int seq, string end, string label, string name, string? value)
    {
        var id = $"{ControlId}-{end}";
        builder.OpenElement(seq, "div");
        builder.AddAttribute(seq + 1, "class", "ib-field ib-field-sm");
        builder.OpenElement(seq + 2, "label");
        builder.AddAttribute(seq + 3, "class", "ib-field-label");
        builder.AddAttribute(seq + 4, "for", id);
        builder.AddContent(seq + 5, label);
        builder.CloseElement();
        builder.OpenElement(seq + 6, "input");
        builder.AddMultipleAttributes(seq + 7, InputAttributes);
        builder.AddAttribute(seq + 8, "type", "date");
        builder.AddAttribute(seq + 9, "id", id);
        builder.AddAttribute(seq + 10, "name", name);
        builder.AddAttribute(seq + 11, "class", "ib-field-input");
        builder.AddAttribute(seq + 12, "value", value);
        builder.AddAttribute(seq + 13, "min", Min?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        builder.AddAttribute(seq + 14, "max", Max?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        builder.CloseElement();
        builder.CloseElement();
    }
}

/// <summary>
/// A number range for a <see cref="FilterForm"/>, such as an order's total: a button that reads
/// "Total: 100 to 500" once set, opening a lowest and a highest value, both included, either left
/// empty for no limit, as a grid's number filter has them. The URL holds <c>?{Name}=</c> and
/// <c>?{Name}-to=</c>, which the page reads as the number's type, such as a <c>decimal?</c>.
/// </summary>
[ImportantParameters(nameof(Name), nameof(Label))]
public sealed class FilterNumberRange : FilterFieldBase
{
    /// <summary>The query key of the lowest value: its <c>Name</c>, or a column's own.</summary>
    public string FromKey => Column?.QueryKey ?? Name;

    /// <summary>The query key of the highest value: <c>{Name}-to</c>, or a column's own.</summary>
    public string ToKey => $"{FromKey}-to";

    private protected override bool RequiresLabel => true;

    private protected override bool ShowsSet => false;

    private protected override IEnumerable<string> Keys => Column?.QueryKeys ?? [FromKey, ToKey];

    // Between, a range's own; either end may be empty.
    private protected override FilterOperator? Operator => Column is null ? null : FilterOperator.Between;

    internal override string? Chip(Func<string, string?> valueOf) => RangeChip(valueOf(FromKey), valueOf(ToKey));

    /// <inheritdoc />
    private protected override void Draw(RenderTreeBuilder builder) => DrawButton(builder, "numberrange", RangeText(ValueOf(FromKey), ValueOf(ToKey)), b =>
    {
        b.OpenElement(0, "div");
        b.AddAttribute(1, "class", "ib-filter-ends");
        b.AddAttribute(2, "role", "group");
        b.AddAttribute(3, "aria-label", LabelText);
        Box(b, 10, ControlId, FromKey, TextDefaults.FilterMin);
        Box(b, 30, ControlId + "-to", ToKey, TextDefaults.FilterMax);
        b.AddContent(50, OperatorInput);
        b.CloseElement();
    });

    // A box for one end: text with a number keyboard, as the grid's, so a typed "1,000" isn't dropped
    // by the browser; the page's number parameter reads what it can.
    private void Box(RenderTreeBuilder builder, int seq, string id, string key, string end)
    {
        builder.OpenElement(seq, "div");
        builder.AddAttribute(seq + 1, "class", "ib-field ib-field-sm");
        builder.OpenElement(seq + 2, "label");
        builder.AddAttribute(seq + 3, "class", "ib-field-label");
        builder.AddAttribute(seq + 4, "for", id);
        builder.AddContent(seq + 5, end);
        builder.CloseElement();
        builder.OpenElement(seq + 6, "input");
        builder.AddMultipleAttributes(seq + 7, InputAttributes);
        builder.AddAttribute(seq + 8, "type", "text");
        builder.AddAttribute(seq + 9, "inputmode", "decimal");
        builder.AddAttribute(seq + 10, "autocomplete", "off");
        builder.AddAttribute(seq + 11, "id", id);
        builder.AddAttribute(seq + 12, "name", key);
        builder.AddAttribute(seq + 13, "value", ValueOf(key));
        builder.AddAttribute(seq + 14, "class", "ib-field-input");
        builder.CloseElement();
        builder.CloseElement();
    }
}

/// <summary>A select's or a multi-select's options: a column's own (an enum's, a boolean's) unless the page gives its own, an enum's, then the items.</summary>
internal static class FilterOptions
{
    public static IEnumerable<(string Value, string Text)> Of(FilterColumnInfo? column, IEnumerable<string>? items, Type? enumType, Func<string, string>? itemText)
    {
        if (column is not null && items is null && enumType is null)
        {
            foreach (var (value, text) in column.Choices)
            {
                yield return (value, itemText?.Invoke(value) ?? text);
            }
        }

        if (enumType is { IsEnum: true } type)
        {
            foreach (var (value, text) in EnumNames.Of(type))
            {
                yield return (value, itemText?.Invoke(value) ?? text);
            }
        }

        foreach (var value in items ?? [])
        {
            yield return (value, itemText?.Invoke(value) ?? value);
        }
    }
}

