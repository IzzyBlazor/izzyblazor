using System.Text.Json;
using System.Text.Json.Nodes;

namespace IzzyBlazor.Generation;

/// <summary>What an item is and how it's generated: the contents of its <c>izzy.json</c>.</summary>
public sealed class ItemManifest
{
    /// <summary>The id the CLI and <c>dotnet new</c> know it by, such as <c>blazor</c>.</summary>
    public required string Id { get; init; }

    /// <summary>The name shown in lists and forms.</summary>
    public required string Name { get; init; }

    /// <summary>What it creates: a whole project, a page, a block on a page, and so on.</summary>
    public required ItemKind Kind { get; init; }

    /// <summary>
    /// What it's for, a few words that the site's gallery, <c>izzy list --tag</c> and the IDE filter by, such as
    /// Marketing or Records. Several per item, unlike a category: a pricing page and the pricing block share Pricing.
    /// </summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>Free and account items run in the CLI; Pro items run on IzzyBlazor's server.</summary>
    public ItemTier Tier { get; init; } = ItemTier.Free;

    /// <summary>One sentence on what it's for.</summary>
    public string? Summary { get; init; }

    /// <summary>Other words people search for it by, beside its name, such as <c>admin pages</c> for CRUD.</summary>
    public IReadOnlyList<string> Keywords { get; init; } = [];

    /// <summary>
    /// The code files it writes with its default settings, such as <c>Consent.cs</c>, for its
    /// docs page, which has the manifest and not the files. None for an item that goes on a page of yours.
    /// </summary>
    public IReadOnlyList<string> Writes { get; init; } = [];

    /// <summary>
    /// An account item's files that only Pro may have, by path in its <c>files</c> folder, such as crud's Pages-mode
    /// screens: a free account's copy of the private catalog leaves them out, as it leaves out a block's Pro
    /// layouts. Its Pro choices write them, so a free account never asks for them.
    /// </summary>
    public IReadOnlyList<string> ProFiles { get; init; } = [];

    /// <summary>The IzzyBlazor components it uses.</summary>
    public IReadOnlyList<string> Components { get; init; } = [];

    /// <summary>
    /// What some of its <see cref="Components"/> do in this item, one short line each, in the order the item reads
    /// ("roles" in izzy.json). The docs list these first; a component without one is only linked.
    /// </summary>
    public IReadOnlyList<ComponentRole> Roles { get; init; } = [];

    /// <summary>Support per render mode (Static SSR, Server, WebAssembly, Auto), as the docs and the MCP mode check read it.</summary>
    public IReadOnlyDictionary<string, string> Modes { get; init; } = new Dictionary<string, string>();

    /// <summary>Why it doesn't run in the modes it leaves out (<c>modesNote</c>), a sentence for its docs page. Null when it has none.</summary>
    public string? ModesNote { get; init; }

    /// <summary>
    /// A starter's or kit's screenshots, or the pages an item makes (crud's), in the order to show them: the docs site has each under
    /// <c>img/templates/{id}/</c> as <c>{file}.webp</c>, <c>{file}-dark.webp</c> and a <c>-thumb</c> of each.
    /// </summary>
    public IReadOnlyList<ItemScreen> Screens { get; init; } = [];

    /// <summary>
    /// The account a starter's or kit's sample data logs in as (<c>"sampleUser"</c>), which <c>izzy audit --login sample</c>
    /// uses. Null when it makes none.
    /// </summary>
    public SampleUser? SampleUser { get; init; }

    /// <summary>The settings, as a JSON Schema object; the IDE forms and the MCP tools take it as is.</summary>
    public JsonObject Schema { get; init; } = new() { ["type"] = "object", ["properties"] = new JsonObject() };

    /// <summary>The settings, read from <see cref="Schema"/>, in the order written.</summary>
    public IReadOnlyList<ItemParameter> Parameters { get; init; } = [];

    /// <summary>Values worked out from the settings, by name, each a condition expression.</summary>
    public IReadOnlyDictionary<string, string> Computed { get; init; } = new Dictionary<string, string>();

    /// <summary>Files left out when a condition holds.</summary>
    public IReadOnlyList<ExcludeRule> Exclude { get; init; } = [];

    /// <summary>NuGet packages the item needs.</summary>
    public IReadOnlyList<PackageSpec> Packages { get; init; } = [];

    /// <summary>Text added to files: ones this item creates, or ones already in the project.</summary>
    public IReadOnlyList<InsertSpec> Inserts { get; init; } = [];

    /// <summary>Paths moved when a condition holds, applied in order before tokens (a starter's folder layout per mode).</summary>
    public IReadOnlyList<RenameRule> Rename { get; init; } = [];

    /// <summary>
    /// Paths (after renames and tokens, as globs) that must stay in the server project when an app's pages run in
    /// the browser: files that read the request (<c>HttpContext</c>) or that server code renders. Program.cs,
    /// root C# files, appsettings, <c>Components/App.razor</c> and <c>Components/Account/**</c> always do.
    /// </summary>
    public IReadOnlyList<string> Server { get; init; } = [];

    /// <summary>When packages are restored after a starter is made: a condition over the settings, or null for never.</summary>
    public string? Restore { get; init; }

    /// <summary>
    /// The item a page layout or a kit is made over (a layout's is <c>page</c>, whose container its <c>Body.razor</c>
    /// takes the place of). A kit's is a starter (<c>"base": { "item": "blazor", "fixed": { … }, "defaults": { … } }</c>):
    /// its files, settings and rules come first, and the kit's own files replace any at the same path.
    /// <see cref="Catalog.Load"/> makes the merged item; a manifest read alone still has it.
    /// </summary>
    public BaseSpec? Base { get; init; }

    /// <summary>
    /// Settings of the base a kit fixes, as typed values (bool or text): not settings of the kit, so they can't be
    /// given, and conditions and tokens read them as if they had been.
    /// </summary>
    public IReadOnlyDictionary<string, object> Fixed { get; init; } = new Dictionary<string, object>();

    /// <summary>
    /// What to look for in a file the item goes in, by name, such as whether a layout has an <c>AppShell</c>:
    /// conditions on the item's files, inserts and checks can ask for the name (computed values can't).
    /// </summary>
    public IReadOnlyDictionary<string, FoundSpec> Found { get; init; } = new Dictionary<string, FoundSpec>();

    /// <summary>Things to tell the user about the project as it is, such as a page that already has an h1.</summary>
    public IReadOnlyList<CheckSpec> Checks { get; init; } = [];

    /// <summary>
    /// The IzzyBlazor version its markup relies on, where an older one builds but looks or behaves differently: an
    /// app with an older one gets a warning that says what differs.
    /// </summary>
    public IReadOnlyList<NeedSpec> Needs { get; init; } = [];

    /// <summary>
    /// A kit's follow-on commands: <c>izzy new kit</c> runs each, in order, over the new app as it would run in it,
    /// so the kit is made of the pages those commands make (Users, Roles, the audit log, crud pages) rather than
    /// copies of them. Each is an <c>izzy</c> command line without <c>izzy</c>, such as <c>add page users --mode pages</c>.
    /// </summary>
    public IReadOnlyList<KitStep> Steps { get; init; } = [];

    /// <summary>
    /// A kit's own files that win over what its steps make, by path in the app (Notifications/NotificationTypes.cs):
    /// the step writes its file and its inserts as it would, then the kit's copy takes its place. For a file a step
    /// makes as a sample for the developer to replace, such as the notification kinds.
    /// </summary>
    public IReadOnlyList<string> Replaces { get; init; } = [];

    /// <summary>What the item does for accessibility, one point each, for its docs page.</summary>
    public IReadOnlyList<string> Accessibility { get; init; } = [];

    /// <summary>
    /// What the app needs before the item can be added, one each, such as Individual accounts: its template page
    /// and <c>izzy show</c> list them, and the CLI refuses without them.
    /// </summary>
    public IReadOnlyList<string> Requires { get; init; } = [];

    /// <summary>What to know before and after adding it, one each: what it changes, what to run, what's left to you.</summary>
    public IReadOnlyList<string> Considerations { get; init; } = [];

    /// <summary>
    /// The settings its docs page previews, each a switch: every combination of their options is a preview.
    /// Generation ignores them.
    /// </summary>
    public IReadOnlyList<VariationSpec> Variations { get; init; } = [];

    /// <summary>Settings every preview uses, such as a heading level that fits the docs page. Generation ignores them.</summary>
    public IReadOnlyDictionary<string, string> PreviewSettings { get; init; } = new Dictionary<string, string>();

    /// <summary>Reads a manifest from the text of an <c>izzy.json</c>.</summary>
    public static ItemManifest Parse(string json)
    {
        var root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })
            as JsonObject ?? throw new GenerationException("izzy.json must hold a JSON object.");

        var schema = root["parameters"] as JsonObject ?? new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() };
        return new ItemManifest
        {
            Id = Required(root, "id"),
            Name = Required(root, "name"),
            Kind = ParseEnum<ItemKind>(Required(root, "kind"), "kind"),
            Tags = (root["tags"] as JsonArray)?.Select(t => Text(t, "tags")).ToList() ?? [],
            Tier = root["tier"] is { } tier ? ParseEnum<ItemTier>((string)tier!, "tier") : ItemTier.Free,
            Summary = (string?)root["summary"],
            Keywords = (root["keywords"] as JsonArray)?.Select(k => Text(k, "keywords")).ToList() ?? [],
            Writes = (root["writes"] as JsonArray)?.Select(c => (string)c!).ToList() ?? [],
            ProFiles = (root["proFiles"] as JsonArray)?.Select(c => Text(c, "proFiles")).ToList() ?? [],
            Components = (root["components"] as JsonArray)?.Select(c => (string)c!).ToList() ?? [],
            Roles = ParseRoles(root),
            Modes = (root["modes"] as JsonObject)?.ToDictionary(p => p.Key, p => (string)p.Value!) ?? new Dictionary<string, string>(),
            ModesNote = (string?)root["modesNote"],
            Screens = (root["screens"] as JsonArray)?.Select(s => new ItemScreen((string)s!["file"]!, (string)s["caption"]!, (string)s["alt"]!, (bool?)s["phone"] ?? false)).ToList() ?? [],
            SampleUser = root["sampleUser"] is JsonObject user
                ? new SampleUser(Required(user, "name"), Required(user, "email"), Required(user, "password"), (string?)user["signIn"] ?? "/Account/Login") : null,
            Schema = schema,
            Parameters = ItemParameter.FromSchema(schema),
            Computed = (root["computed"] as JsonObject)?.ToDictionary(p => p.Key, p => (string)p.Value!) ?? new Dictionary<string, string>(),
            Exclude = (root["exclude"] as JsonArray)?.Select(e => new ExcludeRule(
                Required(e!.AsObject(), "if"),
                (e["paths"] as JsonArray)?.Select(p => (string)p!).ToList() ?? [])).ToList() ?? [],
            Packages = (root["packages"] as JsonArray)?.Select(p => new PackageSpec(
                Required(p!.AsObject(), "id"), Required(p.AsObject(), "version"), (string?)p["if"]) { Project = (string?)p["project"] ?? "" }).ToList() ?? [],
            Inserts = (root["inserts"] as JsonArray)?.Select(i => InsertSpec.Parse(i!.AsObject())).ToList() is { } inserts
                ? inserts.Count(i => i.Place) <= 1 || inserts.Where(i => i.Place).All(i => i.If is not null)
                    ? inserts : throw new GenerationException("Only one insert can be the item's place, unless each place has an \"if\".")
                : [],
            Rename = (root["rename"] as JsonArray)?.Select(r => new RenameRule(
                Required(r!.AsObject(), "if"),
                (r["paths"] as JsonObject)?.ToDictionary(p => p.Key, p => (string)p.Value!) ?? new Dictionary<string, string>())).ToList() ?? [],
            Server = (root["server"] as JsonArray)?.Select(p => (string)p!).ToList() ?? [],
            Restore = (string?)root["restore"],
            Base = root["base"] is JsonObject b ? new BaseSpec(
                Required(b, "item"),
                (b["fixed"] as JsonObject)?.ToDictionary(p => p.Key, p => Text(p.Value, $"base.fixed.{p.Key}")) ?? new Dictionary<string, string>(),
                (b["defaults"] as JsonObject)?.ToDictionary(p => p.Key, p => Text(p.Value, $"base.defaults.{p.Key}")) ?? new Dictionary<string, string>()) : null,
            Steps = (root["steps"] as JsonArray)?.Select(t => new KitStep((string?)t!["if"], Required(t.AsObject(), "run"))).ToList() ?? [],
            Replaces = (root["replaces"] as JsonArray)?.Select(r => Text(r, "replaces")).ToList() ?? [],
            Found = (root["found"] as JsonObject)?.ToDictionary(p => p.Key, p => new FoundSpec(
                Required(p.Value!.AsObject(), "file"), Required(p.Value.AsObject(), "pattern"))) ?? new Dictionary<string, FoundSpec>(),
            Checks = (root["checks"] as JsonArray)?.Select(c => new CheckSpec(
                (string?)c!["if"], Required(c.AsObject(), "file"), Required(c.AsObject(), "pattern"), Required(c.AsObject(), "message"))).ToList() ?? [],
            Needs = (root["needs"] as JsonArray)?.Select(n => new NeedSpec(
                (string?)n!["if"], Required(n.AsObject(), "version"), Required(n.AsObject(), "message"))).ToList() ?? [],
            Accessibility = (root["accessibility"] as JsonArray)?.Select(a => Text(a, "accessibility")).ToList() ?? [],
            Requires = (root["requires"] as JsonArray)?.Select(a => Text(a, "requires")).ToList() ?? [],
            Considerations = (root["considerations"] as JsonArray)?.Select(a => Text(a, "considerations")).ToList() ?? [],
            Variations = (root["variations"] as JsonArray)?.Select(v => VariationSpec.Parse(v!.AsObject())).ToList() ?? [],
            PreviewSettings = (root["preview"] as JsonObject)?.ToDictionary(p => p.Key, p => Text(p.Value, $"preview.{p.Key}")) ?? new Dictionary<string, string>(),
        };
    }

    // A value that must be text, such as a preview setting ("2", not 2).
    // "roles": { "SectionHeader": "The section's eyebrow, heading and lead" }, each a component the item lists.
    static List<ComponentRole> ParseRoles(JsonObject root)
    {
        if (root["roles"] is not JsonObject roles) return [];
        var components = (root["components"] as JsonArray)?.Select(c => (string?)c).ToHashSet() ?? [];
        return roles.Select(p => components.Contains(p.Key)
            ? new ComponentRole(p.Key, Text(p.Value, $"roles.{p.Key}"))
            : throw new GenerationException($"izzy.json \"roles\" names {p.Key}, which \"components\" doesn't list.")).ToList();
    }

    internal static string Text(JsonNode? node, string name) =>
        node is JsonValue value && value.TryGetValue<string>(out var text)
            ? text
            : throw new GenerationException($"izzy.json \"{name}\" must be text in quotes.");

    internal static string Required(JsonObject o, string name) =>
        (string?)o[name] is { Length: > 0 } value ? value : throw new GenerationException($"izzy.json needs \"{name}\".");

    static T ParseEnum<T>(string value, string name) where T : struct, Enum =>
        Enum.TryParse<T>(value, ignoreCase: true, out var result)
            ? result
            : throw new GenerationException($"izzy.json \"{name}\" is \"{value}\"; expected one of {string.Join(", ", Enum.GetNames<T>().Select(n => n.ToLowerInvariant()))}.");
}

/// <summary>What an item creates.</summary>
public enum ItemKind
{
    /// <summary>A whole project.</summary>
    Starter,
    /// <summary>A whole app for a purpose, such as an admin console: a starter made over another (<see cref="ItemManifest.Base"/>).</summary>
    Kit,
    /// <summary>A page in an existing project.</summary>
    Page,
    /// <summary>
    /// A new page with an empty arrangement to build in: the page item with another body
    /// (<see cref="ItemManifest.Base"/>), so it takes the settings of <c>izzy add page</c>.
    /// </summary>
    Layout,
    /// <summary>A part of a page.</summary>
    Block,
    /// <summary>A part of a page wired to data or services.</summary>
    Section,
    /// <summary>
    /// A service of the app, set up by its own command's group (<c>izzy email add smtp</c>), which uses the item's files:
    /// not listed, and not added by id.
    /// </summary>
    Service,
    /// <summary>IzzyBlazor's own setup, which <c>izzy init</c> runs: not listed, and not added by id.</summary>
    Setup,
}

/// <summary>What kinds of item do.</summary>
public static class ItemKinds
{
    /// <summary>Whether it makes a new project (<c>izzy new</c>, <c>dotnet new</c>) rather than going into one.</summary>
    public static bool MakesProject(this ItemKind kind) => kind is ItemKind.Starter or ItemKind.Kit;

    /// <summary>
    /// The command that makes a project from a starter or a kit: <c>izzy new starter sidebar</c>,
    /// <c>izzy new kit crm</c>. The kind is part of it, so a short id such as <c>sidebar</c> can't be taken
    /// for a component.
    /// </summary>
    public static string NewCommand(this ItemManifest manifest) => $"izzy new {manifest.Kind.ToString().ToLowerInvariant()} {manifest.Id}";

    /// <summary>
    /// The command that adds an item to a project: <c>izzy add block hero</c>, the kind and then the id, so a
    /// block and a component may share a name. The crud page is named alone and takes a model.
    /// </summary>
    public static string AddCommand(this ItemManifest manifest) =>
        manifest.Id switch
        {
            "crud" => "izzy add crud <Model>",
            "email" => "izzy email add smtp",
            "users" => "izzy add page users",
            "page" => "izzy add page --name <Name>",
            "razor" => "izzy add razor --name <Name>",
            _ when manifest.Kind == ItemKind.Layout => $"izzy add layout {manifest.Id} --name <Name>",
            _ => $"izzy add {manifest.Kind.ToString().ToLowerInvariant()} {manifest.Id}",
        };

    /// <summary>An item its own command names with no kind before it: <c>izzy add crud</c>, <c>izzy add page</c>, <c>izzy add razor</c>.</summary>
    public static bool NamedAlone(this ItemManifest manifest) => manifest.Id is "crud" or "page" or "razor";

    /// <summary>
    /// A block or page template the docs site previews live (<c>/templates/{blocks|pages}/{id}</c>, a picture taken from
    /// its first preview). A page shown by screenshots of an app instead (<see cref="ItemManifest.Screens"/>: the Users
    /// page, which reads Identity's accounts) and one named alone are not.
    /// </summary>
    public static bool Previewed(this ItemManifest manifest) =>
        manifest.Kind == ItemKind.Block || manifest.Kind == ItemKind.Page && !manifest.NamedAlone() && manifest.Screens.Count == 0;
}

/// <summary>The item a kit is made over.</summary>
/// <param name="Item">Its id, such as <c>blazor</c>.</param>
/// <param name="Fixed">Its settings the kit fixes, by name, as text: they aren't the kit's settings.</param>
/// <param name="Defaults">Its settings the kit gives other defaults, such as a denser preset.</param>
public sealed record BaseSpec(string Item, IReadOnlyDictionary<string, string> Fixed, IReadOnlyDictionary<string, string> Defaults);

/// <summary>Who can generate an item.</summary>
public enum ItemTier
{
    /// <summary>Anyone; runs in the CLI.</summary>
    Free,
    /// <summary>
    /// A free IzzyBlazor account; runs in the CLI. The manifest is in the public catalog and the item's
    /// files are in the private one, which an account brings.
    /// </summary>
    Account,
    /// <summary>
    /// IzzyBlazor Pro; runs in the CLI. Its files are only in Pro's copy of the private catalog; its manifest is
    /// in the public catalog (a Pro page template, such as the audit log) or beside its files (a Pro kit).
    /// </summary>
    Pro,
}

/// <summary>A command a kit runs over the new app after making it.</summary>
/// <param name="If">A condition expression over the settings; run only when it holds. Null always.</param>
/// <param name="Run">The command line without <c>izzy</c>, such as <c>add page roles</c>.</param>
public sealed record KitStep(string? If, string Run);

/// <summary>Files left out when <see cref="If"/> holds.</summary>
/// <param name="If">A condition expression over the settings.</param>
/// <param name="Paths">Globs over paths in the item's <c>files</c> folder: <c>*</c> within a folder, <c>**</c> across folders.</param>
public sealed record ExcludeRule(string If, IReadOnlyList<string> Paths);

/// <summary>
/// Something a file in the project may hold: true for conditions when the pattern matches (outside Razor comments),
/// and a token of the same name with the text of the pattern's first group, or empty. False, and empty, when there's
/// no file, or when the item goes at a line that was given (<see cref="Placement"/>), which nothing moves.
/// </summary>
/// <param name="File">The file, relative to the project folder; tokens allowed.</param>
/// <param name="Pattern">A regular expression, matched anywhere in the file.</param>
public sealed record FoundSpec(string File, string Pattern);

/// <summary>A warning when a file in the project matches a pattern, such as a page that already has an h1.</summary>
/// <param name="If">A condition expression; checked only when it holds. Null always.</param>
/// <param name="File">The file, relative to the project folder; tokens allowed.</param>
/// <param name="Pattern">A regular expression; a match anywhere in the file gives the warning.</param>
/// <param name="Message">The warning; tokens allowed.</param>
public sealed record CheckSpec(string? If, string File, string Pattern, string Message);

/// <summary>An IzzyBlazor version the item's markup relies on, for a warning in an app with an older one.</summary>
/// <param name="If">A condition expression; it's needed only when it holds. Null always.</param>
/// <param name="Version">The first IzzyBlazor version with what the markup relies on.</param>
/// <param name="Message">What an older version does, a sentence after the versions ("In an older version the heading is centered."); tokens allowed.</param>
public sealed record NeedSpec(string? If, string Version, string Message);

/// <summary>Paths moved when <see cref="If"/> holds.</summary>
/// <param name="If">A condition expression over the settings.</param>
/// <param name="Paths">From → to: a folder (ending in <c>/</c>) moves everything under it, a file moves itself; <c>./</c> is the project folder.</param>
public sealed record RenameRule(string If, IReadOnlyDictionary<string, string> Paths);

/// <summary>A NuGet package the item adds.</summary>
/// <param name="Id">The package id.</param>
/// <param name="Version">The version to reference.</param>
/// <param name="If">A condition expression; the package is added only when it holds. Null adds it always.</param>
public sealed record PackageSpec(string Id, string Version, string? If)
{
    /// <summary>The project it goes in, as a folder from the app's (a token such as <c>{{Client}}</c>); empty for the server project.</summary>
    public string Project { get; init; } = "";
}

/// <summary>
/// Text added to a file, beside the line that holds an anchor. Skipped when the file already holds the text, so
/// generating twice changes nothing; a file without the anchor gets a warning, not a guess.
/// </summary>
/// <param name="File">The file, relative to the project folder; tokens allowed.</param>
/// <param name="Anchor">Text a line holds, such as a marker comment (<c>@* izzy:nav *@</c>), or null with <paramref name="Pattern"/>.</param>
/// <param name="Pattern">A regular expression a line matches, when there's no marker to look for.</param>
/// <param name="Position">Whether the text goes before or after that line.</param>
/// <param name="Text">The text, with tokens; it takes the file's line endings. Empty with <see cref="TextFrom"/>.</param>
/// <param name="If">A condition expression; the insert happens only when it holds. Null always.</param>
public sealed record InsertSpec(string File, string? Anchor, string? Pattern, InsertPosition Position, string Text, string? If)
{
    /// <summary>
    /// Whether this is where the item itself goes on a page (<c>"place": true</c>), such as a block's tag; a
    /// <see cref="Placement"/> (the CLI's <c>--at</c>, an editor's cursor) moves it there. One per item, or
    /// several in the same file with an <c>if</c> each, such as a hero placed under the page's own heading.
    /// </summary>
    public bool Place { get; init; }

    /// <summary>
    /// A file in the item's <c>files</c> folder whose text is inserted instead of <see cref="Text"/>
    /// (<c>"textFrom": "EmptyState.razor"</c>), with its conditions and tokens applied as for any file;
    /// the file itself isn't written. Its name can hold tokens (<c>layouts/{{Layout}}.razor</c>): no file it could
    /// name is written. For a block: its whole source, put on the page each time it's added, its ids made unique
    /// there by <c>{{Slug}}</c> (<c>hero</c>, then <c>hero-2</c>).
    /// </summary>
    public string? TextFrom { get; init; }

    /// <summary>
    /// Text that means the insert is made already when the file holds it (<c>"unless": "\"Maintenance\""</c>),
    /// tokens allowed. For text people edit after it's added, such as a settings section: the file no longer
    /// holds the text as written, so only this says it's there.
    /// </summary>
    public string? Unless { get; init; }

    internal static InsertSpec Parse(JsonObject o)
    {
        var anchor = (string?)o["anchor"];
        var pattern = (string?)o["pattern"];
        var position = (string?)o["position"] ?? "before";
        var text = (string?)o["text"];
        var textFrom = (string?)o["textFrom"];
        if (text is null == textFrom is null) throw new GenerationException("An insert needs \"text\" or \"textFrom\", not both.");
        if (position == "end")
        {
            if (anchor is not null || pattern is not null) throw new GenerationException("An insert at the end takes no \"anchor\" or \"pattern\".");
        }
        else if (anchor is null == pattern is null) throw new GenerationException("An insert needs \"anchor\" or \"pattern\", not both.");
        return new InsertSpec(
            ItemManifest.Required(o, "file"), anchor, pattern,
            position switch
            {
                "before" => InsertPosition.Before,
                "after" => InsertPosition.After,
                "end" => InsertPosition.End,
                "replace" => InsertPosition.Replace,
                _ => throw new GenerationException($"An insert's \"position\" is before, after, end or replace, not \"{position}\"."),
            },
            text ?? "", (string?)o["if"]) { Place = (bool?)o["place"] ?? false, TextFrom = textFrom, Unless = (string?)o["unless"] };
    }
}

/// <summary>Where inserted text goes, next to the anchor's line.</summary>
public enum InsertPosition
{
    /// <summary>On the lines above it.</summary>
    Before,
    /// <summary>On the lines below it.</summary>
    After,
    /// <summary>At the end of the file, with no anchor: a section added below a page's others.</summary>
    End,

    /// <summary>In place of the anchor or the pattern's match, on the first line holding it; a line left blank goes too.</summary>
    Replace,
}

/// <summary>A switch on an item's docs page: a setting and the values it's previewed with.</summary>
/// <param name="Key">The switch's name in the address, such as <c>layout</c>.</param>
/// <param name="Label">Its label, such as "Layout".</param>
/// <param name="Setting">The setting it sets.</param>
/// <param name="Options">Each option's label and the setting's value; the first is shown first.</param>
public sealed record VariationSpec(string Key, string Label, string Setting, IReadOnlyList<VariationOption> Options)
{
    internal static VariationSpec Parse(JsonObject o) => new(
        ItemManifest.Required(o, "key"),
        ItemManifest.Required(o, "label"),
        ItemManifest.Required(o, "setting"),
        (o["options"] as JsonObject is { Count: > 0 } options
            ? options.Select(p => new VariationOption(p.Key, ItemManifest.Text(p.Value, $"options.{p.Key}"))).ToList()
            : throw new GenerationException($"izzy.json: the variation \"{(string?)o["key"]}\" needs \"options\", at least one.")));
}

/// <summary>One option of a <see cref="VariationSpec"/>.</summary>
/// <param name="Label">What the switch shows, such as "Split".</param>
/// <param name="Value">The setting's value, such as <c>Split</c>, or empty text to leave a part out.</param>
public sealed record VariationOption(string Label, string Value)
{
    /// <summary>The option in the address, such as <c>split</c>.</summary>
    public string Slug => Label.ToLowerInvariant().Replace(' ', '-');
}

/// <summary>A screenshot of a starter, a kit or what an item makes: its file name without the extension, a short caption, what it shows, and whether it was taken at a phone's width.</summary>
public sealed record ItemScreen(string File, string Caption, string Alt, bool Phone = false);

/// <summary>What one component does in an item: its name and one short line.</summary>
public sealed record ComponentRole(string Component, string Role);

/// <summary>
/// The account an app's sample data makes, to log in as. <paramref name="Email"/> and <paramref name="Password"/> may
/// name the app's settings in braces (<c>jamie@{Seed:Domain}</c>), read from appsettings.Development.json, then appsettings.json.
/// </summary>
/// <param name="Name">Who it is, as the app shows them, such as Jamie Davis.</param>
/// <param name="Email">The email address it logs in with.</param>
/// <param name="Password">Its password.</param>
/// <param name="SignIn">The app's login page, ASP.NET Core Identity's by default.</param>
public sealed record SampleUser(string Name, string Email, string Password, string SignIn);
