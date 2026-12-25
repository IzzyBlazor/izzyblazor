using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace IzzyBlazor;

/// <summary>
/// The buttons in a chart's own tools row. Download: the button that saves a chart as a PNG, in the tools row across from its title.
/// chart.ts's click handler loads the code (chart-export.ts) on the first press; a button
/// of the app's own with <c>data-ib-chart-download="the chart's id"</c> works the same way. With
/// JavaScript off the button isn't shown (data-ib-script).
/// </summary>
internal static class ChartTools
{
    /// <summary>The download button, for a tools row that has other buttons (Chart's zoom and pause).</summary>
    public static RenderFragment Button(IzzyText text) => builder =>
    {
        builder.OpenElement(0, "button");
        builder.AddAttribute(1, "type", "button");
        builder.AddAttribute(2, "class", "ib-btn ib-btn-neutral ib-btn-outline ib-btn-sm ib-btn-icon-only ib-chart-download");
        builder.AddAttribute(3, "data-ib-script", true);
        builder.AddAttribute(4, "data-ib-chart-download", "");
        builder.AddAttribute(5, "aria-label", text.ChartDownload);
        builder.AddAttribute(6, "title", text.ChartDownload);
        builder.OpenComponent<OwnIcon>(7);
        builder.AddComponentParameter(8, nameof(Icon.Purpose), IconPurpose.Export);
        builder.CloseComponent();
        builder.CloseElement();
    };

    /// <summary>A tools row with only the download button, for the charts that have no other tools.</summary>
    public static RenderFragment Tools(IzzyText text) => builder =>
    {
        builder.OpenElement(0, "div");
        builder.AddAttribute(1, "class", "ib-chart-tools");
        builder.AddContent(2, Button(text));
        builder.CloseElement();
    };

    /// <summary>
    /// A chart's table of values: a "Show data" button that opens it in a popover over the chart
    /// (<see cref="ChartDataTable.Popover"/>, the default), or a "Show data" disclosure under the
    /// chart (<see cref="ChartDataTable.Collapsed"/>, or open with <see cref="ChartDataTable.Visible"/>).
    /// </summary>
    public static RenderFragment Data(ChartDataTable mode, string labelId, string? title, string? titledBy, IzzyText text, RenderFragment table, IReadOnlyDictionary<string, object>? attributes) => builder =>
    {
        builder.OpenComponent<ChartDataView>(0);
        builder.AddComponentParameter(1, nameof(ChartDataView.Id), PartLinks.IdOf(attributes));
        builder.AddComponentParameter(2, nameof(ChartDataView.HasTable), mode != ChartDataTable.None);
        builder.AddComponentParameter(3, nameof(ChartDataView.Own), Shown(mode, labelId, title, titledBy, text, table, header: false));
        builder.AddComponentParameter(4, nameof(ChartDataView.Header), Shown(ChartDataTable.Popover, labelId, title, titledBy, text, table, header: true));
        builder.CloseComponent();
    };

    // The button (or disclosure) and the table: under the chart, or in a header as an icon (ChartShowData).
    private static RenderFragment Shown(ChartDataTable mode, string labelId, string? title, string? titledBy, IzzyText text, RenderFragment table, bool header) => builder =>
    {
        if (mode == ChartDataTable.None)
        {
            return;
        }

        // Its name: "Show data", then the chart's title (hidden) or the title it's named by.
        var labelledBy = titledBy is null ? null : $"{labelId}-show {titledBy}";
        RenderFragment name = b =>
        {
            b.OpenElement(0, "span");
            b.AddAttribute(1, "id", $"{labelId}-show");
            if (header) b.AddAttribute(6, "class", "ib-visually-hidden");
            b.AddContent(2, text.ChartShowData);
            if (title is not null)
            {
                b.OpenElement(3, "span");
                b.AddAttribute(4, "class", "ib-visually-hidden");
                b.AddContent(5, $", {title}");
                b.CloseElement();
            }

            b.CloseElement();
        };

        if (mode == ChartDataTable.Popover)
        {
            builder.OpenComponent<Popover>(10);
            builder.AddComponentParameter(11, nameof(Popover.Placement), header ? Placement.BottomEnd : Placement.TopStart);
            // Headed by the chart's title. A chart named by a heading on the page (TitledBy) has none to
            // repeat: the popover then has no heading, and takes its name from the button ("Show data, …").
            builder.AddComponentParameter(12, nameof(Popover.Title), title);
            builder.AddComponentParameter(13, nameof(Popover.Class), "ib-chart-data-pop");
            // As wide as the table, up to the screen's width.
            builder.AddComponentParameter(16, nameof(Popover.PanelWidth), Length.MaxContent);
            builder.AddComponentParameter(14, nameof(Popover.Trigger), (RenderFragment<IReadOnlyDictionary<string, object>>)(wire => b =>
            {
                b.OpenElement(0, "button");
                b.AddMultipleAttributes(1, wire);
                b.AddAttribute(2, "type", "button");
                b.AddAttribute(3, "class", header ? "ib-btn ib-btn-neutral ib-btn-outline ib-btn-sm ib-btn-icon-only" : "ib-btn ib-btn-neutral ib-btn-ghost ib-btn-sm ib-chart-data-button");
                if (header) b.AddAttribute(8, "title", text.ChartShowData);
                b.AddAttribute(4, "aria-labelledby", labelledBy);
                b.OpenComponent<OwnIcon>(5);
                b.AddComponentParameter(6, nameof(Icon.Name), Lucide.Table2);
                b.CloseComponent();
                b.AddContent(7, name);
                b.CloseElement();
            }));
            // Named as its button is: a name isn't read through the button's own aria-labelledby.
            if (labelledBy is not null) builder.AddAttribute(17, "aria-labelledby", labelledBy);
            builder.AddComponentParameter(15, nameof(Popover.ChildContent), table);
            builder.CloseComponent();
            return;
        }

        // A disclosure like Collapsible's: the script opens and closes it (toggle.ts). Its state is
        // rendered from the mode alone, so Blazor never patches it over the user's.
        var open = mode == ChartDataTable.Visible;
        builder.OpenElement(20, "div");
        builder.AddAttribute(21, "class", "ib-collapsible ib-disclosure ib-chart-data");
        builder.OpenElement(22, "button");
        builder.AddAttribute(23, "type", "button");
        builder.AddAttribute(24, "class", "ib-disclosure-trigger ib-collapsible-trigger");
        builder.AddAttribute(25, "aria-expanded", open ? "true" : "false");
        builder.AddAttribute(26, "aria-controls", $"{labelId}-data");
        builder.AddAttribute(27, "aria-labelledby", labelledBy);
        builder.OpenComponent<OwnIcon>(28);
        builder.AddComponentParameter(29, nameof(Icon.Purpose), IconPurpose.ChevronRight);
        builder.AddComponentParameter(30, nameof(Icon.Class), "ib-collapsible-chevron");
        builder.CloseComponent();
        builder.AddContent(31, name);
        builder.CloseElement();
        builder.OpenElement(32, "div");
        builder.AddAttribute(33, "class", "ib-disclosure-panel");
        builder.AddAttribute(34, "id", $"{labelId}-data");
        builder.AddAttribute(35, "hidden", open ? null : "until-found");
        builder.AddContent(36, table);
        builder.CloseElement();
        builder.CloseElement();
    };
}

/// <summary>
/// A chart's table of values, under the chart or in its card's header: a <see cref="ChartShowData"/>
/// there (or one that names the chart) takes the table, and the chart's own button is left out.
/// </summary>
internal sealed class ChartDataView : ComponentBase, IDisposable
{
    /// <summary>The chart's <c>id</c>, for a ChartShowData's For.</summary>
    [Parameter] public string? Id { get; set; }

    /// <summary>False with <see cref="ChartDataTable.None"/>: there's nothing for a button to show.</summary>
    [Parameter] public bool HasTable { get; set; }

    [Parameter] public RenderFragment? Own { get; set; }

    /// <summary>The icon button and its table, as a ChartShowData draws them.</summary>
    [Parameter] public RenderFragment? Header { get; set; }

    [CascadingParameter] private HeaderHost? Host { get; set; }

    [Inject] private IServiceProvider Services { get; set; } = default!;

    private readonly List<PartLink> _links = [];

    // The link its id last asked for. Kept for Dispose, when a static page's services are already gone.
    private PartLink? _named;

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        var asked = new List<PartLink>();
        if (HasTable && Host is not null) asked.Add(Host.Parts(typeof(ChartDataView)));
        if (HasTable && Id is not null && PartLinks.From(Services) is { } links) asked.Add(_named = links.Of(typeof(ChartDataView), Id));
        foreach (var gone in _links.Except(asked).ToList())
        {
            _links.Remove(gone);
            gone.Release(this);
        }

        foreach (var link in asked)
        {
            if (_links.Contains(link)) link.Drew();
            else if (link.Claim(this, StateHasChanged, Retry)) _links.Add(link);
        }
    }

    private void Retry()
    {
        OnParametersSet();
        StateHasChanged();
    }

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        if (!_links.Any(l => l.HasParts)) builder.AddContent(0, Own);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var link in _links) link.Release(this);
        // One still waiting for a link stops waiting.
        if (Host is not null) Host.Parts(typeof(ChartDataView)).Release(this);
        _named?.Release(this);
    }
}
