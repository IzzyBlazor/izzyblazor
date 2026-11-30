using System.Collections;
using System.Data.Common;
using System.Linq.Expressions;
using Dapper;

namespace IzzyBlazor.Dapper;

/// <summary>A <see cref="SqlTable{TItem}"/> on a connection, with the calls composed on it so far.</summary>
internal sealed class SqlQuery<TItem> : IOrderedQueryable<TItem>, IAsyncEnumerable<TItem>
{
    private readonly SqlQueryProvider<TItem> _provider;

    public SqlQuery(SqlQueryProvider<TItem> provider)
    {
        _provider = provider;
        Expression = Expression.Constant(this);
    }

    public SqlQuery(SqlQueryProvider<TItem> provider, Expression expression)
    {
        _provider = provider;
        Expression = expression;
    }

    public Type ElementType => typeof(TItem);

    public Expression Expression { get; }

    public IQueryProvider Provider => _provider;

    public IEnumerator<TItem> GetEnumerator() => _provider.List(Expression).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public async IAsyncEnumerator<TItem> GetAsyncEnumerator(CancellationToken cancellationToken = default)
    {
        foreach (var item in await _provider.ListAsync(Expression, cancellationToken))
        {
            yield return item;
        }
    }
}

/// <summary>
/// Rows of a <see cref="SqlQuery{TItem}"/> projected on the client: a <c>Select</c> after the
/// filters, sort and page (an export's columns). The SQL reads whole rows.
/// </summary>
internal sealed class ProjectedQuery<TItem, TResult>(SqlQueryProvider<TItem> provider, Expression source, Func<TItem, TResult> selector, Expression expression)
    : IQueryable<TResult>, IAsyncEnumerable<TResult>
{
    public Type ElementType => typeof(TResult);

    public Expression Expression { get; } = expression;

    public IQueryProvider Provider => throw new NotSupportedException("A Select on a SqlTable runs on the client, after the SQL: compose Where, OrderBy, Skip and Take before it.");

    public IEnumerator<TResult> GetEnumerator() => provider.List(source).Select(selector).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public async IAsyncEnumerator<TResult> GetAsyncEnumerator(CancellationToken cancellationToken = default)
    {
        foreach (var item in await provider.ListAsync(source, cancellationToken))
        {
            yield return selector(item);
        }
    }
}

/// <summary>Turns the calls composed on a <see cref="SqlTable{TItem}"/> into SQL and runs it with Dapper.</summary>
internal sealed class SqlQueryProvider<TItem>(SqlTable<TItem> table, DbConnection connection) : IQueryProvider
{
    public SqlTable<TItem> Table { get; } = table;

    public DbConnection Connection { get; } = connection;

    public SqlDialect Dialect { get; } = SqlDialects.Of(connection);

    public IQueryable CreateQuery(Expression expression) =>
        throw new NotSupportedException("Compose a SqlTable's query with the generic Queryable methods.");

    public IQueryable<TElement> CreateQuery<TElement>(Expression expression)
    {
        if (typeof(TElement) == typeof(TItem))
        {
            return (IQueryable<TElement>)(object)new SqlQuery<TItem>(this, expression);
        }

        // A Select at the end: the rows are read whole, then projected.
        if (expression is MethodCallExpression { Method.Name: nameof(Queryable.Select) } call
            && call.Arguments.Count == 2 && SqlExpressions.StripQuotes(call.Arguments[1]) is LambdaExpression { Parameters.Count: 1 } lambda)
        {
            var selector = (Func<TItem, TElement>)lambda.Compile();
            return new ProjectedQuery<TItem, TElement>(this, call.Arguments[0], selector, expression);
        }

        throw new NotSupportedException($"A SqlTable's query takes Where, OrderBy, ThenBy, Skip, Take, Count and a final Select, not {(expression as MethodCallExpression)?.Method.Name ?? expression.NodeType.ToString()}.");
    }

    public object? Execute(Expression expression) => throw new NotSupportedException("Use the generic Execute.");

    public TResult Execute<TResult>(Expression expression)
    {
        if (expression is MethodCallExpression { Method.Name: nameof(Queryable.Count) or nameof(Queryable.LongCount), Arguments.Count: 1 } call)
        {
            var command = Command(call.Arguments[0], count: true);
            var count = Connection.ExecuteScalar<long>(command.Sql, command.Parameters);
            return (TResult)Convert.ChangeType(count, typeof(TResult));
        }

        throw new NotSupportedException($"A SqlTable's query runs Count and LongCount, or is listed; not {(expression as MethodCallExpression)?.Method.Name ?? expression.NodeType.ToString()}.");
    }

    public IEnumerable<TItem> List(Expression expression)
    {
        var command = Command(expression, count: false);
        return Table.Types is { } types
            ? Connection.Query(command.Sql, types, MapOrThrow(), command.Parameters, splitOn: Table.SplitOn)
            : Connection.Query<TItem>(command.Sql, command.Parameters);
    }

    public async Task<List<TItem>> ListAsync(Expression expression, CancellationToken cancellationToken)
    {
        var command = Command(expression, count: false);
        var rows = Table.Types is { } types
            // Dapper's multi-mapping by types takes no cancellation token.
            ? await Connection.QueryAsync(command.Sql, types, MapOrThrow(), command.Parameters, splitOn: Table.SplitOn)
            : await Connection.QueryAsync<TItem>(new CommandDefinition(command.Sql, command.Parameters, cancellationToken: cancellationToken));
        return rows.AsList();
    }

    public async Task<int> CountAsync(Expression expression, CancellationToken cancellationToken)
    {
        var command = Command(expression, count: true);
        return checked((int)await Connection.ExecuteScalarAsync<long>(new CommandDefinition(command.Sql, command.Parameters, cancellationToken: cancellationToken)));
    }

    private Func<object[], TItem> MapOrThrow() =>
        Table.Map ?? throw new InvalidOperationException($"The SqlTable<{typeof(TItem).Name}> has Types but no Map to put a row's parts together.");

    // The SQL of the calls composed on the table: its filters, order and page.
    internal SqlCommandText Command(Expression expression, bool count)
    {
        var calls = SqlCalls.Read(expression);
        var writer = new SqlWriter(Dialect, Table.Columns, typeof(TItem));
        var conditions = calls.Where.Select(writer.Predicate).ToList();
        if (calls.Take == 0)
        {
            // An empty page (SQL Server can't FETCH NEXT 0).
            conditions.Add("1=0");
        }

        var where = conditions.Count == 0 ? "" : " WHERE " + string.Join(" AND ", conditions);
        var paged = calls.Skip is not null || calls.Take is not null;
        if (count && !paged)
        {
            return new($"SELECT COUNT(*) FROM {Table.From}{where}", writer.Parameters);
        }

        // Each column once, at its first place: SQL Server refuses a column twice in ORDER BY, though a later sort
        // by the same column (or the key below, after a sort by the key) changes nothing.
        var order = calls.Order.Select(o => (Column: writer.Order(o.Key), o.Descending)).DistinctBy(o => o.Column).ToList();
        // A page needs a stable order: the key, last.
        if (paged && Table.Key is { } key && order.All(o => o.Column != key))
        {
            order.Add((key, false));
        }

        var sql = $"SELECT {Table.Select} FROM {Table.From}{where}";
        if (order.Count > 0)
        {
            sql += " ORDER BY " + string.Join(", ", order.Select(o => o.Column + (o.Descending ? " DESC" : "")));
        }

        if (paged)
        {
            sql += writer.Page(calls.Skip ?? 0, calls.Take, ordered: order.Count > 0);
        }

        return new(count ? $"SELECT COUNT(*) FROM ({sql}) AS q" : sql, writer.Parameters);
    }
}

internal sealed record SqlCommandText(string Sql, DynamicParameters Parameters);

/// <summary>The Queryable calls on a table, read from the outside in.</summary>
internal sealed class SqlCalls
{
    public List<LambdaExpression> Where { get; } = [];

    public List<(LambdaExpression Key, bool Descending)> Order { get; } = [];

    public int? Skip { get; private set; }

    public int? Take { get; private set; }

    public static SqlCalls Read(Expression expression)
    {
        var calls = new SqlCalls();
        calls.Add(expression);
        return calls;
    }

    private void Add(Expression expression)
    {
        if (expression is ConstantExpression)
        {
            return;
        }

        if (expression is not MethodCallExpression call || call.Method.DeclaringType != typeof(Queryable))
        {
            throw new NotSupportedException($"A SqlTable's query takes Queryable's Where, OrderBy, ThenBy, Skip and Take, not {expression}.");
        }

        Add(call.Arguments[0]);
        var argument = call.Arguments.Count > 1 ? SqlExpressions.StripQuotes(call.Arguments[1]) : null;
        switch (call.Method.Name)
        {
            case nameof(Queryable.Where) when argument is LambdaExpression { Parameters.Count: 1 } predicate:
                if (Skip is not null || Take is not null)
                {
                    throw new NotSupportedException("A SqlTable's query filters before it pages: Where after Skip or Take isn't written as SQL.");
                }

                Where.Add(predicate);
                break;
            case nameof(Queryable.OrderBy) or nameof(Queryable.OrderByDescending) when argument is LambdaExpression key:
                Order.Clear();
                Order.Add((key, call.Method.Name == nameof(Queryable.OrderByDescending)));
                break;
            case nameof(Queryable.ThenBy) or nameof(Queryable.ThenByDescending) when argument is LambdaExpression key:
                Order.Add((key, call.Method.Name == nameof(Queryable.ThenByDescending)));
                break;
            case nameof(Queryable.Skip):
                if (Take is not null)
                {
                    throw new NotSupportedException("A SqlTable's query skips before it takes.");
                }

                Skip = (Skip ?? 0) + Math.Max(0, (int)SqlExpressions.Evaluate(argument!)!);
                break;
            case nameof(Queryable.Take):
                var take = Math.Max(0, (int)SqlExpressions.Evaluate(argument!)!);
                Take = Take is { } before ? Math.Min(before, take) : take;
                break;
            default:
                throw new NotSupportedException($"A SqlTable's query takes Where, OrderBy, ThenBy, Skip and Take, not {call.Method.Name}.");
        }
    }
}

/// <summary>Count and list a <see cref="SqlTable{TItem}"/>'s query without blocking, as EF Core's methods do.</summary>
public static class SqlQueryableExtensions
{
    /// <summary>How many rows the query's filters keep (or its page has), as one <c>SELECT COUNT(*)</c>.</summary>
    /// <exception cref="ArgumentException">The query isn't from <see cref="SqlTable{TItem}.On"/>.</exception>
    public static Task<int> CountAsync<TItem>(this IQueryable<TItem> query, CancellationToken cancellationToken = default) =>
        ProviderOf(query).CountAsync(query.Expression, cancellationToken);

    /// <summary>The query's rows.</summary>
    /// <exception cref="ArgumentException">The query isn't from <see cref="SqlTable{TItem}.On"/>.</exception>
    public static Task<List<TItem>> ToListAsync<TItem>(this IQueryable<TItem> query, CancellationToken cancellationToken = default) =>
        ProviderOf(query).ListAsync(query.Expression, cancellationToken);

    /// <summary>The SQL the query runs, for a log or a test.</summary>
    public static string ToSql<TItem>(this IQueryable<TItem> query) => ProviderOf(query).Command(query.Expression, count: false).Sql;

    private static SqlQueryProvider<TItem> ProviderOf<TItem>(IQueryable<TItem> query) =>
        query.Provider as SqlQueryProvider<TItem> ?? throw new ArgumentException("This query isn't from a SqlTable: call SqlTable.On(connection).", nameof(query));
}

/// <summary>Helpers for reading expressions.</summary>
internal static class SqlExpressions
{
    public static Expression StripQuotes(Expression expression)
    {
        while (expression.NodeType == ExpressionType.Quote)
        {
            expression = ((UnaryExpression)expression).Operand;
        }

        return expression;
    }

    /// <summary>The value of an expression that reads no row: a constant, a captured variable, a call on them.</summary>
    public static object? Evaluate(Expression expression) => expression switch
    {
        ConstantExpression c => c.Value,
        MemberExpression { Expression: null or ConstantExpression } m when m.Member is System.Reflection.FieldInfo f => f.GetValue((m.Expression as ConstantExpression)?.Value),
        _ => Expression.Lambda<Func<object?>>(Expression.Convert(expression, typeof(object))).Compile(preferInterpretation: true)(),
    };
}
