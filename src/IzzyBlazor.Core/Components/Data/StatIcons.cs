namespace IzzyBlazor;

/// <summary>Where a <see cref="StatGroup"/> shows each <see cref="Stat"/>'s <see cref="Stat.Icon"/>.</summary>
public enum StatIcons
{
    /// <summary>
    /// On the tiles, in a tinted square at each one's end, and in the rows form (below
    /// <see cref="StatGroup.RowsBelow"/>, a phone by default), at the row's start in a gray tile. The default.
    /// </summary>
    Always,

    /// <summary>Only in the rows form, where it tells the rows apart at a glance. The tiles leave it out.</summary>
    Rows,
}
