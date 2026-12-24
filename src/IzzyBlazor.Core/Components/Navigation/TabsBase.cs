using System.ComponentModel;
using Microsoft.AspNetCore.Components;

namespace IzzyBlazor;

/// <summary>
/// What <see cref="Tabs"/> and <see cref="TabNav"/> share: the strip's name, look and size, and how a
/// tab's icon, text and badge draw. Not a component of its own.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class TabsBase : LayoutItemBase
{
    private protected TabsBase()
    {
    }

    /// <summary>The tab strip's name for screen readers, such as "Account settings".</summary>
    [Parameter] public string? Label { get; set; }

    /// <summary>How the tabs look. Defaults to <see cref="TabsVariant.Line"/>.</summary>
    [Parameter] public TabsVariant Variant { get; set; } = TabsVariant.Line;

    /// <summary>
    /// The chosen tab's color: the line under it, or its tint and text. Null, the default, is the primary
    /// color, and gray for <see cref="TabsVariant.Segmented"/>.
    /// </summary>
    [Parameter] public Accent? Accent { get; set; }

    /// <summary>
    /// Runs the tab strip, so tabs that don't fit scroll off the screen's edge rather than the padding's, and a line's rule spans the width edge to edge, at each breakpoint: it reaches past the main area's side padding to the
    /// main area's edges, with its content starting in line with the page's. Off by default. A phone page
    /// sets <c>new() { Base = true, Sm = false }</c>. It measures from AppMain, so use it at the page's top
    /// level, not in a box with padding.
    /// </summary>
    [Parameter] public Responsive<bool> FullBleed { get; set; }

    /// <summary>Tab height and text size, shared with buttons and fields. Defaults to <see cref="ControlSize.Md"/>.</summary>
    [Parameter] public ControlSize Size { get; set; } = ControlSize.Md;

    /// <summary>Stretches the tabs to share the full width (or, vertical, the list's width).</summary>
    [Parameter] public bool FullWidth { get; set; }

    /// <summary>The element id. Generated when not set.</summary>
    [Parameter] public string? Id { get; set; }

    /// <summary>The tabs.</summary>
    [Parameter] public RenderFragment? ChildContent { get; set; }

    /// <inheritdoc />
    private protected override void BuildAttributes(ClassBuilder classes, StyleBuilder styles)
    {
        classes.Add("ib-tabs");
        classes.Add($"ib-tabs-{Variant.Name()}");
        classes.Add("ib-tabs-sm", Size == ControlSize.Sm);
        classes.Add("ib-tabs-lg", Size == ControlSize.Lg);
        classes.Add("ib-tabs-fitted", FullWidth);
        ResponsiveBands.Add(classes, FullBleed, "ib-fullbleed");
        // A segmented strip is gray already, a step lighter than other tints in light mode.
        if (Accent is { } accent && (Variant != TabsVariant.Segmented || accent != IzzyBlazor.Accent.Neutral))
        {
            var (fill, text) = ColorOverride.Quiet(accent);
            styles.AddVar("tabs-mark", accent.ToColor().Css);
            styles.AddVar("tabs-fill", fill);
            styles.AddVar("tabs-text", text);
        }

        base.BuildAttributes(classes, styles);
    }

    /// <summary>A tab's icon, text and badge, then <paramref name="after"/>.</summary>
    private protected static RenderFragment TabContent(IconData? icon, string label, string? badge, Status badgeStatus, Breakpoint? badgeFrom, RenderFragment? after = null) => builder =>
    {
        if (icon is { } shown)
        {
            builder.OpenComponent<OwnIcon>(0);
            builder.AddComponentParameter(1, nameof(Icon.Name), (IconData?)shown);
            builder.CloseComponent();
        }

        builder.OpenElement(2, "span");
        builder.AddAttribute(3, "class", "ib-tab-text");
        builder.AddContent(4, label);
        builder.CloseElement();
        if (badge is not null)
        {
            builder.OpenComponent<OwnBadge>(5);
            builder.AddComponentParameter(6, nameof(Badge.Size), BadgeSize.Sm);
            builder.AddComponentParameter(7, nameof(Badge.Pill), true);
            if (badgeStatus != Status.Neutral)
            {
                builder.AddComponentParameter(8, nameof(Badge.Status), badgeStatus);
                builder.AddComponentParameter(9, nameof(Badge.Variant), BadgeVariant.Solid);
            }
            if (badgeFrom is { } from)
            {
                builder.AddComponentParameter(11, nameof(Badge.VisibleFrom), (Breakpoint?)from);
            }

            builder.AddComponentParameter(12, nameof(Badge.ChildContent), (RenderFragment)(b => b.AddContent(0, badge)));
            builder.CloseComponent();
        }

        builder.AddContent(13, after);
    };
}
