using System.Text.Json.Nodes;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Generation.Tests;

/// <summary>
/// izzy add component (the tag at the cursor), izzy show component, the tokens and the app's own settings, and
/// inspect and set: what izzy reads from an app's own IzzyBlazor package and changes on its pages.
/// </summary>
[Collection(ProjectBuild.Collection)]
public sealed class ComponentTests : IDisposable
{
    readonly string _work = Directory.CreateTempSubdirectory("izzy-components-").FullName;

    (int Exit, string Out, string Error) Izzy(params string[] args) => Izzy(ItemTier.Pro, args);

    // With no account service the run has the access it's given: an account's, or Pro's.
    (int Exit, string Out, string Error) Izzy(ItemTier access, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = new Cli.Cli(Path.Combine(ProjectBuild.RepoRoot, "catalog"), _work, output, error, access: access).Run(args);
        return (exit, output.ToString(), error.ToString());
    }

    // The IDE places a tag at the cursor, which is often in the page's C# or a tag's attributes: refused there, with
    // where it can go. A type Blazor can't infer is written on the tag.
    [Fact]
    public void A_tag_goes_only_where_markup_can_with_its_type()
    {
        ChangesetWriter.Apply(Generator.Generate(ProjectBuild.Item("blazor"), ProjectBuild.StarterSettings(), ProjectInfo.ForNewProject("Acme")), _work);
        const string weather = "Components/Pages/Weather.razor";
        var lines = File.ReadAllLines(Path.Combine(_work, weather));
        var code = Array.FindIndex(lines, l => l.StartsWith("@code", StringComparison.Ordinal)) + 1;
        var inCode = Izzy("add", "component", "Button", "--at", $"{weather}:{code + 1}");
        Assert.Equal(1, inCode.Exit);
        Assert.Contains($"{weather}:{code + 1} is inside the page's @code block", inCode.Error);
        var grid = Array.FindIndex(lines, l => l.TrimStart().StartsWith("<DataGrid", StringComparison.Ordinal)) + 1;
        Assert.Contains("is inside the <DataGrid> tag's attributes", Izzy("add", "component", "Button", "--at", $"{weather}:{grid + 1}").Error);

        var typed = Izzy("add", "component", "ChartLineSeries", "--type", "TItem=WeatherForecast", "--at", $"{weather}:{code}");
        Assert.True(typed.Exit == 0, typed.Error);
        Assert.Contains("<ChartLineSeries TItem=\"WeatherForecast\"", File.ReadAllText(Path.Combine(_work, weather)));
    }

    // An app restored against a package that holds the data is described by that data: its own version's.
    [Fact]
    public void An_app_is_described_by_the_data_in_its_own_package()
    {
        ChangesetWriter.Apply(Generator.Generate(ProjectBuild.Item("blazor"), ProjectBuild.StarterSettings(), ProjectInfo.ForNewProject("Acme")), _work);
        Assert.Equal("tool", (string)JsonNode.Parse(Izzy("show", "component", "--all", "--json").Out)!["source"]!);

        // What a restore leaves: obj/project.assets.json naming the package's folder, and the package with its data.
        var packages = Path.Combine(_work, "packages");
        var data = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "components.json")))!;
        data["version"] = "9.9.9";
        Directory.CreateDirectory(Path.Combine(packages, "izzyblazor.core", "9.9.9", "tools", "izzy"));
        File.WriteAllText(Path.Combine(packages, "izzyblazor.core", "9.9.9", "tools", "izzy", "components.json"), data.ToJsonString());
        Directory.CreateDirectory(Path.Combine(_work, "obj"));
        File.WriteAllText(Path.Combine(_work, "obj", "project.assets.json"), new JsonObject
        {
            ["libraries"] = new JsonObject { ["IzzyBlazor.Core/9.9.9"] = new JsonObject { ["type"] = "package", ["path"] = "izzyblazor.core/9.9.9" } },
            ["packageFolders"] = new JsonObject { [packages + Path.DirectorySeparatorChar] = new JsonObject() },
        }.ToJsonString());

        var described = JsonNode.Parse(Izzy("show", "component", "--all", "--json").Out)!;
        Assert.Equal("package", (string)described["source"]!);
        Assert.Equal("9.9.9", (string)described["version"]!);
        // A component's picture is of its docs page's first example.
        var button = described["components"]!.AsArray().First(c => (string)c!["name"]! == "Button")!;
        Assert.Equal("https://izzyblazor.com/img/components/button-dark.webp", (string)button["picture"]!["dark"]!);

        // The docs' code comes through as Markdown code, for a form to show in the editor's font.
        var chart = JsonNode.Parse(Izzy("show", "component", "chart", "--json").Out)!;
        Assert.Contains("such as `Refresh=\"TimeSpan.FromSeconds(5)\"`.", (string)chart["parameters"]!["properties"]!["Refresh"]!["description"]!);
    }

    // The CSS variables come from the library's own CSS and the registry: values per scheme, the names they
    // replaced, and IzzyTheme's settings by the option theme vars takes.
    [Fact]
    public void The_tokens_are_described_with_their_values_and_old_names()
    {
        var described = JsonNode.Parse(Izzy("list", "tokens", "--json").Out)!;
        var tokens = described["tokens"]!.AsArray().ToDictionary(t => (string)t!["name"]!);

        var fill = tokens["--ib-color-fill"]!;
        Assert.Equal(("Page and surfaces", "color", true), ((string)fill["group"]!, (string)fill["type"]!, (bool)fill["public"]!));
        Assert.StartsWith("#", (string)fill["light"]!);
        Assert.NotEqual((string)fill["light"]!, (string)fill["dark"]!);
        Assert.Equal(["--ib-color-surface-container"], fill["replaces"]!.AsArray().Select(n => (string)n!));
        // A family's member, and one read from another variable.
        Assert.Equal("0.75rem", (string)tokens["--ib-space-3"]!["light"]!);
        Assert.Equal("600", (string)tokens["--ib-weight-heading"]!["light"]!);
        // A component's own variable, which tokens.css doesn't declare, and one the library keeps to itself.
        Assert.Equal("--ib-radius-control", (string)tokens["--ib-btn-radius"]!["default"]!);
        Assert.False((bool)tokens["--ib-on-light"]!["public"]!);

        Assert.Equal("heading-weight", (string)described["theme"]!["properties"]!["HeadingWeight"]!["x-option"]!);
    }

    // An app's own color: its variables in theme.css (made and linked), its members beside the built-in ones, then
    // renamed wherever the app has it.
    [Fact]
    public void An_apps_own_token_is_added_and_renamed()
    {
        ChangesetWriter.Apply(Generator.Generate(ProjectBuild.Item("blazor"), ProjectBuild.StarterSettings(), ProjectInfo.ForNewProject("Acme")), _work);
        var result = Izzy("color", "add", "promo", "--light", "#7c3aed");
        Assert.Equal(0, result.Exit);

        var css = File.ReadAllText(Path.Combine(_work, "wwwroot", "theme.css"));
        Assert.Matches(@"--ib-color-promo: light-dark\(#7c3aed, #[0-9a-f]{6}\);", css);
        Assert.Matches(@"--ib-color-on-promo: light-dark\(#ffffff, #[0-9a-f]{6}\);", css);
        Assert.Contains("<link rel=\"stylesheet\" href=\"@Assets[\"theme.css\"]\" />", File.ReadAllText(Path.Combine(_work, "Components", "App.razor")));
        var members = File.ReadAllText(Path.Combine(_work, "Theme", "AppTokens.cs"));
        Assert.Contains("        /// <summary>A user-defined color.</summary>\n        public static Accent Promo => Accent.Token(\"promo\");", members);
        Assert.Contains("public static Color Promo => Color.Token(\"promo\");", members);
        // Which colors izzy worked out: a lifted dark one is, one given isn't.
        Assert.Equal(0, Izzy("color", "add", "wine", "--light", "#7a1a1a").Exit);
        Assert.Equal(0, Izzy("color", "add", "rust", "--light", "#7a1a1a", "--dark", "#ff0000", "--on", "#ffffff").Exit);
        var own = JsonNode.Parse(Izzy("color", "--json").Out)!["tokens"]!.AsArray().ToDictionary(t => (string)t!["name"]!, t => ((string)t!["darkFrom"]!, (string)t["onFrom"]!));
        Assert.Equal((("light", "color"), ("given", "given")), (own["wine"], own["rust"]));
        Assert.Equal(0, Izzy("color", "remove", "wine").Exit);
        Assert.Equal(0, Izzy("color", "remove", "rust").Exit);
        members = File.ReadAllText(Path.Combine(_work, "Theme", "AppTokens.cs"));
        // The person's own summary, which color add and rename keep and inspect shows.
        File.WriteAllText(Path.Combine(_work, "Theme", "AppTokens.cs"), members.Replace("/// <summary>A user-defined color.</summary>\n        public static Accent", "/// <summary>The upgrade banner's color.</summary>\n        public static Accent"));
        Assert.Equal(0, Izzy("color", "add", "promo", "--light", "#6d28d9").Exit);
        Assert.Equal(2, File.ReadAllText(Path.Combine(_work, "Theme", "AppTokens.cs")).Split("<summary>").Length - 1);

        File.AppendAllText(Path.Combine(_work, "Components", "Pages", "Home.razor"), "<Button Accent=\"Accent.Promo\">Upgrade</Button>\n");
        // A form's choices for the Button's Accent: the library's, then the app's own.
        var line = File.ReadAllLines(Path.Combine(_work, "Components", "Pages", "Home.razor")).Length;
        var accents = JsonNode.Parse(Izzy("inspect", $"Components/Pages/Home.razor:{line}:1", "--json").Out)!["choices"]!["Accent"]!.AsArray();
        Assert.Equal(["Primary", "Neutral", "Danger", "Promo"], accents.Select(a => (string)a!["name"]!));
        Assert.Equal("promo", (string)accents[3]!["token"]!);
        Assert.Equal("The upgrade banner's color.", (string)accents[3]!["summary"]!);

        Assert.Equal(0, Izzy("color", "rename", "promo", "offer").Exit);
        Assert.Contains("--ib-color-on-offer:", File.ReadAllText(Path.Combine(_work, "wwwroot", "theme.css")));
        Assert.Contains("/// <summary>The upgrade banner's color.</summary>\n        public static Accent Offer => Accent.Token(\"offer\");", File.ReadAllText(Path.Combine(_work, "Theme", "AppTokens.cs")));
        Assert.Contains("Accent=\"Accent.Offer\"", File.ReadAllText(Path.Combine(_work, "Components", "Pages", "Home.razor")));
    }

    // What the app is, set from the person's own images and words: the name in both Program.cs files and the
    // header, App.razor's head, a manifest made for the icons, the project file; then read back by izzy app.
    [Fact]
    public void An_apps_name_icons_and_description_are_set_and_described()
    {
        ChangesetWriter.Apply(Generator.Generate(ProjectBuild.Item("blazor"), ProjectBuild.StarterSettings("Interactivity=Auto"), ProjectInfo.ForNewProject("Acme")), _work);
        var images = Directory.CreateTempSubdirectory("izzy-images-").FullName;
        File.WriteAllBytes(Path.Combine(images, "touch.png"), Png(180));
        File.WriteAllText(Path.Combine(images, "Logo Mark.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 32 32\"><circle cx=\"16\" cy=\"16\" r=\"14\" /></svg>");

        var set = Izzy(ItemTier.Free, "app", "set", "--name", "Izzy CRM", "--description", "Deals & contacts for small teams.", "--icon", Path.Combine(images, "touch.png"),
            "--icon", Path.Combine(images, "Logo Mark.svg"), "--language", "en-US", "--author", "Appforia", "--version", "1.2.0");
        Assert.True(set.Exit == 0, set.Error);
        // The name changes in place, beside the app's component defaults (AppDefaults.Set).
        Assert.Contains("builder.Services.AddIzzyBlazor(o =>\n{\n    o.AppName = \"Izzy CRM\";\n    AppDefaults.Set(o);\n});", File.ReadAllText(Path.Combine(_work, "Acme", "Program.cs")).ReplaceLineEndings("\n"));
        Assert.Contains("builder.Services.AddIzzyBlazorCore(o =>\n{\n    o.AppName = \"Izzy CRM\";\n    AppDefaults.Set(o);\n});", File.ReadAllText(Path.Combine(_work, "Acme.Client", "Program.cs")).ReplaceLineEndings("\n"));
        Assert.Contains("<AppBrand Href=\"\" Icon=\"Lucide.Box\" Label=\"Izzy CRM\" />", File.ReadAllText(Path.Combine(_work, "Acme", "Components", "Layout", "MainLayout.razor")));
        var app = File.ReadAllText(Path.Combine(_work, "Acme", "Components", "App.razor")).ReplaceLineEndings("\n");
        Assert.Contains("<html lang=\"en-US\">", app);
        Assert.Contains("    <meta name=\"viewport\" content=\"width=device-width, initial-scale=1.0\" />\n    <meta name=\"description\" content=\"Deals &amp; contacts for small teams.\" />\n    <meta name=\"author\" content=\"Appforia\" />\n", app);
        // The icons in place of the starter's favicon, and the manifest after them.
        Assert.Contains("    <link rel=\"icon\" type=\"image/svg+xml\" href=\"icon.svg\" />\n    <link rel=\"apple-touch-icon\" href=\"apple-touch-icon.png\" />\n    <link rel=\"manifest\" href=\"manifest.webmanifest\" />\n", app);
        Assert.DoesNotContain("favicon.ico", app);
        Assert.Equal(Png(180), File.ReadAllBytes(Path.Combine(_work, "Acme", "wwwroot", "apple-touch-icon.png")));
        var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(_work, "Acme", "wwwroot", "manifest.webmanifest")))!;
        Assert.Equal(("Izzy CRM", "Deals & contacts for small teams."), ((string)manifest["name"]!, (string)manifest["description"]!));
        Assert.Equal(["icon.svg"], manifest["icons"]!.AsArray().Select(i => (string)i!["src"]!));
        var csproj = File.ReadAllText(Path.Combine(_work, "Acme", "Acme.csproj"));
        Assert.Contains("<Authors>Appforia</Authors>", csproj);
        Assert.Contains("<Version>1.2.0</Version>", csproj);
        Assert.Contains("No 192 and 512px PNG in the manifest", set.Error);

        var described = JsonNode.Parse(Izzy(ItemTier.Free, "app", "--json").Out)!;
        var settings = described["settings"]!["properties"]!;
        Assert.Equal("Izzy CRM", (string)settings["Name"]!["default"]!);
        Assert.Equal("en-US", (string)settings["Language"]!["default"]!);
        Assert.Equal("1.2.0", (string)settings["Version"]!["default"]!);
        Assert.Equal("icon", (string)settings["BrandIcon"]!["x-kind"]!);
        Assert.Equal(["Acme/wwwroot/icon.svg", "Acme/wwwroot/apple-touch-icon.png"], settings["Icons"]!["default"]!.AsArray().Select(i => (string)i!));
        Assert.Equal("180x180", (string)described["icons"]![1]!["sizes"]!);
        Assert.Contains(described["warnings"]!.AsArray(), w => ((string)w!).StartsWith("No 192 and 512px PNG", StringComparison.Ordinal));
        // An href through @Assets["…"] is read as its file, and the same settings again change nothing, keeping it.
        var appPath = Path.Combine(_work, "Acme", "Components", "App.razor");
        File.WriteAllText(appPath, File.ReadAllText(appPath).Replace("href=\"icon.svg\"", "href=\"@Assets[\"icon.svg\"]\"").Replace("href=\"apple-touch-icon.png\"", "href=\"@Assets[\"apple-touch-icon.png\"]\""));
        var assets = JsonNode.Parse(Izzy(ItemTier.Free, "app", "--json").Out)!;
        Assert.Equal(["Acme/wwwroot/icon.svg", "Acme/wwwroot/apple-touch-icon.png"], assets["settings"]!["properties"]!["Icons"]!["default"]!.AsArray().Select(i => (string)i!));
        Assert.DoesNotContain(assets["warnings"]!.AsArray(), w => ((string)w!).Contains("isn't in the project", StringComparison.Ordinal));
        Assert.Contains("Nothing to change", Izzy(ItemTier.Free, "app", "set", "--name", "Izzy CRM", "--icon", "Acme/wwwroot/icon.svg", "--icon", "Acme/wwwroot/apple-touch-icon.png", "--version", "1.2.0").Out);

        // Only a picture goes into wwwroot: a file of anything else is refused, whatever its name.
        File.WriteAllText(Path.Combine(images, "secrets.png"), "{\"key\": \"hunter2\"}");
        var refused = Izzy(ItemTier.Free, "app", "set", "--social-image", Path.Combine(images, "secrets.png"));
        Assert.Equal(1, refused.Exit);
        Assert.Contains("--social-image takes a PNG, JPEG, WebP or GIF picture", refused.Error);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_work, "Acme", "wwwroot"), "og-image.*"));

        // A PNG of that size: its IHDR is what izzy reads.
        static byte[] Png(int size)
        {
            var header = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' };
            return [.. header, .. BitConverter.GetBytes(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(size)), .. BitConverter.GetBytes(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(size)), 8, 6, 0, 0, 0, 0, 0, 0, 0];
        }
    }

    // The header's icon taken out, the app's own logo put there with one for dark mode, and an icon again; a Logo
    // the person wrote is left alone.
    [Fact]
    public void The_header_shows_no_icon_or_the_apps_own_logo()
    {
        ChangesetWriter.Apply(Generator.Generate(ProjectBuild.Item("blazor"), ProjectBuild.StarterSettings(), ProjectInfo.ForNewProject("Acme")), _work);
        var images = Directory.CreateTempSubdirectory("izzy-images-").FullName;
        const string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 32 32\"><circle cx=\"16\" cy=\"16\" r=\"14\" /></svg>";
        File.WriteAllText(Path.Combine(images, "acme mark.svg"), svg);
        File.WriteAllText(Path.Combine(images, "acme white.svg"), svg.Replace("<circle", "<circle fill=\"#fff\""));
        var layout = Path.Combine(_work, "Components", "Layout", "MainLayout.razor");
        string Layout() => File.ReadAllText(layout).ReplaceLineEndings("\n");
        var original = Layout();
        const string icon = "        <AppBrand Href=\"\" Icon=\"Lucide.Box\" Label=\"Acme\" />\n";
        Assert.Contains(icon, original);

        Assert.Equal(0, Izzy(ItemTier.Free, "app", "set", "--brand-icon", "").Exit);
        Assert.Equal(original.Replace(icon, "        <AppBrand Href=\"\" Label=\"Acme\" />\n"), Layout());

        var set = Izzy(ItemTier.Free, "app", "set", "--brand-image", Path.Combine(images, "acme mark.svg"), "--brand-image-dark", Path.Combine(images, "acme white.svg"), "--brand-hide-name", "true");
        Assert.True(set.Exit == 0, set.Error);
        var logo = "        <AppBrand Href=\"\" Label=\"Acme\" HideLabel>\n            <Logo><Image Src=\"logo.svg\" DarkSrc=\"logo-dark.svg\" Alt=\"\" Lazy=\"false\" Style=\"height: 1.5rem\" /></Logo>\n        </AppBrand>\n";
        Assert.Equal(original.Replace(icon, logo), Layout());
        Assert.Equal(svg, File.ReadAllText(Path.Combine(_work, "wwwroot", "logo.svg")));
        var settings = JsonNode.Parse(Izzy(ItemTier.Free, "app", "--json").Out)!["settings"]!["properties"]!;
        Assert.Equal(("", "wwwroot/logo.svg", "wwwroot/logo-dark.svg", true), ((string)settings["BrandIcon"]!["default"]!, (string)settings["BrandImage"]!["default"]!, (string)settings["BrandImageDark"]!["default"]!, (bool)settings["BrandHideName"]!["default"]!));
        // A form sends back what it was given: nothing changes.
        Assert.Contains("Nothing to change", Izzy(ItemTier.Free, "app", "set", "--brand-icon", "", "--brand-image", "wwwroot/logo.svg", "--brand-image-dark", "wwwroot/logo-dark.svg", "--brand-hide-name", "true").Out);

        // Back to an icon, the files left for the person to delete.
        var back = Izzy(ItemTier.Free, "app", "set", "--brand-icon", "Lucide.Box", "--brand-hide-name", "false");
        Assert.Contains("wwwroot/logo.svg is no longer in the header", back.Error);
        Assert.Equal(original.Replace(icon, "        <AppBrand Href=\"\" Label=\"Acme\" Icon=\"Lucide.Box\" />\n"), Layout());

        File.WriteAllText(layout, original.Replace(icon, "        <AppBrand Href=\"\" Label=\"Acme\">\n            <Logo><b>A</b></Logo>\n        </AppBrand>\n"));
        var own = Layout();
        Assert.Contains("has a Logo of its own", Izzy(ItemTier.Free, "app", "set", "--brand-image", Path.Combine(images, "acme mark.svg")).Error);
        Assert.Equal(own, Layout());
    }

    [Fact]
    public void A_tag_is_inspected_with_an_account_and_its_options_set_with_Pro()
    {
        ChangesetWriter.Apply(Generator.Generate(ProjectBuild.Item("blazor"), ProjectBuild.StarterSettings(), ProjectInfo.ForNewProject("Acme")), _work);
        const string page = "Components/Pages/Orders.razor";
        // A tag over two lines, with a value that's an expression and one that's text.
        File.WriteAllText(Path.Combine(_work, page), "@page \"/orders\"\n\n<Card>\n    <Button Variant=\"ButtonVariant.Outline\" Size=\"@_size\" Submit\n            Href=\"a&amp;b\">Save</Button>\n</Card>\n");

        var tag = JsonNode.Parse(Izzy(ItemTier.Account, "inspect", $"{page}:4:8", "--json").Out)!;
        Assert.Equal("Button", (string)tag["component"]!);
        var attributes = tag["attributes"]!.AsArray().ToDictionary(a => (string)a!["name"]!, a => a!);
        Assert.Equal("Outline", (string)attributes["Variant"]["value"]!);
        Assert.Equal("_size", (string)attributes["Size"]["expression"]!);
        Assert.Null(attributes["Variant"]["expression"]);
        Assert.True((bool)attributes["Submit"]["value"]!);
        Assert.Equal("a&b", (string)attributes["Href"]["value"]!);
        // From inside its content too.
        Assert.Contains("\"component\": \"Card\"", Izzy(ItemTier.Account, "inspect", $"{page}:6:1", "--json").Out);

        // A comment over two lines above a tag, with Windows line endings: the line under it is the tag's.
        File.WriteAllText(Path.Combine(_work, "Components/Pages/Notes.razor"), "@page \"/notes\"\r\n\r\n@* A sample page. Its headings\r\n   list themselves. *@\r\n<Column Gap=\"4\">\r\n</Column>\r\n");
        Assert.Contains("\"component\": \"Column\"", Izzy(ItemTier.Account, "inspect", "Components/Pages/Notes.razor:5:2", "--json").Out);

        // Logged out there is no panel and no editing; a free account does both.
        Assert.Equal(4, Izzy(ItemTier.Free, "inspect", $"{page}:4:8", "--json").Exit);
        Assert.Equal(4, Izzy(ItemTier.Free, "set", $"{page}:4:8", "--variant", "Ghost").Exit);

        Assert.Equal(0, Izzy(ItemTier.Account, "set", $"{page}:4:8", "--variant", "ghost", "--full-width", "--unset", "submit").Exit);
        Assert.Contains("    <Button Variant=\"ButtonVariant.Ghost\" Size=\"@_size\"\n            Href=\"a&amp;b\" FullWidth>Save</Button>\n", File.ReadAllText(Path.Combine(_work, page)));
    }

    public void Dispose()
    {
        try { Directory.Delete(_work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
