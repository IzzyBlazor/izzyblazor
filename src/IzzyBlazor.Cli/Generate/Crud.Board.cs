namespace IzzyBlazor.Cli;

/// <summary>
/// --board, --board-ask and --board-card (Pages mode, Pro): the list as a board too, a column for each value of a choice,
/// behind a Board / List switch. The board shows what the grid would (its search, filters and view), reads its columns
/// through the store, and saves a move as a bulk action saves a row. A phone has the list only.
/// </summary>
static partial class Crud
{
    /// <summary>The board's choice, its columns in order (an enum's values, or null for records with none) and what to record.</summary>
    sealed record BoardPick(ModelField Field, IReadOnlyList<EnumValue?> Columns, string Pick);

    /// <summary>A column that asks for a reason, and the text field it's saved in.</summary>
    sealed record BoardAsk(EnumValue Column, ModelField Reason);

    const string BoardUsage = "such as --board Status, or --board Status:New+Open+OnHold for some of its columns";

    /// <summary>
    /// --board Status or Status:New+Open: the choice the board's columns are, all of them in the enum's order or those
    /// named. Null for none, and when a pick recorded earlier can't be made now.
    /// </summary>
    static BoardPick? PickBoard(ModelInfo info, string text, bool given, List<string> written)
    {
        if (IsNone(text)) return null;
        try
        {
            var parts = text.Split(['\n', ','], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 1) throw new UsageException($"--board {info.Name} takes one choice, {BoardUsage}.");
            var colon = parts[0].IndexOf(':');
            var named = colon < 0 ? parts[0] : parts[0][..colon].Trim();
            if (FieldNamed(info, named) is not { Kind: FieldKind.Enum } field)
                throw new UsageException($"--board {info.Name}: \"{named}\" isn't a choice (an enum) of {info.Name}'s, {BoardUsage}. Its choices: {OrNone(info.Fields.Where(f => f.Kind == FieldKind.Enum && !f.Flags).Select(f => f.Name))}.");
            if (field.Flags) throw new UsageException(OneValue(info, "board", field));
            if (field.ReadOnly) throw new UsageException($"--board {info.Name}: {field.Name} is read-only, and moving a card sets it.");
            // Records with none come first, before the work starts. A [Required] one is null only in a new form.
            var hasNone = field.Nullable && !field.Required;
            if (colon < 0) return new(field, [.. hasNone ? new EnumValue?[] { null } : [], .. field.Values], field.Name);
            var columns = new List<EnumValue?>();
            foreach (var value in parts[0][(colon + 1)..].Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                // "none" is the records with no value, also where the enum has a None of its own.
                var none = hasNone && value == "none";
                var choice = none ? null : field.Values.FirstOrDefault(v => v.Name == value) ?? field.Values.FirstOrDefault(v => v.Name.Equals(value, StringComparison.OrdinalIgnoreCase));
                if (choice is null && !none && !(hasNone && value.Equals("none", StringComparison.OrdinalIgnoreCase)))
                {
                    var why = $"{info.Name}.{field.Name} has no {value}. It takes {string.Join(", ", field.Values.Select(v => v.Name))}{(hasNone ? " or none" : "")}.";
                    if (given) throw new UsageException($"--board {info.Name}: {why}");
                    written.Add($"The board's column {value} was chosen on an earlier run and is left out: {why}");
                    continue;
                }
                if (!columns.Contains(choice)) columns.Add(choice);
            }
            if (columns.Count < 2) throw new UsageException($"--board {info.Name}: a board needs at least two columns, {BoardUsage}.");
            return new(field, columns, $"{field.Name}:{string.Join('+', columns.Select(c => c?.Name ?? "none"))}");
        }
        catch (UsageException e) when (!given)
        {
            written.Add($"{info.Name}'s board {text} was chosen on an earlier run and crud can't make it now: left out. ({e.Message})");
            return null;
        }
    }

    /// <summary>--board-ask OnHold:HoldReason: the columns that ask for a reason first, each with the text field that keeps it.</summary>
    static List<BoardAsk> PickBoardAsks(ModelInfo info, BoardPick board, string text, bool given, bool canEdit, List<string> written)
    {
        var asks = new List<BoardAsk>();
        if (IsNone(text)) return asks;
        foreach (var entry in text.Split(['\n', ','], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = entry.IndexOf(':');
            var column = colon <= 0 ? null : board.Columns.FirstOrDefault(c => c is not null && c.Name.Equals(entry[..colon].Trim(), StringComparison.OrdinalIgnoreCase));
            var field = colon <= 0 ? null : FieldNamed(info, entry[(colon + 1)..].Trim());
            var text_ = info.Fields.Where(f => TakesReason(info, f)).Select(f => f.Name);
            string? why = colon <= 0 ? $"\"{entry}\" isn't a column and the text field that keeps its reason, such as --board-ask OnHold:HoldReason"
                : !canEdit ? "editing is off (--actions has no edit), so no card moves"
                : column is null ? $"the board has no column {entry[..colon].Trim()}. Its columns: {OrNone(board.Columns.OfType<EnumValue>().Select(c => c.Name))}"
                : field is null ? $"{info.Name} has no column {entry[(colon + 1)..].Trim()} to keep the reason in: add it to the class, such as public string? {entry[(colon + 1)..].Trim()} {{ get; set; }}. Its text: {OrNone(text_)}"
                : !TakesReason(info, field) ? $"{field.Name} can't keep the reason: it has to be text people can write. {info.Name}'s text: {OrNone(text_)}"
                : asks.Any(a => a.Column == column) ? $"{column.Name} is given twice" : null;
            if (why is null) asks.Add(new(column!, field!));
            else if (given) throw new UsageException($"--board-ask {info.Name}: {why}.");
            else written.Add($"{info.Name}'s board reason {entry} was chosen on an earlier run and crud can't make it now: left out ({why}).");
        }
        return asks;
    }

    static bool TakesReason(ModelInfo info, ModelField f) => !f.ReadOnly && f.Kind is FieldKind.Text or FieldKind.LongText && info.References.All(r => r.Property != f.Name);

    /// <summary>--board-card Priority,Due: what a card shows under its name. Null when nothing recorded can be shown now.</summary>
    static List<ModelField>? PickBoardCard(ModelInfo info, string text, bool given, IReadOnlySet<string> links, List<string> written)
    {
        var fields = new List<ModelField>();
        if (IsNone(text)) return fields;
        foreach (var name in text.Split(['\n', ','], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var field = FieldNamed(info, name);
            string? why = field is null ? $"{info.Name} has no column {name}. Its columns: {OrNone(info.Fields.Select(f => FieldName(info, f)))}"
                : field.Flags ? $"{name} can have several values at once ([Flags])"
                : !links.Contains(field.Name) && info.References.Any(r => r.Property == field.Name) ? $"{name} is a link crud can't read the name of: the linked model has to be in the same DbContext"
                : null;
            if (why is null)
            {
                if (!fields.Contains(field!)) fields.Add(field!);
            }
            else if (given) throw new UsageException($"--board-card {info.Name}: {why}.");
            else written.Add($"{info.Name}'s board card field {name} was chosen on an earlier run and is left out ({why}).");
        }
        return fields.Count == 0 && !given ? null : fields;
    }

    // The columns as the page lists them: the value a card's column is, its title, and the C# a move sets.
    static List<IReadOnlyDictionary<string, object>> BoardColumnRecords(BoardPick board, string type) =>
        [.. board.Columns.Select(c => (IReadOnlyDictionary<string, object>)new Dictionary<string, object>
        {
            ["Value"] = c?.Name ?? "none", ["Label"] = c?.Label ?? "Not set", ["Code"] = c is null ? "null" : $"{type}.{c.Name}",
        })];

    static List<IReadOnlyDictionary<string, object>> BoardAskRecords(IEnumerable<BoardAsk> asks) =>
        [.. asks.Select(a => (IReadOnlyDictionary<string, object>)new Dictionary<string, object>
        {
            ["Value"] = a.Column.Name, ["Label"] = a.Column.Label, ["Field"] = a.Reason.Name, ["FieldLabel"] = a.Reason.Label,
            ["Max"] = a.Reason.MaxLength > 0 ? a.Reason.MaxLength.ToString(System.Globalization.CultureInfo.InvariantCulture) : "null",
        })];

    // A card's lines: each field's text in C#, null when it has none, and its label where the value doesn't say what it is.
    static List<IReadOnlyDictionary<string, object>> BoardCardRecords(IEnumerable<ModelField> fields, Func<ModelField, string> typeOf, IReadOnlyDictionary<string, Dictionary<string, object>> references) =>
        [.. fields.Select((f, i) =>
        {
            var linked = references.GetValueOrDefault(f.Name);
            var value = $"x.{f.Name}";
            var dot = f.Nullable ? "?." : ".";
            var text = linked is not null ? $"({linked["Text"]})" : f.Kind switch
            {
                FieldKind.Enum => $"({value} switch {{ {string.Join(", ", f.Values.Select(v => $"{typeOf(f)}.{v.Name} => \"{v.Label}\""))}, _ => null }})",
                FieldKind.Bool => $"({value} == true ? \"{f.ShortLabel}\" : null)",
                _ when Format(f.Kind) is { Length: > 0 } format => $"{value}{dot}ToString(\"{format}\")",
                FieldKind.Time => $"{value}{dot}ToString(\"t\")",
                FieldKind.Integer or FieldKind.Decimal or FieldKind.Guid => $"{value}{dot}ToString()",
                _ => value,
            };
            var says = linked is null && f.Kind is FieldKind.Integer or FieldKind.Decimal or FieldKind.Money or FieldKind.Date or FieldKind.DateTime or FieldKind.Time;
            return (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { ["Text"] = text, ["Var"] = $"line{i + 1}", ["Prefix"] = says ? f.ShortLabel + Zone(f) + ": " : "" };
        })];
}
