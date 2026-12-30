using IzzyBlazor.Generation;

namespace IzzyBlazor.Site.Services;

/// <summary>
/// A block or a page template in the catalog (<c>catalog/&lt;id&gt;/izzy.json</c>), for the Templates gallery: both are
/// previewed and pictured alike. A page owns its route (access denied, legal, maintenance); a block goes on a page.
/// </summary>
public sealed record Block(ItemDefinition Definition)
{
    /// <summary>The manifest.</summary>
    public ItemManifest Manifest => Definition.Manifest;

    /// <summary>The id, as in <c>izzy add block hero</c> and <c>/templates/blocks/hero</c>.</summary>
    public string Id => IsBlank ? "blank" : Manifest.Id;

    /// <summary>The name, such as "Hero".</summary>
    public string Name => IsBlank ? "Blank page" : Manifest.Name;

    /// <summary>A page template, which owns its route, rather than a block.</summary>
    public bool IsPage => Manifest.Kind == ItemKind.Page && !IsBlank;

    /// <summary>A page layout: a new page with an empty arrangement to build in, listed apart from the templates (<see cref="BlockCatalog.Layouts"/>).</summary>
    public bool IsLayout => Manifest.Kind == ItemKind.Layout || IsBlank;

    /// <summary>The page <c>izzy add page --name</c> makes, the first page layout. It has no preview or pictures: it is a title on an empty page.</summary>
    public bool IsBlank => Manifest.Id == "page";

    /// <summary>The group a page layout is listed under, such as Records.</summary>
    public string LayoutGroup => Manifest.Tags.FirstOrDefault() ?? "";

    /// <summary>The command that makes a page from this layout.</summary>
    public string LayoutCommand(string name) => $"izzy add {(IsBlank ? "page" : $"layout {Id}")} --name {name} --nav";

    /// <summary>What it's for, such as Marketing.</summary>
    public IReadOnlyList<string> Tags => Manifest.Tags;

    /// <summary>Free to use, with or without an account; Pro ones are generated on IzzyBlazor's server.</summary>
    public bool Free => Manifest.Tier != ItemTier.Pro;

    /// <summary>Comes with a free IzzyBlazor account: its template isn't in the CLI or the site.</summary>
    public bool Account => Manifest.Tier == ItemTier.Account;

    /// <summary>Its page.</summary>
    public string Href => $"templates/{(IsLayout ? "layouts" : IsPage ? "pages" : "blocks")}/{Id}";

    /// <summary>Its name as a C# identifier, for its previews' folder and namespace, such as <c>FeatureGrid</c>.</summary>
    public string TypeName => BlockCatalog.Identifier(Name.Replace(" ", ""));

    /// <summary>The picture on its card, a render of its first preview (<c>wwwroot/img/blocks</c>, taken by the site tests' BlockPictureTests).</summary>
    public string Picture => $"img/blocks/{Id}.webp";

    /// <summary>The same picture in the dark scheme (<c>img/blocks/{id}-dark.webp</c>).</summary>
    public string PictureDark => $"img/blocks/{Id}-dark.webp";

    /// <summary>The picture at twice the pixels, for high-density displays (<c>img/blocks/{id}-2x.webp</c>).</summary>
    public string Picture2x => $"img/blocks/{Id}-2x.webp";

    /// <summary>The dark picture at twice the pixels (<c>img/blocks/{id}-dark-2x.webp</c>).</summary>
    public string PictureDark2x => $"img/blocks/{Id}-dark-2x.webp";

    /// <summary>
    /// A free block's Pro layouts (<c>"x-tiers"</c> on its Layout setting), such as faq's Split. Their templates are
    /// only in the private catalog, so the site has only their screens (<see cref="Screens"/>).
    /// </summary>
    public IReadOnlyList<string> ProLayouts => Free
        ? Manifest.Parameters.FirstOrDefault(p => p.Name == "Layout")?.ProChoices ?? []
        : [];

    /// <summary>A layout's slug in the frame's address and its screens' names, such as <c>split</c>.</summary>
    public static string LayoutSlug(string layout) => layout.ToLowerInvariant().Replace(' ', '-');

    /// <summary>
    /// A page a free block writes besides the block itself, by its default name, such as cookies' settings page
    /// (<c>Cookies</c>), or null. Its screens follow the layouts' (<see cref="ScreenLayouts"/>), from its own preview.
    /// </summary>
    public string? ExtraPage => Free
        ? Manifest.Writes.Skip(1).Where(w => w.EndsWith(".razor", StringComparison.Ordinal) && w.Contains("/Pages/", StringComparison.Ordinal))
            .Select(Path.GetFileNameWithoutExtension).FirstOrDefault()
        : null;

    /// <summary>Where its screens are (<see cref="Screens"/>), such as <c>img/blocks/faq</c>.</summary>
    public string ScreenFolder => $"img/blocks/{Id}";

    /// <summary>
    /// Its layouts as its screens show them: its first preview's (null when it has no Layout setting), then each other one,
    /// Pro ones marked, with the name its screens' files take (<c>split</c>; <c>preview</c> with no Layout setting),
    /// then the page it writes, if any (<see cref="ExtraPage"/>, <c>page</c>).
    /// </summary>
    public IReadOnlyList<(string? Layout, string Slug, bool Pro, bool Page)> ScreenLayouts
    {
        get
        {
            var setting = Manifest.Parameters.FirstOrDefault(p => p.Name == "Layout");
            // The first preview's layout: the Layout variation's first option, which the hero has as Split though the
            // setting's default is Centered; with no such variation, the default.
            var layout = Manifest.Variations.FirstOrDefault(v => v.Setting == "Layout")?.Options.First().Value
                ?? (setting?.Default is { Length: > 0 } d ? d : null);
            return
            [
                (layout, layout is null ? "preview" : LayoutSlug(layout), ProLayouts.Contains(layout ?? ""), false),
                .. (setting?.Choices ?? []).Where(c => c != layout).Select(c => ((string?)c, LayoutSlug(c), ProLayouts.Contains(c), false)),
                .. ExtraPage is { } page ? [((string?)page, "page", false, true)] : Array.Empty<(string?, string, bool, bool)>(),
            ];
        }
    }

    /// <summary>The address of a screen's preview, such as <c>frame/blocks/faq?layout=split</c>.</summary>
    public string FrameAddress(string slug, bool pro, bool page) =>
        $"frame/blocks/{Id}{(page ? "?page=1" : slug != ScreenLayouts[0].Slug ? "?layout=" + slug : "")}";

    /// <summary>
    /// Its screens, as a page or an app template has them (TemplateScreens): each layout at a desktop's width, then each
    /// at a phone's, taken by BlockPictureTests from its previews (a Pro layout's from a build with the private catalog).
    /// </summary>
    public IReadOnlyList<TemplateScreen> Screens =>
        [
            .. ScreenLayouts.Select(l => new TemplateScreen(l.Slug, Caption(l.Layout, l.Page, phone: false), Alt(l.Layout, l.Page, phone: false), Pro: l.Pro)),
            .. ScreenLayouts.Select(l => new TemplateScreen($"phone-{l.Slug}", Caption(l.Layout, l.Page, phone: true), Alt(l.Layout, l.Page, phone: true), Phone: true, Pro: l.Pro)),
        ];

    // "Split layout", "Split layout on a phone"; with no Layout setting, "At a desktop's width" and "On a phone".
    private static string Caption(string? layout, bool page, bool phone) =>
        page ? $"The {layout} page{(phone ? " on a phone" : "")}" : layout is null ? (phone ? "On a phone" : "At a desktop's width") : $"{layout} layout{(phone ? " on a phone" : "")}";

    private string Alt(string? layout, bool page, bool phone) => page
        ? $"The {Name} block's {layout} page at a {(phone ? "phone" : "desktop")}'s width"
        : $"The {Name}{(IsLayout ? " page layout" : IsPage || Name.EndsWith(" page", StringComparison.OrdinalIgnoreCase) ? "" : " block")}{(layout is null ? "" : $"'s {layout} layout")} at a {(phone ? "phone" : "desktop")}'s width";
}

/// <summary>
/// One preview of a block: an option picked for each of its variations (<see cref="ItemManifest.Variations"/>).
/// </summary>
public sealed record BlockVariant(Block Block, IReadOnlyList<VariationOption> Picks)
{
    /// <summary>The generated component's name, such as <c>Hero_split_screenshot_pill_off</c>: letters, digits and underscores.</summary>
    public string ComponentName => string.Join('_', Picks.Select(p => BlockCatalog.Identifier(p.Slug)).Prepend(Block.TypeName));

    /// <summary>The settings it's generated with: the variations' values over the preview's own.</summary>
    public Dictionary<string, string> Settings(bool preview)
    {
        var settings = preview ? new Dictionary<string, string>(Block.Manifest.PreviewSettings) : [];
        for (var i = 0; i < Picks.Count; i++)
        {
            settings[Block.Manifest.Variations[i].Setting] = Picks[i].Value;
        }
        return settings;
    }

    /// <summary>The address's query for it, such as <c>layout=split&amp;media=image</c>.</summary>
    public string Query => string.Join('&', Block.Manifest.Variations.Select((v, i) => $"{v.Key}={Picks[i].Slug}"));
}

/// <summary>
/// The blocks, read from the catalog copied beside the site (<c>catalog/</c> in its output): their
/// manifests, since an account block's template is in the private catalog and never in the site. Each
/// block's previews are the code <c>izzy add</c> writes, generated into <c>Blocks/Previews</c>
/// (<see cref="PreviewFiles"/>) by a test that runs where the private catalog is.
/// </summary>
public sealed class BlockCatalog
{
    /// <summary>Where the generated previews live in the site's source, and their namespace below the site's.</summary>
    public const string PreviewFolder = "Blocks/Previews";

    /// <summary>
    /// Where the Pro layouts' previews are generated, for their pictures: ignored by git and Docker, so the Pro
    /// markup is compiled only into a local build that has the private catalog, never published.
    /// </summary>
    public const string ProPreviewFolder = "Blocks/ProPreviews";

    private readonly Dictionary<string, Block> _byId;

    /// <summary>
    /// Reads every block under <paramref name="catalogRoot"/>, with its template files from
    /// <paramref name="privateRoot"/> when given (the tests that generate the previews).
    /// </summary>
    public BlockCatalog(string catalogRoot, string? privateRoot = null)
    {
        _byId = Directory.Exists(catalogRoot)
            ? Catalog.Load(catalogRoot, privateRoot).Items.Values
                .Where(d => d.Manifest.Previewed() || d.Manifest.Kind == ItemKind.Layout || d.Manifest.Id == "page")
                .Select(d => new Block(d))
                .ToDictionary(b => b.Id, StringComparer.OrdinalIgnoreCase)
            : [];
        All = _byId.Values.Where(b => !b.IsLayout).OrderBy(b => b.Name, StringComparer.OrdinalIgnoreCase).ToList();
        Layouts = _byId.Values.Where(b => b.IsLayout).OrderByDescending(b => b.IsBlank).ThenBy(b => Array.IndexOf(LayoutGroups, b.LayoutGroup)).ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Every block and page template, A to Z.</summary>
    public IReadOnlyList<Block> All { get; }

    // The page layouts' groups (each one's first tag), in the order the site lists them.
    private static readonly string[] LayoutGroups = ["Dashboards", "Records", "Settings", "Browsing"];

    /// <summary>The page layouts, the blank page first, then by group and A to Z: not templates, since a page made from one is yours to fill in.</summary>
    public IReadOnlyList<Block> Layouts { get; }

    /// <summary>The blocks, A to Z.</summary>
    public IEnumerable<Block> Blocks => All.Where(b => !b.IsPage);

    /// <summary>The page templates, A to Z.</summary>
    public IEnumerable<Block> Pages => All.Where(b => b.IsPage);

    /// <summary>How many blocks a free account adds, for the copy that counts them.</summary>
    public int FreeBlocks => Blocks.Count(b => b.Account);

    /// <summary>How many page templates a free account adds.</summary>
    public int FreePages => Pages.Count(b => b.Account);

    /// <summary>How many page layouts a free account adds, besides the blank page.</summary>
    public int FreeLayouts => Layouts.Count(b => b.Account && !b.IsBlank);

    /// <summary>A block by its id, or null.</summary>
    public Block? ById(string id) => _byId.GetValueOrDefault(id);

    /// <summary>Text as a C# identifier: anything but letters, digits and underscores becomes an underscore.</summary>
    public static string Identifier(string text)
    {
        var name = new string(text.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_').ToArray());
        return name.Length == 0 || char.IsAsciiDigit(name[0]) ? "_" + name : name;
    }

    /// <summary>The blocks that use a component, by its name, such as <c>BrowserFrame</c>.</summary>
    public IEnumerable<Block> Using(string component) => All.Where(b => b.Manifest.Components.Contains(component));

    /// <summary>The variant a query picks: each variation's option by its slug, else its first.</summary>
    public static BlockVariant Variant(Block block, Func<string, string?> query) =>
        new(block, block.Manifest.Variations
            .Select(v => v.Options.FirstOrDefault(o => o.Slug == query(v.Key)) ?? v.Options[0])
            .ToList());

    /// <summary>Every variant: each combination of the variations' options.</summary>
    public static IEnumerable<BlockVariant> Variants(Block block)
    {
        IEnumerable<IReadOnlyList<VariationOption>> combos = [[]];
        foreach (var variation in block.Manifest.Variations)
        {
            combos = combos.SelectMany(c => variation.Options.Select(o => (IReadOnlyList<VariationOption>)[.. c, o]));
        }
        return combos.Select(c => new BlockVariant(block, c));
    }

    /// <summary>
    /// The code files <c>izzy add</c> writes with the default settings (Razor, then C#), generated from the
    /// template: what the manifest's <c>writes</c> must list. Needs the block's files.
    /// </summary>
    public static IReadOnlyList<string> GeneratedWrites(Block block)
    {
        var changes = Generator.Generate(block.Definition, new Dictionary<string, string>(), ProjectInfo.ForNewProject("MyApp"));
        return changes.Creates.Where(c => c.Path.EndsWith(".razor", StringComparison.Ordinal))
            .Concat(changes.Creates.Where(c => c.Path.EndsWith(".cs", StringComparison.Ordinal)))
            .Select(c => c.Path).ToList();
    }

    /// <summary>The page <c>izzy add layout</c> writes for a name, from its template: what its preview is made from.</summary>
    public static string LayoutPage(Block layout, string name, string title)
    {
        var project = ProjectInfo.ForNewProject("MyApp") with
        {
            Facts = new Dictionary<string, object> { ["Routed"] = true, ["AddNav"] = false, ["NavIcons"] = false, ["HasLayout"] = false, ["SaysRenderMode"] = false, ["HasAccess"] = false, ["HasRouteParameters"] = false, ["RouteParameters"] = new List<IReadOnlyDictionary<string, object>>() },
            Tokens = new Dictionary<string, string> { ["File"] = $"~/Components/Pages/{name}.razor" },
        };
        return Generator.Generate(layout.Definition, new Dictionary<string, string> { ["Name"] = name, ["Title"] = title, ["Route"] = name.ToLowerInvariant() }, project)
            .Creates.Single(c => c.Path.EndsWith(".razor", StringComparison.Ordinal)).Text!.ReplaceLineEndings("\n");
    }

    // A recipe's markup, as izzy add --at puts it on a page: generated onto an empty one.
    static string Recipe(Block block, IReadOnlyDictionary<string, string> settings)
    {
        const string page = "Page.razor";
        var project = ProjectInfo.ForNewProject("MyApp") with { ReadFile = path => path == page ? "" : null };
        var changes = Generator.Generate(block.Definition, settings, project, new IzzyBlazor.Generation.Placement(page, 1));
        return changes.Inserts.Single(i => i.Path == page).Text;
    }

    /// <summary>The files <c>izzy add</c> writes besides the markup it puts on a page, such as cookies' <c>Consent.cs</c>: its code files, with the default names.</summary>
    public static IReadOnlyList<string> Writes(Block block) => block.Manifest.Writes;

    /// <summary>
    /// The generated preview components, by path under the site: each variant's Razor, named for it, with
    /// the preview settings; and the block's own wwwroot files (its placeholder images). None for a Pro
    /// block: its template never reaches the site's source, so its page shows its picture. Needs the
    /// block's files (a catalog read with its private root).
    /// </summary>
    public static IEnumerable<(string Path, byte[] Content)> PreviewFiles(Block block)
    {
        if (!block.Free)
        {
            yield break;
        }

        // A layout's preview is its page without the route and the browser's title, which would be the site's own.
        if (block.IsLayout)
        {
            var name = Variants(block).Single().ComponentName;
            var page = LayoutPage(block, name, block.Name);
            var injects = string.Concat(page.Split('\n').Where(l => l.StartsWith("@inject ", StringComparison.Ordinal)).Select(l => l + "\n"));
            yield return ($"{PreviewFolder}/{block.TypeName}/{name}.razor", System.Text.Encoding.UTF8.GetBytes(
                $"@* Generated from catalog/{block.Manifest.Id} by BlockPreviewTests: don't edit. *@\n" + injects + page[page.IndexOf("<Container ", StringComparison.Ordinal)..]));
            yield break;
        }

        foreach (var variant in Variants(block))
        {
            var settings = variant.Settings(preview: true);
            if (block.Manifest.Parameters.Any(p => p.Name == "Name")) settings["Name"] = variant.ComponentName;
            var changes = Generator.Generate(block.Definition, settings, ProjectInfo.ForNewProject("MyApp"));
            var razor = changes.Creates.FirstOrDefault(c => c.Path.EndsWith(".razor", StringComparison.Ordinal))?.Text ?? Recipe(block, settings);
            var text = $"@* Generated from catalog/{block.Id} by BlockPreviewTests: don't edit. *@\n" + razor.Replace("\r\n", "\n");
            yield return ($"{PreviewFolder}/{block.TypeName}/{variant.ComponentName}.razor", System.Text.Encoding.UTF8.GetBytes(text));
        }
        // The page it writes besides, with the default variant: in the previews' namespace, with the code it uses
        // (cookies' Consent.cs), so it builds in the site.
        if (block.ExtraPage is not null)
        {
            var settings = Variants(block).First().Settings(preview: true);
            if (block.Manifest.Parameters.Any(p => p.Name == "Name")) settings["Name"] = Variants(block).First().ComponentName;
            settings["PageName"] = PageComponentName(block);
            var project = ProjectInfo.ForNewProject("MyApp") with { RootNamespace = $"IzzyBlazor.Site.{PreviewFolder.Replace('/', '.')}.{block.TypeName}" };
            var changes = Generator.Generate(block.Definition, settings, project);
            var page = changes.Creates.Single(c => c.Path.EndsWith($"/{PageComponentName(block)}.razor", StringComparison.Ordinal));
            yield return ($"{PreviewFolder}/{block.TypeName}/{PageComponentName(block)}.razor",
                System.Text.Encoding.UTF8.GetBytes($"@* Generated from catalog/{block.Id} by BlockPreviewTests: don't edit. *@\n" + page.Text!.Replace("\r\n", "\n")));
            foreach (var code in changes.Creates.Where(c => c.Path.EndsWith(".cs", StringComparison.Ordinal)))
            {
                yield return ($"{PreviewFolder}/{block.TypeName}/{Path.GetFileName(code.Path)}",
                    System.Text.Encoding.UTF8.GetBytes($"// Generated from catalog/{block.Id} by BlockPreviewTests, for its page's preview: don't edit.\n" + code.Text!.Replace("\r\n", "\n")));
            }
        }
        foreach (var (path, content) in block.Definition.Files.Where(f => f.Key.StartsWith("wwwroot/", StringComparison.Ordinal)))
        {
            yield return (path, content);
        }
    }

    /// <summary>
    /// A free block's Pro layouts' previews, by path under the site (<see cref="ProPreviewFolder"/>): each layout with
    /// the preview settings and every variation at its first option, as the block's first preview. Needs the block's
    /// files and Pro (a catalog read with its private root).
    /// </summary>
    public static IEnumerable<(string Path, byte[] Content)> ProPreviewFiles(Block block)
    {
        foreach (var layout in block.ProLayouts)
        {
            var settings = Variants(block).First().Settings(preview: true);
            settings["Layout"] = layout;
            var changes = Generator.Generate(block.Definition, settings, ProjectInfo.ForNewProject("MyApp"));
            var razor = changes.Creates.FirstOrDefault(c => c.Path.EndsWith(".razor", StringComparison.Ordinal))?.Text ?? Recipe(block, settings);
            var text = $"@* Generated from the private catalog's {block.Id} by BlockPreviewTests, for its {layout} pictures: never committed. *@\n" + razor.Replace("\r\n", "\n");
            yield return ($"{ProPreviewFolder}/{block.TypeName}/{ProComponentName(block, layout)}.razor", System.Text.Encoding.UTF8.GetBytes(text));
        }
    }

    static string ProComponentName(Block block, string layout) => $"{block.TypeName}_{Identifier(Block.LayoutSlug(layout))}";

    /// <summary>A Pro layout's preview component, or null where it isn't built (anywhere but a local build with the private catalog).</summary>
    public static Type? ProPreviewType(Block block, string layout) =>
        typeof(BlockCatalog).Assembly.GetType($"IzzyBlazor.Site.{ProPreviewFolder.Replace('/', '.')}.{block.TypeName}.{ProComponentName(block, layout)}");

    /// <summary>The Pro layout an address picks with <c>layout=</c>, such as faq's Split for <c>layout=split</c>, or null.</summary>
    public static string? ProLayout(Block block, string? slug) =>
        slug is null ? null : block.ProLayouts.FirstOrDefault(l => Block.LayoutSlug(l) == slug);

    static string PageComponentName(Block block) => $"{block.TypeName}_Page";

    /// <summary>The preview of the page a block writes besides (<see cref="Block.ExtraPage"/>), or null.</summary>
    public static Type? PagePreviewType(Block block) =>
        block.ExtraPage is null ? null
            : typeof(BlockCatalog).Assembly.GetType($"IzzyBlazor.Site.{PreviewFolder.Replace('/', '.')}.{block.TypeName}.{PageComponentName(block)}");

    /// <summary>A variant's preview component, or null if it hasn't been generated.</summary>
    public static Type? PreviewType(BlockVariant variant) =>
        variant.Block.Free
            ? typeof(BlockCatalog).Assembly.GetType($"IzzyBlazor.Site.{PreviewFolder.Replace('/', '.')}.{variant.Block.TypeName}.{variant.ComponentName}")
            : null;
}
