using System.Text.RegularExpressions;

namespace IzzyBlazor.Cli;

/// <summary>
/// --views and --bulk (Pages mode, Pro): the list's tabs, each a named filter with a count, and what people can do to the
/// rows they select. Both are written into the page; the store, its interface and the export stay as every set has them:
/// a view is a filter they already take, and each selected record is saved or deleted through the store on its own.
/// </summary>
static partial class Crud
{
    /// <summary>One tab: its words, its key in the address (?view=unassigned) and the conditions a record in it meets; none is every record.</summary>
    sealed record ListView(string Name, string Key, IReadOnlyList<ViewCondition> Conditions);

    /// <summary>A field and the values it can have: an enum's names, yes or no, <c>me</c> (the logged-in person's account) or <c>none</c>.</summary>
    sealed record ViewCondition(ModelField Field, string Named, IReadOnlyList<string> Values, bool Linked);

    const string ViewsUsage = "such as --views \"Yours=Assignee:me,Unassigned=Assignee:none,Open=Status:New+Open,All\", or --views Status for All and a tab for each status";

    /// <summary>
    /// --views Yours=Assignee:me,Open=Status:New+Open,All: the tabs in the order given. A field alone (Status) is All and
    /// a tab for each of its values; several conditions in one view are parted by spaces. Empty for none.
    /// </summary>
    /// <param name="given">Picked on this run; otherwise recorded by an earlier one, and a view crud can't make now is left out.</param>
    /// <param name="noMe">Why this app has no <c>me</c>, or null when it has.</param>
    /// <returns>The tabs, and the picks to record: a field alone stays one, so a value added to its enum later gets its tab.</returns>
    static (List<ListView> Views, List<string> Picks) PickViews(ModelInfo info, string text, bool given, IReadOnlySet<string> accountLinks, string? noMe, List<string> written)
    {
        var views = new List<ListView>();
        var picks = new List<string>();
        if (IsNone(text)) return (views, picks);
        void Add(ListView view)
        {
            if (view.Key.Length == 0) throw new UsageException($"--views {info.Name}: \"{view.Name}\" has no letters or digits to name it by in the page's address.");
            if (views.FirstOrDefault(v => v.Key == view.Key) is { } same)
                throw new UsageException($"--views {info.Name}: " + (same.Name == view.Name ? $"two views are named {view.Name}." : $"{same.Name} and {view.Name} would have the same address (?view={view.Key}): rename one."));
            views.Add(view);
        }
        foreach (var entry in text.Split(['\n', ','], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var equals = entry.IndexOf('=');
                if (equals < 0)
                {
                    if (entry.Equals("All", StringComparison.OrdinalIgnoreCase))
                    {
                        Add(new("All", "all", []));
                        picks.Add("All");
                        continue;
                    }
                    if (FieldNamed(info, entry) is not { Kind: FieldKind.Enum } each)
                        throw new UsageException($"--views {info.Name}: \"{entry}\" is neither All nor a choice (an enum) of {info.Name}'s. A view is a name and what its records have, {ViewsUsage}.");
                    if (each.Flags) throw new UsageException(OneValue(info, "views", each));
                    if (views.All(v => v.Conditions.Count > 0)) Add(new("All", "all", []));
                    foreach (var value in each.Values)
                    {
                        // Labels that make the same address (A and A+), or none, go by the value's own name.
                        bool Free(string key) => key.Length > 0 && views.All(v => v.Key != key);
                        var key = new[] { Slug(value.Label), Slug(value.Name), Slug($"{each.Name}-{value.Name}") }.FirstOrDefault(Free) ?? $"view-{views.Count + 1}";
                        Add(new(value.Label, key, [new(each, each.Name, [value.Name], false)]));
                    }
                    picks.Add(FieldName(info, each));
                    continue;
                }
                var name = ModelReader.Safe(entry[..equals].Trim());
                var conditions = entry[(equals + 1)..].Split(' ', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                    .Select(c => Condition(info, name, c, accountLinks, noMe)).ToList();
                if (name.Length == 0 || conditions.Count == 0)
                    throw new UsageException($"--views {info.Name}: \"{entry}\" isn't a view. It's a name and what its records have, {ViewsUsage}.");
                var made = new ListView(name, Slug(name), conditions);
                Add(made);
                picks.Add(Written(made));
            }
            catch (UsageException e) when (!given)
            {
                written.Add($"{info.Name}'s view {entry} was chosen on an earlier run and crud can't make it now: left out. ({e.Message})");
            }
        }
        return (views, picks);
    }

    static string OneValue(ModelInfo info, string option, ModelField f) =>
        $"--{option} {info.Name}: {f.Name} can have several values at once ([Flags]), and --{option} goes by one.";

    static ViewCondition Condition(ModelInfo info, string view, string text, IReadOnlySet<string> accountLinks, string? noMe)
    {
        var colon = text.IndexOf(':');
        if (colon <= 0 || colon == text.Length - 1)
            throw new UsageException($"--views {info.Name}: {view}'s \"{text}\" isn't a field and its value, {ViewsUsage}.");
        var named = text[..colon];
        var field = FieldNamed(info, named) ?? throw new UsageException($"--views {info.Name}: {info.Name} has no column {named}. Its columns: {OrNone(info.Fields.Select(f => FieldName(info, f)))}.");
        if (field.Flags) throw new UsageException(OneValue(info, "views", field));
        var linked = info.References.Any(r => r.Property == field.Name);
        var values = text[(colon + 1)..].Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        string Value(string value)
        {
            // An enum's own None or Me comes first.
            if (field.Values.FirstOrDefault(v => v.Name.Equals(value, StringComparison.OrdinalIgnoreCase)) is { } choice) return choice.Name;
            if (value.Equals("none", StringComparison.OrdinalIgnoreCase))
                return field.Nullable || !linked && Searchable(field) ? "none"
                    : throw new UsageException($"--views {info.Name}: {view} asks for no {FieldName(info, field)}, and every {info.Name} has one: {field.Name} can't be null.");
            if (value.Equals("me", StringComparison.OrdinalIgnoreCase) && (accountLinks.Contains(field.Name) || !linked && field.Kind == FieldKind.Text))
                return noMe is null ? "me" : throw new UsageException($"--views {info.Name}: {view} asks for the logged-in person's records (me), and {noMe}");
            if (field.Kind == FieldKind.Bool && value.ToLowerInvariant() is "yes" or "true" or "no" or "false") return value.ToLowerInvariant() is "yes" or "true" ? "yes" : "no";
            var takes = field.Kind switch
            {
                FieldKind.Enum => string.Join(", ", field.Values.Select(v => v.Name)) + (field.Nullable ? " or none" : ""),
                FieldKind.Bool => "yes or no",
                _ when accountLinks.Contains(field.Name) || !linked && field.Kind == FieldKind.Text => "me (the logged-in person's account) or none",
                _ when field.Nullable => "none, for records without one",
                _ => null,
            };
            throw new UsageException($"--views {info.Name}: {view} can't ask for {FieldName(info, field)}:{value}. " + (takes is null
                ? $"A view goes by a choice, a yes-no, an account or a field that can be empty, and {FieldName(info, field)} is none of them." : $"{FieldName(info, field)} takes {takes}."));
        }
        return new(field, FieldName(info, field), [.. values.Select(Value).Distinct()], linked);
    }

    static string Slug(string words) => Regex.Replace(words.ToLowerInvariant(), @"[^\p{L}\p{Nd}]+", "-").Trim('-');

    // A view as recorded, and as --views takes it.
    static string Written(ListView v) => $"{v.Name}={string.Join(' ', v.Conditions.Select(c => $"{c.Named}:{string.Join('+', c.Values)}"))}";

    // A view's filter in C#, by the store's names for the fields.
    static string FilterCode(ListView view)
    {
        static string One(ViewCondition c)
        {
            var key = $"\"{c.Field.Name.ToLowerInvariant()}\"";
            string Where(string value) => value switch
            {
                "none" when c.Field.Values.All(v => v.Name != "none") => $"Filter.Where({key}, FilterOperator.{(!c.Linked && Searchable(c.Field) ? "IsEmpty" : "IsNull")})",
                "me" when c.Field.Values.All(v => v.Name != "me") => $"Filter.Where({key}, FilterOperator.Equals, _me)",
                _ when c.Field.Kind == FieldKind.Bool => $"Filter.Where({key}, FilterOperator.Equals, {(value == "yes" ? "true" : "false")})",
                _ => $"Filter.Where({key}, FilterOperator.Equals, \"{value}\")",
            };
            if (c.Values.Count == 1) return Where(c.Values[0]);
            return c.Field.Kind == FieldKind.Enum && !c.Values.Contains("none")
                ? $"Filter.In({key}, [{string.Join(", ", c.Values.Select(v => $"\"{v}\""))}])"
                : $"Filter.Any({string.Join(", ", c.Values.Select(Where))})";
        }
        return view.Conditions.Count switch { 0 => "null", 1 => One(view.Conditions[0]), _ => $"Filter.All({string.Join(", ", view.Conditions.Select(One))})" };
    }

    static List<IReadOnlyDictionary<string, object>> ViewRecords(IReadOnlyList<ListView> views) =>
        [.. views.Select((v, i) => (IReadOnlyDictionary<string, object>)new Dictionary<string, object>
        {
            ["Name"] = v.Name, ["Key"] = v.Key, ["First"] = i == 0, ["Index"] = i.ToString(System.Globalization.CultureInfo.InvariantCulture), ["Filter"] = FilterCode(v),
        })];

    static bool AsksForMe(IEnumerable<ListView> views) => views.Any(v => v.Conditions.Any(c => c.Values.Contains("me") && c.Field.Kind != FieldKind.Enum));

    /// <summary>--bulk Status,Assignee,Delete: the fields people can set on the rows they select, and whether they can delete them.</summary>
    static (List<ModelField> Fields, bool Delete) PickBulk(ModelInfo info, string text, bool given, IReadOnlyCollection<string> actions, IReadOnlySet<string> links, List<string> written)
    {
        var fields = new List<ModelField>();
        var delete = false;
        if (IsNone(text)) return (fields, false);
        foreach (var name in text.Split(['\n', ','], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var isDelete = name.Equals("Delete", StringComparison.OrdinalIgnoreCase);
            var field = isDelete ? null : FieldNamed(info, name);
            var linked = field is not null && info.References.Any(r => r.Property == field.Name);
            string? why = isDelete ? actions.Contains("Delete") ? null : "deleting is off (--actions has no delete)"
                : field is null ? $"{info.Name} has no column {name}. It takes Delete, choices, yes-no fields and links: {OrNone(info.Fields.Where(f => !f.ReadOnly && (links.Contains(f.Name) || f.Kind is FieldKind.Enum or FieldKind.Bool)).Select(f => FieldName(info, f)))}"
                : !actions.Contains("Edit") ? "editing is off (--actions has no edit)"
                : field.ReadOnly ? $"{name} is read-only"
                : field.Flags ? $"{name} can have several values at once ([Flags]), and this sets one"
                : links.Contains(field.Name) || !linked && field.Kind is FieldKind.Enum or FieldKind.Bool ? null
                : linked ? $"{name} is a link crud has no picker for: the linked model has to be in the same DbContext"
                : $"{name} is neither a choice, a yes-no nor a link";
            if (why is null)
            {
                if (isDelete) delete = true;
                else if (!fields.Contains(field!)) fields.Add(field!);
            }
            else if (given) throw new UsageException($"--bulk {info.Name}: {why}.");
            else written.Add($"{info.Name}'s bulk action {name} was chosen on an earlier run and crud can't make it now: left out ({why}).");
        }
        return (fields, delete);
    }

    // What the page needs of each field set in bulk, beside the field's own record: how it's chosen, and its words.
    static List<IReadOnlyDictionary<string, object>> BulkRecords(IReadOnlyList<ModelField> fields, List<IReadOnlyDictionary<string, object>> records, bool me, IReadOnlySet<string> accountLinks) =>
        [.. fields.Zip(records, (f, record) =>
        {
            var linked = (bool)record["IsReference"];
            var label = Lower(linked ? (string)record["RefLabel"] : f.Label);
            return (IReadOnlyDictionary<string, object>)new Dictionary<string, object>(record)
            {
                ["IsRecord"] = linked,
                ["IsChoice"] = !linked && f.Kind == FieldKind.Enum,
                ["IsYesNo"] = !linked && f.Kind == FieldKind.Bool,
                ["Words"] = label,
                ["Icon"] = accountLinks.Contains(f.Name) ? "UserCheck" : linked ? "Link" : f.Kind == FieldKind.Bool ? "ToggleLeft" : "CircleDot",
                ["Optional"] = f.Nullable,
                // An account's text key can be the logged-in person's own: a button of its own.
                ["CanBeMe"] = me && f.Kind == FieldKind.Text && accountLinks.Contains(f.Name),
            };
        })];
}
