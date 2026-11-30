using System.Data.Common;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Scaffolding;
using Microsoft.EntityFrameworkCore.Scaffolding.Metadata;
using Microsoft.Extensions.DependencyInjection;

namespace IzzyBlazor.Cli;

// izzy database pull (Pro): models and a context for the tables picked, written by EF Core's own reverse engineering
// (as dotnet ef dbcontext scaffold --data-annotations --no-onconfiguring writes them) into Data/Generated, the
// context registered in Program.cs on the app's connection, and the pull recorded in .izzy/items.json with a hash
// per file so a file edited by hand is never written over unasked.
#pragma warning disable EF1001
static partial class Database
{
    /// <summary>The id of a pull's entry in .izzy/items.json.</summary>
    public const string PullId = "database-pull";

    /// <summary>The folder pull writes, under the server project.</summary>
    public const string PullFolder = "Data/Generated";

    /// <summary>What database pull is asked to do.</summary>
    public sealed record PullRequest
    {
        public List<string> Add { get; init; } = [];
        public List<string> Remove { get; init; } = [];
        public bool All { get; init; }
        public List<string> Schemas { get; init; } = [];
        public string? Context { get; init; }
        public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);
    }

    /// <summary>A table as pull records it: its schema only when it isn't the database's default.</summary>
    public sealed record PulledTable(string? Schema, string Name)
    {
        public override string ToString() => Schema is null ? Name : $"{Schema}.{Name}";
    }

    /// <summary>A model whose pages crud made, and what changed in it since: columns the pages don't show, and columns gone that they use.</summary>
    public sealed record Behind(string Model, List<string> Added, List<(string Property, List<(string Path, int Line)> Uses)> Removed);

    /// <summary>What database pull does: the changeset, the record to write after it, and what to tell the user.</summary>
    public sealed record PullResult
    {
        public required Changeset Changeset { get; init; }
        public required string Context { get; init; }
        public required List<PulledTable> Tables { get; init; }
        /// <summary>Each generated file's hash, by path, as written.</summary>
        public required Dictionary<string, string> Hashes { get; init; }
        /// <summary>Tables that could be pulled and aren't in the record.</summary>
        public required List<PulledTable> Available { get; init; }
        public required List<Behind> Behind { get; init; }
        /// <summary>The classes written, by table.</summary>
        public required Dictionary<string, string> Classes { get; init; }
        public required List<string> Notes { get; init; }
        /// <summary>The record's key, kept from an earlier pull.</summary>
        public string? Key { get; init; }
    }

    /// <summary>The pulls .izzy/items.json records (one per context).</summary>
    public static List<JsonObject> PullRecords(ProjectInfo project)
    {
        try
        {
            return JsonNode.Parse(project.ReadFile(".izzy/items.json") ?? "{}")?["items"] is JsonArray items
                ? [.. items.OfType<JsonObject>().Where(i => (string?)i["id"] == PullId)]
                : [];
        }
        catch (System.Text.Json.JsonException) { return []; }
    }

    static List<PulledTable> RecordedTables(JsonObject record) =>
        [.. (record["tables"] as JsonArray ?? []).OfType<JsonObject>().Select(t => new PulledTable((string?)t["schema"], (string)t["name"]!))];

    /// <summary>
    /// The changes database pull makes, or { ok: false, error } in <paramref name="failed"/> when the database can't be read.
    /// </summary>
    public static PullResult? Pull(State state, PullRequest request, out JsonObject? failed)
    {
        failed = null;
        var project = state.Project;
        var provider = state.Provider!;
        // The pull: the context named, else the one pulled from this connection.
        var records = PullRecords(project);
        var fromHere = records.Where(r => string.Equals((string?)r["settings"]?["Connection"] ?? DefaultName, state.ConnectionName, StringComparison.OrdinalIgnoreCase)).ToList();
        JsonObject? record = request.Context is { } named
            ? records.FirstOrDefault(r => (string?)r["settings"]?["Context"] == named)
            : fromHere.Count switch
            {
                0 => null,
                1 => fromHere[0],
                _ => throw new UsageException($"The app pulls from {state.ConnectionName} into {string.Join(" and ", fromHere.Select(r => (string?)r["settings"]?["Context"]))}: say which with --context."),
            };
        var recorded = record is null ? [] : RecordedTables(record);
        var schemas = request.Schemas.Count > 0 ? request.Schemas
            : record?["settings"]?["Schemas"] is JsonArray s ? [.. s.Select(x => (string)x!)] : [];
        if (record is null && request.Add.Count == 0 && !request.All)
            throw new UsageException("Name the tables to pull: izzy database pull --table <name> (once per table), or --all for every table it can. izzy database tables lists them.");

        var (opened, parsed, fail) = Connect(state, Math.Max(1, (int)request.Timeout.TotalSeconds), readOnly: true);
        if (fail is not null) { failed = fail; return null; }
        using var connection = opened!;
        using var services = DesignTimeServices(provider);
        DatabaseModel model;
        try
        {
            model = services.GetRequiredService<IDatabaseModelFactory>().Create(connection, new DatabaseModelFactoryOptions([], schemas));
        }
        catch (Exception e) when (e is DbException or SocketException or TimeoutException or InvalidOperationException or AuthenticationException or PlatformNotSupportedException or IOException or DllNotFoundException or EntryPointNotFoundException)
        {
            var (kind, field) = Classify(provider, parsed!, e);
            failed = Failed(kind, field, e.Message.Trim());
            return null;
        }
        var defaultSchema = model.DefaultSchema ?? provider switch { "sqlserver" => "dbo", "postgres" => "public", _ => null };
        var owned = MigrationTables(state);
        PulledTable Of(DatabaseTable t) => new(t.Schema is { } sc && !sc.Equals(defaultSchema, StringComparison.OrdinalIgnoreCase) ? sc : null, t.Name);
        bool Same(PulledTable a, PulledTable b) => a.Name.Equals(b.Name, StringComparison.OrdinalIgnoreCase)
            && (a.Schema ?? defaultSchema ?? "").Equals(b.Schema ?? defaultSchema ?? "", StringComparison.OrdinalIgnoreCase);

        // A name as given: Orders, or sales.Orders.
        DatabaseTable Find(string given, string option)
        {
            var dot = given.LastIndexOf('.');
            var wanted = dot > 0 ? new PulledTable(given[..dot], given[(dot + 1)..]) : null;
            var matches = model.Tables.Where(t => wanted is not null ? Same(Of(t), wanted) : t.Name.Equals(given, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count > 1)
                throw new UsageException($"{given} is in more than one schema ({string.Join(", ", matches.Select(m => m.Schema))}): give it as {matches[0].Schema}.{matches[0].Name}.");
            if (matches.Count == 0)
            {
                var near = model.Tables.Where(t => t.Name.Contains(given, StringComparison.OrdinalIgnoreCase) || given.Contains(t.Name, StringComparison.OrdinalIgnoreCase)).Select(t => Of(t).ToString()).Take(5).ToList();
                throw new UsageException($"--{option} {given}: the database has no table {given}{(schemas.Count > 0 ? $" in {string.Join(", ", schemas)}" : "")}."
                    + (near.Count > 0 ? $" Did you mean {string.Join(" or ", near)}?" : " izzy database tables lists them."));
            }
            return matches[0];
        }

        // The tables: the recorded ones, those added, less those removed. A table is never dropped unasked.
        // --remove names a recorded table, which may be gone from the database by now.
        bool Named(PulledTable r, string given) => given.Contains('.')
            ? Same(r, new PulledTable(given[..given.LastIndexOf('.')], given[(given.LastIndexOf('.') + 1)..]))
            : r.Name.Equals(given, StringComparison.OrdinalIgnoreCase);
        foreach (var x in request.Remove)
            if (recorded.Count(r => Named(r, x)) is var n && n != 1)
                throw new UsageException(n == 0
                    ? $"--remove {x}: {x} isn't pulled{(recorded.Count > 0 ? $" (pulled: {string.Join(", ", recorded)})" : "")}."
                    : $"--remove {x}: more than one pulled table is {x}; give its schema ({string.Join(", ", recorded.Where(r => Named(r, x)))}).");
        var picked = new List<PulledTable>();
        foreach (var r in recorded)
        {
            if (request.Remove.Any(x => Named(r, x))) continue;
            if (!model.Tables.Any(t => Same(Of(t), r)))
                throw new UsageException($"{r} was pulled, and the database has no {r} now. izzy database pull --remove {r} takes its model out.");
            picked.Add(r);
        }
        var adding = request.All
            ? model.Tables.Where(t => Pullable(t, owned, defaultSchema).Why is null).ToList()
            : request.Add.Select(a => Find(a, "table")).ToList();
        foreach (var table in adding)
        {
            if (Pullable(table, owned, defaultSchema).Why is { } why) throw new UsageException($"{Of(table)} can't be pulled: {why}");
            if (!picked.Any(p => Same(p, Of(table)))) picked.Add(Of(table));
        }
        if (picked.Count == 0 && recorded.Count == 0)
            throw new UsageException(request.All ? "The database has no table pull can make a model of. izzy database tables says why." : "Name the tables to pull: --table <name>.");

        // EF's model of just those tables: links to a table not picked are left out, as dotnet ef does.
        var selected = model.Tables.Where(t => picked.Any(p => Same(p, Of(t)))).ToList();
        var available = model.Tables.Where(t => !selected.Contains(t) && Pullable(t, owned, defaultSchema).Why is null).Select(Of).ToList();
        foreach (var t in model.Tables.Except(selected).ToList()) model.Tables.Remove(t);
        foreach (var t in selected)
        {
            foreach (var fk in t.ForeignKeys.Where(f => !selected.Contains(f.PrincipalTable)).ToList()) t.ForeignKeys.Remove(fk);
            // SQLite's INTEGER PRIMARY KEY is the rowid, which the database numbers: EF reads it as never generated,
            // which would insert 0.
            if (provider == "sqlite" && t.PrimaryKey?.Columns is [{ StoreType: var st } key] && st?.Equals("INTEGER", StringComparison.OrdinalIgnoreCase) == true)
                key.ValueGenerated = ValueGenerated.OnAdd;
        }
        var scaffolded = services.GetRequiredService<IScaffoldingModelFactory>().Create(model, new ModelReverseEngineerOptions());

        // The context: as recorded, given, or named from the database.
        var context = (string?)record?["settings"]?["Context"] ?? request.Context ?? ContextName(model.DatabaseName ?? connection.Database, state.Contexts.Select(c => c.Name));
        if (record is null && state.Contexts.FirstOrDefault(c => c.Name == context) is { } taken)
            throw new UsageException($"{taken.Path} has a {context} already. Name the pulled one with --context <Name>.");
        var csproj = project.ReadFile(state.Csproj) ?? "";
        var nullable = Regex.IsMatch(csproj, @"<Nullable>\s*enable\s*</Nullable>", RegexOptions.IgnoreCase);
        var ns = project.RootNamespace + ".Data";
        var options = new ModelCodeGenerationOptions
        {
            UseDataAnnotations = true, SuppressOnConfiguring = true, SuppressConnectionStringWarning = true, UseNullableReferenceTypes = nullable,
            // Required, though SuppressOnConfiguring keeps it out of the code: never the real one.
            ConnectionString = "Name=ConnectionStrings:" + state.ConnectionName,
            ContextName = context, ContextNamespace = ns, ModelNamespace = ns, RootNamespace = project.RootNamespace, Language = "C#",
        };
        var code = services.GetRequiredService<IModelCodeGeneratorSelector>().Select(options).GenerateModel(scaffolded, options);
        var folder = project.Host + PullFolder + "/";
        var files = new List<(string Path, string Text)>();
        foreach (var f in new[] { code.ContextFile }.Concat(code.AdditionalFiles))
            files.Add((folder + Path.GetFileName(f.Path), Header + f.Code.ReplaceLineEndings("\n")));
        var classes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var et in scaffolded.GetEntityTypes())
            if (et.GetTableName() is { } tn) classes[new PulledTable(et.GetSchema() is { } sc && !sc.Equals(defaultSchema, StringComparison.OrdinalIgnoreCase) ? sc : null, tn).ToString()] = et.Name;

        // Each file against the record: izzy's own (its hash as recorded) is written again; one edited by hand, or
        // one izzy didn't write, is a conflict. Files the pull no longer makes are deleted, unless edited.
        var hashes = record?["hashes"] as JsonObject ?? [];
        bool Ours(string path, string text) => (string?)hashes[path] == Inserts.Hash(text.ReplaceLineEndings("\n"));
        var creates = new List<FileCreate>();
        var conflicts = new List<string>();
        var deletes = new List<string>();
        var written = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (path, text) in files)
        {
            written[path] = Inserts.Hash(text);
            var existing = project.ReadFile(path);
            if (existing is not null && existing.ReplaceLineEndings("\n") == text) continue;
            if (existing is not null && !Ours(path, existing)) conflicts.Add(path);
            creates.Add(new FileCreate(path, existing?.Contains("\r\n", StringComparison.Ordinal) == true ? text.ReplaceLineEndings("\r\n") : text, null));
        }
        foreach (var (path, _) in hashes)
        {
            if (written.ContainsKey(path) || project.ReadFile(path) is not { } old) continue;
            if (!Ours(path, old)) conflicts.Add(path);
            deletes.Add(path);
        }

        // Program.cs: the context on the app's connection, as a factory (crud's stores use it), once.
        var inserts = new List<TextInsert>();
        if (!ServerSources(project).Any(s => Registrations(s.Path, s.Text).Any(r => r.Context == context || r.Context.EndsWith("." + context, StringComparison.Ordinal))))
        {
            var program = project.ReadFile(state.ProgramCs) ?? throw new UsageException($"{state.ProgramCs} isn't there, so izzy can't register {context}.");
            var method = state.Registration?.Method is { } m && MethodProviders.ContainsKey(m) ? m : Method(provider);
            var updated = RegisterFactory(program, context, ns, method, state.ConnectionName, state.ProgramCs);
            inserts.Add(AppSettings.Replace(state.ProgramCs, program, updated));
        }

        // What crud's pages are behind: a column added that they don't show, a column gone that they use.
        var behind = new List<Behind>();
        var crud = JsonNode.Parse(project.ReadFile(".izzy/items.json") ?? "{}")?["items"] is JsonArray all ? all.OfType<JsonObject>().Where(i => (string?)i["id"] == "crud").ToList() : [];
        foreach (var cls in classes.Values.Distinct())
        {
            var path = folder + cls + ".cs";
            if (project.ReadFile(path) is not { } before || files.FirstOrDefault(f => f.Path == path).Text is not { } after) continue;
            var pages = crud.Where(c => (string?)c["settings"]?["Model"] is { } mo && (mo == cls || mo.EndsWith("." + cls, StringComparison.Ordinal))).ToList();
            if (pages.Count == 0) continue;
            var (old, now) = (Columns(before), Columns(after));
            var added = now.Except(old).ToList();
            var removed = new List<(string, List<(string, int)>)>();
            foreach (var gone in old.Except(now))
            {
                var uses = new List<(string, int)>();
                foreach (var file in pages.SelectMany(p => p["files"] as JsonArray ?? []).Select(f => (string)f!).Distinct())
                    if (project.ReadFile(file) is { } text)
                    {
                        var lines = text.Split('\n');
                        for (var i = 0; i < lines.Length; i++)
                            if (Regex.IsMatch(lines[i], $@"\.{Regex.Escape(gone)}\b")) uses.Add((file, i + 1));
                    }
                removed.Add((gone, uses));
            }
            if (added.Count > 0 || removed.Count > 0) behind.Add(new Behind(cls, added, removed));
        }

        var notes = new List<string>();
        var unmapped = selected.SelectMany(t => t.Columns.Where(c => scaffolded.FindEntityType(classes.GetValueOrDefault(Of(t).ToString()) ?? "") is { } et
            && !et.GetProperties().Any(p => p.GetColumnName() == c.Name)).Select(c => $"{Of(t)}.{c.Name} ({c.StoreType})")).ToList();
        if (unmapped.Count > 0) notes.Add($"Left out, since EF Core can't map their type: {string.Join(", ", unmapped)}.");
        return new PullResult
        {
            Changeset = new Changeset
            {
                Creates = creates, Inserts = inserts, Deletes = deletes, Packages = [], Conflicts = conflicts, Warnings = [],
                Settings = new Dictionary<string, string> { ["Context"] = context, ["Connection"] = state.ConnectionName },
            },
            Context = context, Tables = picked, Hashes = written, Available = available, Behind = behind, Classes = classes, Notes = notes,
            Key = (string?)record?["key"],
        };
    }

    const string Header = "// Made by izzy database pull from the database: pulling again writes it over. Put your code in a partial class beside it.\n";

    // The context's name from the database's: Northwind → NorthwindContext. A name .NET or the app has already
    // (app.db's AppContext is System.AppContext) gets Data before Context.
    static string ContextName(string? database, IEnumerable<string> taken)
    {
        var words = Regex.Split(database ?? "", "[^A-Za-z0-9]+").Where(w => w.Length > 0).Select(w => char.ToUpperInvariant(w[0]) + w[1..]).ToList();
        var stem = string.Concat(words);
        if (stem.Length == 0 || char.IsDigit(stem[0]) || stem.Equals("main", StringComparison.OrdinalIgnoreCase)) stem = "Database";
        var name = stem + "Context";
        return typeof(object).Assembly.GetType("System." + name) is not null || taken.Contains(name) ? stem + "DataContext" : name;
    }

    // The columns of a generated entity: its properties that aren't navigations (EF writes those virtual).
    static List<string> Columns(string code) =>
        [.. CSharpSyntaxTree.ParseText(code).GetRoot().DescendantNodes().OfType<PropertyDeclarationSyntax>()
            .Where(p => !p.Modifiers.Any(SyntaxKind.VirtualKeyword)).Select(p => p.Identifier.Text)];

    /// <summary>Program.cs with the pulled context registered as a factory before builder.Build(), and its namespace's using.</summary>
    static string RegisterFactory(string code, string context, string ns, string method, string connectionName, string path)
    {
        var nl = code.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var call = $"builder.Services.AddDbContextFactory<{context}>(options => options.{method}(builder.Configuration.GetConnectionString(\"{connectionName}\")));";
        var build = Regex.Match(code, @"^(?<indent>[ \t]*)var\s+app\s*=\s*builder\.Build\(\)\s*;", RegexOptions.Multiline);
        if (!build.Success) throw new UsageException($"{path} has no var app = builder.Build(); for izzy to register {context} before. Register it by hand: {call}");
        code = code.Insert(build.Index, $"{build.Groups["indent"].Value}{call}{nl}{nl}");
        var root = (CompilationUnitSyntax)CSharpSyntaxTree.ParseText(code).GetRoot();
        var have = root.Usings.Select(u => u.Name?.ToString()).ToHashSet();
        var add = new[] { "Microsoft.EntityFrameworkCore", ns }.Where(n => !have.Contains(n)).Select(n => $"using {n};{nl}").ToList();
        if (add.Count == 0) return code;
        var at = root.Usings.Count > 0 ? code.IndexOf('\n', root.Usings[^1].Span.End - 1) + 1 : 0;
        return code.Insert(at, string.Concat(add) + (root.Usings.Count == 0 ? nl : ""));
    }

    /// <summary>.izzy/items.json with the pull recorded: its context, connection, schemas, tables and a hash per generated file.</summary>
    public static void RecordPull(string directory, PullResult pull, IReadOnlyList<string> schemas, System.Text.Json.JsonSerializerOptions json)
    {
        var path = Path.Combine(directory, ".izzy", "items.json");
        JsonObject root;
        try { root = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? [] : []; }
        catch (System.Text.Json.JsonException)
        {
            throw new UsageException(".izzy/items.json isn't valid JSON, so the pull wasn't recorded in it. The files above were written.");
        }
        if (root["items"] is not JsonArray items) root["items"] = items = [];
        var changed = pull.Changeset.Inserts.Select(i => i.Path).ToList();
        foreach (var earlier in items.OfType<JsonObject>().Where(i => (string?)i["id"] == PullId && (string?)i["settings"]?["Context"] == pull.Context).ToList())
        {
            changed.AddRange((earlier["changed"] as JsonArray ?? []).Select(c => (string)c!));
            items.Remove(earlier);
        }
        var settings = new JsonObject { ["Context"] = pull.Context, ["Connection"] = pull.Changeset.Settings["Connection"] };
        if (schemas.Count > 0) settings["Schemas"] = new JsonArray([.. schemas.Select(s => (JsonNode)s)]);
        var files = pull.Hashes.Keys.ToList();
        items.Add(new JsonObject
        {
            ["key"] = pull.Key ?? Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(4)),
            ["id"] = PullId,
            ["version"] = Generator.IzzyBlazorVersion,
            ["settings"] = settings,
            ["tables"] = new JsonArray([.. pull.Tables.Select(t => (JsonNode)new JsonObject { ["schema"] = t.Schema, ["name"] = t.Name })]),
            ["files"] = new JsonArray([.. files.Select(f => (JsonNode)f)]),
            ["changed"] = new JsonArray([.. changed.Distinct().Select(p => (JsonNode)p)]),
            ["hashes"] = new JsonObject(pull.Hashes.Select(h => KeyValuePair.Create(h.Key, (JsonNode?)h.Value))),
        });
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, root.ToJsonString(json) + "\n");
    }
}
#pragma warning restore EF1001
