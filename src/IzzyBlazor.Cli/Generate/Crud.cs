using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

/// <summary>
/// izzy add crud &lt;Model&gt;: reads the model from the app's source and gives the crud item what it's made from.
/// The settings it leaves out get their defaults here, from the model and the app, so .izzy/items.json
/// records what was made: Name the plural, Route its kebab case, Store Ef when one DbContext has a DbSet
/// of the model (else Memory), Authorize when the app logs people in. The fields go to the engine as
/// lists (Fields, FormFields, ListFields, SearchFields), the rest as facts and tokens.
/// </summary>
static partial class Crud
{
    const int ListColumns = 6;

    /// <param name="notes">Said on every run: what is in the way, or needs a hand.</param>
    /// <param name="written">Said only by a run that writes: what was made, such as where the records are kept.</param>
    /// <param name="pro">Whether the account has Pro, a preview too: the note on linked records says what Pro will add.</param>
    /// <summary>
    /// What <see cref="Prepare"/> gives a model's settings when none is given, for a form to show before it runs
    /// (izzy add crud --help --json --model): Model as the class is named, Name, Singular, Plural, Route, Store, Context and Authorize.
    /// </summary>
    public static Dictionary<string, object> Defaults(ProjectInfo project, string model)
    {
        var info = ModelReader.Read(SourceFiles(project), model, nullableEnabled: false);
        var name = Plural(info.Name);
        var program = project.ReadFile(project.Host + "Program.cs") ?? "";
        return new()
        {
            ["Model"] = info.Name, ["Name"] = name, ["Singular"] = Words(info.Name), ["Plural"] = Words(name), ["Route"] = Kebab(name),
            // The store the model has already, which every set of its pages shares; an app whose pages all run in
            // the browser takes only the Http store.
            ["Store"] = StoreInUse(program, info.Name)?.Store ?? (project.LayoutInBrowser ? "Http" : info.Contexts.Count > 0 ? "Ef" : "Memory"),
            ["Context"] = info.Contexts.Count == 1 ? info.Contexts[0].Name : "",
            ["Authorize"] = SignsIn(program),
        };
    }

    /// <summary>
    /// The models crud would take in this app (izzy add crud --help --json --project --json): each class with a key, by the name
    /// add crud takes (its full name when two share it), where it is, the modes it can have and, when it can't have
    /// both, why. One that can't have pages at all is listed with no modes and crud's reason, so a form can say why
    /// it isn't offered. The same checks as <see cref="Prepare"/>, so the list and the command agree.
    /// </summary>
    public static JsonArray Models(ProjectInfo project, bool pro, string? part = null)
    {
        var trees = ModelReader.Parse(SourceFiles(project));
        var candidates = ModelReader.Candidates(trees);
        var nullable = NullableOn(project, project.LayoutInBrowser);
        // Read once for every model's columns: the few files that make a unique index.
        var indexed = trees.Where(t => t.Root.ToString().Contains("IsUnique", StringComparison.Ordinal)).ToList();
        var list = new JsonArray();
        foreach (var c in candidates)
        {
            string[] modes;
            string? note;
            ModelInfo? info = null;
            try
            {
                info = ModelReader.Read(trees, c.FullName, nullable);
                note = NothingToEdit(info) ?? (project.LayoutInBrowser ? NotInClient(project, info) : null);
                if (note is not null) modes = [];
                else if (GridRefusal(info) is { } grid) (modes, note) = (["Pages"], grid);
                else modes = ["Grid", "Pages"];
                // Its pages' default address another page has: add crud would refuse it, so the form says so first.
                // The list's address is made in every mode, so its note stands for all; the record's and form's are
                // in routeTaken, by mode. A details or form page alone doesn't make the list.
                if (modes.Length > 0 && part is null or "List" && TakenRoute(project, info) is { } taken)
                    note = (note is null ? "" : note + " ") + taken;
            }
            catch (UsageException e)
            {
                (modes, note) = ([], e.Message);
            }
            var entry = new JsonObject
            {
                ["name"] = candidates.Count(o => o.Name == c.Name) > 1 ? c.FullName : c.Name,
                ["path"] = c.Path, ["line"] = c.Line,
                ["modes"] = new JsonArray([.. modes.Select(m => (JsonNode)m)]),
                ["note"] = note,
            };
            entry["routeTaken"] = info is not null && modes.Length > 0 ? RoutesTaken(project, info, modes, part) : new JsonArray();
            if (info is not null && modes.Length > 0)
            {
                Describe(entry, info, trees, pro);
                DescribeUses(entry, project, info, trees, indexed, nullable);
            }
            list.Add(entry);
        }
        return list;
    }

    // A model's pages' default address (its plural in kebab case, or the one its set was made with) and the folder of
    // its set's pages, which don't count against it: the folder it was made with, else the usual one.
    static (string Route, string Folder) DefaultRoute(ProjectInfo project, ModelInfo info)
    {
        var name = Plural(info.Name);
        var set = Sets(project, info.Name).FirstOrDefault(s => (string?)s["Name"] == name);
        var route = (set?["Route"]?.ToString() is { Length: > 0 } made ? made : Kebab(name)).Trim('/');
        var folder = (set?["Folder"]?.ToString() is { Length: > 0 } given ? Pages.InApp(project, given.Replace('\\', '/').Trim('/'))
            : "Http".Equals(set?["Store"]?.ToString(), StringComparison.OrdinalIgnoreCase) ? project.Client + "Pages" : project.Host + "Components/Pages") + $"/{name}/";
        return (route, folder);
    }

    // Every default address of the model's pages another page has, with the modes that would make it, as add crud
    // refuses them: the list's in every mode the model can have, the record's and the form's in Pages mode. For add
    // page list|details|form, only that page's own (Pages mode's page alone).
    static JsonArray RoutesTaken(ProjectInfo project, ModelInfo info, string[] modes, string? part)
    {
        var (route, folder) = DefaultRoute(project, info);
        string[] own = [folder + "Index.razor", folder + "Details.razor", folder + "Edit.razor"];
        string[] pages = part is null ? [.. modes.Where(m => m == "Pages")] : ["Pages"];
        var addresses = new List<(string Address, string[] Modes)>();
        if (part is null or "List") addresses.Add((route, part is null ? modes : pages));
        if (pages.Length > 0 && part is null or "Details") addresses.Add((route + "/{id}", pages));
        if (pages.Length > 0 && part is null or "Form") addresses.AddRange([(route + "/new", pages), (route + "/{id}/edit", pages)]);
        var taken = new JsonArray();
        foreach (var (address, made) in addresses)
            if (Pages.RouteOf(project, address, own) is { } file)
                taken.Add(new JsonObject { ["route"] = "/" + address, ["file"] = file, ["modes"] = new JsonArray([.. made.Select(m => (JsonNode)m)]) });
        return taken;
    }

    // The sentence for a model whose default address is another page's, or null.
    static string? TakenRoute(ProjectInfo project, ModelInfo info)
    {
        var (route, folder) = DefaultRoute(project, info);
        return Pages.RouteOf(project, route, [folder + "Index.razor", folder + "Details.razor", folder + "Edit.razor"]) is { } file
            ? $"/{route} is already the route of {file}: set Route to another address."
            : null;
    }

    // For the IDE's form, a model's tree: its key, its DbContexts, and its columns as --fields names them (a link by
    // what it links to), each with whether crud can show it and why not; its links with the column each is shown by.
    static void Describe(JsonObject entry, ModelInfo info, IReadOnlyList<(string Path, Microsoft.CodeAnalysis.CSharp.Syntax.CompilationUnitSyntax Root)> trees, bool pro)
    {
        entry["key"] = info.Key.Name;
        entry["contexts"] = new JsonArray([.. info.Contexts.Select(x => (JsonNode)x.Name)]);
        var columns = new JsonArray();
        // The search and filters by rule, a link as its picker (Pro; without it a link is its key): what --search and
        // --filters replace.
        var links = pro ? info.References.Select(r => r.Property).ToHashSet() : [];
        var shape = Shape(info, info, links);
        var search = DefaultSearch(shape, links);
        var filters = DefaultFilters(shape, links);
        foreach (var f in info.Fields)
        {
            var link = info.References.FirstOrDefault(r => r.Property == f.Name);
            var (filter, filterWhy) = FilterOf(f, links.Contains(f.Name));
            columns.Add(new JsonObject
            {
                ["name"] = link is null ? f.Name : Keyless(f.Name),
                ["property"] = f.Name,
                ["label"] = link is null ? f.Label : Words(Keyless(f.Name)),
                ["kind"] = link is null ? Lower(f.Kind.ToString()) : "link",
                ["type"] = f.Type,
                ["required"] = f.Required,
                ["readOnly"] = f.ReadOnly,
                ["shown"] = true,
                // The actions whose form needs it: a form keeps it ticked while they're on.
                ["neededFor"] = new JsonArray([.. NeededFor(info, f).Select(a => (JsonNode)a.ToLowerInvariant())]),
                // --search: whether the search can look in it, and does by default.
                ["searchable"] = Searchable(f),
                ["searchDefault"] = search.Contains(f),
                // --filters: how the list's bar filters it (choice, yesNo, record, dates), else why it can't; and
                // whether it does by default.
                ["filter"] = filter is { } kind ? Camel(kind.ToString()) : null,
                ["filterWhy"] = filterWhy,
                ["filterDefault"] = filters.Any(x => x.Field == f),
            });
        }
        // What crud leaves out, and why: "Photo: binary data (a file or a row version)".
        foreach (var skipped in info.Skipped)
        {
            var colon = skipped.IndexOf(':');
            columns.Add(new JsonObject { ["name"] = skipped[..colon], ["property"] = skipped[..colon], ["shown"] = false, ["why"] = skipped[(colon + 1)..].Trim() });
        }
        entry["columns"] = columns;
        var references = new JsonArray();
        foreach (var r in info.References)
        {
            ModelInfo? target = null;
            try
            {
                target = ModelReader.ReadAccount(trees, r.Target) ?? ModelReader.Read(trees, r.Target, nullableEnabled: false);
            }
            catch (UsageException)
            {
            }
            references.Add(new JsonObject
            {
                ["name"] = Keyless(r.Property), ["property"] = r.Property, ["navigation"] = r.Navigation, ["target"] = r.Target,
                // The column it's shown by (--display), and the ones it could be.
                ["display"] = target is null ? null : target.Account ? target.Fields[0].Name : Title(target.Fields).Title?.Name,
                ["displayChoices"] = target is null ? new JsonArray()
                    : new JsonArray([.. target.Fields.Where(f => f.Kind is FieldKind.Text or FieldKind.Email or FieldKind.Phone).Select(f => (JsonNode)f.Name)]),
            });
        }
        entry["references"] = references;
        entry["collections"] = new JsonArray([.. info.Collections.Select(x => (JsonNode)new JsonObject { ["navigation"] = x.Navigation, ["target"] = x.Target })]);
    }

    // Why the grid can't have the model: a key people type, which the grid can't ask for only when adding.
    static string? GridRefusal(ModelInfo info) => !info.KeyGenerated && info.Key.Kind != FieldKind.Guid
        ? $"{info.Name}'s key {info.Key.Name} is typed by people, and the grid can't ask for a key only when adding. Let the database make the key, or use --mode pages (Pro)."
        : null;

    static string? NothingToEdit(ModelInfo info) => info.Fields.Any(f => !f.ReadOnly && f.Kind != FieldKind.Guid)
        ? null : $"{info.Name} has nothing to edit: every property crud shows is read-only.";

    // The pages in the .Client project can't see a class in the server project; the server sees the client's.
    static string? NotInClient(ProjectInfo project, ModelInfo info) =>
        !info.File.StartsWith(project.Client!, StringComparison.Ordinal) && (project.Host.Length == 0 || info.File.StartsWith(project.Host, StringComparison.Ordinal))
            ? $"{info.Name} is in the server project ({info.File}), and the pages --store http writes are in {project.Client!.TrimEnd('/')}, which can't see it. Move {info.Name} and the enums it uses to {project.Client!.TrimEnd('/')}: the server project sees them there too."
            : null;

    // The store Program.cs gives the model, as crud registers it: Ef or Memory, or Http when the server maps the
    // model's API (with the Ef or Memory store behind it). Null when there's none.
    static (string Store, string Class)? StoreInUse(string program, string model)
    {
        var m = Regex.Escape(model);
        if (Regex.Match(program, $@"builder\.Services\.Add\w+<[\w.]*\bI{m}Store,\s*(?:\w+\.)*(?<store>Ef|Memory|Dapper){m}Store>\(\);") is not { Success: true } match)
            return null;
        return Regex.IsMatch(program, $@"\b{m}Api\.Map\(") ? ("Http", $"Http{model}Store") : (match.Groups["store"].Value, match.Groups["store"].Value + model + "Store");
    }

    // The names of the app's DbContexts (a class deriving from DbContext or IdentityDbContext), in the order of its files.
    static List<string> AppContexts(ProjectInfo project) =>
        [.. SourceFiles(project).SelectMany(f => Regex.Matches(f.Text, @"\bclass\s+(\w+)\b[^{;]*?:\s*(?:[\w.]+\.)?\w*DbContext\b").Select(m => m.Groups[1].Value)).Distinct()];

    // The app's C# files: from memory for an app izzy new is still making (ProjectInfo.ListFiles), else from disk;
    // none for a folder that isn't there yet.
    internal static List<(string Path, string Text)> SourceFiles(ProjectInfo project) =>
        project.ListFiles is { } list
            ? [.. list().Where(f => f.EndsWith(".cs", StringComparison.Ordinal) && !Regex.IsMatch(f, @"(^|/)(bin|obj|\.izzy|node_modules|\.git)/"))
                .Order(StringComparer.Ordinal).Select(f => (f, project.ReadFile(f) ?? ""))]
            : project.Directory is { } root && Directory.Exists(root) ? [.. SourceFiles(root), .. project.Added.Select(f => (f.Key, f.Value))] : [];

    internal static List<(string Path, string Text)> SourceFiles(string root) =>
        Pages.AppFiles(root, ".cs").Order(StringComparer.Ordinal)
            .Select(f => (f, File.ReadAllText(Path.Combine(root, f))))
            .ToList();

    // Whether a string that isn't nullable is required: the setting of the project the model is in (the .Client
    // project's for --store http).
    internal static bool NullableOn(ProjectInfo project, bool client)
    {
        var root = project.Directory!;
        // An app still in memory has its project file there.
        if (project.ListFiles is not null && project.ReadFile((client ? project.Client! : project.Host) + project.Name + (client ? ".Client" : "") + ".csproj") is { } made)
            return Regex.IsMatch(made, @"<Nullable>\s*enable\s*</Nullable>", RegexOptions.IgnoreCase);
        var csproj = client && Directory.EnumerateFiles(Path.Combine(root, project.Client!), "*.csproj").FirstOrDefault() is { } clientProject
            ? File.ReadAllText(clientProject) : File.ReadAllText(Path.Combine(root, project.Host, project.Name + ".csproj"));
        return Regex.IsMatch(csproj, @"<Nullable>\s*enable\s*</Nullable>", RegexOptions.IgnoreCase)
            || DirectoryBuildProps(root).Any(p => Regex.IsMatch(p, @"<Nullable>\s*enable\s*</Nullable>", RegexOptions.IgnoreCase));
    }

    internal static bool SignsIn(string program) => Regex.IsMatch(program, @"\b(AddIdentityCore|AddDefaultIdentity|AddIdentity|AddAuthentication)\b");

    /// <param name="displaysUsed">With several models in one run: the linked models their pickers show, gathered here, so
    /// the run can say which --display none of them uses; null for one model, which says so itself.</param>
    public static ProjectInfo Prepare(ProjectInfo project, string model, Dictionary<string, string> settings, List<string> notes, List<string> written, bool pro,
        HashSet<string>? displaysUsed = null)
    {
        string? Given(string name) => settings.FirstOrDefault(s => s.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;

        // Every set of a model's pages shares its store: one not given is the one the model has already.
        var program = project.ReadFile(project.Host + "Program.cs") ?? "";
        // --access, as add page takes it: Authorize and ViewPolicy, which the pages, the export and the API check.
        var policies = AppPolicies.Read(project);
        string? accessShown = null;
        if (Given("Access") is { Length: > 0 } accessGiven)
        {
            if (Given("Authorize") is not null || Given("ViewPolicy") is { Length: > 0 })
                throw new UsageException("--access says who may open the pages, as --authorize and --view-policy do: give one or the other.");
            var access = AppPolicies.Parse(accessGiven, policies, SignsIn(program));
            accessShown = access.Shown;
            settings["Authorize"] = access.Kind == "Everyone" ? "false" : "true";
            if (access.Policy is { } p) settings["ViewPolicy"] = p.Value;
        }
        foreach (var key in settings.Keys.Where(k => k.Equals("Access", StringComparison.OrdinalIgnoreCase)).ToList()) settings.Remove(key);
        // A run again of a set keeps what it was made with when it isn't given (as its columns, actions and icon,
        // below): a run after a database pull updates the pages it has, not a grid in their place.
        var modelName = model[(model.LastIndexOf('.') + 1)..];
        if (Sets(project, modelName).FirstOrDefault(s => (string?)s["Name"] == (Given("Name") ?? Plural(modelName))) is { } madeWith)
            foreach (var key in new[] { "Mode", "Render", "Route", "Singular", "Plural", "Folder", "Layout", "Nav", "Authorize", "ViewPolicy", "AddPolicy", "EditPolicy", "DeletePolicy", "FilterStyle" })
                if (Given(key) is null && madeWith[key] is JsonValue kept && kept.ToString() is { Length: > 0 } value
                    && !(key is "Authorize" or "ViewPolicy" && accessShown is not null))
                    settings[key] = value;
        // A policy of the app's by its name, as its file has it.
        foreach (var key in new[] { "ViewPolicy", "AddPolicy", "EditPolicy", "DeletePolicy" })
            if (Given(key) is { Length: > 0 } policyName && policies.Find(policyName) is { } known) settings[settings.Keys.First(k => k.Equals(key, StringComparison.OrdinalIgnoreCase))] = known.Value;
        var inUse = StoreInUse(program, model[(model.LastIndexOf('.') + 1)..]);
        if (Given("Store") is null && inUse is not null) settings["Store"] = inUse.Value.Store;
        // A store of the developer's own in Program.cs (what the memory store is swapped for) stays: crud makes its pages
        // over it, and no store. --store ef, memory or dapper, or --context, puts one of crud's in its place.
        var ownClass = Regex.Match(program, $@"builder\.Services\.Add\w+<[\w.]*\bI{Regex.Escape(modelName)}Store,\s*(?:\w+\.)*(?<store>\w+)>\(\);").Groups["store"].Value;
        var ownStore = ownClass.Length > 0 && !new[] { "Ef", "Memory", "Dapper" }.Any(k => ownClass == k + modelName + "Store")
            && (Given("Store") is null || "Http".Equals(Given("Store"), StringComparison.OrdinalIgnoreCase)) && Given("Context") is not { Length: > 0 };
        if (ownStore && Given("Store") is null && Regex.IsMatch(program, $@"\b{Regex.Escape(modelName)}Api\.Map\(")) settings["Store"] = "Http";
        // A model pulled for Dapper (database pull --store dapper) has no DbContext: its store is Dapper, on the pull's
        // connection; in an app whose pages run in the browser, Http with Dapper behind the API.
        var modelFile = $"{Database.PullFolder}/{model[(model.LastIndexOf('.') + 1)..]}.cs";
        var pulledForDapper = Database.PullRecords(project).FirstOrDefault(r => Database.StoreOf(r) == "Dapper"
            && (r["files"] as JsonArray ?? []).Any(f => (string?)f == project.Host + modelFile || project.Client is { } c && (string?)f == c + modelFile));
        if (Given("Store") is null && pulledForDapper is not null && !ownStore)
        {
            if (!pro) throw new UsageException($"{model} was pulled for Dapper (izzy database pull --store dapper), and crud's Dapper store comes with IzzyBlazor Pro. If your account has Pro, run izzy login.");
            settings["Store"] = project.LayoutInBrowser ? "Http" : "Dapper";
        }
        // Http: the pages in the .Client project, calling an API crud adds to the server.
        var http = "Http".Equals(Given("Store"), StringComparison.OrdinalIgnoreCase);
        if (http && project.Client is null)
            throw new UsageException($"--store http is for an app with a .Client project, whose pages run in the browser. {project.Name}'s pages run on the server and read the store there: use --store ef or --store memory.");
        // Dapper (Pro): SQL on a connection of the app's, by name. Behind the API too, for a model pulled for Dapper, one
        // whose store is Dapper already, or with --connection.
        var dapper = "Dapper".Equals(Given("Store"), StringComparison.OrdinalIgnoreCase)
            || http && !ownStore && (pulledForDapper is not null || Given("Connection") is { Length: > 0 }
                || Regex.IsMatch(program, $@"\bDapper{Regex.Escape(model[(model.LastIndexOf('.') + 1)..])}Store>\(\);")
                || Sets(project, model[(model.LastIndexOf('.') + 1)..]).Any(s => s["Connection"]?.ToString() is { Length: > 0 }));
        if (!dapper && Given("Connection") is { Length: > 0 })
            throw new UsageException("--connection names the connection the Dapper store reads: it goes with --store dapper, or --store http to put Dapper behind the API.");
        if (project.LayoutInBrowser && !http)
            throw new UsageException($"{project.Name}'s pages run in the browser (its Routes are in {project.Client}), and crud's pages read the database on the server. Use --store http (Pro), which adds an API for them to call, or add them to a Blazor Web App whose pages are in the server project.");
        var files = SourceFiles(project);
        var nullable = NullableOn(project, http);
        var trees = ModelReader.Parse(files);
        var info = ModelReader.Read(trees, model, nullable);
        foreach (var skipped in info.Skipped) written.Add($"{info.Name}.{skipped}: left out.");

        // What a run again keeps of the set's last run when it isn't given: its columns, display columns and actions,
        // which were picked (the IDE's form, or --fields), so a run after a database pull compares against them.
        var recorded = Sets(project, info.Name).FirstOrDefault(s => (string?)s["Name"] == (Given("Name") ?? Plural(info.Name)));
        // A page made alone (izzy add page list|details|form) records the actions it was for, not the set's.
        string? Recorded(string key) => key == "Actions" && recorded?["Part"]?.ToString() is { Length: > 0 } ? null : recorded?[key] switch
        {
            JsonArray list => string.Join("\n", list.Select(v => v?.ToString()).OfType<string>()),
            JsonValue value => value.ToString(),
            _ => null,
        };
        // A page alone (izzy add page list|details|form) does what it's for, not the whole of crud (Israel, Dec 1: "we
        // should not assume crud on a list page"): a list to read, a record's page to read, the form to add and edit.
        // --actions adds the rest; a set's recorded actions aren't a part's.
        var partOf = Given("Part") is { Length: > 0 } partGiven ? partGiven : null;
        var actions = partOf is null ? ParseActions(Given("Actions") ?? Recorded("Actions"))
            : Given("Actions") is { } partActions ? ParseActions(partActions)
            : partOf switch { "Details" => ["View"], "Form" => ["Add", "Edit"], _ => [] };
        if (partOf == "Details" && !actions.Contains("View"))
            throw new UsageException("izzy add page details makes each record's page: --actions with it includes view.");
        if (partOf == "Form" && !actions.Contains("Add") && !actions.Contains("Edit"))
            throw new UsageException("izzy add page form makes the form to add and edit records: --actions with it includes add, edit or both.");
        var pagesMode = (Given("Mode") ?? "Grid").Equals("Pages", StringComparison.OrdinalIgnoreCase);
        if (pagesMode && actions.Contains("Delete") && !actions.Contains("View"))
            throw new UsageException("In Pages mode, Delete is on each record's page: --actions with delete needs view too.");
        // Picked columns are Pro (the command checks a given --fields): a record of them is used only with Pro.
        var picksGiven = Given("Columns") is not null;
        // The store, its interface, the export and the API are the model's, shared by every set of its pages: they're
        // made from the whole model, and only the pages from the columns picked.
        var whole = info;
        if ((picksGiven || pro) && (Given("Columns") ?? Recorded("Columns")) is { Length: > 0 } picks)
        {
            info = PickFields(info, picks, picksGiven, actions, written);
            settings["Columns"] = string.Join("\n", info.Fields.Select(f => f.Name));
        }
        // A recorded display column whose link isn't shown now is passed over, not refused.
        if (pro && Given("Display") is null && Recorded("Display") is { Length: > 0 } display)
        {
            settings["Display"] = display;
            displaysUsed ??= [];
        }
        // A list alone with nothing more to do records no actions, so a later run of the set isn't held to none.
        if (actions.Count > 0) settings["Actions"] = string.Join(",", actions);
        else settings.Remove("Actions");
        // The nav link's icon (the command checks a given --icon), else the last run's: Rows3 unless one was picked.
        var iconGiven = Given("Icon") is { Length: > 0 };
        var navIcon = Given("Icon") is { Length: > 0 } icon ? icon : Recorded("Icon") ?? "";
        settings["Icon"] = navIcon;
        if (navIcon.Length == 0) navIcon = "Lucide.Rows3";

        if (http && NotInClient(project, info) is { } notInClient)
            throw new UsageException(pulledForDapper is not null
                ? $"{info.Name} was pulled for Dapper into the server project ({info.File}), and the pages --store http writes are in {project.Client!.TrimEnd('/')}, which can't see it. izzy database pull --client{((string?)pulledForDapper["settings"]?["Connection"] is { } pc && pc != Database.DefaultName ? " --connection " + pc : "")} moves the pulled models there."
                : notInClient);

        var name = Given("Name") ?? Plural(info.Name);
        // The words people see, when the class's name isn't them ("team member" for Member); the plural follows.
        var singular = Display(Given("Singular")) ?? Words(info.Name);
        var plural = Display(Given("Plural")) ?? (Given("Singular") is not null ? Plural(singular) : Words(name));
        if (!Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9_]*$"))
            throw new UsageException($"--name is a C# name, such as Customers, not \"{name}\": it names the folder and the components.");
        var route = (Given("Route") ?? Kebab(name)).Trim('/');
        if (route.Length == 0 || route.Contains('{') || route.Contains('?'))
            throw new UsageException($"--route is the address the pages start at, such as customers or admin/customers, not \"{Given("Route")}\".");

        // What the store, the export and the API call the records: the model's words, whatever the pages are named.
        var modelPlural = Lower(Words(Plural(info.Name)));

        // Record permissions: in an app whose policies are permissions (izzy add page roles), the pages ask for the
        // model's own, Customers.View to open them and .Add, .Edit and .Delete for what they do, each a box in the
        // Roles page's Records table. Not when the run says who may (--access, a policy), or the pages are for everyone.
        // Every set of the model's pages shares them, as they share the export and the API.
        string? permissionsOf = null;
        List<string> permissionActions = [];
        if (policies.Permissions && accessShown is null && !"false".Equals(Given("Authorize"), StringComparison.OrdinalIgnoreCase)
            && new[] { "ViewPolicy", "AddPolicy", "EditPolicy", "DeletePolicy" }.All(k => Given(k) is not { Length: > 0 }))
        {
            permissionsOf = Plural(info.Name);
            var sharing = Sets(project, info.Name).Where(s => (string?)s["Name"] != (Given("Name") ?? Plural(info.Name))).SelectMany(ActionsOf);
            permissionActions = ["View", .. AppPolicies.RecordActions.Skip(1).Where(a => actions.Contains(a) || sharing.Contains(a))];
            settings["Authorize"] = "true";
            foreach (var action in AppPolicies.RecordActions) settings[action + "Policy"] = $"{permissionsOf}.{action}";
        }
        // One policy for adding, editing and deleting (--edit-policy) unless each is given its own.
        if (Given("EditPolicy") is { Length: > 0 } editPolicy)
            foreach (var key in new[] { "AddPolicy", "DeletePolicy" })
                if (Given(key) is not { Length: > 0 }) settings[key] = editPolicy;
        // One alone would be left out of the pages, which check these only when editing has a policy.
        if (Given("EditPolicy") is not { Length: > 0 }
            && new[] { (Key: "AddPolicy", Option: "--add-policy"), (Key: "DeletePolicy", Option: "--delete-policy") }.FirstOrDefault(p => Given(p.Key) is { Length: > 0 }) is { Key: not null } alone)
            throw new UsageException($"{alone.Option} needs --edit-policy too, the policy for the changes it doesn't cover. Add --edit-policy <name>.");
        var contexts = info.Contexts;
        if (Given("Context") is { } wanted)
        {
            contexts = [.. contexts.Where(c => c.Name == wanted)];
            if (contexts.Count == 0) throw new UsageException($"{wanted} has no DbSet<{info.Name}>. Add one, or leave out --context.");
        }
        if (ownStore) contexts = [];
        var store = http ? "Http" : dapper ? "Dapper" : Given("Store") ?? (contexts.Count > 0 ? "Ef" : "Memory");
        ContextInfo? context = null;
        // For the Dapper store: the DbContext whose DbSets name the tables, and the connection with its provider.
        ContextInfo? tables = null;
        (string Name, string Provider, IReadOnlyDictionary<string, string> Packages)? dapperDatabase = null;
        // A table by [Table], else its DbSet's name in the context (EF's name for it), else the class's plural.
        string TableName(ModelInfo m) => m.Table ?? m.Contexts.FirstOrDefault(c => tables is null || (c.Name, c.Namespace) == (tables.Name, tables.Namespace))?.SetName ?? Plural(m.Name);
        // The memory store starts with the sample's records (--sample), on later runs too while their file is there.
        var sampleAsked = "true".Equals(Given("Sample"), StringComparison.OrdinalIgnoreCase);
        var hasSamples = project.ReadFile(CrudSample.Records(project, info.Name)) is not null;
        var sampled = sampleAsked || hasSamples;
        // Behind the API, the store the server's pages would have: the DbContext with a DbSet of the model, else memory.
        if (http && !dapper && contexts.Count > 1)
            throw new UsageException($"{string.Join(" and ", contexts.Select(c => c.Name))} each have a DbSet<{info.Name}>: choose one with --context.");
        if (http && !dapper && contexts.Count == 1)
        {
            context = contexts[0];
            settings["Context"] = context.Name;
        }
        else if (ownStore) written.Add($"{(http ? "Behind the API, the" : "The")} {modelPlural} are read and written through {ownClass}, the store {project.Host}Program.cs names.");
        else if (http && !dapper && sampled)
            written.Add($"The pages start with the sample {modelPlural} in {CrudSample.Records(project, info.Name)}, kept in memory behind the API: changes last until the app stops. To use your own data, write a class that implements I{info.Name}Store and name it in {project.Host}Program.cs in place of Memory{info.Name}Store; the pages and the API stay as they are.");
        else if (http && !dapper) written.Add($"No DbContext has a DbSet<{info.Name}>, so behind the API the {modelPlural} are kept in memory until the app stops: Memory{info.Name}Store. When there's one, run again with --overwrite.");
        else if (dapper)
        {
            // A DbContext is only read for the table's name (its DbSet's) and the connection it's on.
            if (contexts.Count > 1 && info.Table is null)
                throw new UsageException($"{string.Join(" and ", contexts.Select(c => c.Name))} each have a DbSet<{info.Name}>, so its table could be either's: choose one with --context, or give {info.Name} [Table(\"…\")].");
            tables = contexts.Count == 1 ? contexts[0] : null;
            // The connection given, else the one the model's store reads already (any set of its pages recorded it).
            var connectionNamed = Given("Connection") is { Length: > 0 } connectionGiven ? connectionGiven
                : Sets(project, info.Name).Select(s => s["Connection"]?.ToString()).FirstOrDefault(c => c is { Length: > 0 })
                ?? (string?)pulledForDapper?["settings"]?["Connection"];
            var state = Database.Read(project, null, connectionNamed is null ? tables?.Name : null, connectionNamed);
            if (state.Provider is null)
                throw new UsageException($"izzy can't tell which database {state.ConnectionName} is, so it can't write its SQL. izzy database add{(connectionNamed is null ? "" : " --connection " + connectionNamed)} --provider sqlite|sqlserver|postgres adds it.");
            dapperDatabase = (state.ConnectionName, state.Provider, state.Packages);
            settings["Connection"] = state.ConnectionName;
            written.Add($"{(http ? "Behind the API, the" : "The")} {modelPlural} are read and written with Dapper, in the {TableName(info)} table on {state.ConnectionName} ({Database.Title(state.Provider)}).");
        }
        else if (store.Equals("Ef", StringComparison.OrdinalIgnoreCase))
        {
            if (contexts.Count == 0)
                throw new UsageException(AppContexts(project) switch
                {
                    [] => $"{project.Name} has no DbContext to keep the {modelPlural} in. izzy database add --provider sqlite|sqlserver|postgres adds one (AppDbContext); then give it a DbSet<{info.Name}> and a migration. Or use --store memory.",
                    var names => $"No DbContext in {project.Name} has a DbSet<{info.Name}>. Add one to {string.Join(" or ", names)} (public DbSet<{info.Name}> {Plural(info.Name)} => Set<{info.Name}>();) and a migration, or use --store memory.",
                });
            if (contexts.Count > 1)
                throw new UsageException($"{string.Join(" and ", contexts.Select(c => c.Name))} each have a DbSet<{info.Name}>: choose one with --context.");
            context = contexts[0];
            settings["Context"] = context.Name;
        }
        else written.Add((sampled
            ? $"The pages start with the sample {modelPlural} in {CrudSample.Records(project, info.Name)}, kept in memory: changes last until the app stops. To use your own data, write a class that implements I{info.Name}Store and name it in Program.cs in place of Memory{info.Name}Store; the pages stay as they are. "
            : $"The {modelPlural} are kept in memory until the app stops: Memory{info.Name}Store. ") + (AppContexts(project) switch
        {
            [] => $"To keep them in a database: izzy database add, give its AppDbContext a DbSet<{info.Name}> and make its table ({Database.Ef(project, $"migrations add {Plural(info.Name)}")}, then {Database.Update(project)}), then run again with --store ef --overwrite.",
            [var only] => $"To keep them in a database: give {only} a DbSet<{info.Name}> and make its table ({Database.Ef(project, $"migrations add {Plural(info.Name)}", only)}, then {Database.Update(project, only)}), then run again with --store ef --overwrite.",
            _ => $"To keep them in a database: give a DbContext a DbSet<{info.Name}> and make its table ({Database.Ef(project, $"migrations add {Plural(info.Name)}", "<Context>", several: true)}, then {Database.Update(project, "<Context>", several: true)}), then run again with --store ef --overwrite.",
        }));

        // The store and export (and the API) are the model's, shared by every set of its pages: a new set takes the
        // store the others have. Running a set again with another store moves them all to it.
        var sets = Sets(project, info.Name);
        var others = sets.Where(s => (string?)s["Name"] != name).ToList();
        // A set planned by this run (several models at once) isn't made yet.
        var newSet = !sets.Any(s => (string?)s["Name"] == name && s["Planned"] is null);
        var storeWord = http ? "Http" : dapper ? "Dapper" : context is not null ? "Ef" : "Memory";
        if (newSet && others.Count > 0 && inUse is { } current && !current.Store.Equals(storeWord, StringComparison.OrdinalIgnoreCase))
            throw new UsageException($"{info.Name}'s records are kept {current.Store switch { "Http" => "over the app's API", "Ef" => "in the database", "Dapper" => "in the database with Dapper", _ => "in memory" }} ({current.Class}) for {PagesOf(project, others)}, and every set of a model's pages shares its store: use --store {current.Store.ToLowerInvariant()}.");

        // A key the database doesn't make (an invoice number, or an int with [DatabaseGenerated(None)]) is typed on New.
        var keyInput = !info.KeyGenerated && info.Key.Kind != FieldKind.Guid;
        if ((Given("Mode") ?? "Grid").Equals("Grid", StringComparison.OrdinalIgnoreCase) && GridRefusal(info) is { } gridRefusal)
            throw new UsageException(gridRefusal);
        // The line that registers the store, as crud writes it; a second run with the other store replaces it.
        var registration = new Regex($@"builder\.Services\.Add\w+<[\w.]*\bI{Regex.Escape(info.Name)}Store,\s*[\w.]+>\(\);");
        if (!registration.IsMatch(program) && Regex.IsMatch(program, $@"\bI{Regex.Escape(info.Name)}Store\b"))
            notes.Add($"Program.cs registers I{info.Name}Store in its own way, so it wasn't changed: check it uses the store you want.");
        // A run with the other store leaves the first one's file in the project, where it breaks the build once the interface changes.
        foreach (var kind in new[] { "Ef", "Memory", "Dapper" }.Where(k => k != (http ? (dapper ? "Dapper" : context is not null ? "Ef" : "Memory") : storeWord)))
        {
            var other = $"{project.Host}Data/{kind}{info.Name}Store.cs";
            if (project.ReadFile(other) is not null)
                notes.Add($"{other} is from a run with another store and isn't used now: delete it.");
        }
        // The same between the server's pages and the browser's: what the other way wrote breaks the build or doubles the routes.
        var stale = new List<string>();
        void Stale(string path) { if (project.ReadFile(path) is not null) stale.Add(path); }
        if (http)
        {
            Stale($"{project.Host}Data/I{info.Name}Store.cs");
            if (!project.LayoutInBrowser) foreach (var page in (string[])["Index", "Details", "Edit"]) Stale($"{project.Host}Components/Pages/{name}/{page}.razor");
        }
        else if (project.Client is { } browser && project.ReadFile($"{browser}Data/Http{info.Name}Store.cs") is not null)
        {
            Stale($"{browser}Data/Http{info.Name}Store.cs");
            Stale($"{browser}Data/I{info.Name}Store.cs");
            foreach (var page in (string[])["Index", "Details", "Edit"]) Stale($"{browser}Pages/{name}/{page}.razor");
            Stale($"{project.Host}Data/{info.Name}Api.cs");
            notes.Add($"{browser}Program.cs registers Http{info.Name}Store, and {project.Host}Program.cs maps {info.Name}Api: remove both lines.");
        }
        if (stale.Count > 0)
            notes.Add($"From a run with {(http ? "the store on the server" : "--store http")}, and in the way now: delete {string.Join(", ", stale)}.");
        // The pages' own files, in the project whose pages they are.
        // The menu the list's link goes in (Pages.Nav): null text when the app has none izzy adds links to.
        var menu = Pages.Nav(project);
        var layoutFile = "~/" + menu.File;
        var layout = menu.Text;
        var clientProgram = http ? project.ReadFile(project.Client + "Program.cs") ?? "" : "";
        var authorize = Given("Authorize") ?? (SignsIn(program) ? "true" : "false");
        // The export (and the API) check who may read and change the records as the first set of pages has them.
        if (newSet && others.Count > 0)
        {
            string Of(JsonObject set, string key) => set[key]?.ToString() ?? "";
            var theirs = (Authorize: Of(others[0], "Authorize").ToLowerInvariant(), View: Of(others[0], "ViewPolicy"), Edit: http ? Of(others[0], "EditPolicy") : "");
            var ours = (Authorize: authorize.ToLowerInvariant(), View: Given("ViewPolicy") ?? "", Edit: http ? Given("EditPolicy") ?? "" : "");
            if (theirs != ours)
            {
                var same = new List<string> { $"--authorize {theirs.Authorize}", theirs.View.Length > 0 ? $"--view-policy {theirs.View}" : "no --view-policy" };
                if (http) same.Add(theirs.Edit.Length > 0 ? $"--edit-policy {theirs.Edit}" : "no --edit-policy");
                throw new UsageException($"{info.Name}{(http ? "Api and " + info.Name + "Export check" : "Export checks")} who may see the {modelPlural} as {PagesOf(project, others[..1])} has it, and every set of a model's pages shares {(http ? "them" : "it")}: use {string.Join(" and ", same)}.");
            }
        }
        // Behind login without being asked: said, with the way out.
        if (Given("Authorize") is null && authorize == "true")
            written.Add($"The pages are behind login ([Authorize]), since {project.Name} logs people in. --authorize false opens them to everyone.");

        if (http)
        {
            // The pages ask who the person is in the browser too, and the browser's app has its own setup.
            var checks = new[] { "ViewPolicy", "AddPolicy", "EditPolicy", "DeletePolicy" }.Select(k => settings.GetValueOrDefault(k)).Where(p => p is { Length: > 0 }).Distinct().ToList();
            // The app's own policies are registered in the browser too when its policies file is the .Client project's.
            var registered = policies.ClientRegisters == true && policies.Path.StartsWith(project.Client!, StringComparison.Ordinal);
            if (registered) checks.RemoveAll(a => policies.Find(a!) is not null);
            if (checks.Count > 0)
                notes.Add($"The pages check {string.Join(" and ", checks)} in the browser as well as on the server: define {(checks.Count == 1 ? "it" : "them")} in {project.Client}Program.cs too (AddAuthorizationCore), or the pages fail there.");
            else if (authorize == "true" && !Regex.IsMatch(clientProgram, @"\bAddAuthorizationCore\b"))
                notes.Add($"The pages are behind login, and {project.Client}Program.cs doesn't call AddAuthorizationCore: add it with AddCascadingAuthenticationState and AddAuthenticationStateDeserialization, or the pages fail in the browser.");
        }

        // The nav entry crud wrote on an earlier run, when the words have changed since (--singular, --plural):
        // only the entry that still reads as crud wrote it, so one you renamed, or a kit's, stays.
        var named = sets.FirstOrDefault(s => (string?)s["Name"] == name)?["Plural"]?.ToString();
        var navRenamed = named is not null && named != plural && layout is not null
            && Regex.IsMatch(layout, NavEntry(route, named), RegexOptions.IgnoreCase);

        // Where the pages run: static with a store on the server, in the browser with --store http. --render
        // puts a server store's pages on a circuit, or picks between the browser's two modes.
        var circuits = Regex.IsMatch(program, @"\bAddInteractiveServerComponents\b");
        var render = Given("Render") is { Length: > 0 } asked && !asked.Equals("Default", StringComparison.OrdinalIgnoreCase) && !asked.Equals("Static", StringComparison.OrdinalIgnoreCase)
            ? (asked.StartsWith("Interactive", StringComparison.OrdinalIgnoreCase) ? asked["Interactive".Length..] : asked).ToLowerInvariant() : null;
        if ("Static".Equals(Given("Render"), StringComparison.OrdinalIgnoreCase) && http)
            throw new UsageException("--store http writes pages that run in the browser: use --render webassembly or auto, or a store on the server.");
        switch (render)
        {
            case null: break;
            case "server":
                if (http) throw new UsageException("--store http writes pages that run in the browser: use --render webassembly or auto, or a store on the server.");
                if (!circuits) throw new UsageException($"--render server needs interactive server components, and {project.Host}Program.cs doesn't add them (AddInteractiveServerComponents). Leave the pages static, or add them first.");
                break;
            case "webassembly" or "auto":
                if (!http) throw new UsageException($"--render {render} runs the pages in the browser, where they can't read a store on the server. Add --store http (Pro), which gives them an API to call.");
                if (render == "auto" && !circuits) throw new UsageException($"--render auto starts on a circuit, and {project.Host}Program.cs doesn't add interactive server components. Use --render webassembly.");
                break;
            default: throw new UsageException($"--render is Server, WebAssembly or Auto, not \"{Given("Render")}\".");
        }
        if (Given("Render") is not null) settings[settings.Keys.First(k => k.Equals("Render", StringComparison.OrdinalIgnoreCase))] = render switch { "server" => "Server", "webassembly" => "WebAssembly", "auto" => "Auto", _ => "Default" };
        // An app whose Routes are interactive: a page says nothing and takes the app's mode.
        var appWide = project.LayoutInBrowser || Regex.IsMatch(project.ReadFile(project.Host + "Components/App.razor") ?? "", @"<Routes\b[^>]*@rendermode");

        // The folder the pages' own folder goes in, when it isn't the usual one.
        string? pagesFolder = null;
        if (Given("Folder") is { Length: > 0 } into)
        {
            var folder = into.Replace('\\', '/').Trim('/');
            if (folder.Split('/').Any(part => part is "" or "." or "..") || Path.IsPathRooted(folder))
                throw new UsageException($"--folder is a folder in the project, such as Components/Pages/Admin, not \"{into}\".");
            var inClient = project.Client is { } clientFolder && folder.StartsWith(clientFolder, StringComparison.Ordinal);
            // In an app whose layout is in the browser, Components/… is the .Client project's own folder (Pages.InApp).
            if (http && !inClient && !(project.LayoutInBrowser && folder.StartsWith("Components/", StringComparison.Ordinal)))
                throw new UsageException($"With --store http the pages are in the .Client project: give --folder a folder under {project.Client}, or leave it out.");
            if (!http && inClient)
                throw new UsageException($"{folder} is in the .Client project, and these pages read the store on the server. Give --folder a folder of the server project, or use --store http (Pro).");
            pagesFolder = "~/" + Pages.InApp(project, folder);
        }
        // [Authorize] on the pages means nothing in a folder whose _Imports.razor gives it [AllowAnonymous].
        if (authorize.Equals("true", StringComparison.OrdinalIgnoreCase))
            AppPolicies.RefuseOpenFolder(project, (pagesFolder?[2..] ?? (http ? project.Client + "Pages" : project.Host + "Components/Pages")) + $"/{name}/Index.razor",
                accessShown is not null ? "--access " + accessShown : Given("Authorize") is not null ? "--authorize true" : "the pages' [Authorize] (on because the app logs people in)", "the pages");
        var pageLayout = Given("Layout") is { Length: > 0 } named2 ? named2 : null;
        if (pageLayout is not null && !Regex.IsMatch(pageLayout, @"^[A-Za-z_]\w*(\.[A-Za-z_]\w*)*$"))
            throw new UsageException($"--layout is a layout component's name, such as EmptyLayout, not \"{pageLayout}\".");
        if (pageLayout is not null && Pages.LayoutNote(project, pageLayout) is { } unknownLayout) notes.Add(unknownLayout);
        var noNav = "false".Equals(Given("Nav"), StringComparison.OrdinalIgnoreCase);

        // An address another page has already: both would answer it, and the app fails there. The set's own pages
        // from an earlier run don't count, since this run writes over them.
        var ownFolder = (pagesFolder?[2..] ?? (http ? project.Client + "Pages" : project.Host + "Components/Pages")) + $"/{name}/";
        var addresses = new List<string>();
        if (partOf is null or "List") addresses.Add(route);
        if (pagesMode && actions.Contains("View") && partOf is null or "Details") addresses.Add(route + "/{id}");
        if (pagesMode && actions.Contains("Add") && partOf is null or "Form") addresses.Add(route + "/new");
        if (pagesMode && actions.Contains("Edit") && partOf is null or "Form") addresses.Add(route + "/{id}/edit");
        string[] own = [ownFolder + "Index.razor", ownFolder + "Details.razor", ownFolder + "Edit.razor"];
        foreach (var address in addresses)
            if (Pages.RouteOf(project, address, own) is { } taken)
                throw new UsageException($"/{address} is already the route of {taken}. Choose another --route.");

        settings["Model"] = info.Name;
        settings["Name"] = name;
        settings["Singular"] = singular;
        settings["Plural"] = plural;
        settings["Route"] = route;
        settings["Store"] = store;
        settings["Authorize"] = authorize;

        // Linked records (Pro): a reference to a model in the same DbContext is a picker that searches it, and shows
        // as its display column; a list of another model's records (Customer's Orders) is on the details page.
        var pages = (Given("Mode") ?? "Grid").Equals("Pages", StringComparison.OrdinalIgnoreCase);
        var links = Links(project, whole, trees, nullable, context, dapper, pro, http, pages, ParseDisplay(Given("Display")), written, displaysUsed);
        // Recorded: the display columns this model's pickers use, not every one the run was given.
        settings["Display"] = string.Join(",", links.Displays.Select(d => $"{d.Key}={d.Value}"));
        // The pages' links: the picked ones, and lists of linked records on the details page in Pages mode.
        var pageReferences = links.References.Where(r => info.Fields.Any(f => f.Name == r.Fk.Name)).ToList();
        var byKey = pageReferences.ToDictionary(r => r.Fk.Name);

        var shown = info.Fields;
        // A Guid other than the key is made by code, not typed: shown, not edited. A Guid link is chosen in its picker.
        var form = shown.Where(f => !f.ReadOnly && (f.Kind != FieldKind.Guid || byKey.ContainsKey(f.Name))).ToList();
        if (NothingToEdit(info) is { } nothing) throw new UsageException(nothing);
        var shape = Shape(info, whole, byKey.Keys);
        var (title, last, subtitle, modelStatus, status, list) = (shape.Title, shape.Last, shape.Subtitle, shape.ModelStatus, shape.Status, shape.List);
        IReadOnlyCollection<ModelField> inName = shape.InName;
        IReadOnlyCollection<ModelField> columns = shape.Columns;

        // The list's search and filters: by rule (the title and the list's text; its status, links and main date),
        // unless --search and --filters pick them. Picks are Pro (the command checks given ones), and a record of them
        // is used only with Pro; "none" turns them off, free.
        // Every setting is recorded, so a set that picked none has an empty list: the rule's.
        string? Picks(string key) => Given(key) is { Length: > 0 } given ? given
            : Recorded(key) is { Length: > 0 } kept && (pro || IsNone(kept)) ? kept : null;
        var searchPicks = Picks("Search") is { } searchText ? PickSearch(whole, searchText, Given("Search") is { Length: > 0 }, written) : null;
        var search = searchPicks ?? DefaultSearch(shape, byKey.Keys);
        // Only picks are recorded: a set by the rule follows it on later runs.
        settings["Search"] = searchPicks is null ? "" : search.Count == 0 ? "none" : string.Join("\n", search.Select(f => f.Name));
        var filterPicks = Picks("Filters") is { } filterText
            ? PickFilters(whole, filterText, Given("Filters") is { Length: > 0 }, links.References.Select(r => r.Fk.Name).ToHashSet(), written) : null;
        var filters = filterPicks ?? DefaultFilters(shape, byKey.Keys);
        settings["Filters"] = filterPicks is null ? "" : filters.Count == 0 ? "none" : string.Join("\n", filters.Select(f => FieldName(whole, f.Field)));
        // The list's tabs and what its selected rows take (--views, --bulk: Pages mode, Pro), in Crud.Views.cs.
        var accountLinks = whole.References.Where(r => ModelReader.ReadAccount(trees, r.Target) is not null).Select(r => r.Property).ToHashSet();
        var makesList = partOf is null or "List";
        foreach (var (option, flag) in new[] { ("Views", "views"), ("Bulk", "bulk"), ("Board", "board"), ("BoardAsk", "board-ask"), ("BoardCard", "board-card") })
            if (Given(option) is { Length: > 0 } listOption && !IsNone(listOption) && (!pages || !makesList))
                throw new UsageException(pages ? $"--{flag} is for the list, which izzy add page {partOf!.ToLowerInvariant()} doesn't make."
                    : $"--{flag} goes with the list of --mode pages (Pro): the grid page's dialog posts a form of its own.");
        // Who "me" is comes from the login's NameIdentifier claim, which the browser gets only when the app sends every claim.
        var noMe = !SignsIn(program) ? "the app has no login (izzy auth shows what it has)."
            : http && !Regex.IsMatch(program, @"SerializeAllClaims\s*=\s*true") ? "the pages run in the browser, which isn't told whose account it is: in Program.cs, make it AddAuthenticationStateSerialization(options => options.SerializeAllClaims = true) and run this again."
            : null;
        var viewText = pages && makesList && pro ? Picks("Views") : null;
        var (views, viewPicks) = viewText is null ? ([], []) : PickViews(whole, viewText, Given("Views") is { Length: > 0 }, accountLinks, noMe, written);
        // A run that makes no such list (a form alone, --mode grid) keeps what an earlier one picked.
        settings["Views"] = viewText is null ? Recorded("Views") ?? "" : string.Join("\n", viewPicks);
        var bulkText = pages && makesList && pro ? Picks("Bulk") : null;
        var (bulkFields, bulkDelete) = bulkText is null ? ([], false)
            : PickBulk(whole, bulkText, Given("Bulk") is { Length: > 0 }, actions, links.References.Select(r => r.Fk.Name).ToHashSet(), written);
        settings["Bulk"] = bulkText is null ? Recorded("Bulk") ?? "" : string.Join("\n", bulkFields.Select(f => FieldName(whole, f)).Concat(bulkDelete ? ["Delete"] : []));
        // The list as a board too (--board, --board-ask, --board-card: the same), in Crud.Board.cs.
        var linkKeys = links.References.Select(r => r.Fk.Name).ToHashSet();
        var boardText = pages && makesList && pro ? Picks("Board") : null;
        var board = boardText is null ? null : PickBoard(whole, boardText, Given("Board") is { Length: > 0 }, written);
        foreach (var (option, flag) in new[] { ("BoardAsk", "board-ask"), ("BoardCard", "board-card") })
            if (board is null && Given(option) is { Length: > 0 } boardOption && !IsNone(boardOption))
                throw new UsageException($"--{flag} is for a board, which this list doesn't have: add --board, {BoardUsage}.");
        var asks = board is not null && Picks("BoardAsk") is { } askText
            ? PickBoardAsks(whole, board, askText, Given("BoardAsk") is { Length: > 0 }, actions.Contains("Edit"), written) : [];
        var cardPicks = board is not null && Picks("BoardCard") is { } cardText ? PickBoardCard(whole, cardText, Given("BoardCard") is { Length: > 0 }, linkKeys, written) : null;
        settings["Board"] = boardText is null ? Recorded("Board") ?? "" : board?.Pick ?? "";
        settings["BoardAsk"] = boardText is null ? Recorded("BoardAsk") ?? "" : string.Join("\n", asks.Select(a => $"{a.Column.Name}:{a.Reason.Name}"));
        settings["BoardCard"] = boardText is null ? Recorded("BoardCard") ?? "" : cardPicks is null ? "" : cardPicks.Count == 0 ? "none" : string.Join("\n", cardPicks.Select(f => FieldName(whole, f)));
        // The list imports a CSV file (--import: either mode, Pro), in Crud.Import.cs.
        var importGiven = Given("Import") is { Length: > 0 };
        if (importGiven && !IsNone(Given("Import")!))
        {
            if (!makesList) throw new UsageException($"--import is for the list, which izzy add page {partOf!.ToLowerInvariant()} doesn't make.");
            if (!actions.Contains("Add")) throw new UsageException("--import adds records, and adding is off (--actions has no add).");
            if (http) throw new UsageException("--import reads the file on the server, and --store http's pages run in the browser: import isn't made for them yet.");
        }
        var importText = makesList && pro && !http && actions.Contains("Add") ? Picks("Import") : null;
        var import = importText is null ? null : PickImport(info, importText, importGiven, keyInput, byKey.Keys.ToHashSet(), written);
        settings["Import"] = importText is null ? Recorded("Import") ?? "" : import is null ? "" : PickOf(info, import);
        var storeImports = import is not null || others.Any(Imports);
        var importFiles = new[] { $"{project.Host}Data/{name}Import.cs", ownFolder + "Import.razor" };
        if (import is not null)
        {
            if (Pages.RouteOf(project, route + "/import", [.. own, importFiles[1]]) is { } importTaken)
                throw new UsageException($"/{route}/import is already the route of {importTaken}. Choose another --route.");
            if (ownStore) notes.Add($"{ownClass} needs what an import asks of a store: ImportAsync{(links.References.Count > 0 ? ", and a Match…Async for each link" : "")} (I{info.Name}Store says what each does).");
            else if (import.Match.Count > 0 && (context is not null || dapper) && !HasUniqueIndex(trees, whole, import.Match))
                written.Add($"The import finds {modelPlural} by {Them([.. import.Match.Select(f => FieldName(info, f))])}, and nothing seen in the app keeps two from having the same. To have the database refuse one: [Index({string.Join(", ", import.Match.Select(f => $"nameof({f.Name})"))}, IsUnique = true)] on {info.Name}, and a migration.");
        }
        else if (importFiles.Where(f => project.ReadFile(f) is not null).ToList() is { Count: > 0 } leftover)
            notes.Add($"The {Lower(plural)} import is off now: delete {Them(leftover)}, and {name}Import.Map(app) in {project.Host}Program.cs, or the app doesn't build.");
        // Import added to a set made before without it, and nothing else changed: its lines go into the files that are there.
        var mine = sets.FirstOrDefault(s => (string?)s["Name"] == name && s["Planned"] is null);
        // As it was before a run for several models wrote this one's options into it.
        if (mine?["Before"] is JsonObject was) mine = was;
        // Whose a card is, by their initials: the first link to an account the pages show, unless the card's lines name it.
        var person = board is null ? null : info.Fields.FirstOrDefault(f => accountLinks.Contains(f.Name) && linkKeys.Contains(f.Name) && cardPicks?.Contains(f) != true);
        // By the rule, the first two of the list's columns that the board doesn't say already.
        var cardFields = board is null ? [] : cardPicks ?? [.. list.Where(f => f != board.Field && f != person && !f.Flags && (linkKeys.Contains(f.Name) || whole.References.All(r => r.Property != f.Name))).Take(2)];
        // Where they go (--filter-style, free): the grid's toolbar (bar, Pages' default), the columns' headers (Grid's),
        // or both: the set in the toolbar and every other list column that can filter in its header. The search is in
        // the toolbar.
        var style = FilterStyle(Given("FilterStyle"), pages);
        if (Given("FilterStyle") is not null) settings[settings.Keys.First(k => k.Equals("FilterStyle", StringComparison.OrdinalIgnoreCase))] = style.Given;
        // A filter needs its column on the page in a header, and the edit dialog's picker for a link in the Grid's bar.
        var unplaced = filters.Where(f => !info.Fields.Contains(f.Field) || f.Kind == FilterKind.Record && !byKey.ContainsKey(f.Field.Name)).ToList();
        if ((style.Header || !pages) && unplaced.Count > 0)
        {
            foreach (var f in unplaced) written.Add($"{info.Name}.{FieldName(whole, f.Field)}: not a filter{(style.Header ? " in the headers" : "")}, as the page doesn't show it (--fields).");
            filters = [.. filters.Except(unplaced)];
        }
        // The list's columns that can filter in a header: a link as its picker's text (Pro), never as its key's number.
        List<ListFilter> Filterable(IEnumerable<ModelField> fields) => [.. fields
            .Where(f => byKey.ContainsKey(f.Name) || whole.References.All(r => r.Property != f.Name))
            .Select(f => (Field: f, FilterOf(f, byKey.ContainsKey(f.Name)).Kind))
            .Where(x => x.Kind is not null)
            .Select(x => new ListFilter(x.Field, x.Kind!.Value))];
        // A header filter costs a column nothing, so with no picks every list column that can filter has one, and
        // --filters narrows them. The bar's room is what keeps its set to the rule's few.
        if (!style.Bar && filterPicks is null) filters = Filterable(list);
        var barFilters = style.Bar ? filters : [];
        var headerFilters = style switch
        {
            { Bar: false } => filters,
            { Header: true } => Filterable(list.Where(f => filters.All(x => x.Field != f))),
            _ => new List<ListFilter>(),
        };
        // In the headers, a filter on a column the list doesn't show adds it.
        if (!style.Bar && filters.Where(f => !shape.Columns.Contains(f.Field)).Select(f => f.Field).ToList() is { Count: > 0 } added)
        {
            list = [.. list, .. added];
            columns = [.. shape.InName, .. list];
        }
        // A link filters from the address too (a record's View all: orders?customer=42), apart from the toolbar's filters.
        var addressReferences = pages ? pageReferences : [];
        var listFiltered = addressReferences.Count > 0;
        // The store's search is the model's, shared by every set of its pages: the rule over the whole model, and each
        // set's picks. A set without a search (none) leaves it, so a second set doesn't change the store.
        var modelSearch = DefaultSearch(Shape(whole, whole, links.References.Select(r => r.Fk.Name)), links.References.Select(r => r.Fk.Name));
        var storeSearch = whole.Fields.Where(f => modelSearch.Contains(f) || search.Contains(f) || others.Any(o => SearchOf(o, whole, links.References.Select(r => r.Fk.Name)).Contains(f))).ToList();
        // Newest first by the last date shown, else by the title.
        var sortDate = list.LastOrDefault(f => f.Kind is FieldKind.Date or FieldKind.DateTime);
        var titleKey = (last ?? title ?? info.Key).Name.ToLowerInvariant();

        // The model and its enums by aliases in each file (using Customer = global::Shop.Models.Customer), not
        // their namespace: a model named Task or Tag would clash with what the pages use, and importing its
        // namespace would bring the clash to every page. A name the pages use already gets a suffix.
        var modelType = Alias(project, info.Name, "Item");
        var aliases = new Dictionary<string, string> { [modelType] = Global(info.Namespace, info.Name) };
        // Each enum by its full name (a nested Ticket.Kind, or two Status enums in different namespaces).
        var enumTypes = new Dictionary<string, string>();
        foreach (var e in whole.Fields.Where(f => f.Kind == FieldKind.Enum))
        {
            if (enumTypes.ContainsKey(e.EnumFullName)) continue;
            var enumName = Alias(project, e.EnumFullName[(e.EnumFullName.LastIndexOf('.') + 1)..], "Value");
            for (var n = 2; aliases.ContainsKey(enumName); n++) enumName = Alias(project, e.EnumFullName[(e.EnumFullName.LastIndexOf('.') + 1)..], "Value") + n;
            enumTypes[e.EnumFullName] = enumName;
            aliases[enumName] = "global::" + e.EnumFullName;
        }
        string TypeOf(ModelField f) => f.Kind == FieldKind.Enum ? enumTypes[f.EnumFullName] : f.Type.TrimEnd('?');
        // The linked models by aliases too, the model itself by its own.
        var linkedTypes = new Dictionary<string, string> { [Global(info.Namespace, info.Name)] = modelType };
        string LinkedType(ModelInfo m)
        {
            var full = Global(m.Namespace, m.Name);
            if (linkedTypes.TryGetValue(full, out var known)) return known;
            var alias = Alias(project, m.Name, "Item");
            for (var n = 2; aliases.ContainsKey(alias); n++) alias = Alias(project, m.Name, "Item") + n;
            aliases[alias] = full;
            return linkedTypes[full] = alias;
        }
        var referenceRecords = links.References.ToDictionary(r => r.Fk.Name, r => ReferenceRecord(r, LinkedType(r.Target)));
        var pageRecords = referenceRecords.Where(r => byKey.ContainsKey(r.Key)).ToDictionary();
        var childRecords = links.Children.Select(c => ChildRecord(c, LinkedType(c.Child), info)).ToList();
        var pageChildren = pages ? childRecords : new List<IReadOnlyDictionary<string, object>>();

        // The DbContext too, for the EF store, unless it's in the store's own namespace.
        if (context is not null && context.Namespace != project.RootNamespace + ".Data")
            aliases[context.Name] = Global(context.Namespace, context.Name);
        // A type in the global namespace is in scope everywhere, and an alias of its own name would clash with it.
        foreach (var plain in aliases.Where(a => a.Value == "global::" + a.Key).Select(a => a.Key).ToList()) aliases.Remove(plain);

        var apiActions = others.SelectMany(ActionsOf).Concat(actions).ToHashSet();
        var boardDrops = board is null ? [] : list.Append(board.Field).Distinct().Where(f => f == board.Field || barFilters.All(b => b.Field != f))
            .Select(f => referenceRecords.TryGetValue(f.Name, out var link) ? (string)link["SortKey"] : f.Name.ToLowerInvariant()).ToList();
        var facts = new Dictionary<string, object>(project.Facts)
        {
            ["Aliases"] = aliases.Select(a => (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { ["Name"] = a.Key, ["Type"] = a.Value }).ToList(),
            ["Fields"] = HeaderFilters(Records(shown, status, columns, inName, TypeOf, pageRecords, last is null ? title : null), headerFilters),
            // The details page's card: not the title's fields or the status, which the header shows.
            ["CardFields"] = Records(shown.Where(f => f != title && f != last && f != status).ToList(), status, columns, inName, TypeOf, pageRecords),
            ["HasCardFields"] = shown.Any(f => f != title && f != last && f != status),
            ["FormFields"] = Records(form, status, columns, inName, TypeOf, pageRecords),
            // A money field shows the currency symbol where the app's culture writes it, so the page works it out.
            ["HasMoneyField"] = form.Any(f => f.Kind == FieldKind.Money),
            // The key in the form's class, when people type it on New.
            ["InputKey"] = keyInput ? Records([info.Key], status, columns, inName, TypeOf, pageRecords) : [],
            ["ListFields"] = HeaderFilters(Records(list, status, columns, inName, TypeOf, pageRecords), headerFilters),
            ["SearchFields"] = Records(storeSearch, modelStatus, columns, inName, TypeOf, referenceRecords),
            // The filters in the grid's toolbar, each drawn by its kind and keyed to its column.
            ["BarFilters"] = FilterRecords(barFilters, Records(barFilters.Select(f => f.Field), status, columns, inName, TypeOf, referenceRecords)),
            ["HasFilters"] = barFilters.Count > 0,
            // The list's columns for the toolbar's filters on what it doesn't show: a link's key, or a field picked.
            ["HiddenFilters"] = Records(barFilters.Where(f => f.Kind == FilterKind.Record || !list.Contains(f.Field)).Select(f => f.Field), status, columns, inName, TypeOf, referenceRecords),
            // The Grid's search and filters in its toolbar, unless its filters are in the headers and its search is the
            // grid's own (Pages has them in its toolbar for a search or a filter, whatever the style).
            ["HasBar"] = style.Bar && (search.Count > 0 || barFilters.Count > 0),
            ["HasRecordFilters"] = barFilters.Any(f => f.Kind == FilterKind.Record),
            // Links filtered in their column's header: the names of the records found as people type.
            ["HeaderRecordFilters"] = headerFilters.Where(f => f.Kind == FilterKind.Record).Select(f => (IReadOnlyDictionary<string, object>)referenceRecords[f.Field.Name]).ToList(),
            ["HasViews"] = views.Count > 0,
            // Orders pages in an app named Orders: see PagesNamespace.
            ["NamedAsApp"] = name == (http ? project.ClientNamespace! : project.RootNamespace).Split('.')[0],
            ["ViewTabs"] = ViewRecords(views),
            ["HasBulk"] = bulkFields.Count > 0 || bulkDelete,
            ["BulkFields"] = BulkRecords(bulkFields, Records(bulkFields, status, columns, inName, TypeOf, referenceRecords), noMe is null, accountLinks),
            ["HasBulkFields"] = bulkFields.Count > 0,
            ["HasBoard"] = board is not null,
            ["BoardColumns"] = board is null ? [] : BoardColumnRecords(board, TypeOf(board.Field)),
            ["BoardAsks"] = BoardAskRecords(asks),
            ["HasBoardAsks"] = asks.Count > 0,
            ["CardLines"] = BoardCardRecords(cardFields, TypeOf, referenceRecords),
            ["HasBoardPerson"] = person is not null,
            // The board's own filters: the toolbar's, but for the one its columns are. The switch to it drops that one
            // and any set in a header the board doesn't have, so nothing narrows it unseen.
            ["BoardFilters"] = board is null ? [] : FilterRecords([.. barFilters.Where(f => f.Field != board.Field)], Records(barFilters.Where(f => f.Field != board.Field).Select(f => f.Field), status, columns, inName, TypeOf, referenceRecords)),
            ["BoardCanMove"] = actions.Contains("Edit"),
            ["BulkDelete"] = bulkDelete,
            // The page asks who is logged in, for a view of theirs or to give them the selected records.
            ["NeedsMe"] = AsksForMe(views) || noMe is null && bulkFields.Any(f => f.Kind == FieldKind.Text && accountLinks.Contains(f.Name)),
            ["AddressReferences"] = addressReferences.Select(r => (IReadOnlyDictionary<string, object>)referenceRecords[r.Fk.Name]).ToList(),
            ["HasAddressReferences"] = addressReferences.Count > 0,
            ["References"] = pageReferences.Select(r => (IReadOnlyDictionary<string, object>)referenceRecords[r.Fk.Name]).ToList(),
            ["HasReferences"] = pageReferences.Count > 0,
            ["Children"] = pageChildren,
            ["HasChildren"] = pageChildren.Count > 0,
            // Pickers for references a person must choose: the form checks them itself, as a number key is never empty.
            ["HasRequiredReferences"] = pageReferences.Any(r => r.Fk.Required && !r.Fk.Nullable),
            // The same of the whole model, for the files its sets share: the store, its interface and the API.
            ["ModelFields"] = Records(whole.Fields, modelStatus, columns, inName, TypeOf, referenceRecords),
            ["ModelFormFields"] = Records(whole.Fields.Where(f => !f.ReadOnly && (f.Kind != FieldKind.Guid || referenceRecords.ContainsKey(f.Name))), modelStatus, columns, inName, TypeOf, referenceRecords),
            ["ModelReferences"] = links.References.Select(r => (IReadOnlyDictionary<string, object>)referenceRecords[r.Fk.Name]).ToList(),
            ["HasModelReferences"] = links.References.Count > 0,
            ["ModelChildren"] = childRecords,
            ["HasModelChildren"] = childRecords.Count > 0,
            ["StatusValues"] = status is null ? new List<IReadOnlyDictionary<string, object>>() : Values(status),
            ["HasTitle"] = title is not null,
            ["HasSubtitle"] = subtitle is not null,
            // The store searches when any set of the model's pages does; this set's page when it does.
            ["HasSearch"] = storeSearch.Count > 0,
            ["HasPageSearch"] = search.Count > 0,
            ["HasStatus"] = status is not null,
            ["KeyGenerated"] = info.KeyGenerated,
            // A whole-number key the database numbers: the Dapper store reads it back after the insert.
            ["KeyFromDatabase"] = info.KeyGenerated && info.Key.Kind == FieldKind.Integer,
            ["KeyIsText"] = info.Key.Kind == FieldKind.Text,
            ["KeyIsGuid"] = info.Key.Kind == FieldKind.Guid,
            // A key people choose (an invoice number): typed on New, fixed after.
            ["KeyInput"] = keyInput,
            ["HasFactory"] = context is not null && Regex.IsMatch(program, $@"AddDbContextFactory\s*<\s*{Regex.Escape(context.Name)}\b"),
            ["NavIcons"] = menu.Icons,
            ["HasMenu"] = layout is not null,
            ["OverHttp"] = http,
            ["InEf"] = context is not null,
            // A date and time, which PostgreSQL takes only in UTC (PostgresDates).
            ["HasDateTime"] = info.Fields.Any(f => Regex.IsMatch(f.Type, @"(^|\.)DateTime(Offset)?\??$")),
            ["InDapper"] = dapper,
            // The connection's data source, registered once for every Dapper store on it.
            ["HasDataSource"] = dapperDatabase is { } source && Database.HasDataSource(program, source.Name),
            // The provider's ADO.NET client, when no package the app has brings it (EF Core's provider does).
            ["NeedsSqliteClient"] = NeedsClient(dapperDatabase, "sqlite", "Microsoft.EntityFrameworkCore.Sqlite", "Microsoft.Data.Sqlite", "Microsoft.Data.Sqlite.Core"),
            ["NeedsSqlServerClient"] = NeedsClient(dapperDatabase, "sqlserver", "Microsoft.EntityFrameworkCore.SqlServer", "Microsoft.Data.SqlClient"),
            ["NeedsPostgresClient"] = NeedsClient(dapperDatabase, "postgres", "Npgsql.EntityFrameworkCore.PostgreSQL", "Npgsql"),
            // In an app whose pages are static unless they say otherwise, a page in the .Client project says so.
            ["ClientRenderMode"] = !appWide && (http || render == "server"),
            ["HasLayout"] = pageLayout is not null,
            // The layout shows a page's breadcrumbs in its header (the admin and CRM kits' PageCrumbs): the pages put theirs there.
            ["HeaderCrumbs"] = AppUsers.HeaderCrumbs(project),
            ["HasHttpClient"] = Regex.IsMatch(clientProgram, @"new\s+HttpClient\b|<\s*HttpClient\s*>"),
            // A run with the other store replaces its registration rather than adding a second.
            ["HasStoreRegistration"] = registration.IsMatch(program),
            // The nav links to the pages already (a second run, or a kit's nav): no second link.
            ["NavRenamed"] = navRenamed && !noNav,
            // A given --icon changes the icon of the link at the pages' address, when it has another.
            ["NavIconChanged"] = iconGiven && !noNav && layout is not null && Regex.Match(layout, NavIconEntry(route)) is { Success: true } linkIcon && linkIcon.Value != navIcon,
            ["HasNavLink"] = noNav || layout is not null && Regex.IsMatch(layout, $@"<NavItem\b[^>]*\bHref=""/?{Regex.Escape(route)}""", RegexOptions.IgnoreCase),
            // What people can do besides list the records (--actions): each record's page, add, edit and delete.
            ["CanView"] = actions.Contains("View"),
            ["CanAdd"] = actions.Contains("Add"),
            ["CanEdit"] = actions.Contains("Edit"),
            ["CanDelete"] = actions.Contains("Delete"),
            // The API is the model's, shared by its sets of pages: it takes the changes any of them makes.
            ["ApiAdd"] = apiActions.Contains("Add"),
            ["ApiEdit"] = apiActions.Contains("Edit"),
            ["ApiDelete"] = apiActions.Contains("Delete"),
            ["HasViewPolicy"] = settings.GetValueOrDefault("ViewPolicy") is { Length: > 0 },
            ["HasEditPolicy"] = settings.GetValueOrDefault("EditPolicy") is { Length: > 0 },
            // The pages check it when they change records: read-only pages have nothing for it to guard (the API still does).
            ["CheckEdit"] = settings.GetValueOrDefault("EditPolicy") is { Length: > 0 } && actions.Any(a => a != "View"),
        };
        facts["AsksWho"] = (bool)facts["NeedsMe"] && !(bool)facts["CheckEdit"];
        // The list narrows what the grid asks for: to a view, or to the record the address names.
        facts["HasListFilter"] = listFiltered || views.Count > 0;
        // Adding, editing and deleting each with a policy of its own (record permissions): a flag each on the pages.
        string PolicyOf(string action) => settings.GetValueOrDefault(action + "Policy") ?? "";
        var split = (bool)facts["CheckEdit"] && (PolicyOf("Add") != PolicyOf("Edit") || PolicyOf("Delete") != PolicyOf("Edit"));
        facts["SplitChecks"] = split;
        string Flag(string action) => !(bool)facts["CheckEdit"] ? "true" : !split ? "_canEdit" : actions.Contains(action) ? "_can" + action : "false";
        string Checks(IEnumerable<string> doing) => doing.Select(PolicyOf).Distinct().ToList() is var named && named.Count == 1
            ? $"the {named[0]} {(permissionsOf is null ? "policy" : "permission")}"
            : $"the {Join(named)} {(permissionsOf is null ? "policies" : "permissions")}";
        var pageActions = AppPolicies.RecordActions.Skip(1).Where(actions.Contains).ToList();
        var apiDoing = new[] { ("Add", (bool)facts["ApiAdd"]), ("Edit", (bool)facts["ApiEdit"]), ("Delete", (bool)facts["ApiDelete"]) }.Where(a => a.Item2).Select(a => a.Item1).ToList();
        var formActions = new[] { "Add", "Edit" }.Where(actions.Contains).ToList();
        var flagTokens = new Dictionary<string, string>
        {
            ["AddFlag"] = Flag("Add"),
            ["EditFlag"] = Flag("Edit"),
            ["DeleteFlag"] = Flag("Delete"),
            // Who can select rows for the list's bulk actions: those who may do any of them.
            ["BulkMode"] = !(bool)facts["CheckEdit"] ? "SelectionMode.Multiple" : $"@({string.Join(" || ", new[] { bulkFields.Count > 0 ? Flag("Edit") : null, bulkDelete ? Flag("Delete") : null }.OfType<string>().Distinct())} ? SelectionMode.Multiple : SelectionMode.None)",
            // Details' Edit and Delete buttons: shown to those who may do either.
            ["ChangeFlag"] = split ? string.Join(" || ", new[] { "Edit", "Delete" }.Where(actions.Contains).Select(Flag).DefaultIfEmpty("false")) : Flag("Edit"),
            ["ChecksText"] = pageActions.Count == 0 ? "" : Checks(pageActions),
            ["ApiChecksText"] = apiDoing.Count == 0 ? "" : Checks(apiDoing),
            ["FormPolicies"] = string.Join(" and ", formActions.Select(PolicyOf)),
            ["FormPolicyExpr"] = formActions.Count == 2 ? $"IsNew ? \"{PolicyOf("Add")}\" : \"{PolicyOf("Edit")}\"" : formActions.Count == 1 ? $"\"{PolicyOf(formActions[0])}\"" : "\"\"",
            // The permissions crud declares in Policies.cs after making the pages (Cli.WithRecordPermissions).
            ["PermissionsOf"] = permissionsOf ?? "",
            ["PermissionsRecord"] = permissionsOf is null ? "" : char.ToUpperInvariant(modelPlural[0]) + modelPlural[1..],
            ["PermissionActions"] = string.Join(",", permissionActions),
        };
        // izzy add page list|details|form <Model> (Part): one of Pages mode's pages alone. It links to the model's other
        // pages as a whole set does; one that isn't made yet gets a TODO in the page, and the same note here (Israel, Dec 1).
        var part = settings.GetValueOrDefault("Part") is { Length: > 0 } p0 ? p0 : null;
        facts["MakesList"] = part is null or "List";
        // No menu izzy adds links to (a stock app's NavMenu.razor): where to add the list's link, and for whom.
        if (part is null or "List" && layout is null && !(bool)facts["HasNavLink"])
            notes.Add(Pages.NoMenuNote(project, menu.File, route, settings.GetValueOrDefault("ViewPolicy") is { Length: > 0 } menuPolicy ? menuPolicy : null));
        facts["MakesDetails"] = part is null or "Details";
        facts["MakesForm"] = part is null or "Form";
        var partTodo = new List<string>();
        if (part is not null)
        {
            var folder = (pagesFolder?[2..] ?? (http ? project.Client + "Pages" : project.Host + "Components/Pages")) + $"/{name}/";
            var made = new Dictionary<string, (string File, string What, string Address)>
            {
                ["List"] = ("Index.razor", $"the {Lower(plural)} list", "/" + route),
                ["Details"] = ("Details.razor", $"each {Lower(singular)}'s page", $"/{route}/{{id}}"),
                ["Form"] = ("Edit.razor", $"the {Lower(singular)} form", $"/{route}/new and /{route}/{{id}}/edit"),
            };
            // What each page links to: the list links to a record's page and the form, a record's page to the list and
            // the form, the form to the list and the record's page; only where the actions have the link at all.
            var partLinks = part switch
            {
                "List" => new[] { actions.Contains("View") ? "Details" : null, actions.Contains("Add") || actions.Contains("Edit") ? "Form" : null },
                "Details" => ["List", actions.Contains("Edit") ? "Form" : null],
                _ => ["List", actions.Contains("View") ? "Details" : null],
            };
            // The command that makes another page of this set: its name and address when they aren't the model's own.
            var command = $"izzy add page {{0}} {info.Name}" + (name != Plural(info.Name) ? $" --name {name}" : "")
                + (route != Kebab(name) ? $" --route {route}" : "") + (pagesFolder is not null ? $" --folder {Given("Folder")}" : "");
            foreach (var linked in partLinks.OfType<string>())
            {
                var (file, what, address) = made[linked];
                if (project.ReadFile(folder + file) is not null) continue;
                partTodo.Add($"This page links to {what} ({address}), which isn't made yet: {string.Format(command, linked.ToLowerInvariant())} makes it.");
                notes.Add($"{folder}{made[part].File} links to {what} ({address}), which isn't made yet: {string.Format(command, linked.ToLowerInvariant())} makes it. The page has a TODO there.");
            }
            // A page made before that said this one was missing: its TODO can go.
            foreach (var (other, (file, _, _)) in made.Where(m => m.Key != part))
                if (project.ReadFile(folder + file) is { } text && text.Contains($"TODO: This page links to {made[part].What}", StringComparison.Ordinal))
                    notes.Add($"{folder}{file} has a TODO about {made[part].What}, which this run makes: delete it.");
        }
        facts["HasPartTodo"] = partTodo.Count > 0;
        // With the audit log in the app (izzy add page audit-log), a record's page ends with its history; one in the
        // .Client project can't read the log, so it has none.
        facts["HasHistory"] = AppAuditLog.In(project) && !http && pages && actions.Contains("View");
        // With notes in the app (izzy add page notes), a record's page has its notes, before its history: a page in
        // the .Client project can't read them, so it has none.
        facts["HasNotes"] = AppNotes.In(project) && !http && pages && actions.Contains("View");
        // A Dapper or memory store writes without EF Core, so the interceptor never sees it: it records its own changes.
        facts["HasAudit"] = AppAuditLog.In(project) && (dapper || context is null);

        var keyType = info.Key.Type.TrimEnd('?');
        // A new link with the pages' policy needs an IzzyBlazor whose NavItem has Policy.
        var navPolicyLibrary = settings.GetValueOrDefault("ViewPolicy") is { Length: > 0 } && !(bool)facts["HasNavLink"] && layout is not null ? AppPolicies.WithoutNavPolicy(project) : null;
        if (navPolicyLibrary is not null) notes.Add(AppPolicies.NavPolicyLeftOff(navPolicyLibrary, settings["ViewPolicy"], route));
        var tokens = new Dictionary<string, string>(project.Tokens)
        {
            ["ModelType"] = modelType,
            // A part's TODOs, one comment a line, and the command that made the page.
            ["PartTodo"] = string.Join("\n", partTodo.Select(t => $"@* TODO: {t} *@")),
            // The record page the audit log links the model's entries to (Audited's Page): its route, or none.
            ["AuditedModel"] = info.Name,
            ["AuditedPage"] = pages && actions.Contains("View") ? route : "",
            ["MadeBy"] = part is null ? "izzy add crud" : $"izzy add page {part.ToLowerInvariant()}",
            // What a record's page does besides show it: Edit, and Delete, as its actions have them.
            ["DetailsDoes"] = (actions.Contains("Edit"), actions.Contains("Delete")) switch
            {
                (true, true) => ", Edit, and Delete, which asks first.\n   Delete posts this page's form, so it works with no circuit and no script.",
                (false, true) => ", and Delete, which asks first.\n   Delete posts this page's form, so it works with no circuit and no script.",
                (true, false) => ", and Edit.",
                _ => ".",
            },
            // Where the interface is: beside the stores, or with --store http in the .Client project, which the pages are in.
            ["StoreNamespace"] = http ? project.ClientNamespace + ".Data" : project.RootNamespace + ".Data",
            // The pages are the server's alone, unless they run in the browser.
            ["ServerOnly"] = http ? "Components/Pages/{{Name}}/-" : "Components/**",
            ["LayoutFile"] = layoutFile,
            ["NavAnchor"] = menu.Anchor,
            ["NavEntry"] = navRenamed ? NavEntry(route, named!) : "",
            ["NavIcon"] = navIcon,
            ["NavIconEntry"] = NavIconEntry(route),
            // A link people without the pages' policy don't see (the library's NavItem Policy).
            ["NavPolicy"] = settings.GetValueOrDefault("ViewPolicy") is { Length: > 0 } viewPolicy && navPolicyLibrary is null ? $" Policy=\"{viewPolicy}\"" : "",
            // The API and the export are the model's, as the store is, whatever --name and --route the pages have.
            ["ApiRoute"] = Kebab(Plural(info.Name)),
            // The grid's Export, to which the grid adds its search, filters, sort and columns.
            ["ExportHref"] = Kebab(Plural(info.Name)) + "/export.xlsx",
            // Auto where the app has circuits too, so the page works before the browser has the app.
            ["RenderMode"] = render switch { "server" => "InteractiveServer", "webassembly" => "InteractiveWebAssembly", "auto" => "InteractiveAuto", _ => circuits ? "InteractiveAuto" : "InteractiveWebAssembly" },
            ["Layout"] = pageLayout ?? "",
            // In an app named Orders, the folder's own namespace (Orders.Components.Pages.Orders) would hide the app's from
            // the pages' usings, which Razor puts inside it; the folder's _Imports.razor names another.
            ["PagesNamespace"] = Setup.FolderNamespace(project, ownFolder + "Index.razor") + "Pages",
            ["PagesFolder"] = pagesFolder ?? (http ? project.Client + "Pages" : "Components/Pages"),
            // A new record's dates start at today, not the type's empty 01/01/0001.
            ["NewItemInit"] = NewItemInit(shown),
            // The same for the form's own class, which has only the form's fields.
            ["NewInputInit"] = NewItemInit(form),
            ["Singular"] = singular,
            ["SingularLower"] = Lower(singular),
            ["Article"] = Article(Lower(singular)),
            ["Plural"] = plural,
            ["PluralLower"] = Lower(plural),
            // The store is the model's, whatever --name the pages have, so a second run with another name matches it.
            ["ModelPlural"] = Words(Plural(info.Name)),
            ["ModelPluralLower"] = modelPlural,
            // One record in the store, the export and the API, which are the model's: the class's name in words.
            ["ModelSingularLower"] = Lower(Words(info.Name)),
            ["ModelArticle"] = Article(Lower(Words(info.Name))),
            ["Key"] = info.Key.Name,
            ["KeyType"] = keyType,
            ["KeyParse"] = info.Key.Kind switch
            {
                FieldKind.Text => "(string?)key",
                FieldKind.Guid => "(Guid.TryParse(key, out var parsed) ? parsed : (Guid?)null)",
                _ => $"({keyType}.TryParse(key, out var parsed) ? parsed : ({keyType}?)null)",
            },
            ["IdValue"] = info.Key.Kind == FieldKind.Text ? "Id!" : "Id!.Value",
            ["KeyConstraint"] = info.Key.Kind switch
            {
                FieldKind.Guid => ":guid",
                FieldKind.Text => "",
                _ => keyType is "long" or "Int64" ? ":long" : ":int",
            },
            ["TitleField"] = title?.Name ?? info.Key.Name,
            // A record's name in an interpolated string over x: its title field, or "Reading 3" when it has none.
            ["RowName"] = RowName(info, singular),
            // The line under the row's name in its ⋯ action sheet on a phone (MP6): the subtitle and the status.
            ["RowDescriptionAttr"] = RowDescriptionAttr(subtitle, status),
            ["TitleSortField"] = (last ?? title ?? info.Key).Name,
            // A string key goes in a URL escaped (INV/001); a number or Guid as it is.
            // The grid's column layout cookie: the pages' name in kebab case. The export's file name is the model's,
            // as the export is, so every set of the model's pages writes the same export.
            ["LayoutKey"] = Kebab(name),
            ["FileName"] = Kebab(Plural(info.Name)),
            ["UrlKey"] = info.Key.Kind == FieldKind.Text ? "Uri.EscapeDataString(key)" : "key",
            ["KeyLabel"] = info.Key.Label,
            ["KeyLabelLower"] = Lower(info.Key.Label),
            ["KeyArticle"] = Article(Lower(info.Key.Label)),
            // A typed key is text, or a number that is never empty.
            ["KeyTrim"] = info.Key.Kind == FieldKind.Text ? "?.Trim() ?? \"\"" : "",
            ["KeyText"] = info.Key.Kind == FieldKind.Text ? "" : ".ToString()",
            ["IdInit"] = info.Key.Kind == FieldKind.Text ? " = \"\";" : "",
            ["TitleLabel"] = last is not null ? "Name" : title?.ShortLabel ?? singular,
            ["TitleSortKey"] = titleKey,
            // The board: the choice its columns are, how a card's is read, and the list's own first order.
            ["BoardField"] = board?.Field.Name ?? "",
            ["BoardKey"] = board?.Field.Name.ToLowerInvariant() ?? "",
            ["BoardLabelLower"] = board is null ? "" : Lower(board.Field.Label),
            ["BoardColumnOf"] = board is null ? "" : board.Field.Nullable ? $"x.{board.Field.Name}?.ToString() ?? \"none\"" : $"x.{board.Field.Name}.ToString()",
            ["BoardSortField"] = (sortDate ?? last ?? title ?? info.Key).Name,
            ["BoardSortAttr"] = sortDate is null ? "" : " SortDescending",
            ["KeyMaybe"] = info.Key.Kind == FieldKind.Text ? "string?" : keyType + "?",
            ["BoardDropKeys"] = string.Join(", ", boardDrops.Select(k => $"\"{k}\"")),
            ["BoardPerson"] = person is null ? "" : (string)referenceRecords[person.Name]["Text"],
            ["InitialSort"] = sortDate is not null ? "-" + sortDate.Name.ToLowerInvariant() : titleKey,
            ["SubtitleField"] = subtitle?.Name ?? "",
            ["StatusField"] = modelStatus?.Name ?? "",
            ["StatusType"] = modelStatus is null ? "" : TypeOf(modelStatus),
            ["StatusLabel"] = modelStatus?.Label ?? "",
            ["StatusPlural"] = modelStatus is null ? "" : Lower(Plural(modelStatus.Label)),
            // By the page's records, not the fields searched: "Search orders" fits the toolbar, where a
            // list of fields was cut off, and reads as what it does.
            ["SearchPlaceholder"] = search.Count == 0 ? "" : "Search " + Lower(plural),
            ["StoreClass"] = (dapper ? "Dapper" : context is null ? "Memory" : "Ef") + info.Name + "Store",
            ["StoreLifetime"] = context is null && !dapper ? "AddSingleton" : "AddScoped",
            ["Connection"] = dapperDatabase?.Name ?? "",
            ["DbFactory"] = dapperDatabase is { } db ? Database.DbFactory(db.Provider) : "",
            ["Context"] = context?.Name ?? "",
            ["Set"] = context?.SetName ?? "",
            // The grid's search as the store's argument: the store's own search looks in more fields than the grid shows.
            ["SearchArg"] = search.Count > 0 ? "request.Search" : "null",
            ["FindRequest"] = "request with { Search = null }",
            ["FindSearch"] = search.Count > 0 ? "request.Search" : "null",
            // The grid's own toolbar search (Grid, with the filters in the headers), off with --search none. It names what it
            // searches ("Search customers"), as the bar style's and the kits' searches do.
            ["SearchableAttr"] = search.Count > 0 && !style.Bar ? $" Searchable SearchLabel=\"Search {Lower(plural)}\"" : "",
            // The keys the address's records name: the store's fields, by name in lower case.
            ["FilterKeys"] = string.Join(", ", addressReferences.Select(r => $"{r.Fk.Name.ToLowerInvariant()} (?{Camel(RefName(r))}=)")),
            ["StoreFields"] = StoreFields(modelType, Lower(Words(info.Name)), [.. links.References.Select(r => referenceRecords[r.Fk.Name])]),
            ["RefFieldsDoc"] = links.References.Count == 0 ? ""
                : $", and a link by what the list shows of it ({string.Join(", ", links.References.Select(r => (string)referenceRecords[r.Fk.Name]["SortKey"]))})",
        };
        AddImport(facts, tokens, info, name, import, storeImports, form, keyInput, list, pageRecords, TypeOf, actions.Contains("Edit"), split);
        facts["ImportAdded"] = import is not null && (mine is null ? others.Count > 0 : !Imports(mine)
            && settings.All(s => s.Key == "Import" || mine[s.Key] is not { } recorded || Recording(recorded).Equals(s.Value, StringComparison.OrdinalIgnoreCase)));
        facts["ImportRoute"] = route;
        facts["OthersImport"] = others.Any(Imports);
        facts["OwnStore"] = ownStore;
        facts["Sampled"] = sampled && context is null && !dapper;
        facts["WritesSampleModel"] = sampleAsked && project.Added.Count > 0;
        facts["WritesSamples"] = sampleAsked && !hasSamples;
        if (dapper)
        {
            foreach (var (key, value) in DapperTokens(whole, modelType, links.References, referenceRecords, links.Children, childRecords, storeSearch, TableName,
                         Database.SqlDefaultsOf(project, whole.Name)))
                tokens[key] = value;
            facts["HasInsertSetup"] = tokens["InsertSetup"].Length > 0;
        }
        foreach (var (key, value) in flagTokens) tokens[key] = value;
        return project with { Facts = facts, Tokens = tokens };
    }

    static bool NeedsClient((string Name, string Provider, IReadOnlyDictionary<string, string> Packages)? database, string provider, params string[] bringing) =>
        database is { } d && d.Provider == provider && !d.Packages.Keys.Any(k => bringing.Contains(k, StringComparer.OrdinalIgnoreCase));

    static readonly string[] ActionNames = ["View", "Add", "Edit", "Delete"];

    /// <summary>
    /// --actions view,add,edit,delete: what people can do with the records besides list them (all by default). View is
    /// each record's page in Pages mode; in Grid mode the grid is the view. In the order above, however given.
    /// </summary>
    internal static List<string> ParseActions(string? given)
    {
        if (given is null) return [.. ActionNames];
        var list = given.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var unknown = list.FirstOrDefault(a => !ActionNames.Contains(a, StringComparer.OrdinalIgnoreCase));
        if (unknown is not null || list.Length == 0)
            throw new UsageException($"--actions is what people can do with the records: view, add, edit and delete (all by default), such as --actions view for a list to read{(unknown is null ? "" : $", not \"{unknown}\"")}.");
        return [.. ActionNames.Where(a => list.Contains(a, StringComparer.OrdinalIgnoreCase))];
    }

    // A set's actions as recorded: all of them when it has none (made before --actions) or they don't parse.
    static List<string> ActionsOf(JsonObject set)
    {
        try
        {
            return ParseActions(set["Actions"]?.ToString());
        }
        catch (UsageException)
        {
            return [.. ActionNames];
        }
    }

    /// <summary>
    /// --fields Order=OrderDate,Customer,Total: the columns the pages show, in the model's order. A link is named by its
    /// key property or by what it links to (CustomerId or Customer); the key is always there. A column the form has to
    /// fill can't be left out while people add or edit: a new record would be saved without it, and the model's
    /// attributes would refuse every edit.
    /// </summary>
    /// <param name="given">Picked on this run; otherwise recorded by an earlier one, and a column gone since is left out.</param>
    static ModelInfo PickFields(ModelInfo info, string picks, bool given, IReadOnlyCollection<string> actions, List<string> written)
    {
        var picked = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in picks.Split(['\n', ','], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var field = info.Fields.FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                ?? (info.References.FirstOrDefault(r => r.Navigation.Equals(name, StringComparison.OrdinalIgnoreCase) || Keyless(r.Property).Equals(name, StringComparison.OrdinalIgnoreCase)) is { } r
                    ? info.Fields.First(f => f.Name == r.Property) : null);
            if (field is not null)
            {
                picked.Add(field.Name);
                continue;
            }
            if (name.Equals(info.Key.Name, StringComparison.OrdinalIgnoreCase)) continue;
            if (!given)
            {
                written.Add($"{info.Name}.{name} was chosen on an earlier run and crud can't show it now: left out.");
                continue;
            }
            throw new UsageException(info.Skipped.FirstOrDefault(s => s.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase)) is { } why
                ? $"--fields {info.Name}: {info.Name}.{why}, so crud can't show it."
                : $"--fields {info.Name}: {info.Name} has no column {name}. Its columns: {string.Join(", ", info.Fields.Select(f => info.References.FirstOrDefault(r => r.Property == f.Name) is { } link ? Keyless(link.Property) : f.Name))}.");
        }
        if (picked.Count == 0) throw new UsageException($"--fields {info.Name} chooses none of its columns: give at least one, such as {info.Fields[0].Name}.");
        var needed = info.Fields.Where(f => !picked.Contains(f.Name) && NeededFor(info, f).Any(actions.Contains)).Select(f => Named(f.Name)).ToList();
        if (needed.Count > 0)
            throw new UsageException($"{info.Name} has to have {Them(needed)}, so the form needs {(needed.Count == 1 ? "it" : "them")}: add {(needed.Count == 1 ? "it" : "them")} to --fields, or let people only view and delete (--actions view,delete).");
        // Named as --fields takes them: a link by what it links to.
        string Named(string field) => info.References.FirstOrDefault(r => r.Property == field) is { } link ? Keyless(link.Property) : field;
        return info with
        {
            Fields = [.. info.Fields.Where(f => picked.Contains(f.Name))],
            References = [.. info.References.Where(r => picked.Contains(r.Property))],
        };
    }

    /// <summary>
    /// The list's columns: the record's name (its title, a last name beside it, the email under it), then its status
    /// and what a list compares.
    /// </summary>
    /// <param name="ModelStatus">The whole model's status: the enum named Status, else its first enum.</param>
    /// <param name="Status">The same when the list shows it.</param>
    sealed record ListShape(ModelField? Title, ModelField? Last, ModelField? Subtitle, ModelField? ModelStatus, ModelField? Status, List<ModelField> List)
    {
        public List<ModelField> InName { get; } = [.. new[] { Title, Last, Subtitle }.OfType<ModelField>()];

        public List<ModelField> Columns => [.. InName, .. List];
    }

    // The list's columns by rule: after the name, the status first, as the design has it; then what a list compares:
    // choices, links, numbers and dates, then other required text. Contact details and optional text (phone, website,
    // notes) are for the detail page.
    static ListShape Shape(ModelInfo shown, ModelInfo whole, IEnumerable<string> links)
    {
        var fields = shown.Fields;
        var linked = links.ToHashSet();
        // A required text field names a record best; an optional one can be empty, and then the name falls back.
        var (title, last) = Title(fields);
        var subtitle = fields.FirstOrDefault(f => f.Kind == FieldKind.Email);
        var modelStatus = whole.Fields.FirstOrDefault(f => f.Kind == FieldKind.Enum && f.Name == "Status") ?? whole.Fields.FirstOrDefault(f => f.Kind == FieldKind.Enum);
        var status = modelStatus is not null && fields.Contains(modelStatus) ? modelStatus : null;
        int Rank(ModelField f) => linked.Contains(f.Name) ? 1 : f.Kind switch
        {
            FieldKind.Enum or FieldKind.Bool => 0,
            FieldKind.Integer or FieldKind.Decimal or FieldKind.Money => 1,
            FieldKind.Date or FieldKind.DateTime => 2,
            FieldKind.Text when f.Required => 3,
            _ => 9,
        };
        var list = (status is null ? [] : new[] { status })
            .Concat(fields.Where(f => f != status && f != title && f != last && f != subtitle && Rank(f) < 9).OrderBy(Rank).ThenBy(f => fields.ToList().IndexOf(f)))
            .Take(ListColumns - 1)
            // In the model's order, the status first.
            .OrderBy(f => f == status ? -1 : fields.ToList().IndexOf(f))
            .ToList();
        return new(title, last, subtitle, modelStatus, status, list);
    }

    /// <summary>How the list's bar filters a column: an enum's select, Yes and No, a record picker, a range of days or of numbers.</summary>
    enum FilterKind { Choice, YesNo, Record, Dates, Numbers }

    sealed record ListFilter(ModelField Field, FilterKind Kind);

    const int SearchColumns = 3;
    const int BarFilters = 4;
    const int LinkFilters = 2;

    // Text the search can look in: the database compares it (a read-only property may be worked out in code).
    static bool Searchable(ModelField f) => !f.ReadOnly && f.Kind is FieldKind.Text or FieldKind.LongText or FieldKind.Email or FieldKind.Phone or FieldKind.Url;

    static string OrNone(IEnumerable<string> names) => string.Join(", ", names) is { Length: > 0 } list ? list : "none";

    static bool IsNone(string picks) => picks.Trim().Equals("none", StringComparison.OrdinalIgnoreCase);

    // The search by rule: the record's name first, then the list's other text and email columns, up to 3.
    // Not a link's key, which the list shows as the record's name.
    static List<ModelField> DefaultSearch(ListShape shape, IEnumerable<string> links) =>
        [.. shape.Columns.Where(f => !links.Contains(f.Name) && f.Kind is FieldKind.Text or FieldKind.Email && Searchable(f)).Take(SearchColumns)];

    // Dates a record keeps about itself, not what it's about: an order is found by when it was placed, not saved.
    static bool Audit(string name) =>
        Regex.IsMatch(name, @"^(Created|Updated|Modified|LastModified|Changed|Deleted|Inserted|RowVersion|Timestamp)(At|On|Date|Time|Utc|DateUtc)?$", RegexOptions.IgnoreCase);

    // The filters by rule: the status, the links the list shows (up to 2), and its main date, the first required one
    // that isn't an audit date. At most 4. Yes-no, other choices, other dates and numbers only when picked.
    static List<ListFilter> DefaultFilters(ListShape shape, IEnumerable<string> links)
    {
        var linked = links.ToHashSet();
        var filters = new List<ListFilter>();
        if (shape.Status is { } status) filters.Add(new(status, FilterKind.Choice));
        filters.AddRange(shape.List.Where(f => linked.Contains(f.Name)).Take(LinkFilters).Select(f => new ListFilter(f, FilterKind.Record)));
        if (shape.List.FirstOrDefault(f => f.Kind is FieldKind.Date or FieldKind.DateTime && f.Required && !Audit(f.Name)) is { } date)
            filters.Add(new(date, FilterKind.Dates));
        return [.. filters.Take(BarFilters)];
    }

    // How a column filters, or why it can't: what --filters says and the IDE's form shows.
    static (FilterKind? Kind, string? Why) FilterOf(ModelField f, bool linked) => linked ? (FilterKind.Record, null) : f.Kind switch
    {
        FieldKind.Enum => (FilterKind.Choice, null),
        FieldKind.Bool => (FilterKind.YesNo, null),
        FieldKind.Date or FieldKind.DateTime => (FilterKind.Dates, null),
        FieldKind.Text or FieldKind.LongText or FieldKind.Email or FieldKind.Phone or FieldKind.Url => (null, "text, which the search covers (--search)"),
        FieldKind.Integer or FieldKind.Decimal or FieldKind.Money => (FilterKind.Numbers, null),
        FieldKind.Guid => (null, "a Guid, made by code"),
        _ => (null, $"{Lower(Words(f.Kind.ToString()))}, which the bar doesn't filter"),
    };

    // A column as --fields and --filters name it: a link by what it links to.
    static string FieldName(ModelInfo info, ModelField f) => info.References.FirstOrDefault(r => r.Property == f.Name) is { } link ? Keyless(link.Property) : f.Name;

    static ModelField? FieldNamed(ModelInfo info, string name) =>
        info.Fields.FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? (info.References.FirstOrDefault(r => r.Navigation.Equals(name, StringComparison.OrdinalIgnoreCase) || Keyless(r.Property).Equals(name, StringComparison.OrdinalIgnoreCase)) is { } r
            ? info.Fields.FirstOrDefault(f => f.Name == r.Property) : null);

    /// <summary>
    /// --search Name,Email: the text columns the list's search looks in, or none. Null when a record of them names
    /// none crud has now, so the rule applies again.
    /// </summary>
    /// <param name="given">Picked on this run; otherwise recorded by an earlier one, and a column gone since is left out.</param>
    static List<ModelField>? PickSearch(ModelInfo info, string picks, bool given, List<string> written)
    {
        if (IsNone(picks)) return [];
        var picked = new List<ModelField>();
        foreach (var name in picks.Split(['\n', ','], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var field = FieldNamed(info, name);
            var linked = field is not null && info.References.Any(r => r.Property == field.Name);
            string? why = field is null || Searchable(field) ? null
                : linked ? "a link: --filters filters it, with a picker"
                : field.ReadOnly ? "read-only, and the search runs in the database"
                : FilterOf(field, false).Kind is not null ? "not text: --filters filters it" : "not text";
            if (field is not null && why is null)
            {
                if (!picked.Contains(field)) picked.Add(field);
                continue;
            }
            if (!given)
            {
                written.Add($"{info.Name}.{name} was chosen for the search on an earlier run and crud can't search it now: left out.");
                continue;
            }
            throw new UsageException(why is not null
                ? $"--search {info.Name}: {FieldName(info, field!)} is {why}."
                : $"--search {info.Name}: {info.Name} has no column {name}. Its text: {OrNone(info.Fields.Where(Searchable).Select(f => f.Name))}.");
        }
        if (picked.Count == 0 && given) throw new UsageException($"--search {info.Name} chooses no columns: give them with commas, or none for no search.");
        return picked.Count == 0 ? null : [.. info.Fields.Where(picked.Contains)];
    }

    /// <summary>
    /// --filters Status,Customer,OrderDate: the list's filters, in the order given, or none. A link by what it links to
    /// (a record picker, with Pro); an enum, a yes-no or a date by its name. Null when a record of them names none crud
    /// has now.
    /// </summary>
    static List<ListFilter>? PickFilters(ModelInfo info, string picks, bool given, IReadOnlySet<string> links, List<string> written)
    {
        if (IsNone(picks)) return [];
        var picked = new List<ListFilter>();
        foreach (var name in picks.Split(['\n', ','], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var field = FieldNamed(info, name);
            var (kind, why) = field is null ? (null, null) : FilterOf(field, links.Contains(field.Name));
            // A link crud has no picker for: its key is a number to the bar.
            if (field is not null && kind is null && info.References.Any(r => r.Property == field.Name))
                why = "a link, and crud makes a picker only for a model in the same DbContext, with Pro";
            if (field is not null && kind is { } k)
            {
                if (picked.All(p => p.Field != field)) picked.Add(new(field, k));
                continue;
            }
            if (!given)
            {
                written.Add($"{info.Name}.{name} was chosen as a filter on an earlier run and crud can't filter it now: left out.");
                continue;
            }
            throw new UsageException(why is not null
                ? $"--filters {info.Name}: {FieldName(info, field!)} is {why}."
                : $"--filters {info.Name}: {info.Name} has no column {name}. What it can filter: {OrNone(info.Fields.Where(f => FilterOf(f, links.Contains(f.Name)).Kind is not null).Select(f => FieldName(info, f)))}.");
        }
        if (picked.Count == 0 && given) throw new UsageException($"--filters {info.Name} chooses no columns: give them with commas, or none for no filters.");
        return picked.Count == 0 ? null : picked;
    }

    // Another set's search, for the store they share: its picks, else the rule over the columns it shows (a set
    // with --fields can search other text than the whole model's rule).
    static List<ModelField> SearchOf(JsonObject set, ModelInfo whole, IEnumerable<string> links) => set["Search"] switch
    {
        JsonArray list when list.Count == 1 && IsNone(list[0]?.ToString() ?? "") => [],
        JsonArray { Count: > 0 } list => [.. list.Select(n => FieldNamed(whole, n?.ToString() ?? "")).OfType<ModelField>().Where(Searchable)],
        _ when set["Columns"] is JsonArray { Count: > 0 } columns => RuleSearchOf(whole, columns, ActionsOf(set), links),
        _ => [],
    };

    static List<ModelField> RuleSearchOf(ModelInfo whole, JsonArray columns, List<string> actions, IEnumerable<string> links)
    {
        try
        {
            var shown = PickFields(whole, string.Join("\n", columns.Select(c => c?.ToString())), false, actions, []);
            return DefaultSearch(Shape(shown, whole, links), links);
        }
        catch (UsageException)
        {
            return [];
        }
    }

    // Each filter's field record, with what the toolbar needs: its kind, its column's key and, for a link, the page's property.
    static List<IReadOnlyDictionary<string, object>> FilterRecords(List<ListFilter> filters, List<IReadOnlyDictionary<string, object>> fields) =>
        [.. filters.Zip(fields, (f, record) =>
        {
            var own = new Dictionary<string, object>(record);
            var linked = f.Kind == FilterKind.Record;
            var prop = (linked ? (string)record["RefName"] : f.Field.Name) + "Chosen";
            own["IsChoice"] = f.Kind == FilterKind.Choice;
            own["IsYesNo"] = f.Kind == FilterKind.YesNo;
            own["IsRecord"] = linked;
            own["IsDates"] = f.Kind == FilterKind.Dates;
            own["IsNumbers"] = f.Kind == FilterKind.Numbers;
            own["Prop"] = prop;
            own["Var"] = Camel(prop);
            // Its column's key, as the store names the field: a link by its key property (customerid), else the column (status, orderdate).
            own["FilterKey"] = linked ? (string)record["RefFkKey"] : f.Field.Name.ToLowerInvariant();
            // What its button reads unset: "All statuses", "All customers". A yes-no reads its label, and lists All, Yes and No.
            own["AllText"] = f.Kind switch
            {
                FilterKind.Choice => "All " + Lower(Plural(f.Field.ShortLabel)),
                FilterKind.Record => "All " + Lower(Plural((string)record["RefLabel"])),
                _ => "",
            };
            return (IReadOnlyDictionary<string, object>)own;
        })];

    // The actions whose form can't do without the field: one the model's attributes or the database require, which a
    // new record would lack and every edit would be refused for; a link that must be chosen, whose 0 names no record.
    static IEnumerable<string> NeededFor(ModelInfo info, ModelField f)
    {
        if (f.ReadOnly || f.Kind == FieldKind.Guid && info.References.All(r => r.Property != f.Name)) yield break;
        if (f.Required && f.Kind != FieldKind.Bool && (f.Nullable || f.Kind is FieldKind.Text or FieldKind.LongText or FieldKind.Email or FieldKind.Phone or FieldKind.Url))
        {
            yield return "Add";
            yield return "Edit";
        }
        else if (!f.Nullable && info.References.Any(r => r.Property == f.Name)) yield return "Add";
    }

    // A key property's name without its Id: CustomerId is Customer, ShipVia stays.
    static string Keyless(string name) => name.Length > 2 && (name.EndsWith("Id", StringComparison.Ordinal) || name.EndsWith("ID", StringComparison.Ordinal)) ? name[..^2] : name;

    // A record's title: a required text field names it best; an optional one can be empty, and then the name falls
    // back. A first and last name ahead of any other text are the title together ("Ada Lindqvist"), sorted by the
    // last; after a Subject, they name the requester, not the record.
    static (ModelField? Title, ModelField? Last) Title(IReadOnlyList<ModelField> shown)
    {
        var title = shown.FirstOrDefault(f => f.Kind == FieldKind.Text && f.Required) ?? shown.FirstOrDefault(f => f.Kind == FieldKind.Text);
        var first = shown.FirstOrDefault(f => f.Kind == FieldKind.Text && f.Name is "FirstName" or "GivenName" or "Forename");
        var last = shown.FirstOrDefault(f => f.Kind == FieldKind.Text && f.Name is "LastName" or "Surname" or "FamilyName");
        return first is not null && last is not null && first == shown.FirstOrDefault(f => f.Kind == FieldKind.Text) ? (first, last) : (title, null);
    }

    /// <summary>The properties that name a record, as its pages name it: its title, or a first and last name; none when it has no text field.</summary>
    internal static IReadOnlyList<string> NameFields(ModelInfo m)
    {
        var (title, last) = Title(m.Fields);
        return last is not null ? [title!.Name, last.Name] : title is not null ? [title.Name] : [];
    }

    // A record's name in an interpolated string over the variable: its title, or "Order 3" when it has none.
    static string RowName(ModelInfo m, string singular, string x = "x")
    {
        var (title, last) = Title(m.Fields);
        return last is not null ? $"{{{x}.{title!.Name}}} {{{x}.{last.Name}}}"
            : title is { Required: true } ? $"{{{x}.{title.Name}}}"
            : title is not null ? $"{{(string.IsNullOrWhiteSpace({x}.{title.Name}) ? \"{singular} \" + {x}.{m.Key.Name} : {x}.{title.Name})}}"
            : $"{singular} {{{x}.{m.Key.Name}}}";
    }

    /// <summary>A reference crud makes a picker for: Order's Customer, by its CustomerId.</summary>
    /// <param name="Display">The target's column people know a record by: its title, or <c>--display</c>; null shows the key.</param>
    /// <param name="Route">Where the target's own pages are (Pages mode), for a link; null when it has none.</param>
    sealed record Linked(ModelReference Reference, ModelField Fk, ModelInfo Target, ContextInfo Set, ModelField? Display, string? Route);

    /// <summary>A list of another model's records shown on the details page: Customer's Orders, by Order.CustomerId.</summary>
    /// <param name="Route">Where the child's own list is (Pages mode), for View all; null when it has none.</param>
    sealed record LinkedChildren(ModelCollection Collection, ModelInfo Child, ContextInfo Set, ModelField Fk, ModelReference Back, string? Route)
    {
        /// <summary>Whether the child's pages have a page for each record, for a link from its row.</summary>
        public bool Details { get; init; }
    }

    // --display Customer=CompanyName,Employee=LastName: the column each linked model is known by.
    static Dictionary<string, string> ParseDisplay(string? given)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in (given ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0)
                throw new UsageException($"--display is a model and its column, such as --display Customer=CompanyName, not \"{pair}\".");
            map[parts[0][(parts[0].LastIndexOf('.') + 1)..]] = parts[1];
        }
        return map;
    }

    // The references that get pickers and the lists that show on the details page, with what's said about the
    // others. Pickers search the database, so they need Pro and the model in a DbContext (the EF store, or the
    // API's over it); the target needs a DbSet in the same context.
    static (List<Linked> References, List<LinkedChildren> Children, Dictionary<string, string> Displays) Links(ProjectInfo project, ModelInfo info,
        IReadOnlyList<(string Path, Microsoft.CodeAnalysis.CSharp.Syntax.CompilationUnitSyntax Root)> trees, bool nullable, ContextInfo? context,
        bool dapper, bool pro, bool http, bool pages, Dictionary<string, string> displays, List<string> written, HashSet<string>? used)
    {
        var references = new List<Linked>();
        var children = new List<LinkedChildren>();
        var chosen = new Dictionary<string, string>(StringComparer.Ordinal);
        var unlinked = info.Linked.Where(n => info.References.All(r => r.Navigation != n) && info.Collections.All(c => c.Navigation != n)).ToList();
        if (unlinked.Count > 0) written.Add($"{Them(unlinked)} {(unlinked.Count == 1 ? "links" : "link")} to other records with no key property crud can read, so the pages leave {(unlinked.Count == 1 ? "it" : "them")} out.");
        if (info.References.Count == 0 && info.Collections.Count == 0)
        {
            if (displays.Count > 0 && used is null) throw new UsageException($"--display names the column a linked model is shown by, and {info.Name} links to none.");
            return (references, children, chosen);
        }
        var keys = info.References.Select(r => r.Property).ToList();
        if (!pro)
        {
            var said = new List<string>();
            if (keys.Count > 0) said.Add($"{Them(keys)} {(keys.Count == 1 ? "is a number box" : "are number boxes")}");
            if (info.Collections.Count > 0) said.Add($"{Them([.. info.Collections.Select(c => c.Navigation)])} {(info.Collections.Count == 1 ? "isn't" : "aren't")} shown");
            written.Add($"{string.Join(" and ", said)}: pickers and lists of linked records are in IzzyBlazor Pro.");
            if (displays.Count > 0 && used is null) throw new UsageException("--display chooses the column a picker shows, and pickers for linked records are in IzzyBlazor Pro.");
            return (references, children, chosen);
        }
        if (context is null && !dapper)
        {
            written.Add($"The {Lower(Words(Plural(info.Name)))} are kept in memory, and pickers for linked records search the database: {Them([.. keys, .. info.Collections.Select(c => c.Navigation)])} {(keys.Count + info.Collections.Count == 1 ? "stays" : "stay")} as {(keys.Count > 0 ? "numbers" : "they are")}. Use --store ef when there's a DbSet<{info.Name}>.");
            return (references, children, chosen);
        }
        ModelInfo? Read(string name, string what, List<string>? to = null)
        {
            try
            {
                return ModelReader.ReadAccount(trees, name) ?? ModelReader.Read(trees, name, nullable);
            }
            catch (UsageException e)
            {
                (to ?? written).Add($"{what}: {e.Message}");
                return null;
            }
        }
        // Dapper's SQL reads any model's table on the connection: one with no DbContext too.
        ContextInfo? SameContext(ModelInfo m) => dapper ? m.Contexts.FirstOrDefault() ?? new ContextInfo("", "", Plural(m.Name))
            : m.Contexts.FirstOrDefault(c => c.Name == context!.Name && c.Namespace == context.Namespace);
        // Where a model's own pages are, by the first set in Pages mode: its list, and whether it has a page for each record.
        (string Route, bool Details)? ListOf(string model) => Sets(project, model).FirstOrDefault(s => "Pages".Equals(s["Mode"]?.ToString(), StringComparison.OrdinalIgnoreCase)) is { } set
            && set["Route"]?.ToString() is { } route ? (route, ActionsOf(set).Contains("View")) : null;
        // A record's own page, for a link to it.
        string? RouteOf(string model) => ListOf(model) is { Details: true } list ? list.Route : null;

        foreach (var r in info.References)
        {
            var fk = info.Fields.First(f => f.Name == r.Property);
            // Accounts are read only by pages on the server, through EF: their rows hold password hashes, which an API would send.
            if ((http || dapper) && ModelReader.ReadAccount(trees, r.Target) is not null)
            {
                written.Add($"{r.Property} stays text: crud's pickers show the app's accounts only with the EF store, on the server.");
                continue;
            }
            if (Read(r.Target, $"{r.Property} stays a number") is not { } target) continue;
            if (SameContext(target) is not { } set)
            {
                written.Add($"{r.Property} stays a number: {context!.Name} has no DbSet<{target.Name}> for its picker to search.");
                continue;
            }
            ModelField? display;
            if (displays.TryGetValue(target.Name, out var column))
            {
                display = target.Fields.FirstOrDefault(f => f.Name.Equals(column, StringComparison.OrdinalIgnoreCase) && f.Kind is FieldKind.Text or FieldKind.Email or FieldKind.Phone)
                    ?? throw new UsageException($"--display {target.Name}={column}: {target.Name} has no text column {column}. Its text columns: "
                        + (string.Join(", ", target.Fields.Where(f => f.Kind is FieldKind.Text or FieldKind.Email or FieldKind.Phone).Select(f => f.Name)) is { Length: > 0 } all ? all : "none") + ".");
                chosen[target.Name] = display.Name;
            }
            else display = target.Account ? target.Fields[0] : Title(target.Fields).Title;
            references.Add(new Linked(r, fk, target, set, display, RouteOf(target.Name)));
        }
        // With several models, the run says once which --display none of them uses.
        if (used is not null) used.UnionWith(references.Select(r => r.Target.Name));
        else foreach (var name in displays.Keys.Where(k => references.All(r => r.Target.Name != k)))
            throw new UsageException($"--display {name}=…: {info.Name} has no picker for a {name}. It links to {(Them([.. references.Select(r => r.Target.Name).Distinct()]) is { Length: > 0 } t ? t : "none")}.");

        if (!pages && info.Collections.Count > 0)
            written.Add($"{Them([.. info.Collections.Select(c => c.Navigation)])} {(info.Collections.Count == 1 ? "isn't" : "aren't")} shown: lists of linked records are on the details page, with --mode pages.");
        // The store has each list whatever the mode, as every set of the model's pages shares it; only Pages mode shows
        // them, and says why one can't be.
        var shownNotes = pages ? written : [];
        foreach (var c in info.Collections)
            {
                if (Read(c.Target, $"{c.Navigation} isn't shown", shownNotes) is not { } child) continue;
                // Its rows named and shown by the columns picked for its own pages.
                if (Sets(project, child.Name).Select(s => s["Columns"]).OfType<JsonArray>().FirstOrDefault(a => a.Count > 0) is { } columns)
                {
                    var names = columns.Select(n => n?.ToString()).ToHashSet();
                    child = child with { Fields = [.. child.Fields.Where(f => names.Contains(f.Name) || child.References.Any(r => r.Target == info.Name && r.Property == f.Name))] };
                }
                var back = child.References.FirstOrDefault(r => r.Target == info.Name);
                if (back is null || SameContext(child) is not { } set)
                {
                    shownNotes.Add($"{c.Navigation} isn't shown: {(back is null ? $"{child.Name} has no key property that links back to {info.Name}" : $"{context!.Name} has no DbSet<{child.Name}>")}.");
                    continue;
                }
                var list = ListOf(child.Name);
                children.Add(new LinkedChildren(c, child, set, child.Fields.First(f => f.Name == back.Property), back, list?.Route) { Details = list?.Details == true });
            }
        return (references, children, chosen);
    }

    static string Them(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        _ => $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}",
    };

    static string RefName(Linked r) => r.Fk.Name.Length > 2 && (r.Fk.Name.EndsWith("Id", StringComparison.Ordinal) || r.Fk.Name.EndsWith("ID", StringComparison.Ordinal)) ? r.Fk.Name[..^2] : r.Fk.Name;

    static string Camel(string name) => name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];

    /// <summary>
    /// The store's Fields: what a request's filters and sorts name. The model's fields by name in lower case
    /// (DataFields.Of), and each link by its navigation, read as its display column or its key, so the grid's
    /// column and the list's filters name the same field in the server's pages and over the API.
    /// </summary>
    static string StoreFields(string modelType, string model, IReadOnlyList<Dictionary<string, object>> references)
    {
        var lines = new List<string>
        {
            $"    // What a request's filters and sorts can name: the {model}'s fields, by name in lower case{(references.Count == 0 ? "" : ", and each link by what the list shows of it")}.",
        };
        if (references.Count == 0)
        {
            lines.Add($"    private static readonly IReadOnlyList<DataField<{modelType}>> Fields = DataFields.Of<{modelType}>();");
            return string.Join("\n", lines);
        }
        lines.Add($"    private static readonly IReadOnlyList<DataField<{modelType}>> Fields =");
        lines.Add("    [");
        lines.Add($"        .. DataFields.Of<{modelType}>(),");
        lines.AddRange(references.Select(r => $"        Link(\"{r["SortKey"]}\", {r["SortBy"]}),"));
        lines.Add("    ];");
        lines.Add("");
        lines.Add("    // A field read through a link: sorted and filtered, as the grid's column for it is.");
        lines.Add($"    private static DataField<{modelType}> Link<TValue>(string key, System.Linq.Expressions.Expression<Func<{modelType}, TValue>> value) =>");
        lines.Add("        new() { Key = key, Value = value, Sortable = true, Filterable = true };");
        return string.Join("\n", lines);
    }

    // What the templates need of a reference: its picker, its text in lists, its link, and its filter in the address.
    static Dictionary<string, object> ReferenceRecord(Linked r, string type)
    {
        var nav = r.Reference.Navigation;
        var keyType = r.Fk.Type.TrimEnd('?');
        var text = r.Fk.Kind == FieldKind.Text;
        // Named by its key property without the Id (CustomerId is Customer, ShipVia stays): EF names a navigation
        // ShipViaNavigation when the key doesn't end in Id.
        var name = RefName(r);
        var label = r.Fk.Label != Words(r.Fk.Name) ? r.Fk.Label : Words(name);
        var singular = Lower(Words(r.Target.Name));
        var display = r.Display;
        // The display column as text from the target (c) and from the row's navigation (x).
        string Of(string c) => display is null ? $"\"{Words(r.Target.Name)} \" + {c}.{r.Target.Key.Name}" : display.Required && display.Else is null ? $"{c}.{display.Name}" : $"({Column(c)} ?? \"\")";
        // The column, or for an account without a name its email (ReadAccount).
        // An account's name can be null or empty: then its email.
        string Column(string c) => display!.Else is { } other ? $"(string.IsNullOrEmpty({c}.{display.Name}) ? {c}.{other} : {c}.{display.Name})" : $"{c}.{display.Name}";
        return new()
        {
            ["Nav"] = nav,
            ["Name"] = name,
            ["Camel"] = Camel(name),
            ["Fk"] = r.Fk.Name,
            ["FkCamel"] = Camel(r.Fk.Name),
            ["FkType"] = r.Fk.Type,
            ["KeyType"] = keyType,
            // The filter in the list's address: ?customer=42.
            ["FilterType"] = text ? "string?" : keyType + "?",
            // The same as a component's TValue in markup, where Razor's code warns about string? (CS8669) and a string takes null anyway.
            ["PickerType"] = text ? "string" : r.Fk.Type,
            ["FilterPickerType"] = text ? "string" : keyType + "?",
            ["Query"] = Camel(name),
            ["Type"] = type,
            ["Set"] = r.Set.SetName,
            ["TargetKey"] = r.Target.Key.Name,
            ["Label"] = label,
            ["LabelLower"] = Lower(label),
            ["Article"] = Article(Lower(label)),
            ["TargetSingular"] = singular,
            ["TargetArticle"] = Article(singular),
            ["Searchable"] = display is not null,
            ["DisplayField"] = display?.Name ?? r.Target.Key.Name,
            // An import's cells as keys, for a link shown by its key.
            ["ParseKeys"] = text ? "some" : $"some.Select(n => {keyType}.TryParse(n, out var key) ? key : ({keyType}?)null).OfType<{keyType}>().ToList()",
            ["DisplayColumn"] = display is null ? $"c.{r.Target.Key.Name}" : Column("c"),
            ["Choice"] = $"new KeyValuePair<{keyType}, string>(c.{r.Target.Key.Name}, {Of("c")})",
            ["DisplayOf"] = Of("c"),
            // The same from a variable named for the navigation, where several are in one method.
            ["DisplayOfCamel"] = Of(Camel(name) + "Item"),
            // Its text in a list's row (x): the linked record's display column, or its key.
            ["Text"] = display is { Else: { } other } ? $"string.IsNullOrEmpty(x.{nav}?.{display.Name}) ? x.{nav}?.{other} : x.{nav}.{display.Name}" : display is not null ? $"x.{nav}?.{display.Name}"
                : r.Fk.Nullable ? $"(x.{r.Fk.Name} is null ? null : $\"{Words(r.Target.Name)} {{x.{r.Fk.Name}}}\")" : $"$\"{Words(r.Target.Name)} {{x.{r.Fk.Name}}}\"",
            // Sorted and filtered by its display column (or its key), named by its navigation: the store's fields name it so,
            // in the server's pages and over the API. Its key property keeps its own name (customerid, or shipvia).
            ["SortBy"] = display is null ? $"x => x.{r.Fk.Name}" : $"x => {Column($"x.{nav}!")}",
            ["SortKey"] = nav.ToLowerInvariant(),
            // Its column's header filter: the text it filters by, and a found record as a value to tick (its name, or its
            // key when it has no display column).
            ["FilterBy"] = display is null ? $"x => x.{r.Fk.Name}.ToString()" : $"x => {Column($"x.{nav}!")}",
            ["FilterValue"] = display is null ? "f.Key.ToString(), f.Value" : "f.Value",
            ["FkKey"] = r.Fk.Name.ToLowerInvariant(),
            // Whether a required one is still unchosen, around the field's value: string.IsNullOrEmpty(…), or … == default
            // (a new record's 0, which no picker offers).
            ["UnsetStart"] = text ? "string.IsNullOrEmpty(" : "",
            ["UnsetEnd"] = text ? ")" : " == default",
            ["Required"] = r.Fk.Required && !r.Fk.Nullable,
            ["Choose"] = $"Choose {Article(Lower(label))} {Lower(label)}.",
            ["Route"] = r.Route ?? "",
            ["HasRoute"] = r.Route is not null,
            // A text key goes in an address escaped, around the value.
            ["EscapeStart"] = text ? "Uri.EscapeDataString(" : "",
            ["EscapeEnd"] = text ? ")" : "",
        };
    }

    // What the details page needs of a list of linked records: the first few rows, their columns and where they go.
    static IReadOnlyDictionary<string, object> ChildRecord(LinkedChildren c, string type, ModelInfo parent)
    {
        var child = c.Child;
        var (title, last) = Title(child.Fields);
        var singular = Words(child.Name);
        // A few columns after its name: what a list compares (status, numbers, dates), never the link back.
        var columns = child.Fields.Where(f => f != title && f != last && f != c.Fk && f.Kind is FieldKind.Enum or FieldKind.Integer or FieldKind.Decimal or FieldKind.Money or FieldKind.Date or FieldKind.DateTime or FieldKind.Bool)
            .Where(f => child.References.All(r => r.Property != f.Name))
            .Take(3).ToList();
        var label = Words(c.Collection.Navigation);
        return new Dictionary<string, object>
        {
            ["Nav"] = c.Collection.Navigation,
            ["Camel"] = Camel(c.Collection.Navigation),
            ["Type"] = type,
            ["Set"] = c.Set.SetName,
            ["Fk"] = c.Fk.Name,
            ["Key"] = child.Key.Name,
            ["Label"] = label,
            ["LabelLower"] = Lower(label),
            ["Singular"] = singular,
            ["RowName"] = RowName(child, singular),
            ["Route"] = c.Route ?? "",
            ["HasRoute"] = c.Route is not null,
            ["HasDetails"] = c.Route is not null && c.Details,
            ["UrlKey"] = child.Key.Kind == FieldKind.Text ? "Uri.EscapeDataString(x." + child.Key.Name + ")" : "x." + child.Key.Name,
            // Its list filtered to this record: ?customer=42.
            ["Query"] = Camel(c.Fk.Name.Length > 2 && (c.Fk.Name.EndsWith("Id", StringComparison.Ordinal) || c.Fk.Name.EndsWith("ID", StringComparison.Ordinal)) ? c.Fk.Name[..^2] : c.Fk.Name),
            ["ViewAllNote"] = c.Route is null ? $". With pages of its own (izzy add crud {child.Name} --mode pages), run this again for View all" : ", and View all opens the rest on their list",
            // Newest first when the database numbers them.
            ["OrderBy"] = child.KeyGenerated && child.Key.Kind != FieldKind.Guid ? "OrderByDescending" : "OrderBy",
            ["Sent"] = string.Join(", ", new[] { child.Key, c.Fk, title, last }.Concat(columns).OfType<ModelField>().Select(f => $"nameof({type}.{f.Name})")),
            ["Columns"] = columns.Select(f => (IReadOnlyDictionary<string, object>)new Dictionary<string, object>
            {
                ["Name"] = f.Name,
                ["Column"] = f.ShortLabel + Zone(f),
                ["FormatAttr"] = Format(f.Kind) is { Length: > 0 } format ? $" Format=\"{format}\"" : "",
                ["IsBool"] = f.Kind == FieldKind.Bool,
            }).ToList(),
        };
    }

    // Names the generated files use for their own types and the library's: a model or enum named one of these is
    // aliased with a suffix (TaskItem, StatusValue).
    static readonly HashSet<string> Taken =
    [
        "Task", "ValueTask", "Guid", "Enum", "Lock", "List", "IEnumerable", "IQueryable", "StringComparison", "CancellationToken",
        "DbUpdateException", "EF", "IFormattable", "Math", "String", "Object", "Action", "Func", "DateOnly", "DateTime", "TimeOnly",
        "System", "Microsoft", "IzzyBlazor", "Index", "Details", "Edit", "Grid", "EditContext", "ValidationMessageStore",
        "ToastService", "NavigationManager", "DataResult", "DataRequest", "Filter", "Selection", "DataGridSave", "DataGridDelete", "Status", "Accent",
        "Length", "Color", "Orientation", "Justify", "Breakpoint", "ButtonVariant", "ControlSize", "TextSize", "FontWeight",
        "ContainerSize", "ContainerAlign", "RequiredMark", "TextFieldType", "DateFieldType", "DataGridSmallScreen",
        "DataGridEditMode", "RowActionOverflow", "Lucide",
        // The API and the store over HTTP.
        "Results", "Validator", "ValidationContext", "ValidationResult", "HttpContext", "HttpClient", "HttpStatusCode", "Uri", "Stream",
        "StatusCodes", "JsonSerializerOptions", "HashSet", "Dictionary", "IResult",
        // The import.
        "Match", "Fields", "Labels", "Address", "Check", "CsvImport", "CsvUpload", "CsvUploads", "CsvRow", "CsvFile", "ImportField", "ImportRow", "ImportResult", "Import", "File", "Encoding", "CultureInfo", "ClaimsPrincipal",
    ];

    // The app's own name too: in an app named Order, an alias Order would clash with the namespace.
    static string Alias(ProjectInfo project, string name, string suffix) =>
        Taken.Contains(name) || Setup.ComponentNames.Contains(name) || name == project.RootNamespace.Split('.')[0] ? name + suffix : name;

    // The text of the nav entry at the route, when it is these words: a pattern for the manifest's replacement.
    static string NavEntry(string route, string words) =>
        $@"(?i)(?<=<NavItem\b[^>]*\bHref=""/?{Regex.Escape(route)}""[^>]*>){Regex.Escape(words)}(?=</NavItem>)";

    // The icon of the nav entry at the route: a pattern for the manifest's replacement.
    static string NavIconEntry(string route) =>
        $@"(?i)(?<=<NavItem\b[^>]*\bHref=""/?{Regex.Escape(route)}""[^>]*\bIcon="")[^""]*(?="")";

    // The sets of pages crud made for the model, as .izzy/items.json records them (one entry a set, by Name): each
    // one's settings. Empty when there's none or the record doesn't parse.
    static List<JsonObject> Sets(ProjectInfo project, string model)
    {
        try
        {
            var items = JsonNode.Parse(project.ReadFile(".izzy/items.json") ?? "{}")?["items"] as JsonArray;
            return [.. (items ?? []).Where(i => (string?)i?["id"] == "crud" && (string?)i?["settings"]?["Model"] == model && i?["settings"]?["Name"] is JsonValue)
                .Select(i => i!["settings"]!.AsObject())];
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or FormatException)
        {
            return [];
        }
    }

    /// <summary>
    /// izzy add page roles: the models whose pages were made with no policy (before the Roles page), each with its
    /// permissions' prefix (Customers), its row's title, the actions its sets have and their pages' files.
    /// </summary>
    internal static List<(string Prefix, string Record, List<string> Actions, List<string> Pages)> Unchecked(ProjectInfo project)
    {
        JsonArray items;
        try
        {
            items = JsonNode.Parse(project.ReadFile(".izzy/items.json") ?? "{}")?["items"] as JsonArray ?? [];
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or FormatException)
        {
            return [];
        }
        var crud = items.OfType<JsonObject>().Where(i => (string?)i["id"] == "crud" && i["settings"]?["Model"] is JsonValue && i["settings"]?["Name"] is JsonValue).ToList();
        var result = new List<(string, string, List<string>, List<string>)>();
        foreach (var model in crud.GroupBy(i => (string)i["settings"]!["Model"]!))
        {
            var sets = model.Select(i => i["settings"]!.AsObject()).ToList();
            if (sets.Any(s => new[] { "ViewPolicy", "AddPolicy", "EditPolicy", "DeletePolicy" }.Any(k => s[k]?.ToString() is { Length: > 0 }))) continue;
            var doing = sets.SelectMany(ActionsOf).ToHashSet();
            var words = Lower(Words(Plural(model.Key)));
            var pages = model.SelectMany(i => i["files"] as JsonArray ?? []).Select(f => (string?)f).OfType<string>()
                .Where(f => f.EndsWith(".razor", StringComparison.Ordinal) && project.ReadFile(f) is { } text && Regex.IsMatch(text, @"^@page\b", RegexOptions.Multiline))
                .Distinct().ToList();
            result.Add((Plural(model.Key), char.ToUpperInvariant(words[0]) + words[1..],
                ["View", .. AppPolicies.RecordActions.Skip(1).Where(doing.Contains)], pages));
        }
        return result;
    }

    // Where the sets' pages are, from the app's project: Components/Pages/Notes, or the folder they were given.
    static string PagesOf(ProjectInfo project, IEnumerable<JsonObject> sets)
    {
        var paths = sets.Select(s => (s["Folder"]?.ToString() is { Length: > 0 } folder ? folder.Replace('\\', '/').Trim('/')
            : "Http".Equals(s["Store"]?.ToString(), StringComparison.OrdinalIgnoreCase) ? project.Client + "Pages" : "Components/Pages") + "/" + s["Name"]).ToList();
        return paths.Count == 1 ? paths[0] : string.Join(", ", paths[..^1]) + " and " + paths[^1];
    }

    static string Global(string ns, string name) => "global::" + (ns.Length > 0 ? ns + "." : "") + name;

    // " { Joined = DateOnly.FromDateTime(DateTime.Today) }" for the editable dates that can't be empty; "()" with none.
    // A DateTime or DateTimeOffset starts in UTC, the zone its field shows and reads it in: a local midnight would
    // show as the day before east of UTC, and a local time hours from what was saved.
    static string NewItemInit(IEnumerable<ModelField> fields)
    {
        var dates = fields.Where(f => !f.ReadOnly && !f.Nullable && f.Kind is FieldKind.Date or FieldKind.DateTime)
            .Select(f => $"{f.Name} = {(f.Type.TrimEnd('?') switch
            {
                "DateOnly" => "DateOnly.FromDateTime(DateTime.Today)",
                "DateTimeOffset" => f.Kind == FieldKind.Date ? "DateTime.UtcNow.Date" : "DateTimeOffset.UtcNow",
                _ => f.Kind == FieldKind.Date ? "DateTime.UtcNow.Date" : "DateTime.UtcNow",
            })}").ToList();
        return dates.Count == 0 ? "()" : $" {{ {string.Join(", ", dates)} }}";
    }

    // The grid's RowDescription: the subtitle and the status, as the row shows them.
    static string RowDescriptionAttr(ModelField? subtitle, ModelField? status)
    {
        var parts = new List<string>();
        if (subtitle is not null)
        {
            parts.Add($"{{x.{subtitle.Name}}}");
        }

        if (status is not null)
        {
            parts.Add($"{{Label(x.{status.Name})}}");
        }

        return parts.Count == 0 ? "" : $" RowDescription=\"@(x => $\"{string.Join(" · ", parts)}\")\"";
    }

    // nameTwin: the field that is the whole name column (a title with no last name beside it), whose hidden copy
    // for the edit dialog would be a second column of the same title in the column picker.
    static List<IReadOnlyDictionary<string, object>> Records(IEnumerable<ModelField> fields, ModelField? status, IReadOnlyCollection<ModelField> columns, IReadOnlyCollection<ModelField> inName, Func<ModelField, string> typeOf,
        IReadOnlyDictionary<string, Dictionary<string, object>> references, ModelField? nameTwin = null) =>
        [.. fields.Select(f => (IReadOnlyDictionary<string, object>)Merge(references.GetValueOrDefault(f.Name), new Dictionary<string, object>
        {
            ["Name"] = f.Name,
            // A picker of another model's records (Pro): its record's keys under Ref, as Field.Ref.Label is spelled.
            ["IsReference"] = references.ContainsKey(f.Name),
            // A date and time is kept and shown in UTC, and its label says so.
            ["Label"] = f.Label + Zone(f),
            ["Column"] = f.ShortLabel + Zone(f),
            ["InList"] = columns.Contains(f),
            // Shown in the list as the record's name (first and last name, with the email under them): the grid's
            // own column for it is hidden, kept for its dialog and its column picker.
            ["InName"] = inName.Contains(f),
            ["NameTwin"] = f == nameTwin,
            ["LabelLower"] = Lower(f.Label),
            ["Article"] = Article(Lower(f.Label)),
            ["Enter"] = Enter(Lower(f.Label)),
            ["Kind"] = f.Kind.ToString(),
            // A bool? can be unset: a Select of Yes and No, not a Switch.
            ["NullableBool"] = f.Kind == FieldKind.Bool && f.Nullable,
            ["Key"] = f.Name.ToLowerInvariant(),
            ["IsStatus"] = f == status,
            ["PriorityAttr"] = f == status ? " Priority=\"1\"" : "",
            ["Format"] = Format(f.Kind),
            ["HasFormat"] = Format(f.Kind).Length > 0,
            ["FormatAttr"] = Format(f.Kind) is { Length: > 0 } format ? $" Format=\"{format}\"" : "",
            // A Guid that isn't the key is made by code, as in the form pages: shown, not typed.
            ["EditableAttr"] = f.ReadOnly || f.Kind == FieldKind.Guid ? " Editable=\"false\"" : "",
            // A filter in the column's header (--filter-style header or both): HeaderFilters sets it.
            ["FilterAttr"] = "",
            ["WidthAttr"] = WidthAttr(f, f.ShortLabel + Zone(f), filtered: false),
            ["Type"] = f.Type,
            // Its property in the form's own class (the page's Input): the model's type and checks, and a string
            // that can't be null starts empty.
            ["InputType"] = typeOf(f) + (f.Nullable ? "?" : ""),
            ["InputInit"] = !f.Nullable && typeOf(f) is "string" or "String" or "System.String" ? " = \"\";" : "",
            ["HasChecks"] = f.Checks.Count > 0,
            ["Checks"] = string.Join(", ", f.Checks),
            ["EnumType"] = f.Kind == FieldKind.Enum ? typeOf(f) : "",
            // A nullable enum's choices are of the nullable type, as its property is.
            ["EnumParam"] = f.Kind == FieldKind.Enum ? typeOf(f) + (f.Nullable ? "?" : "") : "",
            ["EnumItems"] = f.Kind != FieldKind.Enum ? "" : f.Nullable
                ? $"Enum.GetValues<{typeOf(f)}>().Select(v => ({typeOf(f)}?)v)"
                : $"Enum.GetValues<{typeOf(f)}>()",
            ["Required"] = f.Required,
            // Required by the model but not by an attribute the form reads, such as a string that isn't
            // nullable: the page checks it itself.
            ["CheckRequired"] = f.Required && f.Kind is FieldKind.Text or FieldKind.LongText or FieldKind.Email or FieldKind.Phone or FieldKind.Url,
            // Marked required in the form when it can be left empty, as the grid's dialog marks it: text, or a
            // value that can be null. A number or a date always has a value, and a yes or no is never required.
            ["RequiredAttr"] = f.Required && f.Kind != FieldKind.Bool && (f.Nullable || f.Kind is FieldKind.Text or FieldKind.LongText or FieldKind.Email or FieldKind.Phone or FieldKind.Url) ? " Required" : "",
            ["Nullable"] = f.Nullable,
            ["ReadOnly"] = f.ReadOnly,
            ["Numeric"] = f.Numeric,
            ["Wide"] = f.Kind == FieldKind.LongText,
            ["MaxLength"] = (long)f.MaxLength,
            // A nullable enum is a Select that can be cleared; radios can't go back to none.
            ["Radio"] = f.Kind == FieldKind.Enum && !f.Nullable && f.Values.Count is >= 2 and <= 4,
            // Cleared, it shows its placeholder again, as the design's optional Country ("Choose a country").
            ["ClearableAttr"] = f.Nullable && f.Kind is FieldKind.Enum ? $" Placeholder=\"Choose {Article(Lower(f.Label))} {Lower(f.Label)}\" Clearable" : "",
            ["Values"] = Values(f),
        }))];

    // A reference's keys beside the field's, as Ref… (Field.RefLabel): every field has them, empty when it isn't one.
    static Dictionary<string, object> Merge(Dictionary<string, object>? reference, Dictionary<string, object> field)
    {
        foreach (var key in Empty.Keys) field["Ref" + key] = reference?.GetValueOrDefault(key) ?? Empty[key];
        if (reference is null) return field;
        // In lists, a reference is its display text: no width for a number, no format.
        field["WidthAttr"] = "";
        field["FormatAttr"] = "";
        field["HasFormat"] = false;
        field["Label"] = reference["Label"];
        field["Column"] = reference["Label"];
        // Its picker is marked required when one must be chosen, and can be emptied when it needn't.
        field["RequiredAttr"] = (bool)reference["Required"] ? " Required" : "";
        field["ClearableAttr"] = field["Nullable"] is true ? " Clearable" : "";
        return field;
    }

    // Every key a reference's record has, with an empty value, so a template can ask a field that isn't one.
    static readonly Dictionary<string, object> Empty = new()
    {
        ["Nav"] = "", ["Name"] = "", ["Camel"] = "", ["Fk"] = "", ["FkCamel"] = "", ["FkType"] = "", ["PickerType"] = "", ["FilterPickerType"] = "", ["KeyType"] = "", ["FilterType"] = "", ["Query"] = "", ["Type"] = "", ["Set"] = "",
        ["TargetKey"] = "", ["Label"] = "", ["LabelLower"] = "", ["Article"] = "", ["TargetSingular"] = "", ["TargetArticle"] = "", ["Searchable"] = false,
        ["DisplayField"] = "", ["DisplayColumn"] = "", ["Choice"] = "", ["DisplayOf"] = "", ["DisplayOfCamel"] = "", ["Text"] = "", ["SortBy"] = "", ["SortKey"] = "", ["FilterBy"] = "", ["FilterValue"] = "", ["FkKey"] = "", ["UnsetStart"] = "", ["UnsetEnd"] = "", ["Required"] = false,
        ["Choose"] = "", ["Route"] = "", ["HasRoute"] = false, ["EscapeStart"] = "", ["EscapeEnd"] = "",
    };

    static List<IReadOnlyDictionary<string, object>> Values(ModelField field) =>
        [.. field.Values.Select(v => (IReadOnlyDictionary<string, object>)new Dictionary<string, object>
        {
            ["Name"] = v.Name, ["Label"] = v.Label, ["Tone"] = Tone(v.Name),
        })];

    static string Zone(ModelField f) => f.Kind == FieldKind.DateTime && !f.Label.Contains("UTC", StringComparison.Ordinal) ? " (UTC)" : "";

    // What a required field says when it's empty: "Enter a name.", and "Enter notes." or "Enter text." for words
    // that take no article.
    static string Enter(string label)
    {
        var last = label.Split(' ')[^1];
        var bare = last is "text" or "information" or "info" or "feedback" or "content" or "advice" or "data" or "copy"
            || (last.EndsWith('s') && !Regex.IsMatch(last, "(ss|us|is)$"));
        return bare ? $"Enter {label}." : $"Enter {Article(label)} {label}.";
    }

    // How a value is shown in the list and on the detail page.
    static string Format(FieldKind kind) => kind switch
    {
        FieldKind.Money => "C",
        FieldKind.Date => "MMM d, yyyy",
        FieldKind.DateTime => "MMM d, yyyy h:mm tt",
        _ => "",
    };

    // A list column's width by what it holds, as the design sizes them (Status 120px, Orders 90px, Joined 130px),
    // so the grid fits them before hiding any; text takes what's left.
    static double? Width(ModelField field, string title, bool filtered) => ByKind(field) is { } width
        // Wide enough for the title and its sort arrow too: about 0.55rem a letter, 2.75rem of padding and arrow;
        // a column filtered in its header also has its filter button: 1.5rem and the gap before it.
        ? Math.Max(width, Math.Ceiling((title.Length * 0.55 + 2.75) * 2) / 2 + (filtered ? 2 : 0))
        : null;

    static string WidthAttr(ModelField field, string title, bool filtered) =>
        Width(field, title, filtered) is { } rem ? $" Width=\"Length.Rem({rem.ToString(CultureInfo.InvariantCulture)})\"" : "";

    // Each column filtered in its header: a choice or yes-no as a list to tick, a date or number as a range (both ends
    // included, as the bar's), a link by its record's name, listed from the store's search for it.
    static List<IReadOnlyDictionary<string, object>> HeaderFilters(List<IReadOnlyDictionary<string, object>> records, List<ListFilter> filters)
    {
        foreach (var record in records.OfType<Dictionary<string, object>>())
        {
            if (filters.FirstOrDefault(f => f.Field.Name == (string)record["Name"]) is not { } filter) continue;
            record["FilterAttr"] = filter.Kind switch
            {
                FilterKind.Record => $" FilterBy=\"{record["RefFilterBy"]}\" Filterable FilterValues=\"{record["RefName"]}Values\"",
                FilterKind.Dates or FilterKind.Numbers => " Filterable FilterOperators=\"[FilterOperator.Between]\"",
                _ => " Filterable",
            };
            if (filter.Kind != FilterKind.Record) record["WidthAttr"] = WidthAttr(filter.Field, (string)record["Column"], filtered: true);
        }
        return records;
    }

    // --filter-style: Bar, Header or Both (Default is the mode's own: Pages' bar, Grid's headers), as recorded.
    static (bool Bar, bool Header, string Given) FilterStyle(string? given, bool pages) => (given ?? "").ToLowerInvariant() switch
    {
        "" or "default" => (pages, !pages, "Default"),
        "bar" => (true, false, "Bar"),
        "header" => (false, true, "Header"),
        "both" => (true, true, "Both"),
        _ => throw new UsageException($"--filter-style is bar (the filters above the list), header (in the columns' headers) or both, not \"{given}\"."),
    };

    static double? ByKind(ModelField field) => field.Kind switch
    {
        // Its longest name in a badge ("Waiting on parts") on one line: about 0.42rem a letter, and 3rem of padding and dot.
        FieldKind.Enum => Math.Max(7.5, Math.Ceiling((Values(field).Select(v => ((string)v["Label"]).Length).DefaultIfEmpty().Max() * 0.42 + 3) * 2) / 2),
        FieldKind.Bool => 6,
        FieldKind.Integer => 6.5,
        FieldKind.Decimal => 7,
        FieldKind.Money => 9,
        FieldKind.Date or FieldKind.Time => 8.5,
        // "Dec 28, 2026 12:08 AM" on one line, at a touch screen's 16px too.
        FieldKind.DateTime => 13.5,
        _ => null,
    };

    // A badge's color from what the value usually means; anything else is neutral. Yours to change in the page.
    static string Tone(string value) => value switch
    {
        "Active" or "Paid" or "Done" or "Completed" or "Complete" or "Approved" or "Published" or "Open" or "Enabled" or "Shipped" or "Delivered" => "Success",
        "Trial" or "New" or "Scheduled" or "Invited" or "Sent" => "Info",
        "Pending" or "OnHold" or "Paused" or "Review" or "InReview" or "Waiting" or "Late" or "Locked" => "Warning",
        "Failed" or "Cancelled" or "Canceled" or "Overdue" or "Rejected" or "Blocked" or "Suspended" or "Banned" => "Danger",
        _ => "Neutral",
    };

    static IEnumerable<string> DirectoryBuildProps(string root)
    {
        for (var dir = new DirectoryInfo(root); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Directory.Build.props"))) yield return File.ReadAllText(Path.Combine(dir.FullName, "Directory.Build.props"));
    }

    /// <summary>The plural of a C# name: Customer is Customers, Category Categories, Box Boxes, Person People.</summary>
    public static string Plural(string name)
    {
        var words = Regex.Split(name, @"(?<=[a-z])(?=[A-Z])|(?<= )");
        var last = words[^1];
        var head = name[..^last.Length];
        string plural = last switch
        {
            "Person" => "People", "person" => "people",
            "Child" => "Children", "child" => "children",
            _ when Regex.IsMatch(last, "[^aeiou]y$") => last[..^1] + "ies",
            _ when Regex.IsMatch(last, "(s|x|z|ch|sh)$") => last + "es",
            _ => last + "s",
        };
        return head + plural;
    }

    // A display name as given, capitalized, without characters that would end a string or attribute; null when none.
    static string? Display(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : ModelReader.Safe(char.ToUpperInvariant(text.Trim()[0]) + text.Trim()[1..]);

    internal static string Kebab(string name) => Regex.Replace(name, @"(?<=[a-z0-9])(?=[A-Z])", "-").ToLowerInvariant();

    static string Words(string name) => ModelReader.Words(name);

    // Lowercase but for acronyms: "Email" is "email", "URL" stays.
    static string Lower(string words) => string.Join(' ', words.Split(' ').Select(w => w.Length > 1 && w.All(char.IsUpper) ? w : w.ToLower(CultureInfo.InvariantCulture)));

    static string Article(string word) => Regex.IsMatch(word, "^(?:[aeio]|u(?!ni|se|su|r)|hour|honest)", RegexOptions.IgnoreCase) ? "an" : "a";

    static string Join(IEnumerable<string> words)
    {
        var list = words.ToList();
        return list.Count switch { 0 => "", 1 => list[0], _ => string.Join(", ", list[..^1]) + " or " + list[^1] };
    }
}
