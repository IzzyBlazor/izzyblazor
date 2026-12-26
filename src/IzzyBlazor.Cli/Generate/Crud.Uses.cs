using System.Text.Json.Nodes;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IzzyBlazor.Cli;

/// <summary>
/// What a form needs to offer --views, --bulk, --board, --board-ask, --board-card and --import as picks (izzy add crud
/// --help --json): each column's values and what it can be used for, asked of the same checks that take or refuse the
/// options, and the settings the model's pages were made with.
/// </summary>
static partial class Crud
{
    /// <summary>The settings izzy records as a list, and what parts them.</summary>
    static readonly Dictionary<string, char> ListSettings = new(StringComparer.Ordinal)
    {
        ["Actions"] = ',', ["Display"] = ',', ["Columns"] = '\n', ["Search"] = '\n', ["Filters"] = '\n', ["Views"] = '\n', ["Bulk"] = '\n', ["BoardAsk"] = '\n', ["BoardCard"] = '\n',
    };

    // Whether a view can ask for the records without one (:none). An enum's own None is a value like its others.
    static bool CanBeEmpty(ModelField f, bool linked) =>
        !f.Flags && (f.Nullable || !linked && Searchable(f)) && f.Values.All(v => !v.Name.Equals("none", StringComparison.OrdinalIgnoreCase));

    // Whether an option takes the column: its own check, as for one given on the command line.
    static bool Takes(Func<bool> check)
    {
        try
        {
            return check();
        }
        catch (UsageException)
        {
            return false;
        }
    }

    /// <summary>Adds to a model's entry what the list's settings can use, and what its pages were made with.</summary>
    /// <param name="entry">The model's entry, with its columns.</param>
    /// <param name="indexed">The source files that make a unique index: the others say nothing about <c>unique</c>.</param>
    static void DescribeUses(JsonObject entry, ProjectInfo project, ModelInfo info, IReadOnlyList<(string Path, CompilationUnitSyntax Root)> trees,
        IReadOnlyList<(string Path, CompilationUnitSyntax Root)> indexed, bool nullable)
    {
        // The links crud has a picker for, as the pages would (the linked model in the same DbContext, or Dapper's SQL).
        var made = Sets(project, info.Name).Select(s => s["Before"] as JsonObject ?? s).Where(s => s["Planned"] is null).ToList();
        var dapper = made.Any(s => (string?)s["Store"] == "Dapper") || Database.PullRecords(project).Any(r => Database.StoreOf(r) == "Dapper"
            && (r["files"] as JsonArray ?? []).Any(f => (string?)f == info.File));
        var links = Links(project, info, trees, nullable, info.Contexts.FirstOrDefault(), dapper, pro: true, http: false, pages: true, [], [], []).References
            .Select(r => r.Fk.Name).ToHashSet();
        var accounts = info.References.Where(r => ModelReader.ReadAccount(trees, r.Target) is not null).Select(r => r.Property).ToHashSet();
        var keyInput = !info.KeyGenerated && info.Key.Kind != FieldKind.Guid;
        foreach (var column in entry["columns"]!.AsArray().OfType<JsonObject>())
        {
            if (info.Fields.FirstOrDefault(f => f.Name == (string?)column["property"]) is not { } f || column["shown"]?.GetValue<bool>() != true) continue;
            var linked = info.References.Any(r => r.Property == f.Name);
            if (f.Kind == FieldKind.Enum)
                column["values"] = new JsonArray([.. f.Values.Select(v => (JsonNode)new JsonObject { ["name"] = v.Name, ["label"] = v.Label })]);
            column["view"] = f.Flags ? null : accounts.Contains(f.Name) ? "account" : linked ? null : f.Kind switch { FieldKind.Enum => "choice", FieldKind.Bool => "yesNo", _ => null };
            column["canBeEmpty"] = CanBeEmpty(f, linked);
            column["bulk"] = Takes(() => PickBulk(info, f.Name, true, ["Edit"], links, []).Fields.Count > 0);
            BoardPick? board = null;
            column["board"] = Takes(() => (board = PickBoard(info, f.Name, true, [])) is not null);
            column["boardNone"] = board?.Columns.Contains(null) == true;
            column["boardReason"] = TakesReason(info, f);
            column["boardCard"] = Takes(() => PickBoardCard(info, f.Name, true, links, []) is not null);
            var importKey = Takes(() => PickImport(info, f.Name, true, keyInput, links, []) is not null);
            column["importKey"] = importKey;
            column["unique"] = importKey && HasUniqueIndex(indexed, info, [f]);
        }
        // A key people type is in no column, and finds a record best.
        entry["keyImport"] = keyInput;
        // The pages with the usual name are what a run without --name makes again, so their settings are the ones kept.
        var usual = made.FirstOrDefault(s => (string?)s["Name"] == Plural(info.Name)) ?? made.FirstOrDefault();
        entry["made"] = usual is null ? null : MadeWith(usual);
        entry["madeOthers"] = new JsonArray([.. made.Where(s => s != usual).Select(s => (JsonNode)MadeWith(s))]);
    }

    // A set's recorded settings, by the names --help gives them (views, boardAsk): lists as arrays, and none left empty.
    static JsonObject MadeWith(JsonObject set)
    {
        var made = new JsonObject();
        foreach (var (key, value) in set)
        {
            if (key is "Before" or "Planned" || Recording(value) is not { Length: > 0 } text) continue;
            made[Camel(key)] = ListSettings.TryGetValue(key, out var part)
                ? new JsonArray([.. text.Split([part, '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(v => (JsonNode)v)])
                : text;
        }
        return made;
    }
}
