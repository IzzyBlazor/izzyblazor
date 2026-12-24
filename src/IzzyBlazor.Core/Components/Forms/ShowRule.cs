using System.Collections;
using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Components.Forms;

namespace IzzyBlazor;

/// <summary>
/// A condition on a field's answer, for <see cref="ShowIf{TValue}.Or"/>:
/// <c>ShowRule.When(() =&gt; Input.Rush).Is(true)</c>. Add another field with <see cref="Or"/>; the rule holds when any
/// of its conditions does.
/// </summary>
public sealed class ShowRule
{
    internal ShowRule(IReadOnlyList<ShowTest> tests) => Tests = tests;

    internal IReadOnlyList<ShowTest> Tests { get; }

    /// <summary>Starts a rule about a field, as the form binds it: <c>() =&gt; Input.Amount</c>.</summary>
    public static ShowRuleField When<T>(Expression<Func<T>> field) => new([], new ShowTest(field));

    /// <summary>Adds another field: the rule holds when its condition does, too.</summary>
    public ShowRuleField Or<T>(Expression<Func<T>> field) => new(Tests, new ShowTest(field));

    internal bool Holds(EditContext? context) => Tests.Any(t => t.Holds(context));

    // As the page's script reads it (show-if.ts): it shows when every condition of any one test holds.
    internal string ToJson(FieldRepeaterRow? row) => new JsonArray([.. Tests.Select(t => (JsonNode?)t.ToJson(row))]).ToJsonString();
}

/// <summary>A field in a <see cref="ShowRule"/>, waiting for the answers it holds for.</summary>
public sealed class ShowRuleField
{
    private readonly IReadOnlyList<ShowTest> _before;

    internal ShowRuleField(IReadOnlyList<ShowTest> before, ShowTest test) => (_before, Test) = (before, test);

    internal ShowTest Test { get; }

    /// <summary>Holds for this answer. For a field with several answers, when this is one of them.</summary>
    public ShowRule Is(object value) => Rule(t => t.AddAny("in", [value]));

    /// <summary>Holds for any other answer, and for none.</summary>
    public ShowRule IsNot(object value) => Rule(t => t.AddAny("not", [value]));

    /// <summary>Holds for any of these answers.</summary>
    public ShowRule In(params IEnumerable<object> values) => Rule(t => t.AddAny("in", values));

    /// <summary>Holds for an answer that's none of these, and for no answer.</summary>
    public ShowRule NotIn(params IEnumerable<object> values) => Rule(t => t.AddAny("not", values));

    /// <summary>Holds for an answer over this number, or after this date or time.</summary>
    public ShowRule MoreThan(object value) => Rule(t => t.Add("more", value));

    /// <summary>Holds for an answer under this number, or before this date or time.</summary>
    public ShowRule LessThan(object value) => Rule(t => t.Add("less", value));

    /// <summary>Holds once the field has any answer.</summary>
    public ShowRule IsSet() => Rule(t => t.AddSet(true));

    /// <summary>Holds while the field has no answer.</summary>
    public ShowRule IsNotSet() => Rule(t => t.AddSet(false));

    private ShowRule Rule(Action<ShowTest> add)
    {
        add(Test);
        return new([.. _before, Test]);
    }
}

/// <summary>A field and the conditions its answer must meet, all of them. Values are kept as the field posts them.</summary>
internal sealed class ShowTest
{
    private enum Kind { Text, Number, Date, DateTime, Time, Bool, Offset, Range }

    private readonly LambdaExpression _field;
    private readonly Kind _kind;

    public ShowTest(LambdaExpression field)
    {
        _field = field;
        Label = FieldNames.Format(field)
            ?? throw new InvalidOperationException($"ShowIf's field must be a property the form binds, such as () => Input.Type, not {field.Body}.");
        _kind = KindOf(field.ReturnType);
    }

    public string Label { get; }

    public List<(string Op, IReadOnlyList<string> Values)> Conditions { get; } = [];

    public void Add(string op, object? value)
    {
        if (value is null)
        {
            return;
        }

        if (op is "more" or "less" && _kind is Kind.Text or Kind.Bool)
        {
            throw new InvalidOperationException($"MoreThan and LessThan take a number, date or time field, and {Label} is none of these.");
        }

        AddAny(op, [value]);
    }

    public void AddAny(string op, IEnumerable<object>? values)
    {
        if (values is not null)
        {
            // An offset's answer depends on the field's time zone, which the rule doesn't know; a range is two answers.
            if (_kind is Kind.Offset or Kind.Range)
            {
                throw new InvalidOperationException($"ShowIf on {Label} takes only IsSet: a {(_kind == Kind.Range ? "range" : "DateTimeOffset")} can't be compared.");
            }

            Conditions.Add((op, [.. values.Select(v => Text(v) ?? throw new InvalidOperationException($"ShowIf compares {Label} with \"{v}\", which isn't a value it can have."))]));
        }
    }

    public void AddSet(bool? set)
    {
        if (set is { } wanted)
        {
            Conditions.Add((wanted ? "set" : "unset", []));
        }
    }

    public bool Holds(EditContext? context)
    {
        var (owner, value) = FieldNames.Value(_field);
        // A field that's hidden itself has no answer, as its post won't.
        var hidden = owner is not null && context is not null
            && FormFieldDirectory.Of(context)?.IsHidden(new FieldIdentifier(owner, FieldNames.Path(_field)![^1])) == true;
        var answers = hidden ? [] : Answers(value);
        return Conditions.All(c => c.Op switch
        {
            "in" => answers.Any(c.Values.Contains),
            "not" => !answers.Any(c.Values.Contains),
            "more" => answers.Count > 0 && Compare(answers[0], c.Values[0]) > 0,
            "less" => answers.Count > 0 && Compare(answers[0], c.Values[0]) < 0,
            "set" => answers.Count > 0,
            _ => answers.Count == 0,
        });
    }

    public JsonNode ToJson(FieldRepeaterRow? row) => new JsonObject
    {
        ["name"] = row?.NameFor(_field) ?? Label,
        ["kind"] = _kind.ToString(),
        ["conditions"] = new JsonArray([.. Conditions.Select(c => (JsonNode?)new JsonObject
        {
            ["op"] = c.Op,
            ["values"] = new JsonArray([.. c.Values.Select(v => (JsonNode?)JsonValue.Create(v))]),
        })]),
    };

    private IReadOnlyList<string> Answers(object? value)
    {
        if (_kind is Kind.Offset or Kind.Range)
        {
            return value is null or DateRange { IsEmpty: true } ? [] : ["set"];
        }

        IEnumerable<object?> all = value is IEnumerable many and not string ? many.Cast<object?>() : [value];
        return [.. all.Select(v => v is null ? null : Text(v)).OfType<string>().Where(t => t.Length > 0)];
    }

    private int Compare(string a, string b) => _kind == Kind.Number
        ? decimal.Parse(a, NumberStyles.Float, CultureInfo.InvariantCulture).CompareTo(decimal.Parse(b, NumberStyles.Float, CultureInfo.InvariantCulture))
        : string.CompareOrdinal(a, b);

    private static Kind KindOf(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type != typeof(string) && !type.IsArray && type.IsGenericType && typeof(IEnumerable).IsAssignableFrom(type))
        {
            type = type.GetGenericArguments()[0];
        }
        else if (type.IsArray)
        {
            type = type.GetElementType()!;
        }

        type = Nullable.GetUnderlyingType(type) ?? type;
        return type.IsEnum ? Kind.Text
            : type == typeof(bool) ? Kind.Bool
            : type == typeof(DateOnly) ? Kind.Date
            : type == typeof(DateTime) ? Kind.DateTime
            : type == typeof(DateTimeOffset) ? Kind.Offset
            : type == typeof(DateRange) || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(NumberRange<>)) ? Kind.Range
            : type == typeof(TimeOnly) ? Kind.Time
            : Type.GetTypeCode(type) is >= TypeCode.SByte and <= TypeCode.Decimal ? Kind.Number
            : Kind.Text;
    }

    // A value in the one form both sides compare, for the field's type; null when it doesn't fit it.
    private string? Text(object value) => _kind switch
    {
        Kind.Number => value is not Enum and not bool and not char and not string && value is IConvertible number ? Number(number) : null,
        Kind.Bool => value is bool b ? (b ? "true" : "false") : null,
        Kind.Date => Day(value)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        Kind.DateTime => Day(value)?.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
        Kind.Time => value is TimeOnly time ? time.ToString("HH:mm", CultureInfo.InvariantCulture) : null,
        _ => (value is IFormattable f ? f.ToString(null, CultureInfo.CurrentCulture) : value.ToString())?.Trim(),
    };

    private static string? Number(IConvertible value)
    {
        try
        {
            return value.ToDecimal(CultureInfo.InvariantCulture).ToString("G29", CultureInfo.InvariantCulture);
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    private static DateTime? Day(object value) => value switch
    {
        DateOnly d => d.ToDateTime(TimeOnly.MinValue),
        DateTime d => d,
        _ => null,
    };
}
