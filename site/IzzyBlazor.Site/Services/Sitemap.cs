using System.Security;
using System.Text;

namespace IzzyBlazor.Site.Services;

/// <summary>
/// sitemap.xml and robots.txt for search engines: every page worth indexing, from the registry and
/// the articles as the search index reads them, at its canonical address on izzyblazor.com. No
/// <c>?mode=</c> or other query variants, and no demo frames or search pages.
/// </summary>
public static class Sitemap
{
    public static string Origin => $"https://{CanonicalHost.Host}/";

    /// <summary>The pages, as paths relative to the site's root (<c>""</c> is home).</summary>
    public static IEnumerable<string> Paths(Registry registry, BlockCatalog? blocks = null, TemplateCatalog? templates = null, TemplateGallery? gallery = null, ApiMetadata? api = null)
    {
        yield return "";
        yield return "pricing";
        yield return "newsletter";
        yield return "privacy";
        yield return "terms";
        yield return "docs";
        foreach (var section in Articles.Sections)
        {
            if (section.OpensAt is null)
            {
                yield return section.Href;
            }
            foreach (var article in section.Articles)
            {
                yield return section.HrefOf(article);
            }
        }

        // Each tool's own page (the CLI's, a planned tool's); MCP's opens its one article.
        foreach (var tool in ToolCatalog.All.Where(t => t.Opens == $"tools/{t.Id}"))
        {
            yield return tool.Opens;
        }

        // The API reference: each component's page, then every other type's. A topic's (?topic=) is a
        // query variant of its component's.
        yield return "docs/api";
        foreach (var component in registry.Components)
        {
            yield return Registry.ApiPageHref(component);
        }

        foreach (var type in api?.File.Types.Where(t => t.Obsolete is null) ?? [])
        {
            yield return ApiMetadata.TypeHref(type.Name);
        }

        yield return "docs/components";
        foreach (var component in registry.Components)
        {
            yield return Registry.OverviewHref(component);
            foreach (var topic in component.Topics)
            {
                yield return Registry.TopicHref(component, topic);
            }
        }

        if (blocks is not null)
        {
            foreach (var block in blocks.All)
            {
                yield return block.Href;
            }
        }

        if (blocks is { Layouts.Count: > 0 })
        {
            yield return "templates/layouts";
            foreach (var layout in blocks.Layouts)
            {
                yield return layout.Href;
            }
        }

        if (templates is not null)
        {
            yield return "templates";
            foreach (var template in templates.All)
            {
                yield return template.Href;
            }
        }

        // Page templates shown by screens (the Users page, crud's pages), each with its own page.
        if (gallery is not null)
        {
            foreach (var screened in gallery.Screened)
            {
                yield return screened.Href;
            }
        }
    }

    public static string Xml(Registry registry, BlockCatalog? blocks = null, TemplateCatalog? templates = null, TemplateGallery? gallery = null, ApiMetadata? api = null)
    {
        var xml = new StringBuilder("""<?xml version="1.0" encoding="UTF-8"?>""").Append('\n')
            .Append("""<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">""").Append('\n');
        foreach (var path in Paths(registry, blocks, templates, gallery, api))
        {
            xml.Append("<url><loc>").Append(SecurityElement.Escape(Origin + path)).Append("</loc></url>\n");
        }

        return xml.Append("</urlset>\n").ToString();
    }

    public static string Robots => $"""
        User-agent: *
        Disallow: /frame/
        Disallow: /search
        Disallow: /mcp
        Disallow: /*?

        Sitemap: {Origin}sitemap.xml

        """;
}
