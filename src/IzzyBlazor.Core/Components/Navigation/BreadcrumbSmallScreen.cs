namespace IzzyBlazor;

/// <summary>What a <c>Breadcrumb</c> shows on a phone's screen (narrower than 40rem, 640px).</summary>
public enum BreadcrumbSmallScreen
{
    /// <summary>
    /// Only a back link to the page above the current one, such as "‹ Orders". The default. When the item
    /// before the current page isn't a link (a <c>TextOnly</c> level), the whole trail shows.
    /// </summary>
    Parent,

    /// <summary>The whole trail, on one line, with long items cut short.</summary>
    Full,
}
