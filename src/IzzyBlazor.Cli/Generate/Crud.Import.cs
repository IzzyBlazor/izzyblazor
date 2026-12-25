using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IzzyBlazor.Cli;

/// <summary>
/// --import (Pro, either mode): the list imports a CSV file, in a page of its own (Import.razor) with its columns and checks
/// in Data/{Name}Import.cs, which belong to the set of pages as its form does. The store saves an import in one go
/// (ImportAsync), so its interface has it once any set of the model's pages imports.
/// </summary>
static partial class Crud
{
    /// <param name="Match">The fields that together find the record a row is; empty when every row adds one.</param>
    sealed record ImportPick(IReadOnlyList<ModelField> Match);

    const string ImportUsage = "such as --import Email, --import Warehouse+Sku for a pair, or --import new to add every row";

    /// <summary>--import Email, Warehouse+Sku, new or none. Null for no import.</summary>
    /// <param name="info">The model as the pages show it: a row fills in the form's fields.</param>
    static ImportPick? PickImport(ModelInfo info, string text, bool given, bool keyInput, IReadOnlySet<string> links, List<string> written)
    {
        if (IsNone(text)) return null;
        if (text.Trim().Equals("new", StringComparison.OrdinalIgnoreCase)) return new([]);
        var match = new List<ModelField>();
        if (text.Split(['\n', ','], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Length > 1)
            throw new UsageException($"--import {info.Name} takes one way to find a record: put + between fields that find it together, {ImportUsage}.");
        foreach (var name in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var isKey = name.Equals(info.Key.Name, StringComparison.OrdinalIgnoreCase);
            var field = isKey ? info.Key : FieldNamed(info, name);
            var linked = field is not null && info.References.Any(r => r.Property == field.Name);
            string? why = field is null ? $"{info.Name} has no column {name} on these pages"
                : isKey ? keyInput ? null : $"{name} is made by the app, so files don't have it"
                : field.ReadOnly ? $"{name} is read-only"
                : field.Flags ? $"{name} can have several values at once ([Flags])"
                : links.Contains(field.Name) ? null
                : linked ? $"{name} is a link crud has no picker for: the linked model has to be in the same DbContext"
                : field.Kind is FieldKind.Text or FieldKind.Email or FieldKind.Phone or FieldKind.Url or FieldKind.Integer or FieldKind.Date or FieldKind.Enum ? null
                : $"{name} can't tell one record from another";
            if (why is null)
            {
                if (!match.Contains(field!)) match.Add(field!);
            }
            else if (given) throw new UsageException($"--import {info.Name}: {why}. Give the field that finds a record, {ImportUsage}.");
            else
            {
                written.Add($"{info.Name}'s import found records by {text}, and crud can't make it now: left out ({why}).");
                return null;
            }
        }
        if (match.Count == 0) throw new UsageException($"--import {info.Name} takes the field that finds a record, {ImportUsage}.");
        return new(match);
    }

    static string PickOf(ModelInfo info, ImportPick pick) => pick.Match.Count == 0 ? "new" : string.Join('+', pick.Match.Select(f => FieldName(info, f)));

    // A set whose pages can't import any more (no Add, or the http store) keeps its choice, and asks nothing of the store.
    static bool Imports(JsonObject set) => ActionsOf(set).Contains("Add") && (string?)set["Store"] != "Http" && Recording(set["Import"]) is { Length: > 0 } pick && !IsNone(pick);

    static string Recording(JsonNode? value) => value is JsonArray list ? string.Join("\n", list.Select(v => v?.ToString())) : value?.ToString() ?? "";

    /// <summary>The import's facts and tokens.</summary>
    static void AddImport(Dictionary<string, object> facts, Dictionary<string, string> tokens, ModelInfo info, string name, ImportPick? pick, bool storeImports, IReadOnlyList<ModelField> form, bool keyInput,
        IReadOnlyCollection<ModelField> list, IReadOnlyDictionary<string, Dictionary<string, object>> references, Func<ModelField, string> typeOf, bool canEdit, bool split)
    {
        facts["HasImport"] = pick is not null;
        facts["StoreImports"] = storeImports;
        var match = pick?.Match ?? [];
        facts["ImportMatches"] = match.Count > 0;
        facts["ImportUpdates"] = match.Count > 0 && canEdit;
        facts["ChecksUpdate"] = match.Count > 0 && canEdit && split;
        var (title, last) = Title(info.Fields);
        List<ModelField> fields = pick is null ? [] : keyInput ? [info.Key, .. form] : [.. form];
        string Label(ModelField f) => references.TryGetValue(f.Name, out var link) ? (string)link["Label"] : f.Label + Zone(f);
        facts["ImportFields"] = fields.Select(f => (IReadOnlyDictionary<string, object>)new Dictionary<string, object>
        {
            ["Name"] = f.Name,
            ["Label"] = Label(f),
            ["Needed"] = NeededInFile(f, f == info.Key, references.ContainsKey(f.Name)) ? "true" : "false",
            ["Example"] = references.TryGetValue(f.Name, out var to) && to["Searchable"] is false ? "1" : Example(f, references.ContainsKey(f.Name), Lower(Label(f))),
            // What finds a record always shows, unless the row is named by it.
            ["Shown"] = list.Contains(f) || match.Contains(f) && f != title && f != last ? "true" : "false",
            ["OtherNames"] = string.Concat(OtherNames(f, references.ContainsKey(f.Name), Label(f)).Select(n => $", \"{n}\"")),
            ["Read"] = (match.Count == 0 ? "" : match.Contains(f) || f == info.Key ? "if (!found) " : "") + Reader(f, typeOf(f), references.GetValueOrDefault(f.Name)),
        }).ToList();
        facts["MatchParts"] = match.Select((f, i) => (IReadOnlyDictionary<string, object>)new Dictionary<string, object>
        {
            ["IsText"] = IsText(f) && !references.ContainsKey(f.Name),
            ["In"] = $"Filter.In(\"{f.Name.ToLowerInvariant()}\", some.Select(r => (object?)r.Record.{f.Name}{(f.Kind == FieldKind.Enum ? ".ToString()" : "")}).Distinct())",
            ["Comma"] = i < match.Count - 1 ? "," : "",
        }).ToList();
        tokens["MatchFields"] = string.Join(", ", match.Select(f => $"\"{f.Name}\""));
        tokens["MatchWords"] = Them([.. match.Select(f => Lower(Label(f)))]);
        tokens["MatchExists"] = match.Count > 1 ? "exist" : "exists";
        // Text ignoring case and the spaces around it; a date and time by its ticks' own text.
        var parts = match.Select(f => IsText(f) && !references.ContainsKey(f.Name) ? $"x.{f.Name}{(f.Nullable ? "?" : "")}.Trim().ToLowerInvariant()"
            : f.Kind == FieldKind.Date ? $"{{x.{f.Name}:yyyy-MM-dd}}" : $"x.{f.Name}").ToList();
        tokens["MatchKey"] = match.Count == 0 ? "\"\"" : "$\"" + string.Join("\\n", parts.Select(p => p.StartsWith('{') ? p : $"{{{p}}}")) + "\"";
        tokens["KeyComparer"] = IsText(info.Key) ? "StringComparer.OrdinalIgnoreCase" : "";
        tokens["KeyLower"] = info.Key.Name.ToLowerInvariant();
        tokens["AndCanUpdate"] = (bool)facts["ChecksUpdate"] ? " && _canUpdate" : "";
        tokens["ImportRowName"] = last is not null ? $"$\"{{x.{title!.Name}}} {{x.{last.Name}}}\".Trim()"
            : title is not null ? $"x.{title.Name}"
            : match.Count > 0 ? $"string.Join(\", \", {name}Import.Match.Select(f => row.Values.GetValueOrDefault(f)))"
            : "$\"Row {row.Row}\"";
        var needed = fields.Where(f => match.Contains(f) || NeededInFile(f, f == info.Key, references.ContainsKey(f.Name))).Select(f => Lower(Label(f))).ToList();
        tokens["ColumnsHint"] = "Choose what each column in your file holds." + (needed.Count is > 0 and <= 5 ? $" A new {tokens["SingularLower"]} needs {Them(needed)}." : "");
    }

    static bool IsText(ModelField f) => f.Kind is FieldKind.Text or FieldKind.LongText or FieldKind.Email or FieldKind.Phone or FieldKind.Url;

    // What a new record can't do without: what the form asks for, and a date, which would otherwise be the year 1. A number,
    // a choice or a yes-no starts as the model has it.
    static bool NeededInFile(ModelField f, bool key, bool linked) =>
        key || f.Required && (linked ? !f.Nullable : IsText(f) || f.Nullable && f.Kind != FieldKind.Bool || !f.Nullable && f.Kind is FieldKind.Date or FieldKind.DateTime);

    // How a row reads the field's cell.
    static string Reader(ModelField f, string type, Dictionary<string, object>? link)
    {
        var set = $"\"{f.Name}\", x.{f.Name}, v => x.{f.Name} = v";
        if (link is not null) return $"row.Link{(f.Kind == FieldKind.Text ? "Text" : "")}({set}, {link["Camel"]}Found, \"{link["TargetSingular"]}\");";
        return f.Kind switch
        {
            FieldKind.Integer or FieldKind.Decimal => $"row.Number<{type}>({set});",
            FieldKind.Money => $"row.Number<{type}>({set}, \"C\");",
            FieldKind.Bool => $"row.YesNo({set});",
            FieldKind.Date => $"row.Date<{type}>({set}, \"{Format(FieldKind.Date)}\");",
            FieldKind.DateTime => $"row.Date<{type}>({set}, \"{Format(FieldKind.DateTime)}\");",
            FieldKind.Time => $"row.Time({set});",
            FieldKind.Enum => $"row.Choice<{type}>({set}, {string.Join(", ", f.Values.Select(v => $"({type}.{v.Name}, \"{v.Label}\")"))});",
            _ => $"row.Text({set});",
        };
    }

    static string Example(ModelField f, bool linked, string label)
    {
        var text = linked ? "Example " + label : f.Kind switch
        {
            FieldKind.Email => "nora@example.com",
            FieldKind.Phone => "555 0100",
            FieldKind.Url => "https://example.com",
            FieldKind.Integer => "1",
            FieldKind.Decimal => "1.5",
            FieldKind.Money => "1250.00",
            FieldKind.Bool => "yes",
            FieldKind.Date => $"{DateTime.Today.Year}-12-31",
            FieldKind.DateTime => $"{DateTime.Today.Year}-12-31 14:30",
            FieldKind.Time => "14:30",
            FieldKind.Enum => f.Values.FirstOrDefault()?.Label ?? "",
            _ => f.Name switch
            {
                "FirstName" or "GivenName" or "Forename" => "Nora",
                "LastName" or "Surname" or "FamilyName" => "Lind",
                _ => "Example " + label,
            },
        };
        return !linked && IsText(f) && f.MaxLength > 0 && text.Length > f.MaxLength ? text[..f.MaxLength].TrimEnd() : text;
    }

    // Other names spreadsheets and exports give the column, as CsvFile.Key makes them.
    static IEnumerable<string> OtherNames(ModelField f, bool linked, string label)
    {
        if (linked) return [Regex.Replace(label.ToLowerInvariant(), @"[^\p{L}\p{Nd}]", "") + "name"];
        return f.Name switch
        {
            "FirstName" or "GivenName" or "Forename" => ["first", "firstname", "givenname", "forename"],
            "LastName" or "Surname" or "FamilyName" => ["last", "lastname", "surname", "familyname"],
            _ => f.Kind switch
            {
                FieldKind.Email => ["email", "emailaddress", "mail"],
                FieldKind.Phone => ["phone", "phonenumber", "telephone", "mobile"],
                FieldKind.Url => ["website", "url", "web"],
                _ => [],
            },
        };
    }

    /// <summary>
    /// Whether the database keeps two records from having the same match, as far as the source says: [Index(…, IsUnique = true)]
    /// on the model, or HasIndex(…).IsUnique() in a DbContext or its configuration.
    /// </summary>
    static bool HasUniqueIndex(IReadOnlyList<(string Path, CompilationUnitSyntax Root)> trees, ModelInfo info, IReadOnlyList<ModelField> match)
    {
        if (match.Contains(info.Key)) return true;
        var names = match.Select(f => f.Name).ToHashSet();
        bool Same(string text) => Regex.Matches(text, @"(?<=\.)\w+|(?<=nameof\()\w+(?=\))|(?<="")\w+(?="")").Select(m => m.Value).ToHashSet().SetEquals(names);
        foreach (var (_, root) in trees)
        {
            foreach (var type in root.DescendantNodes().OfType<TypeDeclarationSyntax>().Where(t => t.Identifier.Text == info.Name))
                foreach (var index in type.AttributeLists.SelectMany(l => l.Attributes).Where(a => a.Name.ToString() is "Index" or "IndexAttribute"))
                    if (index.ArgumentList is { } arguments && arguments.Arguments.Any(a => a.NameEquals?.Name.Identifier.Text == "IsUnique" && a.Expression.ToString() == "true")
                        && Same(string.Join(' ', arguments.Arguments.Where(a => a.NameEquals is null).Select(a => a.ToString())))) return true;
            var text = root.ToString();
            if (!text.Contains("IsUnique", StringComparison.Ordinal) || !Regex.IsMatch(text, $@"\b{Regex.Escape(info.Name)}\b")) continue;
            foreach (Match index in Regex.Matches(text, @"HasIndex\((?<fields>[^;]*?)\)\s*(?:\.\w+\([^;()]*\)\s*)*\.IsUnique\(\s*\)", RegexOptions.None, TimeSpan.FromSeconds(1)))
                // The entity it's on: the last one named before it.
                if (Regex.Matches(text[..index.Index], @"(?:\bEntity|EntityTypeConfiguration|EntityTypeBuilder)<(?:[\w.:]*[.:])?(\w+)>").LastOrDefault()?.Groups[1].Value == info.Name && Same(index.Groups["fields"].Value)) return true;
        }
        return false;
    }

    /// <summary>
    /// Import given to a set of pages made before without it: its lines go into the files that are there, whatever else was
    /// changed in them since. What can't take them stays a conflict, but for the list's page: its button is said instead.
    /// </summary>
    /// <param name="route">The pages' address.</param>
    /// <param name="without">The same run without the import: its files are what the set's were before anyone changed them.</param>
    internal static Changeset WithImportAdded(Changeset changes, Changeset without, ProjectInfo project, string route, List<string> notes)
    {
        List<FileCreate> creates = [.. changes.Creates];
        List<TextInsert> inserts = [.. changes.Inserts];
        List<string> conflicts = [.. changes.Conflicts];
        List<string> kept = [];
        foreach (var path in changes.Conflicts)
        {
            var at = creates.FindIndex(c => c.Path == path);
            if (at < 0 || creates[at].Text is not { } text || project.ReadFile(path) is not { } disk) continue;
            var before = without.Creates.FirstOrDefault(c => c.Path == path)?.Text;
            if (path.EndsWith("/CsvImport.cs", StringComparison.Ordinal))
            {
                // Every import shares it, so a changed one stays as it is.
                kept.Add(path);
            }
            // This import's own files, left from before and changed since.
            else if (path.EndsWith("Import.cs", StringComparison.Ordinal) || path.EndsWith("/Import.razor", StringComparison.Ordinal)) continue;
            // The run without the import writes only what differs: the one there is as izzy made it.
            else if (before is null) inserts.Add(AppSettings.Replace(path, disk, text));
            else if (AddLines(before, text, disk) is { } merged)
            {
                if (merged == disk) kept.Add(path);
                // Made before the audit log: the import's lines call what the store doesn't have.
                else if (before.Contains("Audit audit", StringComparison.Ordinal) && !disk.Contains("Audit audit", StringComparison.Ordinal)
                    || before.Contains("RecordAsync(", StringComparison.Ordinal) && !disk.Contains("RecordAsync(", StringComparison.Ordinal)) continue;
                else inserts.Add(AppSettings.Replace(path, disk, merged));
            }
            else if (path.EndsWith("/Index.razor", StringComparison.Ordinal))
                notes.Add($"{path} was changed since izzy made it, so it's left as it is. Add the button where you want it: <Button Href=\"{route}/import\" Variant=\"ButtonVariant.Outline\" Accent=\"Accent.Neutral\" StartIcon=\"Lucide.Upload\">Import</Button>");
            else continue;
            creates.RemoveAt(at);
            conflicts.Remove(path);
        }
        // The import needs nothing from these, but they aren't what this run would write: theirs, or the model's changed.
        if (kept.Count > 0) notes.Add($"{Them(kept)} {(kept.Count == 1 ? "isn't" : "aren't")} what izzy would write now, so {(kept.Count == 1 ? "it was" : "they were")} left alone. To see what differs, run again with --diff --overwrite.");
        return new Changeset
        {
            Creates = creates, Inserts = inserts, Conflicts = conflicts,
            Packages = changes.Packages, Warnings = changes.Warnings, Deletes = changes.Deletes, Settings = changes.Settings, Generated = changes.Generated, Restore = changes.Restore,
        };
    }

    /// <summary>
    /// The lines <paramref name="after"/> adds to <paramref name="before"/>, added to <paramref name="file"/> between the same
    /// lines. Null when it does more than add, or the file no longer has those lines, or has them twice.
    /// </summary>
    internal static string? AddLines(string before, string after, string file)
    {
        var windows = file.Contains("\r\n", StringComparison.Ordinal);
        static string[] Lines(string text) => text.ReplaceLineEndings("\n").Split('\n');
        var (old, made, there) = (Lines(before), Lines(after), Lines(file).ToList());
        var added = new List<(int At, List<string> Lines)>();
        var o = 0;
        foreach (var line in made)
        {
            if (o < old.Length && old[o] == line) o++;
            else if (added.Count > 0 && added[^1].At == o) added[^1].Lines.Add(line);
            else added.Add((o, [line]));
        }
        if (o < old.Length) return null;
        // From the end, so each place found is still right for the ones before it.
        foreach (var (at, lines) in Enumerable.Reverse(added))
        {
            int? place = null;
            for (var around = 1; around <= 8 && place is null; around++)
            {
                var (from, to) = (Math.Max(0, at - around), Math.Min(old.Length, at + around));
                var context = old[from..to];
                var found = Enumerable.Range(0, Math.Max(0, there.Count - context.Length + 1)).Where(i => context.Select((l, n) => there[i + n] == l).All(same => same)).Take(2).ToList();
                if (found.Count == 0) return null;
                if (found.Count == 1) place = found[0] + at - from;
            }
            if (place is null) return null;
            there.InsertRange(place.Value, lines);
        }
        return string.Join(windows ? "\r\n" : "\n", there);
    }
}
