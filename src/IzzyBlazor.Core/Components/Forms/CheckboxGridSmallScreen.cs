namespace IzzyBlazor;

/// <summary>How a <c>CheckboxGrid</c> draws its rows where it's narrower than 36rem, as on a phone.</summary>
public enum CheckboxGridSmallScreen
{
    /// <summary>It stays a table, and scrolls sideways when its columns don't fit. The default.</summary>
    Scroll,

    /// <summary>
    /// Each row is a bordered card: its name, a line, then its boxes in a line, each with its column's text
    /// beside it. Suits rows with several columns, such as a role's View, Add, Edit and Delete.
    /// </summary>
    Cards,

    /// <summary>
    /// One bordered list, a row under its name for each box: the column's text at the start, the box at the
    /// end, as a settings list draws it. Suits two or three columns, such as Email and In app.
    /// </summary>
    List,
}
