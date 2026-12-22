using IzzyBlazor.Generation;

namespace IzzyBlazor.Site.Services;

/// <summary>A kind of template, in the gallery's order: a whole app down to a section.</summary>
public enum TemplateKind
{
    Starters,
    Kits,
    Pages,
    Blocks,
}

/// <summary>
/// One card in the Templates gallery and one link in its sidebar: a starter, a kit, a page template or a block
/// from the catalog, or a page template shown by screens (<see cref="ScreenedTemplate"/>), crud's two
/// configurations among them.
/// </summary>
public sealed record GalleryItem(
    TemplateKind Kind,
    string Id,
    string Name,
    string? Summary,
    IReadOnlyList<string> Tags,
    bool Pro,
    bool NoAccount,
    string Href,
    string Picture,
    string PictureDark);

/// <summary>
/// A page template shown by screenshots of an app with it rather than a live preview, because it reads the app's
/// accounts or database (the Users page, the audit log, the Roles pages) or is one of crud's configurations. Its page
/// is at <c>templates/pages/{Id}</c> like any page template's, and links to the article that says how it works.
/// </summary>
public sealed record ScreenedTemplate(
    string Id,
    string Name,
    string? Summary,
    bool Pro,
    bool NoAccount,
    string Command,
    string Folder,
    IReadOnlyList<TemplateScreen> Screens,
    string DocsHref,
    string DocsTitle,
    ItemManifest Manifest)
{
    /// <summary>Its page, in Templates.</summary>
    public string Href => $"templates/pages/{Id}";
}

/// <summary>
/// The Templates gallery (artifacts/izzyblazor-templates-design.md): every starter, app kit, page and block, by
/// kind, each with the tags it's filtered by. A kind is a heading; tags say what an item is for, several each,
/// so no heading holds one item.
/// </summary>
public sealed class TemplateGallery
{
    /// <summary>
    /// The gallery over the catalog's starters and kits (<paramref name="templates"/>), its blocks and page templates,
    /// crud's two configurations (<paramref name="crud"/>, its manifest; its Pages mode is Pro), and the page
    /// templates shown by screens (<paramref name="screened"/>: each manifest, and the article and its title that say
    /// how it works; Pro by its tier).
    /// </summary>
    public TemplateGallery(TemplateCatalog templates, BlockCatalog blocks, ItemManifest? crud,
        IEnumerable<(ItemManifest Manifest, string DocsHref, string DocsTitle)> screened)
    {
        List<ScreenedTemplate> shown = [];
        if (crud is not null)
        {
            // izzy add crud's two configurations, each with its own screens: the grid page at crud's own tier, and
            // the list, record and form pages, Pro. Captions lose the "Pages: " and "(Pro)" the shared list needs.
            static bool OfPages(TemplateScreen s) => s.Caption.Contains("(Pro)", StringComparison.Ordinal);
            static TemplateScreen Plain(TemplateScreen s) =>
                s with { Caption = s.Caption.Replace("Pages: ", "", StringComparison.Ordinal).Replace(" (Pro)", "", StringComparison.Ordinal) };
            var screens = crud.Screens.Select(s => new TemplateScreen(s.File, s.Caption, s.Alt, s.Phone)).ToList();
            shown.Add(new("crud-datagrid", "CRUD DataGrid",
                "One grid page that lists, adds, edits and deletes a model's records in a dialog, with izzy add crud.",
                crud.Tier == ItemTier.Pro, crud.Tier == ItemTier.Free, "izzy add crud Customer", "img/templates/crud",
                [.. screens.Where(s => !OfPages(s))], "tools/cli/crud-datagrid", "CRUD DataGrid", crud));
            shown.Add(new("crud-pages", "CRUD Pages",
                "A list with filters, a page for each record and a form page, for records with many fields.",
                true, false, "izzy add crud Customer --mode pages", "img/templates/crud",
                [.. screens.Where(OfPages).Select(Plain)], "tools/cli/crud-pages", "CRUD Pages", crud));
        }
        shown.AddRange(screened.Select(s => new ScreenedTemplate(s.Manifest.Id, s.Manifest.Name, s.Manifest.Summary,
            s.Manifest.Tier == ItemTier.Pro, s.Manifest.Tier == ItemTier.Free, s.Manifest.AddCommand(), $"img/templates/{s.Manifest.Id}",
            [.. s.Manifest.Screens.Select(x => new TemplateScreen(x.File, x.Caption, x.Alt, x.Phone))], s.DocsHref, s.DocsTitle, s.Manifest)));
        Screened = shown;

        Base = templates.Base;
        List<GalleryItem> items =
        [
            .. templates.All.Where(t => t != templates.Base).Select(t => new GalleryItem(t.IsKit ? TemplateKind.Kits : TemplateKind.Starters, t.Id, t.Name, t.Manifest.Summary,
                t.Tags, !t.Free, t.Free && !t.Account, t.Href, t.Picture, t.PictureDark)),
            .. blocks.All.Select(b => new GalleryItem(b.IsPage ? TemplateKind.Pages : TemplateKind.Blocks, b.Id, b.Name, b.Manifest.Summary,
                b.Tags, !b.Free, b.Free && !b.Account, b.Href, b.Picture, b.PictureDark)),
            // The first screen is the card's picture.
            .. shown.Select(s => new GalleryItem(TemplateKind.Pages, s.Id, s.Name, s.Summary, s.Manifest.Id == "crud" ? ["Records"] : s.Manifest.Tags,
                s.Pro, s.NoAccount, s.Href, $"{s.Folder}/{s.Screens[0].File}.webp", $"{s.Folder}/{s.Screens[0].File}-dark.webp")),
        ];
        All = [.. items.OrderBy(i => i.Kind).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)];
        Tags = [.. All.SelectMany(i => i.Tags).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The page templates shown by screens, each with its own page.</summary>
    public IReadOnlyList<ScreenedTemplate> Screened { get; }

    /// <summary>A page template shown by screens, by its id (users, crud-pages), or null.</summary>
    public ScreenedTemplate? ScreenedById(string id) => Screened.FirstOrDefault(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>The base starter, in a row of its own above the gallery and not among its items: Microsoft's sample app, not a layout to choose.</summary>
    public Template? Base { get; }

    /// <summary>Every item but the base starter, by kind, then A to Z.</summary>
    public IReadOnlyList<GalleryItem> All { get; }

    /// <summary>Every tag, A to Z.</summary>
    public IReadOnlyList<string> Tags { get; }

    /// <summary>A kind's items, A to Z.</summary>
    public IEnumerable<GalleryItem> OfKind(TemplateKind kind) => All.Where(i => i.Kind == kind);

    /// <summary>A kind's heading: Starters, App kits, Pages, Blocks.</summary>
    public static string Heading(TemplateKind kind) => kind == TemplateKind.Kits ? "App kits" : kind.ToString();

    /// <summary>A kind's filter value and its address's segment: starters, kits, pages, blocks.</summary>
    public static string Slug(TemplateKind kind) => kind.ToString().ToLowerInvariant();

    /// <summary>A tag's filter value, such as <c>errors-and-status</c>.</summary>
    public static string TagSlug(string tag) => IzzyBlazor.Heading.SlugOf(tag);
}
