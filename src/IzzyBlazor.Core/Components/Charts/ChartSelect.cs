using Microsoft.AspNetCore.Components;

namespace IzzyBlazor;

/// <summary>
/// A chart's selected items (bars, slices, stages, tiles), from the page's address: which items they are, and each item's link.
/// <c>Any</c> is false when the address names none of the chart's items, and nothing fades.
/// </summary>
internal sealed record ChartSelection(bool[] On, bool Any, IReadOnlyList<string?> Hrefs, string Said)
{
    /// <summary>Whether an item fades: another is selected.</summary>
    public bool Faded(int item) => Any && item >= 0 && item < On.Length && !On[item];

    /// <summary>The class an item's mark fades with, after a space, or nothing.</summary>
    public string FadedClass(int item) => Faded(item) ? " ib-chart-faded" : "";

    /// <summary>
    /// What a chart's script knows its selection by, to put the focus back after a selection by the
    /// keys: the key and the chart's id, as charts can share a key.
    /// </summary>
    public static string ScriptKey(string key, IReadOnlyDictionary<string, object>? attributes) =>
        PartLinks.IdOf(attributes) is { Length: > 0 } id ? $"{key} {id}" : key;

    /// <summary>A chart's items select or drill down, not both.</summary>
    public static void Check(string chart, string? select, bool drills)
    {
        if (drills && !string.IsNullOrEmpty(select))
        {
            throw new InvalidOperationException($"A {chart} selects or drills down, not both: leave out Select or the ChartDrillLevels.");
        }
    }

    /// <summary>
    /// Reads the selection from <paramref name="key"/>'s values. An item's link selects it alone, or
    /// clears the key when it's the only one selected. The key can be a grid's filter
    /// (<c>f-status</c>): its operator and other parts go with it, and the grid goes to page 1.
    /// </summary>
    public static ChartSelection Of(NavigationManager navigation, string key, IReadOnlyList<object?> arguments, IReadOnlyList<string> texts, IReadOnlyDictionary<string, object>? attributes, IzzyText text)
    {
        // Another operator ("is not", "starts with") doesn't name the items themselves.
        var op = ChartDrill.PathOf(navigation, $"{key}-op").FirstOrDefault();
        var chosen = string.IsNullOrEmpty(op) || ColumnFilter.OperatorOf(op) is FilterOperator.Equals or FilterOperator.In
            ? ChartDrill.PathOf(navigation, key).Where(v => v.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : [];
        var keys = arguments.Select(ChartDrillKey.Of).ToArray();
        var on = keys.Select(k => k.Length > 0 && chosen.Contains(k)).ToArray();
        var alone = keys.Where((_, i) => on[i]).Distinct().Count() == 1;

        var changes = new Dictionary<string, object?> { [$"{key}-op"] = null, [$"{key}-to"] = null, [$"{key}-blank"] = null, [$"{key}-none"] = null };
        // A grid's filter key is its QueryPrefix, then "f-" and the column's.
        if (key.StartsWith("f-", StringComparison.Ordinal) || key.Contains("-f-", StringComparison.Ordinal))
        {
            var prefix = key[..(key.StartsWith("f-", StringComparison.Ordinal) ? 0 : key.IndexOf("-f-", StringComparison.Ordinal) + 1)];
            changes[$"{prefix}page"] = null;
            changes[$"{prefix}cursor"] = null;
        }

        var anchor = PartLinks.IdOf(attributes);
        var hrefs = keys.Select((k, i) => k.Length == 0 ? null : ChartDrill.Href(navigation, key, on[i] && alone ? [] : [k], anchor, changes)).ToArray();
        var names = texts.Where((_, i) => i < on.Length && on[i]).Distinct().ToArray();
        var said = names.Length > 0 ? string.Format(System.Globalization.CultureInfo.CurrentCulture, text.ChartSelected, string.Join(", ", names)) : text.ChartSelectionCleared;
        return new ChartSelection(on, names.Length > 0, hrefs, said);
    }
}
