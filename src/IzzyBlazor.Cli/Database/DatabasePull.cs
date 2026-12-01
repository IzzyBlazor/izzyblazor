using System.Data.Common;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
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

    /// <summary>The folder pull writes, under the server project (or the .Client project, for Dapper models the browser's pages use).</summary>
    public const string PullFolder = "Data/Generated";

    /// <summary>What database pull is asked to do.</summary>
    public sealed record PullRequest
    {
        public List<string> Add { get; init; } = [];
        public List<string> Remove { get; init; } = [];
        public bool All { get; init; }
        public List<string> Schemas { get; init; } = [];
        public string? Context { get; init; }
        /// <summary>Ef or Dapper; null for the recorded one, else Ef.</summary>
        public string? Store { get; init; }
        /// <summary>Dapper models in the .Client project (--client): null for the recorded place, else there when the app's pages run in the browser.</summary>
        public bool? Client { get; init; }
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
        /// <summary>The context written; null for a pull for Dapper, which writes none.</summary>
        public required string? Context { get; init; }
        /// <summary>Ef or Dapper.</summary>
        public required string Store { get; init; }
        /// <summary>What the pull is called in what izzy says: its context, or the Dapper models from a connection.</summary>
        public required string Label { get; init; }
        public required List<PulledTable> Tables { get; init; }
        /// <summary>Each generated file's hash, by path, as written.</summary>
        public required Dictionary<string, string> Hashes { get; init; }
        /// <summary>Tables that could be pulled and aren't in the record.</summary>
        public required List<PulledTable> Available { get; init; }
        public required List<Behind> Behind { get; init; }
        /// <summary>The classes written, by table.</summary>
        public required Dictionary<string, string> Classes { get; init; }
        /// <summary>The folder the models are in, from the app's folder.</summary>
        public required string Folder { get; init; }
        public required List<string> Notes { get; init; }
        /// <summary>The record's key, kept from an earlier pull.</summary>
        public string? Key { get; init; }
        /// <summary>
        /// Each class's properties whose column the database fills in by an expression (CURRENT_TIMESTAMP, getdate()):
        /// crud's Dapper store leaves them out of an insert while they hold C#'s default, as EF Core does.
        /// </summary>
        public Dictionary<string, List<string>> Defaults { get; init; } = [];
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

    /// <summary>A pull's store as recorded: Dapper, or Ef (a pull from before --store has none).</summary>
    public static string StoreOf(JsonObject record) => "Dapper".Equals((string?)record["settings"]?["Store"], StringComparison.OrdinalIgnoreCase) ? "Dapper" : "Ef";

    /// <summary>A pull as izzy names it: its context, or the Dapper models from its connection.</summary>
    /// <summary>The properties of a pulled class whose column the database fills in by an expression (a pull's defaults).</summary>
    internal static HashSet<string> SqlDefaultsOf(ProjectInfo project, string cls) =>
        [.. PullRecords(project).SelectMany(r => r["defaults"]?[cls] as JsonArray ?? []).Select(v => (string?)v).OfType<string>()];

    public static string LabelOf(JsonObject record) => (string?)record["settings"]?["Context"]
        ?? $"the Dapper models from {(string?)record["settings"]?["Connection"] ?? DefaultName}";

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
        // A connection's tables are pulled for Dapper or into EF Core's contexts, not both: both write the same classes
        // in Data/Generated, and the Dapper store reads a context's models too.
        if (request.Store is { } asked && fromHere.FirstOrDefault(r => StoreOf(r) != asked) is { } other)
            throw new UsageException(asked == "Dapper"
                ? $"{state.ConnectionName} is pulled into {LabelOf(other)} (EF Core), so pull doesn't write models of it for Dapper as well. izzy add crud <Model> --store dapper reads the models {LabelOf(other)} has."
                : $"{state.ConnectionName} is pulled for Dapper, with no context, so pull doesn't write one beside it. izzy database pull{(state.Named ? " --connection " + state.ConnectionName : "")} keeps those models up to date.");
        JsonObject? record = request.Context is { } named
            ? records.FirstOrDefault(r => (string?)r["settings"]?["Context"] == named)
            : fromHere.Count switch
            {
                0 => null,
                1 => fromHere[0],
                _ => throw new UsageException($"The app pulls from {state.ConnectionName} into {string.Join(" and ", fromHere.Select(LabelOf))}: say which with --context."),
            };
        var store = request.Store ?? (record is null ? "Ef" : StoreOf(record));
        // A new pull (a context not pulled before) is held to the store the connection is pulled for already.
        if (record is null && request.Store is null && fromHere.FirstOrDefault(r => StoreOf(r) != store) is { } pulledOther)
            throw new UsageException($"{state.ConnectionName} is pulled for Dapper, with no context, so pull doesn't write {request.Context ?? "one"} beside it. izzy database pull{(state.Named ? " --connection " + state.ConnectionName : "")} keeps {LabelOf(pulledOther)} up to date.");
        var dapper = store == "Dapper";
        // Models for Dapper carry no EF Core, so the browser's pages (crud's --store http) can use them: they go to the
        // .Client project when asked, or when the app's pages run in the browser, and stay where the record has them.
        var recordedClient = "true".Equals(record?["settings"]?["Client"]?.ToString(), StringComparison.OrdinalIgnoreCase);
        if (request.Client == true && !dapper)
            throw new UsageException("--client puts models for Dapper in the .Client project: an EF Core pull's models go with its context on the server. Add --store dapper.");
        if (request.Client == true && project.Client is null)
            throw new UsageException($"--client puts the models in the .Client project, and {project.Name} has none.");
        var inClient = dapper && project.Client is not null && (request.Client ?? (record is null ? project.LayoutInBrowser : recordedClient));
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
            // --all with --remove: every table but those.
            if (request.All && request.Remove.Any(x => Named(Of(table), x))) continue;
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

        // The context: as recorded, given, or named from the database. A pull for Dapper writes none.
        var context = (string?)record?["settings"]?["Context"] ?? request.Context ?? ContextName(model.DatabaseName ?? connection.Database, state.Contexts.Select(c => c.Name));
        if (!dapper && record is null && state.Contexts.FirstOrDefault(c => c.Name == context) is { } taken)
            throw new UsageException($"{taken.Path} has a {context} already. Name the pulled one with --context <Name>.");
        var csproj = project.ReadFile(state.Csproj) ?? "";
        var nullable = inClient ? Crud.NullableOn(project, client: true) : Regex.IsMatch(csproj, @"<Nullable>\s*enable\s*</Nullable>", RegexOptions.IgnoreCase);
        var ns = (inClient ? project.ClientNamespace ?? project.RootNamespace + ".Client" : project.RootNamespace) + ".Data";
        var options = new ModelCodeGenerationOptions
        {
            UseDataAnnotations = true, SuppressOnConfiguring = true, SuppressConnectionStringWarning = true, UseNullableReferenceTypes = nullable,
            // Required, though SuppressOnConfiguring keeps it out of the code: never the real one.
            ConnectionString = "Name=ConnectionStrings:" + state.ConnectionName,
            ContextName = context, ContextNamespace = ns, ModelNamespace = ns, RootNamespace = project.RootNamespace, Language = "C#",
        };
        var code = services.GetRequiredService<IModelCodeGeneratorSelector>().Select(options).GenerateModel(scaffolded, options);
        var folder = (inClient ? project.Client : project.Host) + PullFolder + "/";
        var classes = new Dictionary<string, string>(StringComparer.Ordinal);
        // Each entity's table, for the [Table] a model for Dapper always has: with no context, it's where the table's name is.
        var tableOf = new Dictionary<string, PulledTable>(StringComparer.Ordinal);
        foreach (var et in scaffolded.GetEntityTypes())
            if (et.GetTableName() is { } tn)
            {
                var pulledTable = new PulledTable(et.GetSchema() is { } sc && !sc.Equals(defaultSchema, StringComparison.OrdinalIgnoreCase) ? sc : null, tn);
                classes[pulledTable.ToString()] = et.Name;
                tableOf[et.Name] = pulledTable;
            }
        var files = new List<(string Path, string Text)>();
        var defaults = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var f in dapper ? code.AdditionalFiles : new[] { code.ContextFile }.Concat(code.AdditionalFiles))
        {
            var text = f.Code.ReplaceLineEndings("\n");
            if (scaffolded.FindEntityType(Path.GetFileNameWithoutExtension(f.Path)) is { } entity)
            {
                text = Generated(text, entity);
                if (entity.GetProperties().Where(p => p.GetDefaultValueSql() is not null && p.GetDefaultValue() is null).Select(p => p.Name).ToList() is { Count: > 0 } filled)
                    defaults[entity.Name] = filled;
            }
            if (dapper && tableOf.GetValueOrDefault(Path.GetFileNameWithoutExtension(f.Path)) is { } t) text = ForDapper(text, t);
            files.Add((folder + Path.GetFileName(f.Path), Header + text));
        }

        // Each file against the record: izzy's own (its hash as recorded) is written again; one edited by hand, or
        // one izzy didn't write, is a conflict. Files the pull no longer makes are deleted, unless edited.
        var hashes = record?["hashes"] as JsonObject ?? [];
        bool Ours(string path, string text) => (string?)hashes[path] == Inserts.Hash(text.ReplaceLineEndings("\n"));
        var creates = new List<FileCreate>();
        var conflicts = new List<string>();
        var deletes = new List<string>();
        // Case-blind, as the file systems of Windows and macOS are: a class renamed only in case is one file.
        var written = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // Every pull writes to Data/Generated: another pull's model of the same name is refused, never written over.
        var others = records.Where(r => r != record).SelectMany(r => ((r["hashes"] as JsonObject ?? []).Select(h => (Path: h.Key, Pull: r)))).ToList();
        foreach (var (path, _) in files)
            if (others.FirstOrDefault(o => o.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) is { Pull: { } owner })
                throw new UsageException($"{Path.GetFileNameWithoutExtension(path)} is pulled already, with {LabelOf(owner)} ({path}). Every pull writes to {PullFolder}, so two pulls can't both have a model named {Path.GetFileNameWithoutExtension(path)}: pull that table into one of them only.");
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

        // Program.cs: the context on the app's connection, as a factory (crud's stores use it), once. For Dapper, the
        // connection's data source, as crud's Dapper stores register it, and the packages it needs.
        var inserts = new List<TextInsert>();
        var packages = new List<PackageReference>();
        if (dapper)
        {
            var program = project.ReadFile(state.ProgramCs) ?? throw new UsageException($"{state.ProgramCs} isn't there, so izzy can't register the {state.ConnectionName} data source.");
            if (!HasDataSource(program, state.ConnectionName))
                inserts.Add(AppSettings.Replace(state.ProgramCs, program, RegisterDataSource(program, provider, state.ConnectionName, state.ProgramCs)));
            foreach (var (id, version) in DapperPackages(provider, state.Packages))
                packages.Add(new PackageReference(id, version) { Project = project.Host });
        }
        else if (!ServerSources(project).Any(s => Registrations(s.Path, s.Text).Any(r => r.Context == context || r.Context.EndsWith("." + context, StringComparison.Ordinal))))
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
        // A model this pull deletes that crud's pages still use: the build fails until they go too.
        foreach (var gone in deletes.Select(d => Path.GetFileNameWithoutExtension(d)).Distinct())
            if (crud.Where(c => (string?)c["settings"]?["Model"] is { } mo && (mo == gone || mo.EndsWith("." + gone, StringComparison.Ordinal))).SelectMany(c => c["files"] as JsonArray ?? []).Select(f => (string?)f).OfType<string>().Distinct().ToList() is { Count: > 0 } usedBy)
                notes.Add($"{gone}'s model is deleted, and its pages and store use it (the build fails there until they're deleted too): {string.Join(", ", usedBy)}.");
        var unmapped = selected.SelectMany(t => t.Columns.Where(c => scaffolded.FindEntityType(classes.GetValueOrDefault(Of(t).ToString()) ?? "") is { } et
            && !et.GetProperties().Any(p => p.GetColumnName() == c.Name)).Select(c => $"{Of(t)}.{c.Name} ({c.StoreType})")).ToList();
        if (unmapped.Count > 0) notes.Add($"Left out, since EF Core can't map their type: {string.Join(", ", unmapped)}.");
        return new PullResult
        {
            Changeset = new Changeset
            {
                Creates = creates, Inserts = inserts, Deletes = deletes, Packages = packages, Conflicts = conflicts, Warnings = [],
                Settings = dapper
                    ? new Dictionary<string, string> { ["Store"] = store, ["Connection"] = state.ConnectionName, ["Client"] = inClient ? "true" : "false" }
                    : new Dictionary<string, string> { ["Context"] = context, ["Connection"] = state.ConnectionName },
            },
            Context = dapper ? null : context, Store = store,
            Label = dapper ? $"the Dapper models from {state.ConnectionName}" : context,
            Tables = picked, Hashes = written, Available = available, Behind = behind, Classes = classes, Folder = folder.TrimEnd('/'), Notes = notes, Defaults = defaults,
            Key = (string?)record?["key"],
        };
    }

    // EF Core's own attributes, which a model for Dapper leaves out so the app needs no EF Core package. Those of
    // System.ComponentModel.DataAnnotations stay: crud reads [Key], [StringLength], [Column] and [ForeignKey].
    static readonly HashSet<string> EfAttributes = ["Index", "PrimaryKey", "Keyless", "Precision", "Unicode", "DeleteBehavior", "Comment", "BackingField", "Owned", "EntityTypeConfiguration"];

    /// <summary>
    /// An entity as a model for Dapper: [Table] always (with no context, it's the only place the table's name is),
    /// EF Core's own attributes and using left out. A key of several columns stays [Key] on each.
    /// </summary>
    // What EF writes as fluent code in the context, as [DatabaseGenerated] on the entity, where crud's model reader
    // (and Dapper, with no context) sees it: a whole-number or Guid key the database doesn't make (None: it's typed in,
    // not left to the database), and a computed column (Computed: never written).
    static string Generated(string code, IReadOnlyEntityType entity)
    {
        var marks = new Dictionary<string, string>(StringComparer.Ordinal);
        // A constant default (HasDefaultValue(3), "open", true) is the property's starting value, as EF Core advises: a new
        // record starts at the database's value, and every store writes it.
        var starts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in entity.GetProperties())
        {
            if (p.GetDefaultValue() is { } value && !value.Equals(p.ClrType.IsValueType ? Activator.CreateInstance(Nullable.GetUnderlyingType(p.ClrType) ?? p.ClrType) : null)
                && CSharpLiteral(value) is { } literal) starts[p.Name] = literal;
            var type = Nullable.GetUnderlyingType(p.ClrType) ?? p.ClrType;
            if (p.GetComputedColumnSql() is not null) marks[p.Name] = "Computed";
            else if (p.IsPrimaryKey() && entity.FindPrimaryKey()!.Properties.Count == 1 && p.ValueGenerated == ValueGenerated.Never
                     && (type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(Guid)))
                marks[p.Name] = "None";
        }
        if (marks.Count == 0 && starts.Count == 0) return code;
        var root = (CompilationUnitSyntax)CSharpSyntaxTree.ParseText(code).GetRoot();
        var edits = new List<(int At, string Text, int Length)>();
        foreach (var property in root.DescendantNodes().OfType<PropertyDeclarationSyntax>())
        {
            if (starts.TryGetValue(property.Identifier.Text, out var start) && property.AccessorList is { } accessors)
                edits.Add(property.Initializer is { } initializer
                    ? (initializer.Value.SpanStart, start, initializer.Value.Span.Length)
                    : (accessors.Span.End, $" = {start};", 0));
            if (!marks.TryGetValue(property.Identifier.Text, out var mark)
                || property.AttributeLists.SelectMany(l => l.Attributes).Any(a => a.Name.ToString().StartsWith("DatabaseGenerated", StringComparison.Ordinal))) continue;
            var line = code.LastIndexOf('\n', Math.Max(0, property.SpanStart - 1)) + 1;
            edits.Add((line, $"{code[line..property.SpanStart]}[DatabaseGenerated(DatabaseGeneratedOption.{mark})]\n", 0));
        }
        foreach (var (at, text, length) in edits.OrderByDescending(e => e.At)) code = code[..at] + text + code[(at + length)..];
        if (marks.Count > 0 && !Regex.IsMatch(code, @"^using System\.ComponentModel\.DataAnnotations\.Schema;", RegexOptions.Multiline))
            code = Regex.Replace(code, @"^(namespace )", "using System.ComponentModel.DataAnnotations.Schema;\n\n$1", RegexOptions.Multiline);
        return code;
    }

    // A default's value as C# writes it, for the types a column's constant default has; null for others.
    static string? CSharpLiteral(object value) => value switch
    {
        bool b => b ? "true" : "false",
        string t => SymbolDisplay.FormatLiteral(t, quote: true),
        int or short or byte => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture),
        long l => l.ToString(System.Globalization.CultureInfo.InvariantCulture) + "L",
        decimal m => m.ToString(System.Globalization.CultureInfo.InvariantCulture) + "m",
        double d when double.IsFinite(d) => d.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "d",
        float f when float.IsFinite(f) => f.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "f",
        _ => null,
    };

    static string ForDapper(string code, PulledTable table)
    {
        var root = (CompilationUnitSyntax)CSharpSyntaxTree.ParseText(code).GetRoot();
        static string Name(AttributeSyntax a) => a.Name.ToString() is var n && n.EndsWith("Attribute", StringComparison.Ordinal) ? n[..^"Attribute".Length] : n;
        var cls = root.DescendantNodes().OfType<ClassDeclarationSyntax>().First();
        var classAttributes = cls.AttributeLists.SelectMany(l => l.Attributes).ToList();

        // Edits by span, made last first: a list that's all EF Core's goes with its line, others lose those attributes.
        var edits = new List<(int Start, int End, string Text)>();
        (int, int) Line(TextSpan span)
        {
            var start = code.LastIndexOf('\n', Math.Max(0, span.Start - 1)) + 1;
            var end = code.IndexOf('\n', span.End) is var e and >= 0 ? e + 1 : code.Length;
            return code[start..span.Start].Trim().Length == 0 && code[span.End..end].Trim().Length == 0 ? (start, end) : (span.Start, span.End);
        }
        foreach (var list in root.DescendantNodes().OfType<AttributeListSyntax>())
        {
            var kept = list.Attributes.Where(a => !EfAttributes.Contains(Name(a))).ToList();
            if (kept.Count == list.Attributes.Count) continue;
            if (kept.Count == 0) { var (s, e) = Line(list.Span); edits.Add((s, e, "")); }
            else edits.Add((list.Span.Start, list.Span.End, $"[{string.Join(", ", kept)}]"));
        }
        foreach (var u in root.Usings.Where(u => u.Name?.ToString() == "Microsoft.EntityFrameworkCore"))
        {
            var (s, e) = Line(u.Span);
            edits.Add((s, e, ""));
        }
        // [Table] on the class's own line (its modifiers, after its attributes).
        if (!classAttributes.Any(a => Name(a) == "Table"))
        {
            var classLine = code.LastIndexOf('\n', cls.Modifiers.Count > 0 ? cls.Modifiers[0].SpanStart : cls.Keyword.SpanStart) + 1;
            edits.Add((classLine, classLine, $"[Table(\"{table.Name}\"{(table.Schema is { } schema ? $", Schema = \"{schema}\"" : "")})]\n"));
        }
        foreach (var (start, end, text) in edits.OrderByDescending(e => e.Start).ThenByDescending(e => e.End))
            code = code[..start] + text + code[end..];
        if (!Regex.IsMatch(code, @"^using System\.ComponentModel\.DataAnnotations\.Schema;", RegexOptions.Multiline))
            code = Regex.Replace(code, @"^(using System\.ComponentModel\.DataAnnotations;\n)", "$1using System.ComponentModel.DataAnnotations.Schema;\n", RegexOptions.Multiline);
        return code;
    }

    /// <summary>
    /// The packages a Dapper store needs that the app hasn't: Dapper, IzzyBlazor.Dapper, and the provider's ADO.NET
    /// client when no package of the app's brings it (EF Core's provider does). The versions are catalog/crud/izzy.json's.
    /// </summary>
    internal static IEnumerable<(string Id, string Version)> DapperPackages(string provider, IReadOnlyDictionary<string, string> have)
    {
        (string Id, string Version, string[] Bringing) client = provider switch
        {
            "sqlite" => ("Microsoft.Data.Sqlite", "10.0.0", ["Microsoft.EntityFrameworkCore.Sqlite", "Microsoft.Data.Sqlite", "Microsoft.Data.Sqlite.Core"]),
            "sqlserver" => ("Microsoft.Data.SqlClient", "7.1.2", ["Microsoft.EntityFrameworkCore.SqlServer", "Microsoft.Data.SqlClient"]),
            _ => ("Npgsql", "10.0.4", ["Npgsql.EntityFrameworkCore.PostgreSQL", "Npgsql"]),
        };
        if (!have.ContainsKey("Dapper")) yield return ("Dapper", "2.1.100");
        if (!have.ContainsKey("IzzyBlazor.Dapper")) yield return ("IzzyBlazor.Dapper", Generator.IzzyBlazorVersion);
        if (!client.Bringing.Any(have.ContainsKey)) yield return (client.Id, client.Version);
    }

    /// <summary>The ADO.NET factory a provider's data source is made with.</summary>
    internal static string DbFactory(string provider) => provider switch
    {
        "sqlite" => "Microsoft.Data.Sqlite.SqliteFactory.Instance",
        "sqlserver" => "Microsoft.Data.SqlClient.SqlClientFactory.Instance",
        _ => "Npgsql.NpgsqlFactory.Instance",
    };

    /// <summary>Whether Program.cs registers the connection's data source (AddSqlDataSource), as pull and crud's Dapper stores do.</summary>
    internal static bool HasDataSource(string program, string connectionName) =>
        Regex.IsMatch(program, $@"\bAddSqlDataSource\(\s*""{Regex.Escape(connectionName)}""", RegexOptions.IgnoreCase);

    /// <summary>Program.cs with the connection's data source registered before builder.Build().</summary>
    static string RegisterDataSource(string code, string provider, string connectionName, string path)
    {
        var nl = code.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var call = $"builder.Services.AddSqlDataSource(\"{connectionName}\", {DbFactory(provider)}, builder.Configuration.GetConnectionString(\"{connectionName}\"));";
        var build = Regex.Match(code, @"^(?<indent>[ \t]*)var\s+app\s*=\s*builder\.Build\(\)\s*;", RegexOptions.Multiline);
        if (!build.Success) throw new UsageException($"{path} has no var app = builder.Build(); for izzy to register the {connectionName} data source before. Register it by hand: {call}");
        return code.Insert(build.Index, $"{build.Groups["indent"].Value}{call}{nl}{nl}");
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
        foreach (var earlier in items.OfType<JsonObject>().Where(i => (string?)i["id"] == PullId
            && (pull.Key is not null ? (string?)i["key"] == pull.Key : pull.Context is not null && (string?)i["settings"]?["Context"] == pull.Context)).ToList())
        {
            changed.AddRange((earlier["changed"] as JsonArray ?? []).Select(c => (string)c!));
            items.Remove(earlier);
        }
        var settings = pull.Context is null
            ? new JsonObject { ["Store"] = pull.Store, ["Connection"] = pull.Changeset.Settings["Connection"] }
            : new JsonObject { ["Context"] = pull.Context, ["Connection"] = pull.Changeset.Settings["Connection"] };
        // Dapper models in the .Client project stay there on a pull again.
        if (pull.Changeset.Settings.GetValueOrDefault("Client") == "true") settings["Client"] = true;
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
            ["defaults"] = new JsonObject(pull.Defaults.Select(d => KeyValuePair.Create(d.Key, (JsonNode?)new JsonArray([.. d.Value.Select(v => (JsonNode)v)])))),
        });
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, root.ToJsonString(json) + "\n");
    }
}
#pragma warning restore EF1001
