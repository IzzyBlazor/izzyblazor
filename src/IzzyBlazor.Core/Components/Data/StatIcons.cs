namespace IzzyBlazor;

/// <summary>Where a <see cref="StatGroup"/> shows each <see cref="Stat"/>'s <see cref="Stat.Icon"/>.</summary>
public enum StatIcons
{
    /// <summary>
    /// Only in the rows form (below <see cref="StatGroup.RowsBelow"/>, a phone by default), at the row's
    /// start in a gray tile, where it tells the rows apart at a glance. The tiles leave it out. The default.
    /// </summary>
    Rows,

    /// <summary>In the rows form and on the tiles too, in a tinted square at each tile's end.</summary>
    Always,
}
