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
/// from the catalog, or one of crud's two configurations (CRUD DataGrid and CRUD Pages), which have articles of
/// their own rather than a template page.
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
/// The Templates gallery (artifacts/izzyblazor-templates-design.md): every starter, app kit, page and block, by
/// kind, each with the tags it's filtered by. A kind is a heading; tags say what an item is for, several each,
/// so no heading holds one item.
/// </summary>
public sealed class TemplateGallery
{
    /// <summary>
    /// The gallery over the catalog's starters and kits (<paramref name="templates"/>), its blocks and page templates,
    /// crud's configurations at its manifest's tier (<paramref name="crudTier"/>; its Pages mode is Pro), and the page
    /// templates shown by screens (<paramref name="screened"/>: each manifest, the docs section it links to, and whether it's Pro: the audit log's
    /// tier is account, every file of it Pro).
    /// </summary>
    public TemplateGallery(TemplateCatalog templates, BlockCatalog blocks, ItemTier crudTier, IEnumerable<(ItemManifest Manifest, string Href, bool Pro)> screened)
    {
        List<GalleryItem> items =
        [
            .. templates.All.Select(t => new GalleryItem(t.IsKit ? TemplateKind.Kits : TemplateKind.Starters, t.Id, t.Name, t.Manifest.Summary,
                t.Tags, !t.Free, t.Free && !t.Account, t.Href, t.Picture, t.PictureDark)),
            .. blocks.All.Select(b => new GalleryItem(b.IsPage ? TemplateKind.Pages : TemplateKind.Blocks, b.Id, b.Name, b.Manifest.Summary,
                b.Tags, !b.Free, b.Free && !b.Account, b.Href, b.Picture, b.PictureDark)),
            // izzy add crud's two configurations: the grid page, at crud's own tier, and the list, details and
            // form pages, Pro. Each is shown by its own article and the screenshots crud's manifest lists.
            new(TemplateKind.Pages, "crud-datagrid", "CRUD DataGrid",
                "One grid page that lists, adds, edits and deletes a model's records in a dialog, with izzy add crud.",
                ["Records"], Pro: crudTier == ItemTier.Pro, NoAccount: crudTier == ItemTier.Free, "docs/tools/crud-datagrid", "img/templates/crud/list.webp", "img/templates/crud/list-dark.webp"),
            new(TemplateKind.Pages, "crud-pages", "CRUD Pages",
                "A list with filters, a page for each record and a form page, for records with many fields.",
                ["Records"], Pro: true, NoAccount: false, "docs/tools/crud-pages", "img/templates/crud/pages-list.webp", "img/templates/crud/pages-list-dark.webp"),
            // Pages that read the app's accounts or database (the Users page, the audit log) are shown by screenshots of
            // an app with them (their manifests' screens, the first on the card) and their docs section, not a live preview.
            .. screened.Select(s => new GalleryItem(TemplateKind.Pages, s.Manifest.Id, s.Manifest.Name, s.Manifest.Summary, s.Manifest.Tags,
                s.Pro || s.Manifest.Tier == ItemTier.Pro, !s.Pro && s.Manifest.Tier == ItemTier.Free, s.Href,
                $"img/templates/{s.Manifest.Id}/{s.Manifest.Screens[0].File}.webp", $"img/templates/{s.Manifest.Id}/{s.Manifest.Screens[0].File}-dark.webp")),
        ];
        All = [.. items.OrderBy(i => i.Kind).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)];
        Tags = [.. All.SelectMany(i => i.Tags).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Every item, by kind, then A to Z.</summary>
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
