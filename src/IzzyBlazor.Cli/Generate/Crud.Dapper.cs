namespace IzzyBlazor.Cli;

/// <summary>
/// --store dapper (Pro): the SQL Dapper{Model}Store is written with. Each query is a SqlTable (IzzyBlazor.Dapper): its
/// columns aliased to the properties, which Dapper reads by name, and each property's column, so a grid's filters and
/// sorts become SQL. Names are quoted ("Orders"), which SQLite, SQL Server and PostgreSQL all take, so a name keeps its
/// case on PostgreSQL and a name like Key or Left isn't read as a keyword.
/// </summary>
static partial class Crud
{
    const string Indent = "        ";

    /// <param name="table">A model's table's name, as the store reads it: [Table], its DbSet's name or the class's plural.</param>
    static Dictionary<string, string> DapperTokens(ModelInfo model, string modelType, IReadOnlyList<Linked> references,
        IReadOnlyDictionary<string, Dictionary<string, object>> referenceRecords, IReadOnlyList<LinkedChildren> children,
        IReadOnlyList<IReadOnlyDictionary<string, object>> childRecords, IReadOnlyList<ModelField> search, Func<ModelInfo, string> table,
        IReadOnlySet<string> sqlDefaults)
    {
        string Table(ModelInfo m) => (m.Schema is { } schema ? Quote(schema) + "." : "") + Quote(table(m));
        var tables = new List<string>();

        // The model's own query: its columns, and the display column of each record it links to, for its text in lists.
        var shown = references.Where(r => r.Display is not null).ToList();
        var select = Columns("x", [model.Key, .. model.Fields]);
        var from = new List<string> { $"{Table(model)} AS x" };
        var columns = ColumnMap("x", [model.Key, .. model.Fields]);
        var types = new List<string> { modelType };
        var map = new List<string>();
        for (var i = 0; i < shown.Count; i++)
        {
            var r = shown[i];
            var alias = "j" + (i + 1);
            select.AddRange(Columns(alias, [r.Target.Key, r.Display!]));
            from.Add($"LEFT JOIN {Table(r.Target)} AS {alias} ON {alias}.{Quote(ColumnOf(r.Target.Key))} = x.{Quote(ColumnOf(r.Fk))}");
            columns.Add($"[\"{r.Reference.Navigation}.{r.Display!.Name}\"] = {CSharp($"{alias}.{Quote(ColumnOf(r.Display))}")},");
            var type = (string)referenceRecords[r.Fk.Name]["Type"];
            types.Add(type);
            // A link with no record (a key that's null) reads as null.
            map.Add($"x.{r.Reference.Navigation} = ({type}{(r.Fk.Nullable ? "?" : "")})row[{i + 1}];");
        }
        var described = shown.Count == 0 ? $"Each {Lower(Words(model.Name))}"
            : $"Each {Lower(Words(model.Name))} with the {Them([.. shown.Select(r => Lower(Words(RefName(r))))])} it links to, for {(shown.Count == 1 ? "its name" : "their names")} in lists";
        var extra = new List<string> { $"Key = {CSharp("x." + Quote(ColumnOf(model.Key)))}," };
        if (shown.Count > 0)
        {
            extra.Add($"Types = [{string.Join(", ", types.Select(t => $"typeof({t})"))}],");
            extra.Add("Map = row =>");
            extra.Add("{");
            extra.Add($"    var x = ({modelType})row[0];");
            extra.AddRange(map.Select(m => "    " + m));
            extra.Add("    return x;");
            extra.Add("},");
            // Where each linked record's columns start: its key's alias (Dapper looks for each from the right).
            extra.Add($"SplitOn = \"{string.Join(",", shown.Select(r => r.Target.Key.Name))}\",");
        }
        tables.Add(SqlTable($"{described}. A grid's filters and sorts name these columns.", modelType, "Table", select, from, columns, extra));

        foreach (var r in references)
        {
            var record = referenceRecords[r.Fk.Name];
            ModelField[] picked = r.Display is null ? [r.Target.Key] : [r.Target.Key, r.Display];
            tables.Add(SqlTable($"The {Lower(Words(Plural(r.Target.Name)))} the {Lower((string)record["Label"])} picker lists.", (string)record["Type"], RefName(r) + "Table",
                Columns("x", picked), [$"{Table(r.Target)} AS x"], ColumnMap("x", picked),
                [$"Key = {CSharp("x." + Quote(ColumnOf(r.Target.Key)))},"]));
            record["DisplayLower"] = r.Display is null ? "" : $"c.{r.Display.Name}{(r.Display.Nullable ? "!" : "")}.ToLower()";
        }
        for (var i = 0; i < children.Count; i++)
        {
            var c = children[i];
            ModelField[] fields = [c.Child.Key, .. c.Child.Fields];
            tables.Add(SqlTable($"The {Lower(Words(c.Collection.Navigation))} on a {Lower(Words(model.Name))}'s page.", (string)childRecords[i]["Type"], c.Collection.Navigation + "Table",
                Columns("x", fields), [$"{Table(c.Child)} AS x"], ColumnMap("x", fields),
                [$"Key = {CSharp("x." + Quote(ColumnOf(c.Child.Key)))},"]));
        }

        // What add and edit write: every column people fill in, and the key unless the database makes it.
        var keyFromDatabase = model.KeyGenerated && model.Key.Kind == FieldKind.Integer;
        var written = model.Fields.Where(f => !f.ReadOnly).ToList();
        var inserted = keyFromDatabase ? written : [model.Key, .. written];
        // A column the database fills in by an expression (CURRENT_TIMESTAMP) is left out of the insert while its
        // property holds C#'s default, as EF Core does, so the database fills it in: the insert's columns are then
        // put together as it runs.
        var filled = inserted.Where(f => sqlDefaults.Contains(f.Name)).ToList();
        var always = inserted.Except(filled).ToList();
        string InSql(string sql) => filled.Count > 0 ? sql.Replace("{", "{{").Replace("}", "}}") : sql;
        var tokens = new Dictionary<string, string>
        {
            ["DapperTables"] = string.Join("\n\n", tables),
            ["TableName"] = table(model),
            ["SqlTable"] = Table(model),
            ["KeyColumn"] = Quote(ColumnOf(model.Key)),
            ["InsertColumns"] = filled.Count > 0 ? "{string.Join(\", \", columns)}" : string.Join(", ", inserted.Select(f => Quote(ColumnOf(f)))),
            ["InsertValues"] = filled.Count > 0 ? "{string.Join(\", \", values)}" : string.Join(", ", inserted.Select(f => "@" + f.Name)),
            ["InsertTable"] = InSql(Table(model)),
            ["InsertKeyColumn"] = InSql(Quote(ColumnOf(model.Key))),
            ["InsertSetup"] = filled.Count == 0 ? "" : string.Join("\n", [
                $"            // {string.Join(", ", filled.Select(f => f.Name))}: the database fills {(filled.Count == 1 ? "it" : "them")} in while {(filled.Count == 1 ? "it holds" : "they hold")} C#'s default.",
                $"            var columns = new List<string> {{ {string.Join(", ", always.Select(f => CSharp(Quote(ColumnOf(f)))))} }};",
                $"            var values = new List<string> {{ {string.Join(", ", always.Select(f => CSharp("@" + f.Name)))} }};",
                .. filled.Select(f => $"            if (item.{f.Name} != default) {{ columns.Add({CSharp(Quote(ColumnOf(f)))}); values.Add({CSharp("@" + f.Name)}); }}"),
            ]),
            ["UpdateSet"] = string.Join(",\n", written.Select(f => $"{Indent}    {Quote(ColumnOf(f))} = @{f.Name}")),
            ["DapperSearch"] = string.Join(" ||\n", search.Select(f => $"{Indent}        x.{f.Name}{(f.Nullable ? "!" : "")}.ToLower().Contains(term)")),
        };
        // Only the SQL counts: DapperTables and InsertSetup are C#, with raw strings and escaped quotes of their own.
        tokens["Raw"] = Raw([Table(model), Quote(ColumnOf(model.Key)), .. inserted.Select(f => Quote(ColumnOf(f))), tokens["UpdateSet"]]);
        tokens["InsertRaw"] = (filled.Count > 0 ? "$" : "") + tokens["Raw"];
        return tokens;
    }

    static string ColumnOf(ModelField f) => f.Column ?? f.Name;

    static string Quote(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";

    static string CSharp(string text) => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    // Each column aliased to its property: x."company_name" AS "CompanyName".
    static List<string> Columns(string alias, IEnumerable<ModelField> fields) =>
        [.. fields.Select(f => $"{alias}.{Quote(ColumnOf(f))} AS {Quote(f.Name)}")];

    static List<string> ColumnMap(string alias, IEnumerable<ModelField> fields) =>
        [.. fields.Select(f => $"[\"{f.Name}\"] = {CSharp($"{alias}.{Quote(ColumnOf(f))}")},")];

    // A raw string's quotes for this SQL: more than any run of quotes in it, as C# requires. Three, unless a name with a
    // quote in it (a"b is "a""b" in SQL) makes a longer run.
    static string Raw(IEnumerable<string> sql) =>
        new('"', Math.Max(3, sql.SelectMany(v => System.Text.RegularExpressions.Regex.Matches(v, "\"+").Select(m => m.Length)).DefaultIfEmpty(0).Max() + 1));

    // A static SqlTable field, its SQL in raw strings.
    static string SqlTable(string comment, string type, string name, List<string> select, List<string> from, List<string> columns, List<string> extra)
    {
        var raw = Raw([.. select, .. from]);
        List<string> lines =
        [
            $"    // {comment}",
            $"    private static readonly SqlTable<{type}> {name} = new(",
            Indent + raw,
            .. select.Select((c, i) => Indent + c + (i < select.Count - 1 ? "," : "")),
            Indent + raw + ",",
            Indent + raw,
            .. from.Select(f => Indent + f),
            Indent + raw + ")",
            "    {",
            "        Columns =",
            "        {",
            .. columns.Select(c => "            " + c),
            "        },",
            .. extra.Select(e => "        " + e),
            "    };",
        ];
        return string.Join("\n", lines);
    }
}
