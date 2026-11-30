using System.Data.Common;

namespace IzzyBlazor.Dapper;

/// <summary>
/// A query a grid can filter, search, sort and page: its columns (<see cref="Select"/>), its tables
/// (<see cref="From"/>, with any joins), and the column each property is read from
/// (<see cref="Columns"/>). <see cref="On"/> gives it as an <see cref="IQueryable{T}"/> whose
/// <c>Where</c>, <c>OrderBy</c>, <c>Skip</c>, <c>Take</c> and <c>Count</c> become parameterized SQL,
/// so a <see cref="DataRequest{TItem}"/> applies to it as it does to EF Core.
/// </summary>
/// <example><code>
/// static readonly SqlTable&lt;Order&gt; Orders = new(
///     """o."OrderId" AS "OrderId", o."ShipName" AS "ShipName", c."CustomerId" AS "CustomerId", c."CompanyName" AS "CompanyName" """,
///     """"Orders" AS o LEFT JOIN "Customers" AS c ON c."CustomerId" = o."CustomerId" """)
/// {
///     Columns = new() { ["OrderId"] = "o.\"OrderId\"", ["ShipName"] = "o.\"ShipName\"", ["Customer.CompanyName"] = "c.\"CompanyName\"" },
///     Key = "o.\"OrderId\"",
/// };
/// </code></example>
/// <typeparam name="TItem">The record each row is read into.</typeparam>
/// <param name="select">The columns, each aliased to its property's name in double quotes, which all three databases take and which keeps a name like Left or Key from being a keyword (Dapper matches by name): what follows <c>SELECT</c>.</param>
/// <param name="from">The tables and joins: what follows <c>FROM</c>.</param>
public sealed class SqlTable<TItem>(string select, string from)
{
    /// <summary>What follows <c>SELECT</c>.</summary>
    public string Select { get; } = select;

    /// <summary>What follows <c>FROM</c>.</summary>
    public string From { get; } = from;

    /// <summary>
    /// Each property's column, by its path from the record (<c>"Total"</c>, <c>"Customer.CompanyName"</c>,
    /// ignoring case). A filter or sort on a property not here is refused rather than guessed.
    /// </summary>
    public Dictionary<string, string> Columns { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The key's column, which orders a page the request doesn't sort (SQL Server can't page without
    /// an order) and breaks ties in one it does, so rows don't move between pages.
    /// </summary>
    public string? Key { get; init; }

    /// <summary>
    /// For rows read with what they link to (a join): the types each row is split into, in the order
    /// their columns come, with <see cref="Map"/> and <see cref="SplitOn"/>. Dapper's multi-mapping.
    /// </summary>
    public Type[]? Types { get; init; }

    /// <summary>Puts a row's parts together: <c>r =&gt; { var o = (Order)r[0]; o.Customer = (Customer)r[1]; return o; }</c>.</summary>
    public Func<object[], TItem>? Map { get; init; }

    /// <summary>The column each part after the first starts at, comma-separated (Dapper's <c>splitOn</c>).</summary>
    public string SplitOn { get; init; } = "Id";

    /// <summary>The rows on this connection, as a query to filter, sort and page.</summary>
    public IQueryable<TItem> On(DbConnection connection) => new SqlQuery<TItem>(new SqlQueryProvider<TItem>(this, connection));
}
