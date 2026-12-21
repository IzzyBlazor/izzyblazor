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
/// <param name="Hint">
/// A line under the choice, as a field's Hint is under its label. A field with any hinted choice is always radios or
/// checkboxes, since a list can't show them.
/// </param>
public sealed record DynamicOption(string Value, string Label, string? Hint = null);

/// <summary>
/// When a field shows: another field's answer compared with a value, such as Amount more than 1000. A
/// field whose condition doesn't hold is hidden, isn't checked, and its answer isn't kept.
/// </summary>
/// <param name="Field">The other field's <see cref="DynamicField.Key"/>.</param>
/// <param name="Operator">How the answer is compared.</param>
/// <param name="Value">What it's compared with, as text: an option's value, a number, a day (yyyy-MM-dd), a time (HH:mm), "true" or "false". None for IsSet and IsNotSet.</param>
public sealed record DynamicCondition(string Field, DynamicOperator Operator, string? Value = null);

/// <summary>
/// When a field shows (or a rule of your own applies): its conditions, all of which must hold, or with
/// <paramref name="Any"/> at least one. A single condition converts to a rule, so <c>ShowIf = new DynamicCondition(…)</c>
/// works too. With no conditions it always holds.
/// </summary>
/// <param name="Conditions">The conditions, each on a field before the one it shows.</param>
/// <param name="Any">Whether one condition holding is enough; otherwise all must.</param>
public sealed record DynamicRule(IReadOnlyList<DynamicCondition> Conditions, bool Any = false)
{
    /// <summary>A rule of one condition.</summary>
    public static implicit operator DynamicRule(DynamicCondition condition) => new([condition]);

    /// <summary>A rule of one condition.</summary>
    public static DynamicRule FromDynamicCondition(DynamicCondition condition) => condition;
}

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

    /// <summary>
    /// The least answer, as text read by the field's type, as HTML's min is: a Number's or Money's number ("0.01"), a
    /// Date's or DateRange's day ("2027-01-31", "today", "today+90" or "today-1"), a Time's HH:mm ("09:00"). Days from
    /// today count from the day the form is drawn or checked. A Time's Min after its Max is a window across midnight
    /// (22:00 to 06:00), as TimeField's is.
    /// </summary>
    public string? Min { get; init; }

    /// <summary>The greatest answer, as <see cref="Min"/>.</summary>
    public string? Max { get; init; }

    /// <summary>The fewest characters a text field takes, when it's answered.</summary>
    public int? MinLength { get; init; }

    /// <summary>The most characters a text field takes.</summary>
    public int? MaxLength { get; init; }

    /// <summary>
    /// When it shows; null for always. Each condition names a field before this one, as a question's follow-up comes
    /// after it: a condition on a later field never holds.
    /// </summary>
    public DynamicRule? ShowIf { get; init; }

    /// <summary>
    /// The answer a new form starts with (<see cref="DynamicAnswers.New"/>), as text: "1000"; a day as Min takes it,
    /// "2027-01-31" or "today+7"; "09:00"; "true" or "false"; an option's value, or for MultipleChoice values separated
    /// by commas; for a DateRange its first and last day ("today,today+4"). A saved answer, even
    /// one cleared, is never replaced by it.
    /// </summary>
    public string? Default { get; init; }

    /// <summary>The file types a Files field takes, as FileUpload's Accept (".pdf,.png"); null for DynamicFields' Accept.</summary>
    public string? Accept { get; init; }

    /// <summary>The largest file a Files field takes, in bytes; null for DynamicFields' MaxFileSize.</summary>
    public long? MaxFileSize { get; init; }

    /// <summary>Whether it asks for something (every type but Section).</summary>
    [JsonIgnore]
    public bool IsQuestion => Type != DynamicFieldType.Section;

    /// <summary>Its option's label for a value, or the value when no option has it.</summary>
    public string OptionLabel(string value) => Options.FirstOrDefault(o => o.Value == value)?.Label ?? value;

    /// <summary>
    /// What's wrong with a list of fields, for an editor to say before saving one: a key that isn't letters, digits,
    /// - and _, a key used twice, a choice with no options, a ShowIf on a field that isn't before it or a value that
    /// doesn't fit that field, a Min over its Max. Empty when the list is sound. DynamicFields throws on a bad or
    /// repeated key, since its answers couldn't post back.
    /// </summary>
    public static IReadOnlyList<string> Problems(IReadOnlyList<DynamicField> fields)
    {
        var problems = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < fields.Count; i++)
        {
            var f = fields[i];
            if (!IsKey(f.Key))
            {
                problems.Add($"{f.Label}: its key \"{f.Key}\" must be letters, digits, - and _.");
            }
            else if (!seen.Add(f.Key))
            {
                problems.Add($"{f.Label}: another field has the key \"{f.Key}\".");
            }

            if (f.Type is DynamicFieldType.Choice or DynamicFieldType.MultipleChoice && f.Options.Count == 0)
            {
                problems.Add($"{f.Label}: add its choices.");
            }

            if (DynamicLimit.Problem(f.Type, f.Min) is { } min)
            {
                problems.Add($"{f.Label}: its minimum {min}");
            }
            else if (DynamicLimit.Problem(f.Type, f.Max) is { } max)
            {
                problems.Add($"{f.Label}: its maximum {max}");
            }
            else if (DynamicLimit.Over(f.Type, f.Min, f.Max))
            {
                problems.Add($"{f.Label}: its minimum is over its maximum.");
            }

            if (f.MinLength < 0 || f.MaxLength < 1)
            {
                problems.Add($"{f.Label}: a length must be more than 0.");
            }
            else if (f.MinLength > f.MaxLength)
            {
                problems.Add($"{f.Label}: its minimum length is over its maximum.");
            }

            foreach (var condition in f.ShowIf?.Conditions ?? [])
            {
                var at = -1;
                for (var j = 0; j < fields.Count; j++)
                {
                    if (fields[j].Key == condition.Field) { at = j; break; }
                }

                if (at < 0 || at >= i || !fields[at].IsQuestion)
                {
                    problems.Add($"{f.Label}: its condition names a field that isn't above it.");
                }
                else if (condition.Operator is not (DynamicOperator.IsSet or DynamicOperator.IsNotSet) && DynamicAnswers.Canonical(fields[at].Type, condition.Value) is null)
                {
                    problems.Add($"{f.Label}: \"{condition.Value}\" isn't a value {fields[at].Label} can have.");
                }
            }

            if (f.Type == DynamicFieldType.MultipleChoice && f.Options.Any(o => o.Value.Contains(',', StringComparison.Ordinal)))
            {
                problems.Add($"{f.Label}: a choice's value can't have a comma.");
            }

            if (!string.IsNullOrWhiteSpace(f.Default) && DynamicAnswers.Initial(f, new DateOnly(2000, 1, 1)) is null)
            {
                problems.Add($"{f.Label}: its default \"{f.Default.Trim()}\" isn't an answer it can have.");
            }
        }

        return problems;
    }

    internal static bool IsKey(string? key) =>
        !string.IsNullOrEmpty(key) && key.Length <= 60 && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}

/// <summary>A field's Min or Max read for its type: a number, a day (fixed or from today) or a time.</summary>
internal static class DynamicLimit
{
    // The most days from today a limit may name: a century either way.
    private const int Days = 36500;

    public static decimal? Number(string? text) =>
        decimal.TryParse(text?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? n : null;

    public static DateOnly? Day(string? text, DateOnly today)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        if (text.StartsWith("today", StringComparison.OrdinalIgnoreCase))
        {
            var rest = text[5..].Replace(" ", "", StringComparison.Ordinal);
            if (rest.Length == 0)
            {
                return today;
            }

            return rest[0] is '+' or '-' && int.TryParse(rest.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var days) && days <= Days
                ? today.AddDays(rest[0] == '+' ? days : -days)
                : null;
        }

        return DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
    }

    public static TimeOnly? Time(string? text) =>
        TimeOnly.TryParseExact(text?.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;

    // What's wrong with a limit for this type, ending a sentence ("isn't a number."); null when it fits or there's none.
    public static string? Problem(DynamicFieldType type, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return type switch
        {
            DynamicFieldType.Number or DynamicFieldType.Money => Number(text) is null ? $"\"{text.Trim()}\" isn't a number, such as 1000." : null,
            DynamicFieldType.Date or DynamicFieldType.DateRange => Day(text, new DateOnly(2000, 1, 1)) is null ? $"\"{text.Trim()}\" isn't a day, such as 2027-01-31, today or today+30." : null,
            DynamicFieldType.Time => Time(text) is null ? $"\"{text.Trim()}\" isn't a time, such as 09:00." : null,
            _ => "is only for numbers, money, dates and times.",
        };
    }

    // Whether Min is over Max. Two days from today move together, as do two fixed days; a fixed day and one from today
    // can't be compared until the day comes. A Time's Min over its Max is a window across midnight.
    public static bool Over(DynamicFieldType type, string? min, string? max)
    {
        var today = new DateOnly(2000, 1, 1);
        return type switch
        {
            DynamicFieldType.Number or DynamicFieldType.Money => Number(min) > Number(max),
            DynamicFieldType.Date or DynamicFieldType.DateRange => FromToday(min) == FromToday(max) && Day(min, today) > Day(max, today),
            _ => false,
        };
    }

    public static bool FromToday(string? text) => text?.Trim().StartsWith("today", StringComparison.OrdinalIgnoreCase) == true;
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
    /// Of <see cref="Files"/>, the ids to keep, as a form posts them (a box unticked removes a file); null keeps them
    /// all. Add a file you've stored with <see cref="Attach"/>, so it's kept.
    /// </summary>
    public List<string>? Keep { get; set; }

    /// <summary>The files kept: <see cref="Files"/> but those <see cref="Keep"/> leaves out.</summary>
    [JsonIgnore]
    public IEnumerable<DynamicFile> KeptFiles => Keep is null ? Files : Files.Where(f => Keep.Contains(f.Id));

    /// <summary>Adds a file the app has stored (from <see cref="Uploads"/>) to the answer, kept.</summary>
    public void Attach(DynamicFile file)
    {
        Files.Add(file);
        Keep?.Add(file.Id);
    }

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
        DynamicFieldType.Files => KeptFiles.Any() || Uploads is { Count: > 0 },
        DynamicFieldType.Section => false,
        _ => !string.IsNullOrWhiteSpace(Text),
    };
}

/// <summary>A message about one field's answer, from <see cref="DynamicAnswers.Validate(IReadOnlyList{DynamicField}, IReadOnlyList{DynamicOption}?, IzzyText?, DateOnly?)"/>.</summary>
/// <param name="Key">The field's key.</param>
/// <param name="Message">What's wrong, as the field shows it: "Enter amount."</param>
public sealed record DynamicError(string Key, string Message);

/// <summary>
/// A form's answers, by field key: bind it in your model for <see cref="DynamicFields"/>, read and
/// write it as JSON, and check it on the server with <see cref="Validate(IReadOnlyList{DynamicField}, IReadOnlyList{DynamicOption}?, IzzyText?, DateOnly?)"/>.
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

    /// <summary>
    /// Answers for a new form: each field's <see cref="DynamicField.Default"/>, the rest empty. Start a new request with
    /// it; one read back with <see cref="Read(IEnumerable{DynamicField}, string?)"/> keeps what was saved.
    /// </summary>
    /// <param name="fields">The form's fields.</param>
    /// <param name="today">The day a default from today ("today+7") counts from; null for the server's.</param>
    public static DynamicAnswers New(IEnumerable<DynamicField> fields, DateOnly? today = null)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var day = today ?? DateOnly.FromDateTime(DateTime.Now);
        var answers = new DynamicAnswers();
        foreach (var field in fields.Where(f => f.IsQuestion))
        {
            answers[field.Key] = Initial(field, day) ?? new DynamicAnswer();
        }

        return answers;
    }

    // A field's default as an answer; null when it has none or it doesn't fit the field.
    internal static DynamicAnswer? Initial(DynamicField field, DateOnly today)
    {
        if (field.Default?.Trim() is not { Length: > 0 } text)
        {
            return null;
        }

        var answer = new DynamicAnswer();
        switch (field.Type)
        {
            case DynamicFieldType.Number or DynamicFieldType.Money:
                answer.Number = DynamicLimit.Number(text);
                break;
            case DynamicFieldType.Date:
                answer.Date = DynamicLimit.Day(text, today);
                break;
            case DynamicFieldType.DateRange:
                var days = text.Split(',', StringSplitOptions.TrimEntries);
                var (start, end) = (DynamicLimit.Day(days[0], today), days.Length == 2 ? DynamicLimit.Day(days[1], today) : null);
                // A fixed day and one from today can't be put in order until the day comes.
                var ordered = DynamicLimit.FromToday(days[0]) != DynamicLimit.FromToday(days.Length == 2 ? days[1] : null) || end >= start;
                answer.Range = days.Length == 2 && start is not null && end is not null && ordered ? new DateRange(start, end) : null;
                break;
            case DynamicFieldType.Time:
                answer.Time = DynamicLimit.Time(text);
                break;
            case DynamicFieldType.YesNo:
                answer.Flag = bool.TryParse(text, out var flag) ? flag : null;
                break;
            case DynamicFieldType.Choice:
                answer.Text = field.Options.Any(o => o.Value == text) ? text : null;
                break;
            case DynamicFieldType.MultipleChoice:
                var values = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                answer.Choices = values.All(v => field.Options.Any(o => o.Value == v)) ? [.. values.Distinct()] : [];
                break;
            case DynamicFieldType.Files or DynamicFieldType.Section:
                return null;
            default:
                answer.Text = text;
                break;
        }

        return answer.HasValue(field.Type) ? answer : null;
    }

    /// <summary>Answers from <see cref="Write"/>'s JSON. Values for keys no field has are left out, and a value that doesn't fit its field's type is skipped.</summary>
    public static DynamicAnswers Read(IEnumerable<DynamicField> fields, string? json)
    {
        var answers = new DynamicAnswers();
        JsonObject? root;
        try
        {
            root = string.IsNullOrWhiteSpace(json) ? null : JsonNode.Parse(json) as JsonObject;
        }
        catch (JsonException)
        {
            root = null;
        }

        foreach (var field in fields.Where(f => f.IsQuestion))
        {
            var answer = answers.Of(field.Key);
            try
            {
                if (root?[field.Key] is { } node)
                {
                    Read(field.Type, answer, node);
                }
            }
#pragma warning disable CA1031 // Stored JSON is data: a value that doesn't fit its field (its type changed, a hand edit) is no answer, never an error.
            catch (Exception)
#pragma warning restore CA1031
            {
                answers[field.Key] = new DynamicAnswer();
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
                answer.Choices = [.. node.AsArray().OfType<JsonNode>().Select(n => n.GetValue<string>())];
                break;
            case DynamicFieldType.Files:
                answer.Files = [.. node.AsArray().OfType<JsonObject>().Where(f => f["id"] is not null)
                    .Select(f => new DynamicFile(f["id"]!.GetValue<string>(), f["name"]?.GetValue<string>() ?? "", f["size"]?.GetValue<long>() ?? 0))];
                break;
            default:
                answer.Text = node.GetValue<string>();
                break;
        }

        static DateOnly? Day(JsonNode? day) => day?.GetValue<string>() is { } text ? DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
    }

    /// <summary>
    /// Fills each Files answer's stored files from <paramref name="stored"/> (the answers as you saved them), keeping
    /// those the form left ticked. A static post brings back only which files to keep, never the files: call it on an
    /// edit post before checking or saving. Only files in <paramref name="stored"/> come back, so a post can't name
    /// another's file.
    /// </summary>
    public void Restore(IReadOnlyList<DynamicField> fields, DynamicAnswers stored)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(stored);
        foreach (var field in fields.Where(f => f.Type == DynamicFieldType.Files))
        {
            var answer = Of(field.Key);
            var keep = answer.Keep;
            answer.Files = [.. stored.Of(field.Key).Files.Where(f => keep is null || keep.Contains(f.Id))];
            answer.Keep = null;
        }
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
        DynamicFieldType.Files => new JsonArray([.. a.KeptFiles.Select(f => (JsonNode?)new JsonObject { ["id"] = f.Id, ["name"] = f.Name, ["size"] = f.Size })]),
        _ => a.Text?.Trim(),
    };

    /// <summary>
    /// Whether a field shows: it has no <see cref="DynamicField.ShowIf"/>, or its condition holds. A
    /// condition on a field that doesn't show itself doesn't hold (but IsNotSet does).
    /// </summary>
    public bool Shows(IReadOnlyList<DynamicField> fields, DynamicField field) => Shows(fields, field, 0);

    private bool Shows(IReadOnlyList<DynamicField> fields, DynamicField field, int depth)
    {
        if (field.ShowIf is not { Conditions.Count: > 0 } rule)
        {
            return true;
        }

        var self = IndexOf(fields, field.Key);
        bool One(DynamicCondition condition)
        {
            var at = IndexOf(fields, condition.Field);
            var other = at < 0 ? null : fields[at];
            // One on a field that isn't there, or isn't before this one (so no loop), never holds.
            if (other is null || (self >= 0 && at >= self) || depth > fields.Count)
            {
                return false;
            }

            var answer = Shows(fields, other, depth + 1) && TryGetValue(other.Key, out var a) && a.HasValue(other.Type) ? a : null;
            return Holds(condition, other.Type, answer);
        }

        return rule.Any ? rule.Conditions.Any(One) : rule.Conditions.All(One);
    }

    private static int IndexOf(IReadOnlyList<DynamicField> fields, string key)
    {
        for (var i = 0; i < fields.Count; i++)
        {
            if (fields[i].Key == key)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// A condition's value in one form for its field's type, as the server and the page's script both compare it:
    /// a number invariant (1000), a day yyyy-MM-dd, a time HH:mm, true or false. Null when it doesn't fit.
    /// </summary>
    internal static string? Canonical(DynamicFieldType type, string? value)
    {
        value = value?.Trim();
        return type switch
        {
            DynamicFieldType.Number or DynamicFieldType.Money => decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? n.ToString(CultureInfo.InvariantCulture) : null,
            DynamicFieldType.Date => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null,
            DynamicFieldType.Time => TimeOnly.TryParse(value, CultureInfo.InvariantCulture, out var t) ? t.ToString("HH:mm", CultureInfo.InvariantCulture) : null,
            DynamicFieldType.YesNo => bool.TryParse(value, out var b) ? (b ? "true" : "false") : null,
            DynamicFieldType.DateRange or DynamicFieldType.Files or DynamicFieldType.Section => null,
            _ => value,
        };
    }

    internal static bool Holds(DynamicCondition condition, DynamicFieldType type, DynamicAnswer? answer)
    {
        if (condition.Operator is DynamicOperator.IsSet or DynamicOperator.IsNotSet)
        {
            return (answer is not null) == (condition.Operator == DynamicOperator.IsSet);
        }

        // A value that doesn't fit the field never holds, as on the page (its script gets the same value).
        if (Canonical(type, condition.Value) is not { } value)
        {
            return false;
        }

        if (answer is null)
        {
            return condition.Operator == DynamicOperator.IsNot;
        }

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
    /// <param name="fields">The form's fields.</param>
    /// <param name="people">The people a Person field picks from.</param>
    /// <param name="text">The library's text, for the messages.</param>
    /// <param name="today">The day a limit from today ("today+90") counts from; null for the server's.</param>
    public IReadOnlyList<DynamicError> Validate(IReadOnlyList<DynamicField> fields, IReadOnlyList<DynamicOption>? people = null, IzzyText? text = null, DateOnly? today = null) =>
        Validate(fields, people, text, today ?? DateOnly.FromDateTime(DateTime.Now), drawn: false);

    // Drawn: the checks DynamicFields adds to its controls' own (a NumberField's range, a choice among its options, a
    // part-filled range), so no message shows twice.
    internal IReadOnlyList<DynamicError> Validate(IReadOnlyList<DynamicField> fields, IReadOnlyList<DynamicOption>? people, IzzyText? text, DateOnly today, bool drawn)
    {
        text ??= new IzzyText();
        var errors = new List<DynamicError>();
        foreach (var field in fields.Where(f => f.IsQuestion && Shows(fields, f)))
        {
            if (Error(field, Of(field.Key), people, text, today, drawn) is { } message)
            {
                errors.Add(new(field.Key, message));
            }
        }

        return errors;
    }

    private static string? Error(DynamicField field, DynamicAnswer a, IReadOnlyList<DynamicOption>? people, IzzyText text, DateOnly today, bool drawn)
    {
        if (drawn && field.Type == DynamicFieldType.DateRange && a.Range is { IsEmpty: false } && (a.Range.Start is null || a.Range.End is null))
        {
            // The range field says it's incomplete itself.
            return null;
        }

        if (drawn && field.Type is DynamicFieldType.Number or DynamicFieldType.Money or DynamicFieldType.Choice or DynamicFieldType.Person or DynamicFieldType.MultipleChoice
            or DynamicFieldType.Date or DynamicFieldType.DateRange or DynamicFieldType.Time && a.HasValue(field.Type))
        {
            // The controls check a number's, day's or time's range and a choice among their options themselves.
            return null;
        }

        if (!a.HasValue(field.Type))
        {
            if (!field.Required)
            {
                return null;
            }

            // A question as its label ("Does this hire need a badge?") is kept whole: "Answer: Does this hire need a badge?"
            if (field.Label.TrimEnd().EndsWith('?'))
            {
                return ValidationText.Format(text.ValidationQuestion, field.Label.Trim());
            }

            var format = field.Type == DynamicFieldType.YesNo ? text.ValidationYesNo : Picks(field.Type) ? text.ValidationSelect : text.ValidationEnter;
            return ValidationText.Format(format, ValidationText.Lower(field.Label));
        }

        var label = field.Label;
        switch (field.Type)
        {
            case DynamicFieldType.Number or DynamicFieldType.Money:
                return (DynamicLimit.Number(field.Min), DynamicLimit.Number(field.Max)) switch
                {
                    ({ } min, { } max) when a.Number < min || a.Number > max => ValidationText.Format(text.ValidationRange, label, Number(min), Number(max)),
                    ({ } min, null) when a.Number < min => ValidationText.Format(text.NumberTooLow, label, Number(min)),
                    (null, { } max) when a.Number > max => ValidationText.Format(text.NumberTooHigh, label, Number(max)),
                    _ => null,
                };
            case DynamicFieldType.Date or DynamicFieldType.DateRange:
            {
                var (first, last) = field.Type == DynamicFieldType.Date ? (a.Date, a.Date) : (a.Range!.Start, a.Range.End);
                return (DynamicLimit.Day(field.Min, today), DynamicLimit.Day(field.Max, today)) switch
                {
                    ({ } min, _) when first < min => string.Format(CultureInfo.CurrentCulture, text.TooEarly, label, Day(min, CultureInfo.CurrentCulture)),
                    (_, { } max) when last > max => string.Format(CultureInfo.CurrentCulture, text.TooLate, label, Day(max, CultureInfo.CurrentCulture)),
                    _ => null,
                };
            }
            case DynamicFieldType.Time:
                return (DynamicLimit.Time(field.Min), DynamicLimit.Time(field.Max)) switch
                {
                    // A window across midnight, as TimeField takes it: 22:00 to 06:00.
                    ({ } min, { } max) when min > max => a.Time >= min || a.Time <= max ? null
                        : string.Format(CultureInfo.CurrentCulture, text.TimeOutsideWindow, label, min.ToString("t", CultureInfo.CurrentCulture), max.ToString("t", CultureInfo.CurrentCulture)),
                    ({ } min, _) when a.Time < min => string.Format(CultureInfo.CurrentCulture, text.TooEarly, label, min.ToString("t", CultureInfo.CurrentCulture)),
                    (_, { } max) when a.Time > max => string.Format(CultureInfo.CurrentCulture, text.TooLate, label, max.ToString("t", CultureInfo.CurrentCulture)),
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

        if (field.MinLength is { } fewest && a.Text is { } shortText && shortText.Trim().Length < fewest)
        {
            return ValidationText.Format(text.ValidationMinLength, label, fewest);
        }

        return null;

        static string Number(decimal n) => n.ToString("G29", CultureInfo.CurrentCulture);
    }

    /// <summary>
    /// Whether <paramref name="rule"/> holds for these answers: as a field's ShowIf decides, for rules of your own
    /// such as an approval step that applies over an amount (a single condition converts to a rule). A condition on a
    /// field that doesn't show doesn't hold.
    /// </summary>
    public bool Holds(IReadOnlyList<DynamicField> fields, DynamicRule rule) =>
        Shows(fields, new DynamicField { Key = "", Label = "", ShowIf = rule });

    /// <summary>
    /// A field's answer as text, as <see cref="DynamicDetails"/> shows it: a choice's label, money in its currency
    /// ($2,399.00), a day in full (December 19, 2026), a range (Jan 5–9 written out), Yes or No, a person's name,
    /// files' names. Null when there's no answer. For titles and summaries made from answers.
    /// </summary>
    public string? Display(DynamicField field, IReadOnlyList<DynamicOption>? people = null, string? currency = null, IzzyText? text = null)
    {
        if (!TryGetValue(field.Key, out var a) || !a.HasValue(field.Type))
        {
            return null;
        }

        text ??= new IzzyText();
        var culture = CultureInfo.CurrentCulture;
        return field.Type switch
        {
            DynamicFieldType.Number => a.Number?.ToString("#,##0.##########", culture),
            DynamicFieldType.Money => a.Number?.ToString("C", Money(currency, culture)),
            DynamicFieldType.Date => Day(a.Date!.Value, culture),
            DynamicFieldType.DateRange => a.Range switch
            {
                { Start: { } start, End: { } end } when start != end => string.Format(culture, text.FilterBetween, Day(start, culture), Day(end, culture)),
                { Start: { } start, End: { } } => Day(start, culture),
                { Start: { } start } => string.Format(culture, text.RangeFrom, Day(start, culture)),
                _ => string.Format(culture, text.RangeUntil, Day(a.Range!.End!.Value, culture)),
            },
            DynamicFieldType.Time => a.Time?.ToString("t", culture),
            DynamicFieldType.YesNo => a.Flag == true ? text.Yes : text.No,
            DynamicFieldType.Choice => field.OptionLabel(a.Text!),
            DynamicFieldType.MultipleChoice => string.Join(", ", a.Choices.Select(field.OptionLabel)),
            DynamicFieldType.Person => people?.FirstOrDefault(p => p.Value == a.Text)?.Label ?? a.Text,
            DynamicFieldType.Files => string.Join(", ", a.KeptFiles.Select(f => f.Name)),
            _ => a.Text?.Trim(),
        };
    }

    // A day as the culture writes it in full, without the weekday: December 19, 2026.
    internal static string Day(DateOnly day, CultureInfo culture) =>
        day.ToString(culture.DateTimeFormat.LongDatePattern.Replace("dddd", "").Trim(' ', ',', '.'), culture);

    internal static NumberFormatInfo Money(string? currency, CultureInfo culture)
    {
        if (currency is not { Length: > 0 } code)
        {
            return culture.NumberFormat;
        }

        var format = (NumberFormatInfo)culture.NumberFormat.Clone();
        format.CurrencySymbol = DynamicCurrency.Symbol(code, culture);
        return format;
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
    public static string Symbol(string code, CultureInfo culture) =>
        Symbols.GetOrAdd((code, culture.Name), static key => Find(key.Code, CultureInfo.GetCultureInfo(key.Culture)));

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string Code, string Culture), string> Symbols = new();

    private static string Find(string code, CultureInfo culture)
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
