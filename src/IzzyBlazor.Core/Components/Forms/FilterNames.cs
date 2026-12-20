namespace IzzyBlazor;

/// <summary>The filters that are set, named after the count in the line under a filter row or a grid's toolbar.</summary>
internal static class FilterNames
{
    /// <summary>"In review · Waiting over 3 days", led by "· " after a count (filter-sheet.css puts a space before it).</summary>
    public static string Line(IEnumerable<string> names, bool afterCount) =>
        (afterCount ? "· " : "") + string.Join(" · ", names);
}
