namespace IzzyBlazor;

/// <summary>How <see cref="Tabs"/> draw their tab list.</summary>
public enum TabsVariant
{
    /// <summary>A line under the list, with the selected tab underlined (the default).</summary>
    Line,

    /// <summary>The selected tab gets a soft accent background.</summary>
    Soft,

    /// <summary>A segmented control: the tabs sit in a tray and the selected one is raised.</summary>
    Segmented,
}

/// <summary>How a <see cref="LinkList"/> draws its links.</summary>
public enum LinkListVariant
{
    /// <summary>Links in the text color, 14px medium, with a quiet underline, under a 20px title (the default): a page's reference links.</summary>
    Underlined,

    /// <summary>Muted links at the regular weight, underlined on hover, under a 14px title: links that stay in the background, as a footer's columns.</summary>
    Muted,
}

/// <summary>What stands out in a vertical <see cref="NavMenu"/>: its links or its labels.</summary>
public enum NavMenuVariant
{
    /// <summary>Links in the text color under small muted labels (the default): an app's sidebar, where icons set the links apart.</summary>
    App,

    /// <summary>Muted links under small semibold labels: a docs sidebar, a long list of text links scanned by its labels.</summary>
    Docs,
}

/// <summary>How a <see cref="SiteNav"/>'s row marks the current link.</summary>
public enum SiteNavVariant
{
    /// <summary>The current link gets a soft accent background (the default): an app's header, beside its buttons.</summary>
    Soft,

    /// <summary>Plain text links, the current one underlined: a website's header.</summary>
    Line,
}

internal static class NavigationNames
{
    public static string Name(this TabsVariant variant) => variant switch
    {
        TabsVariant.Line => "line",
        TabsVariant.Soft => "soft",
        TabsVariant.Segmented => "segmented",
        _ => throw new ArgumentOutOfRangeException(nameof(variant)),
    };
}

/// <summary>What goes between <see cref="Breadcrumb"/> items.</summary>
public enum BreadcrumbSeparator
{
    /// <summary>A small chevron (the default). Mirrors in right-to-left languages.</summary>
    Chevron,

    /// <summary>A slash.</summary>
    Slash,
}
