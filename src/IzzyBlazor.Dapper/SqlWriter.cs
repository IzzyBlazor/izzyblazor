using System.Collections;
using System.Linq.Expressions;
using System.Reflection;
using Dapper;

namespace IzzyBlazor.Dapper;

/// <summary>
/// Writes the lambdas composed on a <see cref="SqlTable{TItem}"/> as SQL. It reads the expressions
/// IzzyBlazor's filters, search and sort build (and the ones a store writes): and, or, not,
/// comparisons, <c>ToLower</c>, <c>Contains</c>, <c>StartsWith</c>, <c>EndsWith</c>, a list's
/// <c>Contains</c>, <c>HasValue</c>, a <c>DateTimeOffset</c>'s <c>Date</c>, and properties by their
/// column. Every value is a parameter. A comparison on a column that can be null keeps C#'s meaning:
/// it's false, never unknown, so a <c>not</c> around it keeps the rows C# would.
/// </summary>
internal sealed class SqlWriter(SqlDialect dialect, IReadOnlyDictionary<string, string> columns, Type itemType)
{
    private static readonly MethodInfo[] StringMatches =
    [
        typeof(string).GetMethod(nameof(string.Contains), [typeof(string)])!,
        typeof(string).GetMethod(nameof(string.StartsWith), [typeof(string)])!,
        typeof(string).GetMethod(nameof(string.EndsWith), [typeof(string)])!,
    ];

    private ParameterExpression? _row;
    private int _next;

    /// <summary>The values the SQL names, as <c>@p0</c>, <c>@p1</c>, ….</summary>
    public DynamicParameters Parameters { get; } = new();

    /// <summary>A <c>Where</c> lambda as a condition.</summary>
    public string Predicate(LambdaExpression lambda)
    {
        _row = lambda.Parameters[0];
        return Condition(lambda.Body);
    }

    /// <summary>An <c>OrderBy</c> lambda as what to order by.</summary>
    public string Order(LambdaExpression lambda)
    {
        _row = lambda.Parameters[0];
        var value = Value(lambda.Body);
        return IsDecimal(lambda.Body.Type) && dialect == SqlDialect.Sqlite ? $"CAST({value} AS REAL)" : value;
    }

    /// <summary>The page after the order: <c>LIMIT … OFFSET …</c>, or SQL Server's <c>OFFSET … FETCH</c>.</summary>
    public string Page(int skip, int? take, bool ordered) => dialect switch
    {
        SqlDialect.SqlServer => (ordered ? "" : " ORDER BY (SELECT NULL)") + $" OFFSET {Add(skip)} ROWS" + (take is { } t ? $" FETCH NEXT {Add(t)} ROWS ONLY" : ""),
        SqlDialect.Sqlite => $" LIMIT {Add(take ?? -1)} OFFSET {Add(skip)}",
        _ => (take is { } n ? $" LIMIT {Add(n)}" : "") + $" OFFSET {Add(skip)}",
    };

    private string Add(object? value)
    {
        var name = "p" + _next++;
        Parameters.Add(name, value);
        return "@" + name;
    }

    private string Condition(Expression e)
    {
        if (!ReadsRow(e))
        {
            return Evaluate(e) is true ? "1=1" : "1=0";
        }

        switch (e)
        {
            case BinaryExpression { NodeType: ExpressionType.AndAlso or ExpressionType.And } b when b.Type == typeof(bool):
                return $"({Condition(b.Left)} AND {Condition(b.Right)})";
            case BinaryExpression { NodeType: ExpressionType.OrElse or ExpressionType.Or } b when b.Type == typeof(bool):
                return $"({Condition(b.Left)} OR {Condition(b.Right)})";
            case UnaryExpression { NodeType: ExpressionType.Not } n when n.Type == typeof(bool):
                return $"NOT ({Condition(n.Operand)})";
            case BinaryExpression { NodeType: ExpressionType.Equal or ExpressionType.NotEqual or ExpressionType.LessThan or ExpressionType.LessThanOrEqual or ExpressionType.GreaterThan or ExpressionType.GreaterThanOrEqual } b:
                return Compare(b);
            case MethodCallExpression call:
                return Call(call);
            case MemberExpression { Member.Name: nameof(Nullable<int>.HasValue), Expression: { } inner } when Nullable.GetUnderlyingType(inner.Type) is not null:
                return $"{Value(inner)} IS NOT NULL";
            default:
                if (Strip(e).Type == typeof(bool) || Strip(e).Type == typeof(bool?))
                {
                    // A bool column on its own: x => x.Active.
                    var value = Value(e);
                    return $"({value} = {Add(true)} AND {value} IS NOT NULL)";
                }

                throw Unsupported(e);
        }
    }

    // a op b, with what C# means when a column is null: no comparison holds but !=, and null == null.
    private string Compare(BinaryExpression b)
    {
        var (leftRow, rightRow) = (ReadsRow(b.Left), ReadsRow(b.Right));
        if (!rightRow && Evaluate(b.Right) is null)
        {
            return Null(b.NodeType, b.Left);
        }

        if (!leftRow && Evaluate(b.Left) is null)
        {
            return Null(b.NodeType, b.Right);
        }

        var decimals = dialect == SqlDialect.Sqlite && (IsDecimal(Strip(b.Left).Type) || IsDecimal(Strip(b.Right).Type));
        string Side(Expression side, bool row)
        {
            var sql = row ? Value(side) : Add(Evaluate(side));
            // SQLite keeps a decimal as text (EF Core does) or a number: compared as numbers either way.
            return decimals ? $"CAST({sql} AS REAL)" : sql;
        }

        var (left, right) = (Side(b.Left, leftRow), Side(b.Right, rightRow));
        var nullable = new List<string>();
        if (leftRow && CanBeNull(b.Left))
        {
            nullable.Add(left);
        }

        if (rightRow && CanBeNull(b.Right))
        {
            nullable.Add(right);
        }

        string Holds(string op)
        {
            var core = $"{left} {op} {right}";
            return nullable.Count == 0 ? core : $"({core} AND {string.Join(" AND ", nullable.Select(n => $"{n} IS NOT NULL"))})";
        }

        var equal = nullable.Count == 2 ? $"({Holds("=")} OR ({left} IS NULL AND {right} IS NULL))" : Holds("=");
        return b.NodeType switch
        {
            ExpressionType.Equal => equal,
            ExpressionType.NotEqual => $"NOT {equal}",
            ExpressionType.LessThan => Holds("<"),
            ExpressionType.LessThanOrEqual => Holds("<="),
            ExpressionType.GreaterThan => Holds(">"),
            _ => Holds(">="),
        };
    }

    // A comparison with null: only == and != can hold.
    private string Null(ExpressionType op, Expression row) => op switch
    {
        ExpressionType.Equal => $"{Value(row)} IS NULL",
        ExpressionType.NotEqual => $"{Value(row)} IS NOT NULL",
        _ => "1=0",
    };

    private string Call(MethodCallExpression call)
    {
        // text.Contains("a"), StartsWith, EndsWith: the value is matched as written, wildcards and all.
        if (call.Object is { } text && StringMatches.Contains(call.Method))
        {
            if (Evaluate(call.Arguments[0]) is not string value)
            {
                return "1=0";
            }

            var o = Value(text);
            if (value.Length == 0)
            {
                return $"{o} IS NOT NULL";
            }

            if (dialect == SqlDialect.Sqlite)
            {
                // SQLite's LIKE ignores case (ASCII only) and has no way to match case: instr and substr do.
                var p = Add(value);
                return call.Method.Name switch
                {
                    nameof(string.Contains) => $"instr({o}, {p}) > 0",
                    nameof(string.StartsWith) => $"substr({o}, 1, length({p})) = {p}",
                    _ => $"substr({o}, -length({p})) = {p}",
                };
            }

            var escaped = value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[");
            var pattern = call.Method.Name switch
            {
                nameof(string.Contains) => "%" + escaped + "%",
                nameof(string.StartsWith) => escaped + "%",
                _ => "%" + escaped,
            };
            return $"{o} LIKE {Add(pattern)} ESCAPE '\\'";
        }

        // values.Contains(x), as Enumerable's or a list's own.
        if (call.Method.Name == nameof(Enumerable.Contains))
        {
            var (list, item) = call.Object is null && call.Arguments.Count == 2 ? (call.Arguments[0], call.Arguments[1])
                : call.Object is not null && call.Arguments.Count == 1 ? (call.Object, call.Arguments[0])
                : (null, null);
            if (list is not null && item is not null && !ReadsRow(list) && ReadsRow(item))
            {
                return In((Evaluate(list) as IEnumerable)?.Cast<object?>() ?? [], item);
            }
        }

        if (call.Method.DeclaringType == typeof(string) && call.Method.Name == nameof(string.IsNullOrEmpty))
        {
            var o = Value(call.Arguments[0]);
            return $"({o} IS NULL OR {o} = {Add("")})";
        }

        throw Unsupported(call);
    }

    private string In(IEnumerable<object?> values, Expression item)
    {
        var all = values.ToList();
        var withNull = all.Any(v => v is null);
        var some = all.Where(v => v is not null).Distinct().ToList();
        var o = Value(item);
        if (some.Count == 0)
        {
            return withNull ? $"{o} IS NULL" : "1=0";
        }

        var test = $"{o} IN ({string.Join(", ", some.Select(Add))})";
        if (CanBeNull(item))
        {
            test = $"({test} AND {o} IS NOT NULL)";
        }

        return withNull ? $"({test} OR {o} IS NULL)" : test;
    }

    // A value: a column, a parameter, or a function of them.
    private string Value(Expression e)
    {
        if (!ReadsRow(e))
        {
            return Add(Evaluate(e));
        }

        e = Strip(e);
        switch (e)
        {
            case MemberExpression { Member.Name: nameof(Nullable<int>.Value), Expression: { } inner } when Nullable.GetUnderlyingType(inner.Type) is not null:
                return Value(inner);
            case MemberExpression { Member.Name: nameof(DateTimeOffset.Date), Expression: { } inner } when Strip(inner).Type == typeof(DateTimeOffset) || Strip(inner).Type == typeof(DateTimeOffset?):
                return DateOf(Value(inner));
            case MemberExpression m:
                return Column(m);
            case MethodCallExpression { Method.Name: nameof(string.ToLower) or nameof(string.ToLowerInvariant), Object: { } text, Arguments.Count: 0 }:
                return $"LOWER({Value(text)})";
            case MethodCallExpression { Method.Name: nameof(string.ToUpper) or nameof(string.ToUpperInvariant), Object: { } text, Arguments.Count: 0 }:
                return $"UPPER({Value(text)})";
            case BinaryExpression { NodeType: ExpressionType.Coalesce } c:
                return $"COALESCE({Value(c.Left)}, {Value(c.Right)})";
            default:
                throw Unsupported(e);
        }
    }

    // A property's column, by its path from the row.
    private string Column(MemberExpression member)
    {
        var path = new List<string>();
        Expression? at = member;
        while (Strip(at!) is MemberExpression m)
        {
            path.Insert(0, m.Member.Name);
            at = m.Expression;
        }

        if (at is null || Strip(at) != _row)
        {
            throw Unsupported(member);
        }

        var key = string.Join(".", path);
        return columns.TryGetValue(key, out var column) ? column
            : throw new NotSupportedException($"{itemType.Name}.{key} has no column in its SqlTable's Columns, so a filter or sort on it can't be written as SQL.");
    }

    // The day on an offset's own clock, as a DateTime at midnight is written.
    private string DateOf(string value) => dialect switch
    {
        // Microsoft.Data.Sqlite writes offsets as "2026-11-30 09:00:00+02:00" and DateTimes as "2026-11-30 00:00:00".
        SqlDialect.Sqlite => $"(substr({value}, 1, 10) || ' 00:00:00')",
        _ => $"CAST({value} AS date)",
    };

    // Through a nullable, or a link that a LEFT JOIN may leave empty.
    private static bool CanBeNull(Expression e)
    {
        var inner = Strip(e);
        if (!inner.Type.IsValueType || Nullable.GetUnderlyingType(inner.Type) is not null)
        {
            return true;
        }

        return inner is MemberExpression { Expression: { } owner } && Strip(owner) is MemberExpression;
    }

    private static bool IsDecimal(Type type) => (Nullable.GetUnderlyingType(type) ?? type) == typeof(decimal);

    private static Expression Strip(Expression e)
    {
        while (e is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked or ExpressionType.TypeAs } u)
        {
            e = u.Operand;
        }

        return e;
    }

    private bool ReadsRow(Expression e) => new RowFinder(_row).Finds(e);

    private static object? Evaluate(Expression e) => SqlExpressions.Evaluate(e);

    private NotSupportedException Unsupported(Expression e) =>
        new($"{e} on {itemType.Name} can't be written as SQL. A SqlTable's filters take comparisons, and, or, not, Contains, StartsWith, EndsWith, ToLower, a list's Contains and properties in its Columns.");

    private sealed class RowFinder(ParameterExpression? row) : ExpressionVisitor
    {
        private bool _found;

        public bool Finds(Expression e)
        {
            Visit(e);
            return _found;
        }

        public override Expression? Visit(Expression? node) => _found ? node : base.Visit(node);

        protected override Expression VisitParameter(ParameterExpression node)
        {
            _found |= node == row;
            return node;
        }
    }
}
