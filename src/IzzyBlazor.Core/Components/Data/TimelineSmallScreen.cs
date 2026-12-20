namespace IzzyBlazor;

/// <summary>How a <see cref="Timeline"/> draws itself on a screen under 640px.</summary>
public enum TimelineSmallScreen
{
    /// <summary>
    /// <see cref="List"/> once any item has an <see cref="TimelineItem.Href"/> (an activity feed whose rows
    /// open their event or record), otherwise <see cref="Timeline"/>. The default.
    /// </summary>
    Auto,

    /// <summary>As on a wide screen: its markers on a line. For steps in an order (a delivery, a build).</summary>
    Timeline,

    /// <summary>
    /// A list: the line between the markers goes, each item keeps its marker (an icon, an avatar or a dot) and
    /// a divider runs under it. Suits an activity feed, where the items aren't steps.
    /// </summary>
    List,
}
