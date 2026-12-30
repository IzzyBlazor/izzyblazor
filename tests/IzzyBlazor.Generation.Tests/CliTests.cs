using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Cli;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Generation.Tests;

/// <summary>
/// The izzy CLI as a developer uses it: a new app, a block shown first as JSON, then added, each use recorded in
/// .izzy/items.json; and the packed tool, installed from a feed, carrying the catalog with it.
/// </summary>
[Collection(ProjectBuild.Collection)]
public sealed class CliTests : IDisposable
{
    readonly string _work = Directory.CreateTempSubdirectory("izzy-cli-").FullName;

    (int Exit, string Out, string Error) Izzy(string directory, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), directory, output, error, ProjectBuild.PrivateCatalog, ItemTier.Account).Run(args);
        return (exit, output.ToString(), error.ToString());
    }

    [AccountFact]
    public void A_new_app_takes_blocks_as_markup_and_records_each()
    {
        // An editor previews, then writes what it showed: the ports izzy picked given back, and the preview's hash.
        var app = Path.Combine(_work, "Acme");
        string[] starter = ["new", "starter", "Blazor", "-n", "Acme", "--no-restore"];
        var made = JsonNode.Parse(Izzy(_work, [.. starter, "--dry-run", "--json"]).Out)!;
        string[] generated = [.. made["generated"]!.AsObject().SelectMany(g => new[] { "--" + g.Key, (string)g.Value! })];
        Assert.Contains("--KestrelHttpPort", generated);
        Assert.Equal(0, Izzy(_work, [.. starter, .. generated, "--expect", (string)made["hash"]!]).Exit);

        // Ids are found in any case, and recorded as the catalog writes them.
        var preview = Izzy(app, "add", "block", "Hero", "--layout", "Split", "--dry-run", "--json");
        Assert.Equal(0, preview.Exit);
        var json = JsonNode.Parse(preview.Out)!;
        Assert.False((bool)json["written"]!);
        Assert.Equal(["wwwroot/images/hero-screenshot.svg"], json["creates"]!.AsArray().Select(c => (string)c!["path"]!));
        var homePath = Path.Combine(app, "Components", "Pages", "Home.razor");
        Assert.DoesNotContain("hero-title", File.ReadAllText(homePath));

        // --diff is a preview too: the diff, and nothing written.
        var diff = Izzy(app, "add", "block", "hero", "--layout", "Split", "--diff");
        Assert.Equal(0, diff.Exit);
        Assert.Contains("+++ b/Components/Pages/Home.razor", diff.Out);
        Assert.DoesNotContain("hero-title", File.ReadAllText(homePath));
        Assert.False(File.Exists(Path.Combine(app, "wwwroot", "images", "hero-screenshot.svg")));

        // A page changed after the preview: nothing is written, and the editor previews again.
        var before = File.ReadAllText(homePath);
        File.AppendAllText(homePath, "<p>Edited</p>\n");
        var stale = Izzy(app, "add", "block", "hero", "--layout", "Split", "--expect", (string)json["hash"]!);
        Assert.Equal(6, stale.Exit);
        Assert.Contains("Preview them again", stale.Error);
        Assert.DoesNotContain("hero-title", File.ReadAllText(homePath));
        File.WriteAllText(homePath, before);

        Assert.Equal(0, Izzy(app, "add", "block", "hero", "--layout", "Split", "--expect", (string)json["hash"]!).Exit);
        Assert.Contains("<Grid Columns=", File.ReadAllText(homePath));

        // A second use is a copy of its own, with other settings and ids of its own: never a conflict.
        Assert.Equal(0, Izzy(app, "add", "block", "hero", "--layout", "Centered").Exit);
        Assert.Contains("aria-labelledby=\"hero-2-title\"", File.ReadAllText(homePath));

        // A section goes below what the page already has, so a landing page builds top to bottom, above its @code.
        Assert.Equal(0, Izzy(app, "add", "block", "features").Exit);
        var home = File.ReadAllText(homePath);
        Assert.True(home.IndexOf("\"hero-title\"", StringComparison.Ordinal) < home.IndexOf("\"features-title\"", StringComparison.Ordinal));
        Assert.True(home.IndexOf("\"features-title\"", StringComparison.Ordinal) < home.IndexOf("@code {", StringComparison.Ordinal));
        Assert.Contains("private static readonly Feature[] Items", home);
        Assert.Equal(3, Izzy(app, "add", "block", "features", "--layout", "Rows").Exit);

        var items = JsonNode.Parse(File.ReadAllText(Path.Combine(app, ".izzy", "items.json")))!["items"]!.AsArray();
        Assert.Equal(["blazor", "hero", "hero", "features"], items.Select(i => (string)i!["id"]!));
        Assert.Equal("Split", (string)items[1]!["settings"]!["Layout"]!);
    }

    // An editor's cursor: --at puts the hero on that line, and the page it names is the one checked for an h1 (as a level-1 hero).
    [AccountFact]
    public void At_a_line_the_hero_goes_there_instead_of_Home()
    {
        Assert.Equal(0, Izzy(_work, "new", "starter", "blazor", "-n", "Acme", "--no-restore").Exit);
        var app = Path.Combine(_work, "Acme");
        var home = File.ReadAllText(Path.Combine(app, "Components", "Pages", "Home.razor"));

        var added = Izzy(app, "add", "block", "hero", "--heading-level", "1", "--at", "Components/Pages/Counter.razor:3");
        Assert.Equal(0, added.Exit);
        Assert.StartsWith("@* Hero, from izzy add block hero.", File.ReadAllLines(Path.Combine(app, "Components", "Pages", "Counter.razor"))[3]);
        Assert.Equal(home, File.ReadAllText(Path.Combine(app, "Components", "Pages", "Home.razor")));
        Assert.Contains("Components/Pages/Counter.razor already has a level-1 heading", added.Error);
    }

    // add page --nav finds each starter's menu: the docs site's is in DocsNav.razor (after Home, not in its loop), and
    // the website's has no Home link, so the new one goes after its last.
    [AccountFact]
    public void A_new_page_s_link_goes_in_the_starter_s_own_menu()
    {
        Assert.Equal(0, Izzy(_work, "new", "starter", "docs", "-n", "Docs", "--no-restore").Exit);
        Assert.Equal(0, Izzy(Path.Combine(_work, "Docs"), "add", "page", "--name", "Reports", "--nav").Exit);
        Assert.Contains("<NavItem Href=\"\" Match=\"NavLinkMatch.All\">Home</NavItem>\n    <NavItem Href=\"reports\">Reports</NavItem>\n",
            File.ReadAllText(Path.Combine(_work, "Docs", "Components", "Layout", "DocsNav.razor")).ReplaceLineEndings("\n"));

        Assert.Equal(0, Izzy(_work, "new", "starter", "site", "-n", "Site", "--no-restore").Exit);
        Assert.Equal(0, Izzy(Path.Combine(_work, "Site"), "add", "page", "--name", "Reports", "--nav").Exit);
        Assert.Contains("<NavItem Href=\"about\">About</NavItem>\n            <NavItem Href=\"reports\">Reports</NavItem>\n",
            File.ReadAllText(Path.Combine(_work, "Site", "Components", "Layout", "MainLayout.razor")).ReplaceLineEndings("\n"));
    }

    // Articles relies on Section's ContentWidth, new in alpha.50: an app with an older IzzyBlazor is told, and gets the block.
    // The empty state looks the same with either.
    [AccountFact]
    public void A_block_made_for_a_newer_IzzyBlazor_says_what_differs()
    {
        Assert.Equal(0, Izzy(_work, "new", "starter", "blazor", "-n", "Acme", "--no-restore").Exit);
        var app = Path.Combine(_work, "Acme");
        JsonArray Warnings(string block) => JsonNode.Parse(Izzy(app, "add", "block", block, "--dry-run", "--json").Out)!["warningsDetail"]!.AsArray();
        Assert.Empty(Warnings("articles"));

        var csproj = Path.Combine(app, "Acme.csproj");
        File.WriteAllText(csproj, Regex.Replace(File.ReadAllText(csproj), """(Include="IzzyBlazor" Version=")[^"]+""", "${1}0.1.0-alpha.46"));
        var older = Assert.Single(Warnings("articles"))!;
        Assert.Equal("package-older", (string)older["id"]!);
        Assert.Contains("the app has 0.1.0-alpha.46. In an older version the content isn't held to its width or spaced.", (string)older["message"]!);
        Assert.Equal("upgrade", (string)older["fix"]!["args"]![0]!);
        Assert.DoesNotContain(Warnings("empty-state"), w => (string)w!["id"]! == "package-older");
        var added = Izzy(app, "add", "block", "articles");
        Assert.Equal(0, added.Exit);
        Assert.Contains("warning: articles: it's made for IzzyBlazor", added.Error);
    }

    // The footer is the shell's AppFooter, one to a layout; a layout with no shell has it after the page's body.
    [AccountFact]
    public void The_footer_block_is_the_shell_s_footer()
    {
        Assert.Equal(0, Izzy(_work, "new", "starter", "sidebar", "-n", "Acme", "--no-restore").Exit);
        var app = Path.Combine(_work, "Acme");
        var layout = Path.Combine(app, "Components", "Layout", "MainLayout.razor");
        string Read() => File.ReadAllText(layout).ReplaceLineEndings("\n");
        (int Exit, string Out, string Error) Add(string into, params string[] more) => Izzy(app, ["add", "block", "footer", "--into", "Components/Layout/" + into, .. more]);

        Assert.Equal(0, Add("MainLayout.razor").Exit);
        Assert.Matches(@"\n    </AppMain>\n\n    @\* Footer, [^*]*\*@\n    <AppFooter>\n        <Stack [\s\S]*\n    </AppFooter>\n</AppShell>", Read());
        Assert.DoesNotContain("<Section", Read());

        // A second one changes nothing, and says why; --overwrite replaces what's in the AppFooter and keeps its parameters.
        File.WriteAllText(layout, Read().Replace("<AppFooter>", "<AppFooter Sticky>"));
        var before = Read();
        var again = Add("MainLayout.razor", "--holder", "Acme Labs");
        Assert.Equal(2, again.Exit);
        Assert.Contains("already has an AppFooter", again.Error);
        Assert.Equal(before, Read());
        // An editor knows both by their ids, and which layout.
        JsonNode Detail(params string[] more) => Assert.Single(JsonNode.Parse(Add("MainLayout.razor", [.. more, "--dry-run", "--json"]).Out)!["warningsDetail"]!.AsArray())!;
        Assert.Equal(("footer-exists", "Components/Layout/MainLayout.razor"), ((string)Detail()["id"]!, (string)Detail()["path"]!));
        Assert.Equal(("footer-replaced", "Components/Layout/MainLayout.razor"), ((string)Detail("--overwrite")["id"]!, (string)Detail("--overwrite")["path"]!));
        Assert.Equal(0, Add("MainLayout.razor", "--holder", "Acme Labs", "--overwrite").Exit);
        Assert.Single(Regex.Matches(Read(), "<AppFooter Sticky>"));
        Assert.Single(Regex.Matches(Read(), "</AppFooter>"));
        Assert.Single(Regex.Matches(Read(), "from izzy add block footer"));
        Assert.Contains("Acme Labs</TextBlock>", Read());

        File.WriteAllText(Path.Combine(app, "Components", "Layout", "PlainLayout.razor"), "@inherits LayoutComponentBase\n\n<ErrorGuard>\n    @Body\n</ErrorGuard>\n");
        Assert.Equal(0, Add("PlainLayout.razor").Exit);
        var plain = File.ReadAllText(Path.Combine(app, "Components", "Layout", "PlainLayout.razor"));
        Assert.Contains("<Section ", plain);
        Assert.DoesNotContain("AppFooter", plain);
    }

    // izzy add layout is izzy add page with cards arranged in it: the page's route, title and nav link, and the layout's body.
    [AccountFact]
    public void A_page_layout_makes_a_page_with_its_cards()
    {
        Assert.Equal(0, Izzy(_work, "new", "starter", "blazor", "-n", "Acme", "--no-restore").Exit);
        var app = Path.Combine(_work, "Acme");
        var layouts = JsonNode.Parse(Izzy(_work, "list", "layout", "--json").Out)!.AsArray().Select(l => (string)l!["id"]!).ToList();
        Assert.NotEmpty(layouts);
        foreach (var (id, i) in layouts.Select((id, i) => (id, i)))
        {
            var made = Izzy(app, "add", "layout", id, "--name", $"SalesPage{(char)('A' + i)}", "--nav");
            Assert.True(made.Exit == 0, $"{id}: {made.Error}");
            var page = File.ReadAllText(Path.Combine(app, "Components", "Pages", $"SalesPage{(char)('A' + i)}.razor"));
            Assert.StartsWith($"@page \"/sales-page-{(char)('a' + i)}\"", page);
            Assert.Contains("<PageHeader Title=\"Sales page", page);
            Assert.Contains("<Skeleton ", page);
        }
        Assert.Contains("<NavItem Href=\"sales-page-a\"", File.ReadAllText(Path.Combine(app, "Components", "Layout", "MainLayout.razor")));
        Assert.Contains("--name <Name>", Izzy(app, "add", "layout", layouts[0]).Error);
        Assert.DoesNotContain("Description=", File.ReadAllText(Path.Combine(app, "Components", "Pages", "SalesPageA.razor")));

        // Its own title, wherever the title goes, and a line under it.
        foreach (var (name, command) in new[] { ("Quarter", new[] { "add", "page" }), ("Year", ["add", "layout", layouts[0]]) })
        {
            var titled = Izzy(app, [.. command, "--name", name, "--title", $"{name} & \"next\"", "--description", "Revenue and orders", "--nav"]);
            Assert.True(titled.Exit == 0, titled.Error);
            var page = File.ReadAllText(Path.Combine(app, "Components", "Pages", $"{name}.razor"));
            Assert.Contains($"<AppTitle>{name} &amp; ", page);
            Assert.Contains($"<PageHeader Title=\"{name} &amp; &quot;next&quot;\" Description=\"Revenue and orders\" />", page);
            Assert.Contains($"<NavItem Href=\"{name.ToLowerInvariant()}\" Icon=\"Lucide.File\">{name} &amp; ", File.ReadAllText(Path.Combine(app, "Components", "Layout", "MainLayout.razor")));
        }
    }

    // Words a person writes can hold quotes, an ampersand or an @: they stay text in markup and in C# strings.
    [AccountFact]
    public void A_setting_s_words_are_escaped_where_they_land()
    {
        Assert.Equal(0, Izzy(_work, "new", "starter", "blazor", "-n", "Acme", "--no-restore").Exit);
        var app = Path.Combine(_work, "Acme");

        Assert.Equal(0, Izzy(app, "add", "block", "hero", "--eyebrow", "Say \"hi\" @you", "--headline", "Fast & <simple>", "--primary-text", "Buy & <go>").Exit);
        var hero = File.ReadAllText(Path.Combine(app, "Components", "Pages", "Home.razor"));
        Assert.Contains("Eyebrow=\"Say &quot;hi&quot; &#64;you\"", hero);
        Assert.Contains("Title=\"Fast &amp; &lt;simple&gt;\"", hero);
        Assert.Contains(">Buy &amp; &lt;go&gt;</Button>", hero);

        Assert.Equal(0, Izzy(app, "add", "block", "articles", "--link-base", "a\"b/").Exit);
        Assert.Contains("new(\"a\\\"b/blog/", File.ReadAllText(Path.Combine(app, "Components", "Pages", "Home.razor")));
    }

    [Fact]
    public void A_component_is_described_with_its_options_as_a_form_draws_them()
    {
        var button = JsonNode.Parse(Izzy(_work, "show", "component", "button", "--json").Out)!;
        var variant = button["parameters"]!["properties"]!["Variant"]!;
        Assert.Contains("Outline", variant["enum"]!.AsArray().Select(v => (string)v!));
        Assert.Equal("ButtonVariant.{value}", (string)variant["x-write"]!);
        Assert.Equal("Solid", (string)variant["default"]!);
        Assert.Contains("usage", button["examples"]!.AsArray().Select(e => (string)e!["name"]!));
        // An IconData option is an icon, for a picker filled from izzy list icons.
        Assert.Equal("icon", (string)button["parameters"]!["properties"]!["StartIcon"]!["x-kind"]!);

        // Every component and part in one answer, for an editor's inspector.
        var all = JsonNode.Parse(Izzy(_work, "show", "component", "--all", "--json").Out)!;
        Assert.Contains("ActionColumn", all["components"]!.AsArray().Select(c => (string)c!["name"]!));

        // What a form shows first, as the library names it ([ImportantParameters]): a field's Label and Hint
        // from FieldBase, never where an example sits on its page (Grow).
        string[] Important(string name) => [.. all["components"]!.AsArray().Single(c => (string)c!["name"]! == name)!["parameters"]!["properties"]!.AsObject()
            .Where(p => (string?)p.Value!["x-priority"] == "important").Select(p => p.Key).Order(StringComparer.Ordinal)];
        Assert.Equal(["Caption", "EditMode", "FilterRow", "ItemKey", "Items", "PageSize", "Searchable", "SelectionMode"], Important("DataGrid"));
        Assert.Contains("Label", Important("Select"));
        Assert.DoesNotContain("Grow", Important("Card"));
    }

    // An icon picker's data: the sets, and the icons a word finds, best first, as an option takes them, with
    // Lucide's keywords and the SVG the library draws.
    [Fact]
    public void Icons_are_found_by_name_and_keyword()
    {
        var found = JsonNode.Parse(Izzy(_work, "list", "icons", "pencil", "--json").Out)!;
        var sets = found["sets"]!.AsArray().ToDictionary(s => (string)s!["id"]!);
        Assert.Equal(("Lucide", "ISC", "stroke", true), ((string)sets["lucide"]!["name"]!, (string)sets["lucide"]!["license"]!, (string)sets["lucide"]!["style"]!, (bool)sets["lucide"]!["current"]!));
        Assert.True((int)sets["lucide"]!["count"]! > 1000);
        // The logos aren't a set the components draw from.
        Assert.Null(sets["brands"]!["current"]);

        var pencil = found["icons"]![0]!;
        Assert.Equal(("Pencil", "Lucide.Pencil", "lucide", "0 0 24 24"), ((string)pencil["name"]!, (string)pencil["write"]!, (string)pencil["set"]!, (string)pencil["viewBox"]!));
        Assert.StartsWith("<path ", (string)pencil["body"]!);
        Assert.Contains("edit", pencil["keywords"]!.AsArray().Select(k => (string)k!));

        // For a person: names, one a line.
        Assert.Equal("Brands.GitHub", Izzy(_work, "list", "icons", "github").Out.Split('\n')[0].Trim());
    }

    // What IzzyTheme writes, for a preview with no app: a name as a meta tag, a hex as its palette.
    [Fact]
    public void A_theme_preview_gets_the_tags_IzzyTheme_writes()
    {
        var theme = JsonNode.Parse(Izzy(_work, "theme", "vars", "--preset", "compact", "--brand", "#0F766E", "--json").Out)!;
        Assert.Equal("compact", (string)theme["meta"]!.AsArray().Single(m => (string)m!["name"]! == "ib-preset")!["content"]!);
        Assert.Contains("--ib-color-primary: light-dark(#0f766e", (string)theme["css"]!);
        Assert.Contains("<style data-ib-theme-style>@layer izzy.tokens", (string)theme["head"]!);

        // The theme sample: the same settings, on the library's own components, linked to its stylesheets.
        var sample = JsonNode.Parse(Izzy(_work, "theme", "sample", "--preset", "compact", "--json").Out)!;
        var html = (string)sample["html"]!;
        Assert.True(File.Exists(Path.Combine((string)sample["assets"]!, "izzyblazor.css")));
        Assert.Contains("<meta name=\"ib-preset\" content=\"compact\" />", html);
        Assert.Equal(["shell", "type", "color", "actions", "forms", "data", "navigation", "feedback"],
            Regex.Matches(html, "data-izzy-section=\"([a-z]+)\"").Select(m => m.Groups[1].Value));
        Assert.Matches("href=\"file:///[^\"]*/chart\\.css\"", html);

        // Under --base, its links still stay on the page: no <base>, its assets at that address.
        html = Izzy(_work, "theme", "sample", "--base", "https://preview.test/assets/").Out;
        Assert.DoesNotContain("<base", html);
        Assert.Contains("href=\"https://preview.test/assets/izzyblazor.css\"", html);
        Assert.Contains("href=\"#ib-theme-sample-main\"", html);
        Assert.DoesNotMatch("href=\"(?!#|https://preview\\.test/assets/)", html);
    }

    [Fact]
    public async Task The_packed_tool_installs_and_carries_the_catalog()
    {
        var feed = Path.Combine(_work, "feed");
        var tools = Path.Combine(_work, "tools");
        await Run(ProjectBuild.RepoRoot, "pack", Path.Combine("src", "IzzyBlazor.Cli"), "-p:IsPackable=true", "-c", Configuration, "--no-build", "-o", feed);
        await Run(_work, "tool", "install", "IzzyBlazor.Cli", "--tool-path", tools, "--add-source", feed, "--version", Generator.IzzyBlazorVersion);

        var izzy = Path.Combine(tools, OperatingSystem.IsWindows() ? "izzy.exe" : "izzy");
        // The catalog's items, and the components from the data file the build makes.
        var list = await Run(_work, izzy, "list");
        Assert.Contains("hero", list);
        Assert.Contains("DataGrid", list);
        // Dot files ship too: --mcp writes .mcp.json from the catalog.
        await Run(_work, izzy, "new", "starter", "blazor", "-n", "App", "--mcp", "--no-restore");
        Assert.True(File.Exists(Path.Combine(_work, "App", ".mcp.json")));
    }

    // The tests' own build of the CLI (the test project references it), so packing builds nothing.
#if DEBUG
    const string Configuration = "Debug";
#else
    const string Configuration = "Release";
#endif

    static async Task<string> Run(string directory, string program, params string[] args)
    {
        if (!Path.IsPathRooted(program)) args = [program, .. args];
        var start = new ProcessStartInfo(Path.IsPathRooted(program) ? program : "dotnet") { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) start.ArgumentList.Add(a);
        // Its own package cache, so the install takes this pack, not a copy of the same version from an earlier run.
        if (program == "tool") start.Environment["NUGET_PACKAGES"] = Path.Combine(directory, "packages");
        // A build node kept for reuse would hold the output open, and reading it would never end.
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, $"{program} {string.Join(' ', args)} exited {process.ExitCode}:\n{await output}{await error}");
        return await output;
    }

    // Every picture izzy names (list's cards and components, show's screens), at 1x and 2x, is a file the docs site
    // serves, at the size izzy says: a front end draws it at width by height and picks the file for the display.
    [Fact]
    public void Every_picture_izzy_names_is_on_the_site_at_its_size()
    {
        var wwwroot = Path.Combine(ProjectBuild.RepoRoot, "site", "IzzyBlazor.Site", "wwwroot");
        var listed = JsonNode.Parse(Izzy(_work, "list", "--json").Out)!.AsArray();
        var pictures = listed.Select(i => i!["picture"]).OfType<JsonObject>().ToList();
        var screened = Catalog.Load(Path.Combine(ProjectBuild.RepoRoot, "catalog")).Items.Values.Where(i => i.Manifest.Screens.Count > 0).Select(i => i.Manifest.Id).ToHashSet();
        foreach (var item in listed.Where(i => screened.Contains((string)i!["id"]!)))
            { var shown = (string)item!["id"]! == "crud" ? Izzy(_work, "add", "crud", "--help", "--json") : Izzy(_work, "show", (string)item["kind"]!, (string)item["id"]!, "--json"); Assert.True(shown.Exit == 0, $"show {item["kind"]} {item["id"]}: {shown.Error}"); pictures.AddRange(JsonNode.Parse(shown.Out)!["screens"]!.AsArray().OfType<JsonObject>()); }
        // A block's layouts, each with its own; the block's picture is the default one's.
        var hero = JsonNode.Parse(Izzy(_work, "show", "block", "hero", "--json").Out)!;
        var layouts = hero["parameters"]!["properties"]!["Layout"]!;
        pictures.AddRange(layouts["x-pictures"]!.AsObject().Select(p => p.Value!.AsObject()));
        Assert.Equal((string)layouts["x-pictures"]![(string)layouts["default"]!]!["light"]!, (string)hero["picture"]!["light"]!);
        Assert.NotEmpty(pictures);

        var wrong = new List<string>();
        foreach (var picture in pictures)
        {
            var (width, height) = ((int)picture["width"]!, (int)picture["height"]!);
            foreach (var (key, scale) in new[] { ("light", 1), ("dark", 1), ("light2x", 2), ("dark2x", 2) })
            {
                var file = Path.Combine(wwwroot, ((string)picture[key]!)["https://izzyblazor.com/".Length..]);
                if (!File.Exists(file)) { wrong.Add($"{picture[key]} is missing"); continue; }
                var (w, h) = WebpSize(File.ReadAllBytes(file));
                if ((w, h) != (width * scale, height * scale)) wrong.Add($"{picture[key]} is {w} by {h}, not {width * scale} by {height * scale}");
            }
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    // A WebP's size from its header: VP8 (lossy), VP8L (lossless) or VP8X (extended).
    static (int Width, int Height) WebpSize(byte[] b) => System.Text.Encoding.ASCII.GetString(b, 12, 4) switch
    {
        "VP8 " => (BitConverter.ToUInt16(b, 26) & 0x3FFF, BitConverter.ToUInt16(b, 28) & 0x3FFF),
        "VP8L" => (1 + (b[21] | (b[22] & 0x3F) << 8), 1 + ((b[22] >> 6) | b[23] << 2 | (b[24] & 0x0F) << 10)),
        "VP8X" => (1 + (b[24] | b[25] << 8 | b[26] << 16), 1 + (b[27] | b[28] << 8 | b[29] << 16)),
        var other => throw new InvalidDataException($"Not a WebP chunk: {other}"),
    };

    public void Dispose() => Directory.Delete(_work, recursive: true);
}
