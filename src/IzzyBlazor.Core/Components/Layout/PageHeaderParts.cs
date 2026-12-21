using Microsoft.AspNetCore.Components;

namespace IzzyBlazor;

/// <summary>
/// A picture before a <see cref="PageHeader"/>'s title on a record's page, such as a contact's
/// <see cref="Avatar"/> or a company's logo. Write it directly in the header; it's centered on the
/// title and description, and stays beside them on a phone.
/// </summary>
/// <example>
/// <code>
/// &lt;PageHeaderMedia&gt;
///     &lt;Avatar Name="Olivia Chen" Size="AvatarSize.Lg" Decorative /&gt;
/// &lt;/PageHeaderMedia&gt;
/// </code>
/// </example>
public sealed class PageHeaderMedia : ComponentPart
{
    internal override Type HostType => typeof(PageHeader);
}

/// <summary>
/// Buttons, links or a status at the end of a <see cref="PageHeader"/>, such as "New invoice" or a
/// badge. Write it directly in the header; it's drawn after the title and wraps under it on
/// narrow screens.
/// </summary>
/// <example>
/// <code>
/// &lt;PageHeaderActions&gt;
///     &lt;Button Href="/invoices/new"&gt;New invoice&lt;/Button&gt;
/// &lt;/PageHeaderActions&gt;
/// </code>
/// </example>
[ImportantParameters]
public sealed class PageHeaderActions : ComponentPart
{
    internal override Type HostType => typeof(PageHeader);

    /// <summary>The More (⋯) button's name, for the menu that takes buttons on a phone. Defaults to "More actions".</summary>
    [Parameter] public string? MoreLabel { get; set; }

    /// <summary>
    /// Below this width the buttons share the row, as wide as each other, with the More menu's ⋯ square at
    /// the end, such as <see cref="Breakpoint.Sm"/> for phones. Defaults to null: each button keeps its own width.
    /// On a phone, icon buttons alone stay on the title's line at their own size.
    /// </summary>
    [Parameter] public Breakpoint? FillBelow { get; set; }
}

/// <summary>
/// A <see cref="Breadcrumb"/> written in a <see cref="PageHeader"/>: the header draws it first, above the title.
/// With <see cref="Back"/> (a back link on a phone) it's the start of the header's back row there.
/// </summary>
internal sealed class PageHeaderTrail : ComponentPart
{
    internal override Type HostType => typeof(PageHeader);

    /// <summary>Whether it's a back link on a phone (SmallScreen Parent, shown there).</summary>
    [Parameter] public bool Back { get; set; }
}

/// <summary>What a <see cref="PageHeader"/>'s button does, for its copy in the header's More menu.</summary>
internal sealed record HeaderAction(string Label, IconData? Icon)
{
    public string? Href { get; init; }
    public bool Submit { get; init; }
    public string? Name { get; init; }
    public string? Value { get; init; }
    public string? FormAction { get; init; }
    public string? Form { get; init; }
    public bool Disabled { get; init; }
    public bool Danger { get; init; }

    /// <summary>A filled button in a color that isn't neutral or danger: a page's main action.</summary>
    public bool Main { get; init; }
    public ToolbarOverflow Overflow { get; init; }
    public Breakpoint? MenuBelow { get; init; }
    public EventCallback<Microsoft.AspNetCore.Components.Web.MouseEventArgs> OnClick { get; init; }
    public IReadOnlyDictionary<string, object>? Attributes { get; init; }

    // Attributes compare by their entries, so the same button rendered again is no change.
    public bool Equals(HeaderAction? other) => other is not null && Label == other.Label && Icon == other.Icon
        && Href == other.Href && Submit == other.Submit && Name == other.Name && Value == other.Value
        && FormAction == other.FormAction && Form == other.Form && Disabled == other.Disabled && Danger == other.Danger
        && Main == other.Main && Overflow == other.Overflow && MenuBelow == other.MenuBelow && OnClick.Equals(other.OnClick)
        && (Attributes ?? Empty).OrderBy(a => a.Key).SequenceEqual((other.Attributes ?? Empty).OrderBy(a => a.Key));

    public override int GetHashCode() => HashCode.Combine(Label, Href, Submit, Name, Value);

    private static readonly IReadOnlyDictionary<string, object> Empty = new Dictionary<string, object>();
}

/// <summary>
/// The buttons of a <see cref="PageHeader"/>'s actions, in order, and where each goes. Below a width a
/// button can float (<see cref="Button.FloatBelow"/>, or a grid's <see cref="DataGridAdd"/>): the last of
/// those, the main action, floats with its label, and the rest go into the header's More menu. On a phone
/// (below <see cref="Breakpoint.Sm"/>) the More menu also takes a danger button and any but the last two,
/// or every button when the main action floats. With a back row (a <see cref="Breadcrumb"/> in the header,
/// <see cref="Back"/>) the first button that isn't the main action is a word on that row instead, the main
/// action stays under the title, and the rest go into the More menu. <see cref="Button.Overflow"/> overrides it,
/// except that a button with Always that's the header's only item is in the menu on a phone only: a menu of one
/// item hides it for nothing.
/// </summary>
internal sealed class PageFloats
{
    private readonly List<Entry> _items = [];
    private Dictionary<object, (Breakpoint? Below, bool Only)>? _places;
    private object? _word;

    // Items: menu items of a part that brings its own (a grid's Columns and Export), in the menu below ItemsBelow,
    // or at every width with null.
    private sealed record Entry(object Owner, Breakpoint? Below, ToolbarFloat? Float, HeaderAction? Copy, RenderFragment? Items = null, Breakpoint? ItemsBelow = null);

    /// <summary>Raised when a button comes, goes, or changes what it does.</summary>
    public event Action? Changed;

    /// <summary>The floating buttons: at each width, the last that floats there, the main action.</summary>
    public IEnumerable<(Breakpoint Below, ToolbarFloat Float)> Items =>
        _items.Where(i => i.Below is not null && i.Float is not null).GroupBy(i => i.Below!.Value).Select(g => (g.Key, g.Last().Float!));

    /// <summary>
    /// The More menu's items, in the header's order: a button's copy, or a part's own menu items, and below
    /// which width (null: every width).
    /// </summary>
    public IEnumerable<(HeaderAction? Copy, RenderFragment? Items, Breakpoint? Below)> More =>
        _items.Where(i => i.Items is not null || (i.Copy is not null && Places.ContainsKey(i.Owner)))
            .Select(i => i.Items is not null ? (null, i.Items, i.ItemsBelow) : (i.Copy, (RenderFragment?)null, Places[i.Owner].Only ? (Breakpoint?)null : Places[i.Owner].Below));

    /// <summary>Below which width a button is in the More menu instead, and whether it's only ever there.</summary>
    public (Breakpoint? Below, bool Only) PlaceOf(object owner) => Places.TryGetValue(owner, out var place) ? place : (null, false);

    /// <summary>Whether <paramref name="owner"/> is the header's only button or part, or would be once it joins.</summary>
    public bool Lone(object owner) => _items.All(i => ReferenceEquals(i.Owner, owner));

    /// <summary>Whether a button is the word on the header's back row on a phone.</summary>
    public bool IsWord(object owner)
    {
        _ = Places; // Placing the buttons picks the word.
        return ReferenceEquals(_word, owner);
    }

    /// <summary>Whether the header has a back row on a phone: a <see cref="Breadcrumb"/> in it that's a back link there.</summary>
    public bool Back { get; private set; }

    public void SetBack(bool back)
    {
        if (Back != back)
        {
            Back = back;
            _places = null;
            Changed?.Invoke();
        }
    }

    public void Set(object owner, Breakpoint? below, ToolbarFloat? action, HeaderAction? copy)
    {
        var entry = new Entry(owner, below, action, copy);
        var at = _items.FindIndex(i => ReferenceEquals(i.Owner, owner));
        if (at < 0)
        {
            _items.Add(entry);
        }
        else if (_items[at] == entry)
        {
            return;
        }
        else
        {
            _items[at] = entry;
        }

        _places = null;
        Changed?.Invoke();
    }

    /// <summary>
    /// Puts a part's own menu items in the More menu, below <paramref name="below"/> or at every width with null,
    /// in the part's place among the buttons. Drawn again each time: the items follow what the part acts on.
    /// </summary>
    public void SetMenu(object owner, RenderFragment items, Breakpoint? below)
    {
        var entry = new Entry(owner, null, null, null, items, below);
        var at = _items.FindIndex(i => ReferenceEquals(i.Owner, owner));
        if (at < 0)
        {
            _items.Add(entry);
        }
        else
        {
            _items[at] = entry;
        }

        Changed?.Invoke();
    }

    public void Remove(object owner)
    {
        if (_items.RemoveAll(i => ReferenceEquals(i.Owner, owner)) > 0)
        {
            _places = null;
            Changed?.Invoke();
        }
    }

    private Dictionary<object, (Breakpoint? Below, bool Only)> Places => _places ??= Place();

    private Dictionary<object, (Breakpoint? Below, bool Only)> Place()
    {
        var places = new Dictionary<object, (Breakpoint?, bool)>(ReferenceEqualityComparer.Instance);
        // Only a button with a name to show in the menu can move there.
        var movable = _items.Where(i => i.Copy is not null).ToList();
        var mains = _items.Where(i => i.Below is not null).GroupBy(i => i.Below).Select(g => g.Last().Owner).ToHashSet(ReferenceEqualityComparer.Instance);
        var floats = mains.Count > 0;
        var stay = new List<Entry>();
        _word = null;
        foreach (var item in movable)
        {
            switch (item.Copy!.Overflow)
            {
                case ToolbarOverflow.Always:
                    // The header's only item: a menu of one hides it for nothing, so it's a button from a phone's
                    // width up, in the menu on a phone only, where its ⋯ takes less room than its label.
                    places[item.Owner] = Lone(item.Owner) ? (Breakpoint.Sm, false) : (null, true);
                    break;
                case ToolbarOverflow.Never:
                    break;
                default:
                    if (mains.Contains(item.Owner))
                    {
                        break;
                    }

                    if (item.Copy.MenuBelow is { } menuBelow)
                    {
                        // Its Overflow is Always below a width only: in the menu there, in the row above it.
                        places[item.Owner] = (menuBelow, false);
                    }
                    else if (item.Below is { } below)
                    {
                        // Floats at that width, but another is the main action: it's in the menu there.
                        places[item.Owner] = (below, false);
                    }
                    else if (item.Copy.Danger || (floats && !Back))
                    {
                        places[item.Owner] = (Breakpoint.Sm, false);
                    }
                    else
                    {
                        stay.Add(item);
                    }

                    break;
            }
        }

        if (Back)
        {
            // A back row: the main action stays under the title (unless one floats), the first other button is
            // a word on the back row, and the rest go into the menu.
            var main = floats ? null : stay.LastOrDefault(i => i.Copy!.Main);
            _word = stay.FirstOrDefault(i => i != main)?.Owner;
            foreach (var item in stay.Where(i => i != main && !ReferenceEquals(i.Owner, _word)))
            {
                places[item.Owner] = (Breakpoint.Sm, false);
            }

            return places;
        }

        // On a phone, the last two stay beside the menu.
        foreach (var item in stay.Take(Math.Max(0, stay.Count - 2)))
        {
            places[item.Owner] = (Breakpoint.Sm, false);
        }

        return places;
    }
}

/// <summary>Draws a <see cref="PageHeader"/>'s floating buttons, and again as its actions' buttons change.</summary>
internal sealed class PageHeaderFloats : ComponentBase, IDisposable
{
    [Parameter, EditorRequired] public PageFloats Floats { get; set; } = null!;

    /// <inheritdoc />
    protected override void OnInitialized() => Floats.Changed += StateHasChanged;

    /// <inheritdoc />
    protected override void BuildRenderTree(Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder builder) =>
        // One at a width: the main action, with its label.
        FloatActions.Render(builder, "ib-page-header-floats", "", Floats.Items, showLabel: true);

    /// <inheritdoc />
    public void Dispose() => Floats.Changed -= StateHasChanged;
}

/// <summary>
/// A <see cref="PageHeader"/>'s More menu (⋯): copies of the buttons that move into it on a phone, or
/// that are only ever there (<see cref="Button.Overflow"/>). Drawn again as the buttons change.
/// </summary>
internal sealed class PageHeaderMore : ComponentBase, IDisposable
{
    [Parameter, EditorRequired] public PageFloats Floats { get; set; } = null!;

    [Parameter, EditorRequired] public string Label { get; set; } = "";

    /// <summary>The page's title, heading the menu's sheet on a phone.</summary>
    [Parameter] public string? Title { get; set; }

    /// <inheritdoc />
    protected override void OnInitialized() => Floats.Changed += StateHasChanged;

    /// <inheritdoc />
    protected override void BuildRenderTree(Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder builder)
    {
        var items = Floats.More.ToList();
        if (items.Count == 0)
        {
            return;
        }

        // Shown as wide as its widest item needs: every width with one that's only ever there.
        Breakpoint? hiddenFrom = items.Any(i => i.Below is null) ? null : items.Max(i => i.Below);
        builder.OpenComponent<Menu>(0);
        builder.AddComponentParameter(1, nameof(Menu.Placement), Placement.BottomEnd);
        builder.AddComponentParameter(2, nameof(Menu.HiddenFrom), hiddenFrom);
        builder.AddComponentParameter(3, nameof(Menu.Trigger), (RenderFragment<IReadOnlyDictionary<string, object>>)(wiring => t =>
        {
            t.OpenComponent<OwnIconButton>(0);
            t.AddComponentParameter(1, nameof(IconButton.Icon), Lucide.Ellipsis);
            t.AddComponentParameter(2, nameof(IconButton.Label), Label);
            t.AddComponentParameter(3, nameof(IconButton.Variant), ButtonVariant.Outline);
            t.AddComponentParameter(5, nameof(IconButton.Accent), Accent.Neutral);
            // Its place on a phone's back row (layout.css).
            t.AddComponentParameter(6, nameof(IconButton.Class), "ib-page-header-more");
            t.AddMultipleAttributes(7, wiring);
            t.CloseComponent();
        }));
        builder.AddComponentParameter(4, nameof(Menu.ChildContent), (RenderFragment)(m =>
        {
            foreach (var (a, own, below) in items)
            {
                if (own is not null)
                {
                    // A part's own items, in a box that takes no room, hidden from a width where its button shows.
                    m.OpenElement(20, "div");
                    m.AddAttribute(21, "class", below is null ? "ib-page-header-menu-part" : $"ib-page-header-menu-part {LayoutItemProps.VisibilityClasses(below, null)}");
                    m.AddAttribute(22, "role", "none");
                    m.AddContent(23, own);
                    m.CloseElement();
                    continue;
                }

                if (a is null)
                {
                    continue;
                }

                m.OpenComponent<MenuItem>(0);
                m.SetKey(a);
                m.AddComponentParameter(1, nameof(MenuItem.Icon), a.Icon);
                m.AddComponentParameter(2, nameof(MenuItem.Href), a.Href);
                m.AddComponentParameter(3, nameof(MenuItem.Submit), a.Submit);
                m.AddComponentParameter(4, nameof(MenuItem.Name), a.Name);
                m.AddComponentParameter(5, nameof(MenuItem.Value), a.Value);
                m.AddComponentParameter(6, nameof(MenuItem.FormAction), a.FormAction);
                m.AddComponentParameter(7, nameof(MenuItem.Form), a.Form);
                m.AddComponentParameter(8, nameof(MenuItem.Disabled), a.Disabled);
                m.AddComponentParameter(9, nameof(MenuItem.Accent), a.Danger ? Accent.Danger : Accent.Neutral);
                // Only in the menu where its button isn't shown.
                m.AddComponentParameter(10, nameof(MenuItem.HiddenFrom), below);
                if (a.OnClick.HasDelegate)
                {
                    m.AddComponentParameter(11, nameof(MenuItem.OnClick), a.OnClick);
                }

                if (a.Attributes is not null)
                {
                    m.AddMultipleAttributes(12, a.Attributes);
                }

                m.AddComponentParameter(13, nameof(MenuItem.ChildContent), (RenderFragment)(c => c.AddContent(0, a.Label)));
                m.CloseComponent();
            }
        }));
        builder.AddComponentParameter(5, nameof(Menu.Title), Title);
        builder.CloseComponent();
    }

    /// <inheritdoc />
    public void Dispose() => Floats.Changed -= StateHasChanged;
}
