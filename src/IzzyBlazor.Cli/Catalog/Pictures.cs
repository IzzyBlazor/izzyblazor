using System.Text.Json.Nodes;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

/// <summary>
/// Where the docs site has an item's page and pictures, for a front end (an editor's panel, a coding agent) to
/// show: izzy holds no pictures itself. A block has one picture, a starter or kit a card picture and its
/// screens, a component one of its picture scene (the site's Scenes folder); each comes in the light
/// and the dark scheme, at 1x and 2x, with the size to show it at in CSS pixels, so a page draws it at that size
/// and lets the browser pick the file for the display (srcset).
/// </summary>
static class Pictures
{
    const string Site = "https://izzyblazor.com/";

    /// <summary>The item's page on the docs site; null for an item without one.</summary>
    public static JsonNode? Docs(ItemManifest m) => m.Kind switch
    {
        ItemKind.Block => Site + "templates/blocks/" + m.Id,
        ItemKind.Layout => Site + "templates/layouts/" + m.Id,
        // The page izzy add page --name makes is the first of the page layouts.
        _ when m.Id == "page" => Site + "templates/layouts/blank",
        ItemKind.Page when m.Previewed() => Site + "templates/pages/" + m.Id,
        ItemKind.Starter => Site + "templates/starters/" + m.Id,
        ItemKind.Kit => Site + "templates/kits/" + m.Id,
        // crud's own page is its free grid; its Pro pages are templates/pages/crud-pages.
        _ when m.Id == "crud" => Site + "templates/pages/crud-datagrid",
        ItemKind.Page when m.Screens.Count > 0 => Site + "templates/pages/" + m.Id,
        _ => null,
    };

    /// <summary>
    /// The picture for a list or a card, as <c>{ light, dark, light2x, dark2x, width, height }</c>; null for an item without
    /// one. A block's (its default layout's) or page template's is the page frame, 1280 by 800, taken at both densities (BlockPictureTests); a
    /// starter's or kit's card is a 1440 by 900 capture shown at 720 by 450, its 1x an exact half of it.
    /// </summary>
    public static JsonNode? Card(ItemManifest m) => Folder(m) switch
    {
        // A block with layouts: its default layout's, which is what it makes with nothing chosen.
        "blocks" when m.Parameters.FirstOrDefault(p => p.Name == "Layout") is { Default.Length: > 0 } layout && Choices(m, layout)?[layout.Default] is { } picture => picture.DeepClone(),
        "blocks" => Sizes($"{Site}img/blocks/{m.Id}", "", "-2x", PageWidth, PageHeight),
        "templates" => Sizes($"{Site}img/templates/{m.Id}", "-1x", "", 720, 450),
        _ => null,
    };

    /// <summary>
    /// A picture for each choice of a setting that has them, by the choice's name, each as <see cref="Card"/>'s: a block's
    /// Layout (the site's BlockPictureTests takes them); null for the rest.
    /// </summary>
    public static JsonObject? Choices(ItemManifest m, ItemParameter p) => m.Kind == ItemKind.Block && m.Tier != ItemTier.Pro && p.Name == "Layout" && p.Choices.Count > 0
        ? new JsonObject(p.Choices.Select(c => KeyValuePair.Create(c, (JsonNode?)Sizes($"{Site}img/blocks/{m.Id}/{c.ToLowerInvariant()}", "-1x", "", PageWidth, PageHeight))))
        : null;

    /// <summary>A starter's or kit's screens, or the pages crud, users, audit-log, roles or notifications makes, in order, each with its full picture and a thumbnail in both schemes.</summary>
    public static JsonArray Screens(ItemManifest m)
    {
        var at = $"{Site}img/templates/{m.Id}/";
        return new JsonArray(m.Screens.Select(s => (JsonNode)new JsonObject
        {
            ["caption"] = s.Caption, ["alt"] = s.Alt, ["phone"] = s.Phone,
            // A desktop screen is the page frame, a 1280 by 800 viewport, captured at 1x and 2x; a phone's is 375 by
            // 812 captured at 2x, its 1x an exact half.
            ["light"] = $"{at}{s.File}-1x.webp", ["dark"] = $"{at}{s.File}-dark-1x.webp",
            ["light2x"] = $"{at}{s.File}.webp", ["dark2x"] = $"{at}{s.File}-dark.webp",
            ["width"] = s.Phone ? 375 : PageWidth, ["height"] = s.Phone ? 812 : PageHeight,
            ["thumbnail"] = $"{at}{s.File}-thumb.webp", ["thumbnailDark"] = $"{at}{s.File}-dark-thumb.webp",
        }).ToArray());
    }

    // A picture's four files, from its path without the extension: the 1x and 2x suffixes, and its size in CSS pixels.
    static JsonObject Sizes(string path, string one, string two, int width, int height) => new()
    {
        ["light"] = $"{path}{one}.webp", ["dark"] = $"{path}-dark{one}.webp",
        ["light2x"] = $"{path}{two}.webp", ["dark2x"] = $"{path}-dark{two}.webp",
        ["width"] = width, ["height"] = height,
    };

    /// <summary>
    /// A component's picture: its picture scene at its real size, in one 640 by 320 frame for every component but the
    /// ones that are a whole page, which are in the page frame, 1280 by 800; null for a part, which has no page. Every
    /// component the site lists has one (ComponentPictureTests).
    /// </summary>
    public static JsonObject? Component(JsonObject c) => (string?)c["id"] is { } id
        ? PageComponents.Contains(id)
            ? Sizes($"{Site}img/components/{id}", "", "-2x", PageWidth, PageHeight)
            : Sizes($"{Site}img/components/{id}", "", "-2x", 640, 320)
        : null;

    /// <summary>The page frame's size in CSS pixels: a desktop page, 1280 by 800.</summary>
    const int PageWidth = 1280, PageHeight = 800;

    /// <summary>The components whose picture is a whole page, in the page frame: the site's IPagePicture scenes.</summary>
    static readonly HashSet<string> PageComponents = ["app-shell", "app-sidebar", "site-nav"];

    static string? Folder(ItemManifest m) => m.Kind switch
    {
        // A page template's picture is taken as a block's is (BlockPictureTests).
        ItemKind.Block or ItemKind.Layout => "blocks",
        ItemKind.Page when m.Previewed() => "blocks",
        ItemKind.Starter or ItemKind.Kit => "templates",
        _ => null,
    };
}
