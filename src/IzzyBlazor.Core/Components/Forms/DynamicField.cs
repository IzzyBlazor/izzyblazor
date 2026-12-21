using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Components.Forms;

namespace IzzyBlazor;

/// <summary>What a <see cref="DynamicField"/> asks for, and so the control <see cref="DynamicFields"/> draws for it.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DynamicFieldType>))]
public enum DynamicFieldType
{
    /// <summary>A line of text: a TextField.</summary>
    Text,

    /// <summary>Paragraphs: a TextArea.</summary>
    LongText,

    /// <summary>A number: a NumberField.</summary>
    Number,

    /// <summary>An amount of money: a NumberField with the currency's symbol before it.</summary>
    Money,

    /// <summary>A day: a DateField.</summary>
    Date,

    /// <summary>A first and last day: a DateRangeField.</summary>
    DateRange,

    /// <summary>A time of day: a TimeField.</summary>
    Time,

    /// <summary>An email address, checked as one.</summary>
    Email,

    /// <summary>A phone number, checked as one.</summary>
    Phone,

    /// <summary>A web address, checked as one (http or https).</summary>
    Link,

    /// <summary>One of its <see cref="DynamicField.Options"/>: radios for up to five, a Select for more.</summary>
    Choice,

    /// <summary>Any of its <see cref="DynamicField.Options"/>: checkboxes for up to seven, a MultiSelect for more.</summary>
    MultipleChoice,

    /// <summary>Yes or No, as two radios: a question that must be answered, not a box left unticked.</summary>
    YesNo,

    /// <summary>One of <see cref="DynamicFields.People"/>, picked in a Combobox.</summary>
    Person,

    /// <summary>Files, in a FileUpload. The app stores them and keeps each in <see cref="DynamicAnswer.Files"/>.</summary>
    Files,

    /// <summary>Not a question: a heading (its Label) and a line (its Hint) over the fields after it, grouped in a Fieldset.</summary>
    Section,
}

/// <summary>How a <see cref="DynamicCondition"/> compares a field's answer with its value.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DynamicOperator>))]
public enum DynamicOperator
{
    /// <summary>The answer is the value; for MultipleChoice, the value is among the answers; for YesNo, "true" or "false".</summary>
    Is,

    /// <summary>The answer isn't the value, or there's none.</summary>
    IsNot,

    /// <summary>The answer is more than the value: a Number's, Money's, Date's (yyyy-MM-dd) or Time's (HH:mm).</summary>
    MoreThan,

    /// <summary>The answer is less than the value, as <see cref="MoreThan"/>.</summary>
    LessThan,

    /// <summary>There's an answer.</summary>
    IsSet,

    /// <summary>There's no answer.</summary>
    IsNotSet,
}

/// <summary>A choice of a Choice, MultipleChoice field: its <paramref name="Value"/> is what's kept, its <paramref name="Label"/> what's shown.</summary>
/// <param name="Value">What an answer keeps, and conditions name: stable, so a label can change.</param>
/// <param name="Label">What the form and the answers show.</param>
public sealed record DynamicOption(string Value, string Label);

/// <summary>
/// When a field shows: another field's answer compared with a value, such as Amount more than 1000. A
/// field whose condition doesn't hold is hidden, isn't checked, and its answer isn't kept.
/// </summary>
/// <param name="Field">The other field's <see cref="DynamicField.Key"/>.</param>
/// <param name="Operator">How the answer is compared.</param>
/// <param name="Value">What it's compared with, as text: an option's value, a number, a day (yyyy-MM-dd), a time (HH:mm), "true" or "false". None for IsSet and IsNotSet.</param>
public sealed record DynamicCondition(string Field, DynamicOperator Operator, string? Value = null);

/// <summary>
/// A question asked by a form made from data, such as one an admin builds in the app: what
/// <see cref="DynamicFields"/> draws, <see cref="DynamicAnswers"/> checks and keeps, and
/// <see cref="DynamicDetails"/> shows. Store a list of them as JSON (System.Text.Json; enums are written as names).
/// </summary>
public sealed record DynamicField
{
    /// <summary>
    /// Its id among the form's fields, kept with each answer and named by conditions: stable, so the
    /// label can change. Letters, digits, - and _.
    /// </summary>
    public required string Key { get; init; }

    /// <summary>What it asks for.</summary>
    public DynamicFieldType Type { get; init; }

    /// <summary>Its label, or a Section's heading.</summary>
    public required string Label { get; init; }

    /// <summary>A line under the label, or under a Section's heading.</summary>
    public string? Hint { get; init; }

    /// <summary>Text in the empty control, for a text, number or person field.</summary>
    public string? Placeholder { get; init; }

    /// <summary>Whether it must be answered (when it shows).</summary>
    public bool Required { get; init; }

    /// <summary>A Choice's or MultipleChoice's choices.</summary>
    public IReadOnlyList<DynamicOption> Options { get; init; } = [];

    /// <summary>A Number's or Money's least value.</summary>
    public decimal? Min { get; init; }

    /// <summary>A Number's or Money's greatest value.</summary>
    public decimal? Max { get; init; }

    /// <summary>The most characters a text field takes.</summary>
    public int? MaxLength { get; init; }

    /// <summary>When it shows; null for always.</summary>
    public DynamicCondition? ShowIf { get; init; }

    /// <summary>Whether it asks for something (every type but Section).</summary>
    [JsonIgnore]
    public bool IsQuestion => Type != DynamicFieldType.Section;

    /// <summary>Its option's label for a value, or the value when no option has it.</summary>
    public string OptionLabel(string value) => Options.FirstOrDefault(o => o.Value == value)?.Label ?? value;
}

/// <summary>A file an answer keeps: the app stores the upload and keeps its own id for it here.</summary>
/// <param name="Id">The app's id for the stored file, to link to it.</param>
/// <param name="Name">The file's name, as shown.</param>
/// <param name="Size">Its size in bytes.</param>
public sealed record DynamicFile(string Id, string Name, long Size);

/// <summary>
/// One field's answer, in the property its type uses: Text for text, email, phone, link, Choice and
/// Person; Number for Number and Money; Date; Range; Time; Flag for YesNo; Choices for MultipleChoice;
/// Files for Files. Settable for form binding on a static post.
/// </summary>
public sealed class DynamicAnswer
{
    /// <summary>A text, email, phone, link, Choice (the option's value) or Person (the person's value) answer.</summary>
    public string? Text { get; set; }

    /// <summary>A Number or Money answer.</summary>
    public decimal? Number { get; set; }

    /// <summary>A Date answer.</summary>
    public DateOnly? Date { get; set; }

    /// <summary>A DateRange answer.</summary>
    public DateRange? Range { get; set; }

    /// <summary>A Time answer.</summary>
    public TimeOnly? Time { get; set; }

    /// <summary>A YesNo answer.</summary>
    public bool? Flag { get; set; }

    /// <summary>A MultipleChoice answer: the options' values.</summary>
    public List<string> Choices { get; set; } = [];

    /// <summary>A Files answer: the files the app has stored for it.</summary>
    public List<DynamicFile> Files { get; set; } = [];

    /// <summary>
    /// Files chosen in this post (bound from the form on a static page, set from the FileUpload on an
    /// interactive one), for the app to store and add to <see cref="Files"/>. Not kept.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<IBrowserFile>? Uploads { get; set; }

    internal static string Property(DynamicFieldType type) => type switch
    {
        DynamicFieldType.Number or DynamicFieldType.Money => nameof(Number),
        DynamicFieldType.Date => nameof(Date),
        DynamicFieldType.DateRange => nameof(Range),
        DynamicFieldType.Time => nameof(Time),
        DynamicFieldType.YesNo => nameof(Flag),
        DynamicFieldType.MultipleChoice => nameof(Choices),
        DynamicFieldType.Files => nameof(Files),
        _ => nameof(Text),
    };

    /// <summary>Whether it holds an answer for a field of this type.</summary>
    public bool HasValue(DynamicFieldType type) => type switch
    {
        DynamicFieldType.Number or DynamicFieldType.Money => Number is not null,
        DynamicFieldType.Date => Date is not null,
        DynamicFieldType.DateRange => Range is { IsEmpty: false },
        DynamicFieldType.Time => Time is not null,
        DynamicFieldType.YesNo => Flag is not null,
        DynamicFieldType.MultipleChoice => Choices.Count > 0,
        DynamicFieldType.Files => Files.Count > 0 || Uploads is { Count: > 0 },
        DynamicFieldType.Section => false,
        _ => !string.IsNullOrWhiteSpace(Text),
    };
}

/// <summary>A message about one field's answer, from <see cref="DynamicAnswers.Validate"/>.</summary>
/// <param name="Key">The field's key.</param>
/// <param name="Message">What's wrong, as the field shows it: "Enter amount."</param>
public sealed record DynamicError(string Key, string Message);

/// <summary>
/// A form's answers, by field key: bind it in your model for <see cref="DynamicFields"/>, read and
/// write it as JSON, and check it on the server with <see cref="Validate"/>.
/// <code>
/// var answers = DynamicAnswers.Read(fields, request.FieldsJson);  // or new DynamicAnswers()
/// …
/// request.FieldsJson = answers.Write(fields);  // only the fields that show
/// </code>
/// </summary>
public sealed class DynamicAnswers : Dictionary<string, DynamicAnswer>
{
    /// <summary>No answers yet.</summary>
    public DynamicAnswers() : base(StringComparer.Ordinal)
    {
    }

    /// <summary>The answer for a key, added empty when there's none (a post leaves out fields with nothing chosen).</summary>
    public DynamicAnswer Of(string key)
    {
        if (!TryGetValue(key, out var answer))
        {
            this[key] = answer = new DynamicAnswer();
        }

        return answer;
    }

    /// <summary>Answers from <see cref="Write"/>'s JSON. Values for keys no field has are left out, and a value that doesn't fit its field's type is skipped.</summary>
    public static DynamicAnswers Read(IEnumerable<DynamicField> fields, string? json)
    {
        var answers = new DynamicAnswers();
        var root = string.IsNullOrWhiteSpace(json) ? null : JsonNode.Parse(json) as JsonObject;
        foreach (var field in fields.Where(f => f.IsQuestion))
        {
            var answer = answers.Of(field.Key);
            if (root?[field.Key] is not { } node)
            {
                continue;
            }

            try
            {
                Read(field.Type, answer, node);
            }
            catch (Exception e) when (e is FormatException or InvalidOperationException or JsonException)
            {
                // A value written for an earlier version of the field (its type changed): no answer.
            }
        }

        return answers;
    }

    private static void Read(DynamicFieldType type, DynamicAnswer answer, JsonNode node)
    {
        switch (type)
        {
            case DynamicFieldType.Number or DynamicFieldType.Money:
                answer.Number = node.GetValue<decimal>();
                break;
            case DynamicFieldType.Date:
                answer.Date = DateOnly.ParseExact(node.GetValue<string>(), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                break;
            case DynamicFieldType.DateRange:
                answer.Range = new DateRange(Day(node["start"]), Day(node["end"]));
                break;
            case DynamicFieldType.Time:
                answer.Time = TimeOnly.Parse(node.GetValue<string>(), CultureInfo.InvariantCulture);
                break;
            case DynamicFieldType.YesNo:
                answer.Flag = node.GetValue<bool>();
                break;
            case DynamicFieldType.MultipleChoice:
                answer.Choices = [.. node.AsArray().Select(n => n!.GetValue<string>())];
                break;
            case DynamicFieldType.Files:
                answer.Files = [.. node.AsArray().Select(f => new DynamicFile(f!["id"]!.GetValue<string>(), f["name"]!.GetValue<string>(), f["size"]?.GetValue<long>() ?? 0))];
                break;
            default:
                answer.Text = node.GetValue<string>();
                break;
        }

        static DateOnly? Day(JsonNode? day) => day?.GetValue<string>() is { } text ? DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
    }

    /// <summary>
    /// The answers as JSON, by key: only fields that show, and only those answered. Numbers are
    /// numbers, days yyyy-MM-dd, times HH:mm, a range {"start", "end"}, YesNo true or false.
    /// </summary>
    public string Write(IReadOnlyList<DynamicField> fields)
    {
        var root = new JsonObject();
        foreach (var field in fields.Where(f => f.IsQuestion && Shows(fields, f)))
        {
            if (TryGetValue(field.Key, out var a) && a.HasValue(field.Type) && Node(field.Type, a) is { } node)
            {
                root[field.Key] = node;
            }
        }

        return root.ToJsonString();
    }

    private static JsonNode? Node(DynamicFieldType type, DynamicAnswer a) => type switch
    {
        DynamicFieldType.Number or DynamicFieldType.Money => JsonValue.Create(a.Number),
        DynamicFieldType.Date => a.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DynamicFieldType.DateRange => new JsonObject
        {
            ["start"] = a.Range?.Start?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["end"] = a.Range?.End?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        },
        DynamicFieldType.Time => a.Time?.ToString("HH:mm", CultureInfo.InvariantCulture),
        DynamicFieldType.YesNo => JsonValue.Create(a.Flag),
        DynamicFieldType.MultipleChoice => new JsonArray([.. a.Choices.Select(c => (JsonNode?)c)]),
        DynamicFieldType.Files => new JsonArray([.. a.Files.Select(f => (JsonNode?)new JsonObject { ["id"] = f.Id, ["name"] = f.Name, ["size"] = f.Size })]),
        _ => a.Text?.Trim(),
    };

    /// <summary>
    /// Whether a field shows: it has no <see cref="DynamicField.ShowIf"/>, or its condition holds. A
    /// condition on a field that doesn't show itself doesn't hold (but IsNotSet does).
    /// </summary>
    public bool Shows(IReadOnlyList<DynamicField> fields, DynamicField field) => Shows(fields, field, 0);

    private bool Shows(IReadOnlyList<DynamicField> fields, DynamicField field, int depth)
    {
        if (field.ShowIf is not { } condition)
        {
            return true;
        }

        var other = fields.FirstOrDefault(f => f.Key == condition.Field);
        // A loop of conditions, or one on a field that isn't there, never holds.
        if (other is null || depth > fields.Count)
        {
            return false;
        }

        var answer = Shows(fields, other, depth + 1) && TryGetValue(other.Key, out var a) && a.HasValue(other.Type) ? a : null;
        return Holds(condition, other.Type, answer);
    }

    internal static bool Holds(DynamicCondition condition, DynamicFieldType type, DynamicAnswer? answer)
    {
        if (condition.Operator is DynamicOperator.IsSet or DynamicOperator.IsNotSet)
        {
            return (answer is not null) == (condition.Operator == DynamicOperator.IsSet);
        }

        if (answer is null)
        {
            return condition.Operator == DynamicOperator.IsNot;
        }

        var value = condition.Value ?? "";
        var order = Compare(type, answer, value);
        return condition.Operator switch
        {
            DynamicOperator.Is => type == DynamicFieldType.MultipleChoice ? answer.Choices.Contains(value) : order == 0,
            DynamicOperator.IsNot => type == DynamicFieldType.MultipleChoice ? !answer.Choices.Contains(value) : order != 0,
            DynamicOperator.MoreThan => order > 0,
            DynamicOperator.LessThan => order < 0,
            _ => false,
        };
    }

    // How the answer compares with the value: negative, zero or positive; null when they can't be compared.
    private static int? Compare(DynamicFieldType type, DynamicAnswer a, string value) => type switch
    {
        DynamicFieldType.Number or DynamicFieldType.Money => decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? a.Number!.Value.CompareTo(n) : null,
        DynamicFieldType.Date => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? a.Date!.Value.CompareTo(d) : null,
        DynamicFieldType.Time => TimeOnly.TryParse(value, CultureInfo.InvariantCulture, out var t) ? a.Time!.Value.CompareTo(t) : null,
        DynamicFieldType.YesNo => bool.TryParse(value, out var b) ? (a.Flag == b ? 0 : 1) : null,
        DynamicFieldType.DateRange or DynamicFieldType.Files or DynamicFieldType.MultipleChoice => null,
        _ => string.Equals(a.Text?.Trim(), value, StringComparison.Ordinal) ? 0 : string.CompareOrdinal(a.Text?.Trim(), value),
    };

    /// <summary>
    /// What's wrong with the answers to the fields that show: a required one unanswered, a number out
    /// of its range, text too long, an email, phone or link not in its format, a choice that isn't one
    /// of the options (or of <paramref name="people"/>). <see cref="DynamicFields"/> runs it when its
    /// form validates; run it yourself to check answers that didn't come through one.
    /// </summary>
    public IReadOnlyList<DynamicError> Validate(IReadOnlyList<DynamicField> fields, IReadOnlyList<DynamicOption>? people = null, IzzyText? text = null)
    {
        text ??= new IzzyText();
        var errors = new List<DynamicError>();
        foreach (var field in fields.Where(f => f.IsQuestion && Shows(fields, f)))
        {
            if (Error(field, Of(field.Key), people, text) is { } message)
            {
                errors.Add(new(field.Key, message));
            }
        }

        return errors;
    }

    private static string? Error(DynamicField field, DynamicAnswer a, IReadOnlyList<DynamicOption>? people, IzzyText text)
    {
        if (!a.HasValue(field.Type))
        {
            var format = field.Type == DynamicFieldType.YesNo ? text.ValidationYesNo : Picks(field.Type) ? text.ValidationSelect : text.ValidationEnter;
            return field.Required ? ValidationText.Format(format, ValidationText.Lower(field.Label)) : null;
        }

        var label = field.Label;
        switch (field.Type)
        {
            case DynamicFieldType.Number or DynamicFieldType.Money:
                return (field.Min, field.Max) switch
                {
                    ({ } min, { } max) when a.Number < min || a.Number > max => ValidationText.Format(text.ValidationRange, label, Number(min), Number(max)),
                    ({ } min, null) when a.Number < min => ValidationText.Format(text.NumberTooLow, label, Number(min)),
                    (null, { } max) when a.Number > max => ValidationText.Format(text.NumberTooHigh, label, Number(max)),
                    _ => null,
                };
            case DynamicFieldType.Choice:
                return field.Options.Any(o => o.Value == a.Text) ? null : ValidationText.Format(text.ValueInvalid, label);
            case DynamicFieldType.Person:
                return people is null || people.Any(o => o.Value == a.Text) ? null : ValidationText.Format(text.ValueInvalid, label);
            case DynamicFieldType.MultipleChoice:
                return a.Choices.All(c => field.Options.Any(o => o.Value == c)) ? null : ValidationText.Format(text.ValueInvalid, label);
            case DynamicFieldType.Email when !new EmailAddressAttribute().IsValid(a.Text!.Trim()):
                return text.ValidationEmail;
            case DynamicFieldType.Phone when !new PhoneAttribute().IsValid(a.Text!.Trim()):
                return ValidationText.Format(text.ValidationPhone, ValidationText.Lower(label));
            case DynamicFieldType.Link when !(Uri.TryCreate(a.Text!.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"):
                return text.ValidationUrl;
        }

        if (field.MaxLength is { } most && a.Text is { } typed && typed.Trim().Length > most)
        {
            return ValidationText.Format(text.ValidationMaxLength, label, most);
        }

        return null;

        static string Number(decimal n) => n.ToString("G29", CultureInfo.CurrentCulture);
    }

    /// <summary>Whether a field of this type is picked from choices ("Select …") rather than typed ("Enter …").</summary>
    internal static bool Picks(DynamicFieldType type) => type is DynamicFieldType.Choice or DynamicFieldType.MultipleChoice
        or DynamicFieldType.YesNo or DynamicFieldType.Person or DynamicFieldType.Files;
}

/// <summary>A currency's symbol by its ISO code, for Money fields.</summary>
internal static class DynamicCurrency
{
    /// <summary>
    /// The symbol for <paramref name="code"/>: the culture's own when its region uses it, else that of a
    /// culture in the same language that does (€ for EUR in English), else any culture's, else the code.
    /// </summary>
    public static string Symbol(string code, CultureInfo culture)
    {
        if (Region(culture)?.ISOCurrencySymbol == code)
        {
            return culture.NumberFormat.CurrencySymbol;
        }

        var users = CultureInfo.GetCultures(CultureTypes.SpecificCultures).Where(c => Region(c)?.ISOCurrencySymbol == code).ToList();
        return (users.FirstOrDefault(c => c.TwoLetterISOLanguageName == culture.TwoLetterISOLanguageName) ?? users.FirstOrDefault())?.NumberFormat.CurrencySymbol ?? code;
    }

    private static RegionInfo? Region(CultureInfo culture)
    {
        try
        {
            return culture.IsNeutralCulture || culture.Name.Length == 0 ? null : new RegionInfo(culture.Name);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
