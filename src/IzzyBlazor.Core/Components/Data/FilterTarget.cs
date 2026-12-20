namespace IzzyBlazor;

/// <summary>
/// What a Table, DataGrid or TreeList tells the filter controls above it (a <see cref="FilterForm"/>
/// whose <c>For</c> names it): which column a control's <c>Name</c> means, what the column accepts,
/// and the condition on it now. The controls share the column's condition, never its header's parts:
/// each draws what suits it and writes the column's own keys in the address.
/// </summary>
internal interface IFilterTarget
{
    /// <summary>The column a control's name means, by its key, when it understands a filter; null otherwise.</summary>
    FilterColumnInfo? FilterColumn(string name);

    /// <summary>Whether its columns are in, so <see cref="FilterColumn"/> can answer.</summary>
    bool FilterColumnsReady { get; }

    /// <summary>The key of its search across columns (<c>search</c>), for a search box with no name.</summary>
    string SearchKey { get; }
}

/// <summary>
/// A column as a filter control sees it.
/// </summary>
/// <param name="QueryKey">Its first key in the address, such as <c>f-status</c>: the value's.</param>
/// <param name="QueryKeys">Every key its filter uses (<c>-op</c>, <c>-to</c> and the like), to register, clear and carry.</param>
/// <param name="Kind">The kind of value it filters.</param>
/// <param name="Operators">The operators it allows, its default first.</param>
/// <param name="Choices">Its values to choose from, for an enum or a boolean; empty otherwise.</param>
/// <param name="Title">Its title, which names the control.</param>
/// <param name="Current">Its condition now (empty when it has none).</param>
/// <param name="Summary">What the condition says, such as "Lead, Customer"; null when there's none.</param>
internal sealed record FilterColumnInfo(
    string QueryKey,
    IReadOnlyList<string> QueryKeys,
    ColumnFilterKind Kind,
    IReadOnlyList<FilterOperator> Operators,
    IReadOnlyList<(string Value, string Text)> Choices,
    string Title,
    ColumnFilterValue Current,
    string? Summary)
{
    /// <summary>The operator the address means when it names none.</summary>
    public FilterOperator DefaultOperator => Operators.Count > 0 ? Operators[0] : FilterOperator.Equals;

    /// <summary>The key a non-default operator goes in.</summary>
    public string OperatorKey => $"{QueryKey}-op";
}

/// <summary>
/// A DataGrid or TreeList that draws a <see cref="FilterForm"/> around its toolbar, for the filter
/// controls in its <c>ToolbarContent</c>: the form filters it, and draws again when it does.
/// </summary>
internal sealed class FilterFormHost(IFilterTarget target, IDataGridToolbar grid)
{
    public IFilterTarget Target { get; } = target;

    public IDataGridToolbar Grid { get; } = grid;

    /// <summary>The form's redraw, which the grid calls when it draws (its columns, sorts and count).</summary>
    public Action? Redraw { get; set; }

    /// <summary>
    /// What the form's fields have set, once they've joined: with no rows, the grid says nothing matches
    /// rather than that there's no data, and gives one way back.
    /// </summary>
    public FormFilters Set { get; private set; } = FormFilters.None;

    /// <summary>The grid's redraw, for when <see cref="Set"/> changes.</summary>
    public Action? GridRedraw { get; set; }

    /// <summary>The form reports what's set; the grid draws again when that changes.</summary>
    public void Report(FormFilters set)
    {
        if (set != Set)
        {
            Set = set;
            GridRedraw?.Invoke();
        }
    }
}

/// <summary>What a grid's toolbar form has set.</summary>
/// <param name="Search">Its search has words.</param>
/// <param name="Others">A filter other than the search is set.</param>
/// <param name="ClearHref">The address with none of them, back to the first page.</param>
internal sealed record FormFilters(bool Search, bool Others, string? ClearHref)
{
    public static readonly FormFilters None = new(false, false, null);

    public bool Any => Search || Others;
}
