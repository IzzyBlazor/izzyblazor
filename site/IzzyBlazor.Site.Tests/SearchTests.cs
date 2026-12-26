using System.ComponentModel;
using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using IzzyBlazor.DocsGen;
using IzzyBlazor.Site.Services;

namespace IzzyBlazor.Site.Tests;

/// <summary>Site search: what the index holds, what a query finds first, and the search page.</summary>
public partial class SearchTests(SiteFixture site) : IClassFixture<SiteFixture>
{
    [Fact]
    public void The_index_has_every_component_and_article()
    {
        var hrefs = site.Search.Entries.Select(e => e.Href).ToHashSet();
        var missing = site.Registry.Components.Select(Registry.OverviewHref)
            .Concat(site.Registry.Components.SelectMany(c => c.Parts.Select(p => site.Registry.ApiHref(p, null)!)))
            .Concat(Articles.Sections.SelectMany(s => s.Articles.Select(s.HrefOf)))
            .Concat(TemplateGuides.All.Select(g => g.Href))
            .Where(href => !hrefs.Contains(href))
            .ToList();

        Assert.True(missing.Count == 0, "Not in the index: " + string.Join(", ", missing));
        Assert.All(Articles.Section("troubleshooting")!.Articles, a =>
            Assert.Contains(site.Search.Entries, e => e.Kind == SearchKind.Troubleshooting && e.Title == a.Title));
    }

    // The public API, read from the assemblies rather than the metadata, so a type DocsGen leaves out
    // fails here: every type has an entry (a component, a shared base's style props, or its own
    // page), and every member a component's or type's page lists has one too.
    [Fact]
    public void Every_public_type_and_member_can_be_found()
    {
        var entries = site.Search.Entries;
        var named = entries.Where(e => e.Kind is SearchKind.Component or SearchKind.Part or SearchKind.Type).Select(e => e.Title).ToHashSet();
        var missing = new[] { typeof(Button).Assembly, typeof(Microsoft.Extensions.DependencyInjection.IzzyBlazorServiceCollectionExtensions).Assembly }
            .SelectMany(a => a.GetExportedTypes())
            .Where(t => !t.Name.Contains('<') && t.DeclaringType?.Name.Contains('<') != true && t.Name != "_Imports")
            .Where(t => t.GetCustomAttribute<ObsoleteAttribute>() is null)
            .Where(t => t.GetCustomAttribute<EditorBrowsableAttribute>(inherit: false) is not { State: EditorBrowsableState.Never })
            // A base components derive from: its members are on theirs.
            .Where(t => !(typeof(Microsoft.AspNetCore.Components.IComponent).IsAssignableFrom(t) && t.IsAbstract))
            .Where(t => site.Api.Base(TypeNames.Plain(t)) is null)
            .Select(TypeNames.Plain)
            // A component's or part's own page is checked above, by its address.
            .Where(name => !named.Contains(name) && site.Registry.ByName(name) is null && site.Registry.OwnerOfPart(name) is null)
            .Select(name => $"type {name}")
            .ToList();

        var members = entries.Where(e => e.Kind is SearchKind.Member or SearchKind.TypeMember).Select(e => (e.Context?.Split(" · ")[0], e.Title)).ToHashSet();
        foreach (var type in site.Api.File.Types.Where(t => t.Obsolete is null))
        {
            missing.AddRange(type.Members.Where(m => m.Obsolete is null && !members.Contains((type.Name, m.Name))).Select(m => $"{type.Name}.{m.Name}"));
        }

        foreach (var name in site.Registry.Components.SelectMany(c => c.Parts.Prepend(c.Name)))
        {
            var component = site.Api.Component(name)!;
            missing.AddRange(component.Properties.Concat(component.Events).Concat(component.Methods)
                .Where(m => m.Obsolete is null && !members.Contains((name, m.Name)))
                .Select(m => $"{name}.{m.Name}"));
        }

        Assert.True(missing.Count == 0, "Search can't find: " + string.Join(", ", missing));
    }

    [Fact]
    public async Task Every_result_links_to_a_page_and_place_that_exist()
    {
        var broken = new List<string>();
        foreach (var page in site.Search.Entries.GroupBy(e => e.Href.Split('#')[0]))
        {
            var fetched = await SiteFixture.Page(page.Key);
            if (fetched.Status != HttpStatusCode.OK)
            {
                broken.Add($"/{page.Key}: {(int)fetched.Status}");
                continue;
            }

            var html = fetched.Html;
            broken.AddRange(page.Select(e => e.Href).Where(h => h.Contains('#')).Distinct()
                .Where(h => !Regex.IsMatch(html, $"\\sid=\"{Regex.Escape(h.Split('#')[1])}\""))
                .Select(h => $"/{h}: no such id"));
        }

        Assert.True(broken.Count == 0, string.Join("\n", broken));
    }

    [Theory]
    [InlineData("dialog", 1, "docs/components/dialog")]
    [InlineData("Dialog", 1, "docs/components/dialog")]
    [InlineData("text field", 1, "docs/components/text-field")]
    [InlineData("textfield", 1, "docs/components/text-field")]
    [InlineData("modal", 1, "docs/components/dialog")]
    [InlineData("toggle buttons", 1, "docs/components/button#toggle-buttons")]
    [InlineData("button loading", 1, "docs/components/button#loading-and-disabled")]
    [InlineData("loading", 1, "docs/api/button#loading")]
    [InlineData("cardheader", 1, "docs/api/card#cardheader")]
    [InlineData("padding", 1, "docs/common/style-props#styledcomponentbase-padding")]
    [InlineData("form name", 1, "docs/api/form#formname")]
    [InlineData("dark", 1, "docs/theming/color-scheme")]
    [InlineData("dialog accessibility", 1, "docs/components/dialog#accessibility")]
    public void A_query_finds_what_it_names_first(string query, int within, string href)
    {
        var top = site.Search.Search(query).Groups.SelectMany(g => g.Entries).Take(within).Select(e => e.Href).ToList();

        Assert.True(top.Contains(href), $"\"{query}\": expected {href} in the first {within}, got {string.Join(", ", top)}");
    }

    [Fact]
    public async Task The_search_page_works_as_a_get_form()
    {
        // Plain requests: what a browser with JavaScript off gets.
        var html = WebUtility.HtmlDecode(await site.Client.GetStringAsync("search?q=dialog"));
        Assert.Contains("<form method=\"get\"", html);
        Assert.Matches("<p role=\"status\"[^>]*>\\d+ results for “dialog”</p>", html);
        Assert.Contains("id=\"results-components\"", html);
        Assert.Contains("<a class=\"site-search-link\" href=\"docs/components/dialog\"><span class=\"site-search-title\"><span class=\"ib-highlight\"><mark class=\"ib-mark\">Dialog</mark></span>", html);
        Assert.Contains("<meta name=\"robots\" content=\"noindex\"", html);

        var empty = await site.Client.GetStringAsync("search");
        Assert.Contains("Start here", empty);
        Assert.Contains("autofocus", empty);

        // "buttons" finds Button, and marks it.
        Assert.Contains("<mark class=\"ib-mark\">Button</mark>", await site.Client.GetStringAsync("search?q=buttons"));

        var none = WebUtility.HtmlDecode(await site.Client.GetStringAsync("search?q=zqxjv"));
        Assert.Contains("No results for “zqxjv”", none);
    }

    [GeneratedRegex("<a class=\"ib-toc-link\" href=\"[^\"#]*#(?<id>[^\"]+)\">(?<text>[^<]*)</a>")]
    private static partial Regex TocLink();
}
