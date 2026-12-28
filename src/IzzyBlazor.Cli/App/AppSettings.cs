using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IzzyBlazor.Cli;

/// <summary>
/// What the app is (izzy app, izzy app set): its name in Program.cs (<c>AddIzzyBlazor(o =&gt; o.AppName = …)</c>)
/// and on each layout's AppBrand, App.razor's head (language, description, site icons, social tags, the
/// manifest's link), wwwroot/manifest.webmanifest, and the server project's package properties. izzy points the
/// app at images the person has; it never makes or resizes one.
/// </summary>
static partial class AppSettings
{
    /// <summary>A setting: its name in the schema, the option that sets it, its title, and what it says.</summary>
    public sealed record Setting(string Name, string Option, string Title, string Description);

    public static readonly Setting[] All =
    [
        new("Name", "name", "Name", "The app's name: AddIzzyBlazor's AppName in Program.cs (and the .Client project's), so AppTitle adds it to every page's title, each layout's AppBrand that said the old name, the manifest's name and og:site_name."),
        new("NameInTitle", "name-in-title", "Name in page titles", "Whether AppTitle adds the name to each page's title (Deals · Izzy CRM). Off sets AppNameInTitle = false."),
        new("ShortName", "short-name", "Short name", "The manifest's short_name: the name under an installed app's icon, 12 characters or fewer."),
        new("Description", "description", "Description", "What the app is, in a sentence: <meta name=\"description\">, the manifest's description and og:description. Search results show it under the title."),
        new("Language", "language", "Language", "The language of the app's pages, as a BCP 47 tag such as en or en-US: <html lang>. Screen readers pronounce the pages by it."),
        new("Icons", "icon", "Site icons", "The images the browser shows for the app (SVG, PNG or ICO, once per file), as paths from the app's folder or full paths: copied into wwwroot and linked in App.razor's head, with a 180px PNG as the iPhone's home screen icon and 192 and 512px PNGs and the SVG in the manifest. --icon \"\" takes them all out. izzy doesn't make or resize images."),
        new("BrandIcon", "brand-icon", "Header icon", "The icon beside the name in each layout's AppBrand, such as Lucide.Handshake. Empty for none; it takes the place of a header image izzy wrote."),
        new("BrandImage", "brand-image", "Header image", "The app's own logo in each layout's AppBrand in place of the icon, an SVG or PNG as a path from the app's folder or a full path: copied into wwwroot as logo.svg or logo.png (one already in wwwroot is used where it is). Empty for none."),
        new("BrandImageDark", "brand-image-dark", "Header image, dark mode", "The logo the header shows in the dark scheme, beside a header image: an SVG or PNG as a path from the app's folder or a full path, copied into wwwroot as logo-dark.svg or logo-dark.png. Empty shows the one image in both."),
        new("BrandHideName", "brand-hide-name", "Hide the name in the header", "Whether each AppBrand shows only its icon or image (HideLabel), for a logo that already spells the name. Screen readers still get the name."),
        new("SocialImage", "social-image", "Social image", "The picture a link to the app shows in chat and social posts (1200×630 is usual), a PNG, JPEG, WebP or GIF as a path from the app's folder or a full path: copied into wwwroot as og:image, with twitter:card summary_large_image."),
        new("SocialTitle", "social-title", "Social title", "The title a link to the app shows in chat and social posts: og:title."),
        new("Author", "author", "Author", "Who made the app: the project's Authors and <meta name=\"author\">."),
        new("Company", "company", "Company", "The project's Company."),
        new("Copyright", "copyright", "Copyright", "The project's Copyright, such as © 2026 Appforia."),
        new("License", "license", "License", "The project's PackageLicenseExpression, as an SPDX id such as MIT or Apache-2.0."),
        new("Repository", "repository", "Repository", "The project's RepositoryUrl, such as https://github.com/acme/crm."),
        new("Version", "version", "Version", "The project's Version, such as 1.2.0."),
    ];

    /// <summary>The project properties the publishing settings write, by setting.</summary>
    static readonly Dictionary<string, string> Properties = new()
    {
        ["Author"] = "Authors", ["Company"] = "Company", ["Copyright"] = "Copyright",
        ["License"] = "PackageLicenseExpression", ["Repository"] = "RepositoryUrl", ["Version"] = "Version",
    };

    /// <summary>The app's files these settings live in, from its folder.</summary>
    sealed record Files(string ProgramCs, string? ClientProgramCs, string AppRazor, string WwwRoot, string Csproj);

    static Files Locate(ProjectInfo project)
    {
        var sources = AppTokens.Sources(project).ToList();
        // Program.cs first; a server's search leaves out the .Client project's files.
        string? Find(string prefix, string call) =>
            sources.Where(s => s.Path.StartsWith(prefix, StringComparison.Ordinal) && s.Path.EndsWith(".cs", StringComparison.Ordinal)
                    && (project.Client is null || prefix == project.Client || !s.Path.StartsWith(project.Client, StringComparison.Ordinal))
                    && s.Text.Contains(call + "(", StringComparison.Ordinal))
                .OrderBy(s => s.Path == prefix + "Program.cs" ? 0 : 1)
                .FirstOrDefault(s => OptionsCall(s.Text, call) is not null).Path;
        var server = Find(project.Host, "AddIzzyBlazor") ?? Find(project.Host, "AddIzzyBlazorCore") ?? project.Host + "Program.cs";
        var client = project.Client is null ? null : Find(project.Client, "AddIzzyBlazorCore") ?? (project.ReadFile(project.Client + "Program.cs") is not null ? project.Client + "Program.cs" : null);
        var app = project.Host + "Components/App.razor";
        if (project.ReadFile(app) is null)
            app = sources.Where(s => s.Path.EndsWith(".razor", StringComparison.Ordinal) && Regex.IsMatch(s.Text, @"<head\b", RegexOptions.IgnoreCase)).Select(s => s.Path).FirstOrDefault() ?? app;
        return new Files(server, client, app, project.Host + "wwwroot/", project.Host + project.Name + ".csproj");
    }

    // ---------------------------------------------------------------- What the app has

    /// <summary>The app as it is: each setting's value, its site icons and what's missing or half applied.</summary>
    public sealed record State(Dictionary<string, JsonNode?> Values, List<JsonObject> Icons, List<string> Warnings);

    public static State Read(ProjectInfo project)
    {
        var files = Locate(project);
        var values = new Dictionary<string, JsonNode?>();
        var warnings = new List<string>();
        var program = project.ReadFile(files.ProgramCs);
        var server = program is null ? null : ReadOptions(program, "AddIzzyBlazor") ?? ReadOptions(program, "AddIzzyBlazorCore");
        var name = server?.GetValueOrDefault("AppName");
        values["Name"] = name ?? "";
        values["NameInTitle"] = server?.GetValueOrDefault("AppNameInTitle") is "false" ? false : true;
        if (program is null) warnings.Add($"{files.ProgramCs} isn't there, so izzy can't read the app's name.");
        else if (server is null) warnings.Add($"{files.ProgramCs} doesn't call AddIzzyBlazor(), so the library's services and the app's name aren't set up. izzy init sets it up.");
        else if (name is null)
        {
            // Pages with <PageTitle> don't add the name once it's there: the command changes them too.
            var pageTitles = AppTokens.Sources(project).Any(s => s.Path.EndsWith(".razor", StringComparison.Ordinal) && Regex.IsMatch(s.Text, @"<PageTitle\b"));
            warnings.Add(pageTitles
                ? $"{files.ProgramCs} gives the app no name (AddIzzyBlazor's AppName), so page titles don't end with it. izzy app set --name \"<name>\" --titles app sets it and moves the pages from <PageTitle> to <AppTitle>, which adds it."
                : $"{files.ProgramCs} gives the app no name (AddIzzyBlazor's AppName), so page titles don't end with it. izzy app set --name \"<name>\" sets it.");
        }
        if (files.ClientProgramCs is { } clientPath && project.ReadFile(clientPath) is { } clientCode)
        {
            var client = ReadOptions(clientCode, "AddIzzyBlazorCore");
            if (client is null) warnings.Add($"{clientPath} doesn't call AddIzzyBlazorCore(), so pages the browser renders don't get the app's name.");
            else if (client.GetValueOrDefault("AppName") != name || (client.GetValueOrDefault("AppNameInTitle") ?? "true") != (server?.GetValueOrDefault("AppNameInTitle") ?? "true"))
                warnings.Add($"{clientPath} names the app {Quote(client.GetValueOrDefault("AppName"))} and {files.ProgramCs} {Quote(name)}: a page's title changes when the browser takes it over. izzy app set --name writes both.");
        }

        var brands = Brands(project);
        // A Logo is shown in the icon's place, so an icon beside one isn't the header's.
        values["BrandIcon"] = brands.Where(b => b.Body is BrandBody.None).Select(b => b.Icon).FirstOrDefault(i => i is not null) ?? "";
        var logo = brands.FirstOrDefault(b => b.Image is not null);
        string Shown(string? src) => src is null ? "" : Local(files, src) ?? src;
        values["BrandImage"] = Shown(logo?.Src);
        values["BrandImageDark"] = Shown(logo?.DarkSrc);
        values["BrandHideName"] = brands.Any(b => b.HideName);
        foreach (var b in brands.Where(b => b.Body is BrandBody.Own)) warnings.Add($"{b.Path}:{b.Line}'s AppBrand has a Logo of its own, which izzy app set leaves as it is.");
        foreach (var path in brands.SelectMany(b => new[] { b.Src, b.DarkSrc }).OfType<string>().Select(s => Local(files, s)).OfType<string>().Distinct().Where(p => ReadBytes(project, p) is null))
            warnings.Add($"The header shows {path}, which isn't in the project.");
        foreach (var b in brands.Where(b => b.Label is not null && name is not null && !Says(b.Label, name)))
            warnings.Add($"{b.Path}:{b.Line}'s AppBrand says \"{b.Label}\", and {files.ProgramCs} names the app \"{name}\".");
        if (name is not null && server?.GetValueOrDefault("AppNameInTitle") is not "false")
        {
            var titles = AppTokens.Sources(project).Where(s => s.Path.EndsWith(".razor", StringComparison.Ordinal) && Regex.IsMatch(s.Text, @"<PageTitle\b")).Select(s => s.Path).ToList();
            if (titles.Count > 0)
                warnings.Add($"{Count(titles.Count, "page uses", "pages use")} <PageTitle>, so {(titles.Count == 1 ? "its title doesn't" : "their titles don't")} end with the app's name: use <AppTitle> ({string.Join(", ", titles)}). izzy app set --titles app changes {(titles.Count == 1 ? "it" : "them")}.");
        }

        var app = project.ReadFile(files.AppRazor);
        var head = app is null ? null : new Head(app) is { Valid: true } h ? h : null;
        if (app is null) warnings.Add($"{files.AppRazor} isn't there, so izzy can't read the page's head.");
        values["Language"] = app is not null && Regex.Match(app, @"<html\b[^>]*\blang\s*=\s*""(?<l>[^""]*)""", RegexOptions.IgnoreCase) is { Success: true } lang ? lang.Groups["l"].Value : "";
        if (app is not null && (string?)values["Language"] == "") warnings.Add($"{files.AppRazor}'s <html> has no lang, so a screen reader guesses the language. izzy app set --language en sets it.");
        var description = head?.Meta("name", "description");
        values["Description"] = description ?? "";
        if (head is not null && description is null) warnings.Add("The app has no description (<meta name=\"description\">), so search results make one from the page. izzy app set --description sets it.");
        values["SocialTitle"] = head?.Meta("property", "og:title") ?? "";
        var image = head?.Meta("property", "og:image");
        values["SocialImage"] = image is null ? "" : Local(files, image) ?? image;
        if (image is not null && !Uri.IsWellFormedUriString(image, UriKind.Absolute)) warnings.Add(OgImageNote(image));

        // The icons the head links, each read from its file.
        var icons = new List<JsonObject>();
        var found = new List<(string Kind, int Width, int Height)>();
        foreach (var link in head?.Links().Where(l => IconRels.Contains(l.Rel)) ?? [])
        {
            var path = Local(files, link.Href);
            var bytes = path is null ? null : ReadBytes(project, path);
            var (kind, sizes) = bytes is null ? (Kind(link.Href, link.Type), new List<(int, int)>()) : Sniff(bytes);
            icons.Add(new JsonObject
            {
                ["path"] = path, ["href"] = link.Href, ["rel"] = link.Rel, ["type"] = MediaType(kind) ?? link.Type,
                ["sizes"] = kind == "svg" ? "any" : sizes.Count == 0 ? link.Sizes : string.Join(' ', sizes.Select(s => $"{s.Item1}x{s.Item2}")),
                ["exists"] = bytes is not null,
            });
            if (bytes is null) warnings.Add($"{files.AppRazor} links {link.Href} as an icon, and {path ?? link.Href} isn't in the project.");
            else if (link.Rel == "apple-touch-icon") found.Add(("apple", sizes.FirstOrDefault().Item1, sizes.FirstOrDefault().Item2));
            else found.AddRange(sizes.Count == 0 ? [(kind ?? "", 0, 0)] : sizes.Select(s => (kind ?? "", s.Item1, s.Item2)));
        }

        // The manifest the head links, with its icons.
        var manifestHref = head?.Links().FirstOrDefault(l => l.Rel == "manifest")?.Href;
        var manifestPath = manifestHref is null ? null : Local(files, manifestHref);
        var manifest = manifestPath is null ? null : Manifest(project.ReadFile(manifestPath));
        values["ShortName"] = (string?)manifest?["short_name"] ?? "";
        if (manifestHref is not null && manifest is null) warnings.Add($"{files.AppRazor} links the manifest {manifestHref}, and izzy can't read {manifestPath ?? manifestHref}.");
        if (manifest is not null)
        {
            if (name is not null && (string?)manifest["name"] is { } manifestName && manifestName != name)
                warnings.Add($"{manifestPath}'s name is \"{manifestName}\", and {files.ProgramCs} names the app \"{name}\".");
            foreach (var icon in manifest["icons"] as JsonArray ?? [])
                if ((string?)icon?["src"] is { } src && ManifestFile(files, manifestPath!, src) is { } iconPath && ReadBytes(project, iconPath) is { } bytes)
                {
                    var (kind, sizes) = Sniff(bytes);
                    found.AddRange(sizes.Select(s => ("manifest-" + kind, s.Item1, s.Item2)));
                    if (kind == "svg") found.Add(("manifest-svg", 0, 0));
                    // One the head doesn't link too (the 192 and 512px PNGs), so a form gives every icon back.
                    if (!icons.Any(i => (string?)i["path"] == iconPath))
                        icons.Add(new JsonObject
                        {
                            ["path"] = iconPath, ["href"] = src, ["rel"] = "manifest", ["type"] = MediaType(kind),
                            ["sizes"] = kind == "svg" ? "any" : string.Join(' ', sizes.Select(s => $"{s.Item1}x{s.Item2}")), ["exists"] = true,
                        });
                }
        }
        warnings.AddRange(IconWarnings(found, manifest is not null, icons.Any(i => (string)i["rel"]! != "manifest")));
        values["Icons"] = new JsonArray(icons.Select(i => (JsonNode?)((string?)i["path"] ?? (string)i["href"]!)).ToArray());

        // The publishing properties, from the server project.
        var csproj = project.ReadFile(files.Csproj) ?? "";
        foreach (var (setting, property) in Properties)
            values[setting] = Regex.Match(csproj, $@"<{property}>(?<v>[^<]*)</{property}>") is { Success: true } m ? WebUtility.HtmlDecode(m.Groups["v"].Value.Trim()) : "";
        return new State(values, icons, warnings);
    }

    static string Quote(string? name) => name is null ? "nothing" : $"\"{name}\"";

    static string Count(int n, string one, string many) => n == 1 ? "1 " + one : $"{n} {many}";

    /// <summary>The settings as JSON Schema, each with the app's value as its default.</summary>
    public static JsonObject Schema(State state)
    {
        var properties = new JsonObject();
        foreach (var s in All)
        {
            var p = new JsonObject
            {
                ["type"] = s.Name is "NameInTitle" or "BrandHideName" ? "boolean" : s.Name == "Icons" ? "array" : "string",
                ["title"] = s.Title, ["description"] = s.Description, ["x-option"] = s.Option,
            };
            if (s.Name == "Icons")
            {
                // Paths from the app's folder, as the defaults are; app set takes a full path too.
                p["items"] = new JsonObject { ["type"] = "string", ["x-format"] = "file", ["x-relative"] = true, ["x-accept"] = new JsonArray(".svg", ".png", ".ico") };
                p["x-format"] = "file";
                p["x-relative"] = true;
            }
            if (s.Name == "SocialImage") { p["x-format"] = "file"; p["x-relative"] = true; p["x-accept"] = new JsonArray(".png", ".jpg", ".jpeg", ".webp", ".gif"); }
            if (s.Name is "BrandImage" or "BrandImageDark") { p["x-format"] = "file"; p["x-relative"] = true; p["x-accept"] = new JsonArray(".svg", ".png"); }
            if (s.Name == "BrandIcon") p["x-kind"] = "icon";
            if (s.Name == "License") p["x-format"] = "spdx";
            if (s.Name == "Repository") p["x-format"] = "uri";
            if (s.Name is "Name" or "Description" or "Icons") p["x-priority"] = "important";
            p["default"] = state.Values.GetValueOrDefault(s.Name)?.DeepClone();
            properties[s.Name] = p;
        }
        return new JsonObject { ["type"] = "object", ["properties"] = properties };
    }

    // ---------------------------------------------------------------- Changing it

    /// <summary>An image given for --icon, --social-image or --brand-image: where it is and its bytes.</summary>
    public sealed record Image(string Given, string FullPath, byte[] Bytes);

    /// <summary>
    /// The changes that set what's given, each where it belongs. <paramref name="values"/> holds the text
    /// settings by name (empty removes a tag or property); <paramref name="icons"/> the site icons, all of them.
    /// </summary>
    public static Changeset Set(ProjectInfo project, Components library, IReadOnlyDictionary<string, string> values, IReadOnlyList<Image>? icons, Image? socialImage, IReadOnlyCollection<string>? iconNames, Image? brandImage = null, Image? brandImageDark = null)
    {
        var files = Locate(project);
        var warnings = new List<string>();
        var creates = new List<FileCreate>();
        var inserts = new List<TextInsert>();
        var texts = new Dictionary<string, (string Original, string Text)>(StringComparer.Ordinal);
        string? Text(string path)
        {
            if (texts.TryGetValue(path, out var t)) return t.Text;
            if (project.ReadFile(path) is not { } read) return null;
            texts[path] = (read, read);
            return read;
        }
        void Write(string path, string text) => texts[path] = (texts[path].Original, text);
        string? Given(string name) => values.TryGetValue(name, out var v) ? v : null;

        var before = Read(project);
        var oldName = (string?)before.Values["Name"] is { Length: > 0 } n ? n : null;
        var name = Given("Name");
        if (name is { Length: 0 }) throw new UsageException("--name needs the app's name, such as --name \"Izzy CRM\".");
        bool? inTitle = Given("NameInTitle") is { } t2 ? (bool.TryParse(t2, out var b) ? b : throw new UsageException($"--name-in-title is true or false, not \"{t2}\".")) : null;
        if (Given("Language") is { Length: 0 }) throw new UsageException("--language needs a language, such as --language en: the page's <html> keeps one, so screen readers read the pages in it.");
        // Only images go into wwwroot, each under the name its own bytes give it: a file of anything else is refused.
        foreach (var icon in icons ?? [])
            if (Sniff(icon.Bytes).Kind is not ("svg" or "png" or "ico")) throw new UsageException($"--icon takes an SVG, PNG or ICO file: {icon.Given} isn't one.");
        var socialKind = socialImage is null ? null : Sniff(socialImage.Bytes).Kind;
        if (socialImage is not null && socialKind is not ("png" or "jpeg" or "webp" or "gif"))
            throw new UsageException($"--social-image takes a PNG, JPEG, WebP or GIF picture: {socialImage.Given} isn't one.");

        // Program.cs, and the .Client project's: the options' lambda.
        if (name is not null || inTitle is not null)
        {
            var changes = new List<(string Property, string? Value)>();
            if (name is not null) changes.Add(("AppName", SymbolDisplay.FormatLiteral(name, quote: true)));
            if (inTitle is not null) changes.Add(("AppNameInTitle", inTitle.Value ? null : "false"));
            foreach (var (path, call) in new[] { (files.ProgramCs, "AddIzzyBlazor"), (files.ClientProgramCs, "AddIzzyBlazorCore") })
            {
                if (path is null) continue;
                if (Text(path) is not { } code) { warnings.Add($"{path} isn't there: set AppName where the app calls AddIzzyBlazor()."); continue; }
                var edited = EditOptions(code, call, changes) ?? (call == "AddIzzyBlazor" ? EditOptions(code, "AddIzzyBlazorCore", changes) : null);
                if (edited is null) warnings.Add($"{path} doesn't call {call}() as izzy can change it (o => o.AppName = …): set the name there by hand.");
                else Write(path, edited);
            }
        }

        // Each layout's AppBrand: the label that said the old name (or the project's), and what's beside it.
        var brandIcon = Given("BrandIcon");
        if (brandIcon is { Length: > 0 } && iconNames is not null && !iconNames.Contains(brandIcon))
            throw new UsageException($"IzzyBlazor has no icon {brandIcon}. izzy list icons <word> finds one, written as Lucide.Handshake. --brand-image takes an image of your own.");
        bool? hideName = Given("BrandHideName") is { } t3 ? (bool.TryParse(t3, out var hide) ? hide : throw new UsageException($"--brand-hide-name is true or false, not \"{t3}\".")) : null;
        if (brandIcon is { Length: > 0 } && (brandImage ?? brandImageDark) is not null) throw new UsageException("The header shows an icon or an image: give --brand-icon or --brand-image, not both.");
        foreach (var (image, option) in new[] { (brandImage, "brand-image"), (brandImageDark, "brand-image-dark") })
            if (image is not null && Sniff(image.Bytes).Kind is not ("svg" or "png")) throw new UsageException($"--{option} takes an SVG or PNG file: {image.Given} isn't one.");
        var noImage = brandImage is null && Given("BrandImage") is { Length: 0 };
        var noDark = brandImageDark is null && Given("BrandImageDark") is { Length: 0 };
        if (name is not null || brandIcon is not null || brandImage is not null || brandImageDark is not null || noImage || noDark || hideName is not null)
        {
            var brands = Brands(project);
            if (brandImageDark is not null && brandImage is null && (noImage || (brands.Count > 0 && !brands.Any(b => b.Image is not null))))
                throw new UsageException("--brand-image-dark is the dark scheme's version of the header's image: give --brand-image too.");
            var changesLogo = brandIcon is not null || brandImage is not null || brandImageDark is not null || noImage || noDark;
            // Copied only when an AppBrand will show it.
            var takes = brands.Any(b => b.Body is not BrandBody.Own);
            string? Copied(Image? image, string file) => image is null || !takes ? null
                : string.Join('/', Place(files, image, $"{file}.{Sniff(image.Bytes).Kind}", project, creates, warnings).Split('/').Select(Uri.EscapeDataString));
            var src = Copied(brandImage, "logo");
            var dark = Copied(brandImageDark, "logo-dark");
            var shown = new HashSet<string>(StringComparer.Ordinal);
            var hidden = new List<string>();
            foreach (var group in brands.GroupBy(b => b.Path))
            {
                var page = Text(group.Key)!;
                // From the last one up, so an edit doesn't move the ones still to come.
                foreach (var brand in group.Reverse())
                {
                    var set = new List<(string, string?)>();
                    if (name is not null && brand.Label is { } label && new[] { name, oldName, project.Name }.Where(n => Says(label, n)).MaxBy(n => n!.Length) is { } said && said != name) set.Add(("Label", name + label[said.Length..]));
                    var own = brand.Body is BrandBody.Own;
                    if (own && changesLogo) warnings.Add($"{group.Key}:{brand.Line}'s AppBrand has a Logo of its own: izzy left it. To let izzy set the header's icon or image, take the <Logo> out.");
                    // What it has once this is done: a new image, the one it had, or none; and an icon only with no image.
                    var image = own ? null : src ?? (brandIcon is not null || noImage ? null : brand.Src);
                    var imageDark = image is null || noDark ? null : dark ?? brand.DarkSrc;
                    var icon = own ? brand.Icon : image is not null ? null : brandIcon is { Length: > 0 } ? brandIcon : brandIcon is null ? brand.Icon : null;
                    if (!own && changesLogo)
                    {
                        if (icon != brand.Icon) set.Add(("Icon", icon));
                        if (image != brand.Src || imageDark != brand.DarkSrc) page = WithImage(page, group.Key, brand, library, image, imageDark);
                        foreach (var old in new[] { brand.Src, brand.DarkSrc })
                            if (old is not null && Local(files, old) is { } path) hidden.Add(path);
                        foreach (var now in new[] { image, imageDark })
                            if (now is not null && Local(files, now) is { } path) shown.Add(path);
                        if (src is not null && dark is null && imageDark is not null && src != brand.Src)
                            warnings.Add($"{group.Key}:{brand.Line}'s AppBrand still shows {imageDark} in the dark scheme: --brand-image-dark <file> changes it, and --brand-image-dark \"\" takes it out.");
                    }
                    var nothing = !own && icon is null && image is null;
                    if (nothing && hideName == true) throw new UsageException($"{group.Key}:{brand.Line}'s AppBrand would show nothing with no icon, no image and its name hidden: give --brand-image or --brand-icon, or --brand-hide-name false.");
                    if (nothing && brand.HideName && hideName is null)
                    {
                        set.Add(("HideLabel", null));
                        warnings.Add($"{group.Key}:{brand.Line}'s AppBrand shows its name again: with no icon or image, a hidden name left it empty.");
                    }
                    else if (hideName is { } h && h != brand.HideName) set.Add(("HideLabel", h ? "true" : null));
                    if (set.Count > 0) page = ChangesetWriter.Merge(page, TagEdit.Set(page, group.Key, RazorPage.TagAt(page, brand.Tag.Start)!, library, set));
                }
                Write(group.Key, page);
                foreach (var brand in group.Where(b => name is not null && b.Label is { } l && !Says(l, name) && !Says(l, oldName) && !Says(l, project.Name)))
                    warnings.Add($"{group.Key}:{brand.Line}'s AppBrand says \"{brand.Label}\", which isn't the app's old name: izzy left it.");
            }
            foreach (var path in hidden.Distinct().Where(p => !shown.Contains(p) && ReadBytes(project, p) is not null))
                warnings.Add($"{path} is no longer in the header: delete it if nothing else uses it.");
            if (brands.Count == 0)
                foreach (var option in All.Where(s => s.Name.StartsWith("Brand", StringComparison.Ordinal) && Given(s.Name) is not null).Select(s => s.Option))
                    warnings.Add($"No layout has an AppBrand, so --{option} has nowhere to go.");
        }

        // --titles app: every page's <PageTitle> becomes <AppTitle>, its title kept, so it ends with the app's name.
        if (Given("Titles") is { } titlesTo)
        {
            if (titlesTo != "app") throw new UsageException($"--titles takes app (every page's <PageTitle> becomes <AppTitle>), not \"{titlesTo}\".");
            foreach (var (path, _) in AppTokens.Sources(project).Where(s => s.Path.EndsWith(".razor", StringComparison.Ordinal)))
            {
                if (Text(path) is not { } page || !Regex.IsMatch(page, @"</?PageTitle\b")) continue;
                Write(path, Regex.Replace(page, @"(</?)PageTitle\b", "${1}AppTitle"));
            }
        }

        // App.razor's head, and the manifest.
        var appText = Text(files.AppRazor);
        var head = appText is null ? null : new Head(appText) is { Valid: true } valid ? valid : null;
        var description = Given("Description");
        var language = Given("Language");
        var socialTitle = Given("SocialTitle");
        var author = Given("Author");
        var shortName = Given("ShortName");
        var touchesHead = description is not null || language is not null || socialTitle is not null || author is not null || name is not null || icons is not null || socialImage is not null || shortName is not null;
        if (touchesHead && head is null) warnings.Add($"{files.AppRazor} isn't there, so the page's head wasn't changed.");
        // The Open Graph tags go in once the app has one, or this run gives the picture or title.
        var social = head is not null && (head.HasOpenGraph || socialImage is not null || !string.IsNullOrEmpty(socialTitle));
        if (head is not null)
        {
            if (language is not null) head.Language(language);
            if (description is not null) head.SetMeta("name", "description", description);
            if (author is not null) head.SetMeta("name", "author", author);
            if (social)
            {
                // Tags made now take the app's name and description as they are.
                var siteName = name ?? (head.Meta("property", "og:site_name") is null ? oldName : null);
                var ogDescription = description ?? (head.Meta("property", "og:description") is null && (string?)before.Values["Description"] is { Length: > 0 } d ? d : null);
                if (siteName is not null) head.SetMeta("property", "og:site_name", siteName);
                if (socialTitle is not null) head.SetMeta("property", "og:title", socialTitle);
                if (ogDescription is not null) head.SetMeta("property", "og:description", ogDescription);
            }
        }
        if (socialImage is not null && head is not null)
        {
            var href = Place(files, socialImage, "og-image." + (socialKind == "jpeg" ? "jpg" : socialKind), project, creates, warnings);
            var content = "/" + href;
            head.SetMeta("property", "og:image", content);
            head.SetMeta("name", "twitter:card", "summary_large_image");
            warnings.Add(OgImageNote(content));
        }
        else if (values.TryGetValue("SocialImage", out var clear) && clear.Length == 0 && head is not null)
        {
            head.SetMeta("property", "og:image", "");
            if (head.Meta("name", "twitter:card") == "summary_large_image") head.SetMeta("name", "twitter:card", "summary");
        }

        // The site icons: each copied into wwwroot under the name browsers and guides expect, then linked.
        var manifestIcons = new JsonArray();
        // The icon files no longer linked or listed (said once each, unless one is linked still), and the ones linked now.
        var dropped = new Dictionary<string, string>(StringComparer.Ordinal);
        var keep = new HashSet<string>(StringComparer.Ordinal);
        if (icons is not null && head is not null)
        {
            var links = new List<string>();
            // Written as the app's icon links are: through @Assets["…"] when they were, for its fingerprinted files.
            var assets = head.Links().Any(l => IconRels.Contains(l.Rel) && l.Href.StartsWith("@Assets[", StringComparison.Ordinal));
            string Linked(string href) => assets ? $"@Assets[\"{href}\"]" : href;
            var kinds = new List<(string Kind, int Width, int Height)>();
            var placed = new List<(string Kind, int W, int H, string Href, string Sizes)>();
            var roles = new List<string>();
            foreach (var icon in icons)
            {
                var (sniffed, sizes) = Sniff(icon.Bytes);
                var kind = sniffed!;
                if (kind == "png" && sizes is [(0, _) or (_, 0)]) throw new UsageException($"{icon.Given} has no size izzy can read.");
                var (w, h) = sizes.FirstOrDefault();
                var file = kind switch
                {
                    "svg" => "icon.svg",
                    "ico" => "favicon.ico",
                    _ when w == 180 && h == 180 => "apple-touch-icon.png",
                    _ => w == h ? $"icon-{w}.png" : $"icon-{w}x{h}.png",
                };
                // By what the icon is, not where it ends up: one already in wwwroot keeps its own name.
                if (roles.Contains(file))
                    throw new UsageException($"Two --icon files are both {(kind == "png" ? $"a PNG of {w}×{h}" : $"an {kind.ToUpperInvariant()}")}: give one.");
                roles.Add(file);
                var href = Place(files, icon, file, project, creates, warnings);
                placed.Add((kind, w, h, href, string.Join(' ', sizes.Select(s => $"{s.Item1}x{s.Item2}"))));
                kinds.AddRange(kind == "png" && w == 180 && h == 180 ? [("apple", w, h)] : sizes.Count == 0 ? [(kind, 0, 0)] : sizes.Select(s => (kind, s.Item1, s.Item2)));
                if (kind == "png" && w != h) warnings.Add($"{icon.Given} is {w}×{h}: an icon is square, so browsers squeeze it.");
            }
            // A tab icon: the SVG, the ICO or a small PNG; the big PNGs are the manifest's, and a tab's only when there's nothing smaller.
            var small = placed.Any(p => p.Kind is "svg" or "ico" || (p.Kind == "png" && p.W < 180));
            foreach (var p in placed.OrderBy(p => p.Kind switch { "ico" => 0, "svg" => 1, "png" when p.W == 180 => 3, _ => 2 }).ThenBy(p => p.W))
            {
                // An ICO names its sizes, not "any", so Chrome takes the SVG over it.
                if (p.Kind == "ico") links.Add($"<link rel=\"icon\" href=\"{Linked(p.Href)}\" sizes=\"{p.Sizes}\" />");
                else if (p.Kind == "svg") links.Add($"<link rel=\"icon\" type=\"image/svg+xml\" href=\"{Linked(p.Href)}\" />");
                else if (p.W == 180 && p.H == 180) links.Add($"<link rel=\"apple-touch-icon\" href=\"{Linked(p.Href)}\" />");
                else if (p.W < 180 || !small) links.Add($"<link rel=\"icon\" type=\"image/png\" sizes=\"{p.W}x{p.H}\" href=\"{Linked(p.Href)}\" />");
            }
            foreach (var p in placed.Where(p => p.Kind == "png" && p.W == p.H && p.W is 192 or 512).OrderBy(p => p.W))
                manifestIcons.Add(new JsonObject { ["src"] = p.Href, ["sizes"] = $"{p.W}x{p.H}", ["type"] = "image/png" });
            if (placed.FirstOrDefault(p => p.Kind == "svg") is { Href: not null } svg) manifestIcons.Add(new JsonObject { ["src"] = svg.Href, ["sizes"] = "any", ["type"] = "image/svg+xml" });
            keep.UnionWith(placed.Select(p => files.WwwRoot + p.Href));
            foreach (var href in head.Icons(links))
                if (Local(files, href) is { } old) dropped.TryAdd(old, "is no longer linked");
            warnings.AddRange(IconWarnings([.. kinds, .. manifestIcons.Select(i => ("manifest-" + ((string)i!["type"]! == "image/png" ? "png" : "svg"), Size((string)i["sizes"]!), Size((string)i["sizes"]!)))], manifest: true, linked: placed.Count > 0));
        }

        // The manifest: written when a setting only it has is given (the short name, the icons), and kept up to
        // date for the name and description once it's there.
        if (head is not null && (name is not null || shortName is not null || description is not null || icons is not null))
        {
            var linkedHref = head.Links().FirstOrDefault(l => l.Rel == "manifest")?.Href;
            var manifestPath = (linkedHref is null ? null : Local(files, linkedHref)) ?? files.WwwRoot + "manifest.webmanifest";
            var existingText = Text(manifestPath);
            var manifest = existingText is null ? null : Manifest(existingText);
            if (existingText is not null && manifest is null) warnings.Add($"{manifestPath} isn't JSON izzy can read: the manifest wasn't changed.");
            var make = existingText is null && (shortName is { Length: > 0 } || icons is not null);
            if (manifest is not null || make)
            {
                manifest ??= new JsonObject();
                var appName = name ?? oldName ?? project.Name;
                if (name is not null || make) manifest["name"] = appName;
                if (shortName is not null) SetOrRemove(manifest, "short_name", shortName);
                var desc = description ?? (make && (string?)before.Values["Description"] is { Length: > 0 } d ? d : null);
                if (desc is not null) SetOrRemove(manifest, "description", desc);
                if (icons is not null)
                {
                    foreach (var old in manifest["icons"] as JsonArray ?? [])
                        if (old?["src"] is JsonValue v && v.TryGetValue<string>(out var src) && ManifestFile(files, manifestPath, src) is { } path) dropped.TryAdd(path, "is no longer in the manifest");
                    // Each src from the manifest's own folder, as the browser reads it.
                    var up = manifestPath.StartsWith(files.WwwRoot, StringComparison.Ordinal) ? string.Concat(Enumerable.Repeat("../", manifestPath[files.WwwRoot.Length..].Count(c => c == '/'))) : "";
                    foreach (var icon in manifestIcons) icon!["src"] = up + (string)icon["src"]!;
                    manifest["icons"] = manifestIcons;
                }
                if (make) manifest["start_url"] = "./";
                var json = manifest.ToJsonString(ManifestJson) + "\n";
                if (existingText is null) creates.Add(new FileCreate(manifestPath, json, null));
                else if (Manifest(existingText)!.ToJsonString() != manifest.ToJsonString()) Write(manifestPath, json.ReplaceLineEndings(existingText.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n"));
                if (linkedHref is null) head.ManifestLink(Href(files, manifestPath));
                if (shortName is { Length: > 12 }) warnings.Add($"The short name \"{shortName}\" is {shortName.Length} characters: under an icon, more than 12 or so are cut off.");
            }
            else if (shortName is not null) warnings.Add("The app has no manifest, so there was no short name to clear.");
        }
        foreach (var (path, what) in dropped)
            if (!keep.Contains(path) && ReadBytes(project, path) is not null) warnings.Add($"{path} {what}: delete it if nothing else uses it.");
        if (head is not null && head.Text != appText) Write(files.AppRazor, head.Text);

        // The server project's package properties.
        if (Properties.Keys.Any(values.ContainsKey))
        {
            if (Text(files.Csproj) is not { } csproj) warnings.Add($"{files.Csproj} isn't there, so izzy can't set the package properties.");
            else
            {
                foreach (var (setting, property) in Properties)
                    if (Given(setting) is { } value) csproj = SetProperty(csproj, property, value);
                Write(files.Csproj, csproj);
            }
        }

        foreach (var (path, (original, text)) in texts.OrderBy(t => t.Key, StringComparer.Ordinal))
            if (text != original) inserts.Add(Replace(path, original, text));
        return new Changeset { Creates = creates, Inserts = inserts, Packages = [], Conflicts = [], Warnings = warnings };
    }

    static int Size(string sizes) => sizes == "any" ? 0 : int.Parse(sizes.Split('x')[0], CultureInfo.InvariantCulture);

    static void SetOrRemove(JsonObject o, string key, string value)
    {
        if (value.Length == 0) o.Remove(key);
        else o[key] = value;
    }

    /// <summary>One edit for the part of the file that changed: from the first character that differs to the last.</summary>
    internal static TextInsert Replace(string path, string original, string text)
    {
        var start = 0;
        while (start < original.Length && start < text.Length && original[start] == text[start]) start++;
        var end = 0;
        while (end < original.Length - start && end < text.Length - start && original[^(end + 1)] == text[^(end + 1)]) end++;
        return new TextInsert(path, start, text[start..^end], Inserts.Hash(original)) { Length = original.Length - start - end };
    }

    static readonly JsonSerializerOptions ManifestJson = new() { WriteIndented = true, IndentSize = 2, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // An image into wwwroot under its file name there (one already in wwwroot stays where it is): its href, from wwwroot.
    static string Place(Files files, Image image, string file, ProjectInfo project, List<FileCreate> creates, List<string> warnings)
    {
        var wwwroot = Path.GetFullPath(Path.Combine(project.Directory!, files.WwwRoot));
        if (ProjectInfo.Inside(wwwroot, image.FullPath)) return Path.GetRelativePath(wwwroot, image.FullPath).Replace('\\', '/');
        var path = files.WwwRoot + file;
        var existing = ReadBytes(project, path);
        if (existing is not null && existing.AsSpan().SequenceEqual(image.Bytes)) return file;
        if (existing is not null) warnings.Add($"{path} is replaced with {image.Given}.");
        creates.Add(new FileCreate(path, null, image.Bytes));
        return file;
    }

    static string OgImageNote(string content) =>
        $"og:image is {content}, a path from the site's root: link previews need the whole address, so in production write the site's in front of it (https://example.com{(content.StartsWith('/') ? content : "/" + content)}). izzy writes the path because it can't know where the app will be served.";

    // What accepted practice wants of a site's icons and is missing.
    static IEnumerable<string> IconWarnings(List<(string Kind, int Width, int Height)> found, bool manifest, bool linked)
    {
        if (!linked) { yield return "The app links no site icon, so browsers show a blank one in the tab. izzy app set --icon <file> links yours (an SVG, a PNG or an ICO)."; yield break; }
        if (!found.Any(f => f.Kind is "svg" or "ico" || (f.Kind == "png" && f.Width is >= 32 and < 180)))
            yield return "No SVG and no 32px icon, so the browser scales a big picture down for the tab, or shows none.";
        if (!found.Any(f => f.Kind == "apple" && f.Width == 180))
            yield return "No 180px PNG, so an iPhone's home screen shows a picture of the page instead.";
        if (manifest && (!found.Any(f => f.Kind == "manifest-png" && f.Width == 192) || !found.Any(f => f.Kind == "manifest-png" && f.Width == 512)))
            yield return $"No {string.Join(" and ", new[] { 192, 512 }.Where(w => !found.Any(f => f.Kind == "manifest-png" && f.Width == w)))}px PNG in the manifest, which Android and an installed app show.";
    }

    // ---------------------------------------------------------------- Program.cs

    // The AddIzzyBlazor() call (or AddIzzyBlazorCore()) in a file.
    static InvocationExpressionSyntax? OptionsCall(string code, string method) =>
        CSharpSyntaxTree.ParseText(code).GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().FirstOrDefault(i => i.Expression switch
        {
            MemberAccessExpressionSyntax m => m.Name.Identifier.Text == method,
            IdentifierNameSyntax id => id.Identifier.Text == method,
            _ => false,
        });

    static LambdaExpressionSyntax? Lambda(InvocationExpressionSyntax call) =>
        call.ArgumentList.Arguments.Select(a => a.Expression).OfType<LambdaExpressionSyntax>().FirstOrDefault();

    static string? Parameter(LambdaExpressionSyntax lambda) => lambda switch
    {
        SimpleLambdaExpressionSyntax s => s.Parameter.Identifier.Text,
        ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters: [var p] } => p.Identifier.Text,
        _ => null,
    };

    // The assignments to the options' properties in the lambda (o.AppName = "…"), by property.
    static List<(string Property, AssignmentExpressionSyntax Assignment)> Assignments(LambdaExpressionSyntax lambda)
    {
        var p = Parameter(lambda);
        IEnumerable<ExpressionSyntax> expressions = lambda.Body switch
        {
            BlockSyntax block => block.Statements.OfType<ExpressionStatementSyntax>().Select(s => s.Expression),
            ExpressionSyntax e => [e],
            _ => [],
        };
        return [.. expressions.OfType<AssignmentExpressionSyntax>()
            .Where(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression) && a.Left is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax target } && target.Identifier.Text == p)
            .Select(a => (((MemberAccessExpressionSyntax)a.Left).Name.Identifier.Text, a))];
    }

    /// <summary>The options a file's AddIzzyBlazor() sets, as written (a string's value, else its C#); null when there's no call.</summary>
    static Dictionary<string, string>? ReadOptions(string code, string method)
    {
        if (OptionsCall(code, method) is not { } call) return null;
        var found = new Dictionary<string, string>();
        if (Lambda(call) is { } lambda)
            foreach (var (property, a) in Assignments(lambda))
                found[property] = a.Right is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression) ? literal.Token.ValueText : a.Right.ToString();
        return found;
    }

    /// <summary>
    /// The file with the call's options set (a value is C#) or taken out (null): the lambda added to a bare call,
    /// an assignment changed, added or removed inside one, an expression-bodied lambda made a block for a second.
    /// Null when the file has no such call, or one izzy can't change (it's given something other than a lambda).
    /// </summary>
    static string? EditOptions(string code, string method, IReadOnlyList<(string Property, string? Value)> changes)
    {
        if (OptionsCall(code, method) is not { } call) return null;
        var lambda = Lambda(call);
        if (lambda is null)
        {
            if (call.ArgumentList.Arguments.Count > 0) return null;
            var set = changes.Where(c => c.Value is not null).Select(c => $"o.{c.Property} = {c.Value}").ToList();
            if (set.Count == 0) return code;
            var text = set.Count == 1 ? $"o => {set[0]}" : $"o => {{ {string.Join("; ", set)}; }}";
            return code.Insert(call.ArgumentList.OpenParenToken.Span.End, text);
        }
        var p = Parameter(lambda);
        if (p is null) return null;
        var assignments = Assignments(lambda);
        if (lambda.Body is ExpressionSyntax body)
        {
            // One statement: it's kept, changed or taken out, and a second makes the body a block on its line.
            var assigned = assignments.FirstOrDefault();
            var statements = new List<string>();
            var change = changes.FirstOrDefault(c => c.Property == assigned.Property);
            if (assigned.Assignment is null || change.Property is null) statements.Add(body.ToString());
            else if (change.Value is not null) statements.Add(change.Value == assigned.Assignment.Right.ToString() ? body.ToString() : $"{assigned.Assignment.Left} = {change.Value}");
            statements.AddRange(changes.Where(c => c.Value is not null && c.Property != assigned.Property).Select(c => $"{p}.{c.Property} = {c.Value}"));
            if (statements.Count == 0)
            {
                var open = call.ArgumentList.OpenParenToken.Span.End;
                return code[..open] + code[call.ArgumentList.CloseParenToken.SpanStart..];
            }
            var replacement = statements.Count == 1 ? statements[0] : $"{{ {string.Join("; ", statements)}; }}";
            return code[..body.SpanStart] + replacement + code[body.Span.End..];
        }
        var edits = new List<(int Start, int Length, string Text)>();
        var added = new List<string>();
        foreach (var (property, value) in changes)
        {
            var existing = assignments.FirstOrDefault(a => a.Property == property).Assignment;
            if (existing is not null && value is not null)
            {
                if (existing.Right.ToString() != value) edits.Add((existing.Right.SpanStart, existing.Right.Span.Length, value));
            }
            else if (existing?.Parent is ExpressionStatementSyntax statement)
            {
                // The assignment taken out, with its line when it's alone there.
                var (start, length, _) = Line(code, statement.SpanStart, statement.Span.End);
                var end = start + length;
                if (code[start..statement.SpanStart].Trim().Length == 0)
                {
                    while (end < code.Length && code[end] is ' ' or '\t') end++;
                    if (end < code.Length && code[end] == '\r') end++;
                    if (end < code.Length && code[end] == '\n') end++;
                }
                edits.Add((start, end - start, ""));
            }
            else if (value is not null) added.Add($"{p}.{property} = {value}");
        }
        if (added.Count > 0 && lambda.Body is BlockSyntax block)
        {
            // On a line of its own before the closing brace's, as the block's statements are; else before the brace.
            var lineStart = code.LastIndexOf('\n', Math.Max(0, block.CloseBraceToken.SpanStart - 1)) + 1;
            var alone = code[lineStart..block.CloseBraceToken.SpanStart].Trim().Length == 0 && lineStart > block.OpenBraceToken.SpanStart;
            if (alone)
            {
                var nl = code.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
                var indent = block.Statements.Count > 0 ? Indent(code, block.Statements[^1].SpanStart) : Indent(code, block.CloseBraceToken.SpanStart) + "    ";
                edits.Add((lineStart, 0, string.Concat(added.Select(a => $"{indent}{a};{nl}"))));
            }
            else edits.Add((block.CloseBraceToken.SpanStart, 0, string.Concat(added.Select(a => a + "; "))));
        }
        if (edits.Count == 0) return code;
        var result = new StringBuilder(code);
        foreach (var (start, length, text) in edits.OrderByDescending(e => e.Start)) result.Remove(start, length).Insert(start, text);
        return Collapse(result.ToString(), method);
    }

    // A one-line block left with one assignment is written as the expression it is: o => { o.AppName = "X"; } is o => o.AppName = "X".
    static string Collapse(string code, string method)
    {
        if (OptionsCall(code, method) is not { } call || Lambda(call) is not { Body: BlockSyntax { Statements: [ExpressionStatementSyntax only] } block }
            || code[block.SpanStart..block.Span.End].Contains('\n', StringComparison.Ordinal)) return code;
        return code[..block.SpanStart] + only.Expression + code[block.Span.End..];
    }

    // A statement's span widened to its whole line when it's alone there.
    static (int, int, string) Line(string code, int start, int end)
    {
        var lineStart = code.LastIndexOf('\n', Math.Max(0, start - 1)) + 1;
        if (code[lineStart..start].Trim().Length == 0) start = lineStart;
        return (start, end - start, "");
    }

    internal static string Indent(string text, int offset)
    {
        var lineStart = text.LastIndexOf('\n', Math.Max(0, offset - 1)) + 1;
        return Regex.Match(text[lineStart..], @"^[ \t]*").Value;
    }

    // ---------------------------------------------------------------- AppBrand

    // A part of the app can add its own word after the app's name: "Acme Help" on the help center's layout.
    static bool Says(string label, string? name) => name is { Length: > 0 } && (label == name || label.StartsWith(name + " ", StringComparison.Ordinal));

    // What an AppBrand has inside: nothing, the one Image izzy writes, or a Logo the person wrote.
    enum BrandBody { None, Image, Own }

    // Image is the <Image> in a Logo izzy can change, with its pictures as written.
    sealed record Brand(string Path, int Line, RazorTag Tag, string? Label, string? Icon, bool HideName, BrandBody Body, RazorTag? Image, string? Src, string? DarkSrc);

    static List<Brand> Brands(ProjectInfo project)
    {
        var brands = new List<Brand>();
        foreach (var (path, text) in AppTokens.Sources(project).Where(s => s.Path.EndsWith(".razor", StringComparison.Ordinal) && s.Text.Contains("<AppBrand", StringComparison.Ordinal)))
            foreach (var tag in RazorPage.Tags(text).Where(t => t.Name == "AppBrand"))
            {
                string? Value(RazorTag of, string name) => of.Attributes.FirstOrDefault(a => a.Name == name) is { HasValue: true } a ? text.Substring(a.ValueStart, a.ValueLength) : null;
                var label = Value(tag, "Label") is { } l && !l.StartsWith('@') ? WebUtility.HtmlDecode(l.Replace("@@", "@", StringComparison.Ordinal)) : null;
                var inside = BrandClose(text, tag) is { } close ? text[tag.End..close] : "";
                var image = Regex.Match(inside, @"^\s*<Logo>\s*(?<image><Image\b)") is { Success: true } m ? RazorPage.TagAt(text, tag.End + m.Groups["image"].Index) : null;
                // One Image alone, its Src text: anything else in a Logo is the person's.
                var ours = image is { SelfClosing: true } && Regex.IsMatch(text[image.End..(tag.End + inside.Length)], @"^\s*</Logo>\s*$")
                    && Value(image, "Src") is { Length: > 0 } s && !s.Contains('@') && Value(image, "DarkSrc")?.Contains('@') != true;
                var hides = tag.Attributes.Any(a => a.Name == "HideLabel" && (!a.HasValue || Value(tag, "HideLabel")!.TrimStart('@') == "true"));
                brands.Add(new Brand(path, text[..tag.Start].Count(c => c == '\n') + 1, tag, label, Value(tag, "Icon")?.TrimStart('@'), hides,
                    ours ? BrandBody.Image : inside.Trim().Length > 0 ? BrandBody.Own : BrandBody.None, ours ? image : null,
                    ours ? WebUtility.HtmlDecode(Value(image!, "Src")!) : null, ours && Value(image!, "DarkSrc") is { Length: > 0 } d ? WebUtility.HtmlDecode(d) : null));
            }
        return brands;
    }

    // Where the AppBrand's end tag starts; null when it closes itself.
    static int? BrandClose(string text, RazorTag tag) =>
        !tag.SelfClosing && text.IndexOf("</AppBrand>", tag.End, StringComparison.Ordinal) is var close and >= 0 ? close : null;

    // The page with the brand's Logo showing these pictures (hrefs), or with no Logo when src is null. An Image that's
    // there keeps the rest of what it says, such as a height the person gave it.
    static string WithImage(string page, string path, Brand brand, Components library, string? src, string? dark)
    {
        if (src is not null && brand.Image is { } there)
            return ChangesetWriter.Merge(page, TagEdit.Set(page, path, there, library, [("Src", src), ("DarkSrc", dark)]));
        var close = BrandClose(page, brand.Tag);
        var end = close is { } c ? c + "</AppBrand>".Length : brand.Tag.End;
        var open = page[brand.Tag.Start..brand.Tag.End];
        open = open[..^(brand.Tag.SelfClosing ? 2 : 1)].TrimEnd();
        if (src is null) return page[..brand.Tag.Start] + open + " />" + page[end..];
        var nl = page.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var indent = Indent(page, brand.Tag.Start);
        // As tall as the docs' logos; the header's name is beside it, so the picture says nothing of its own.
        var image = $"<Image Src=\"{src}\"{(dark is null ? "" : $" DarkSrc=\"{dark}\"")} Alt=\"\" Lazy=\"false\" Style=\"height: 1.5rem\" />";
        return page[..brand.Tag.Start] + $"{open}>{nl}{indent}    <Logo>{image}</Logo>{nl}{indent}</AppBrand>" + page[end..];
    }

    // ---------------------------------------------------------------- Files and images

    static readonly string[] IconRels = ["icon", "shortcut icon", "apple-touch-icon", "apple-touch-icon-precomposed"];

    // A head's href as the app's file: from wwwroot, @Assets["…"] read as its path; null for another site's.
    static string? Local(Files files, string href)
    {
        if (Regex.Match(href, @"^@(?:Assets\[""(?<p>[^""]+)""\]|\(""(?<p>[^""]+)""\))$") is { Success: true } assets) href = assets.Groups["p"].Value;
        if (href.Contains("://", StringComparison.Ordinal) || href.StartsWith("//", StringComparison.Ordinal) || href.StartsWith('@') || href.StartsWith("data:", StringComparison.Ordinal)) return null;
        href = href.Split('?', '#')[0].TrimStart('/');
        if (href.StartsWith("./", StringComparison.Ordinal)) href = href[2..];
        return href.Length == 0 ? null : files.WwwRoot + Uri.UnescapeDataString(href);
    }

    static string? ManifestFile(Files files, string manifestPath, string src)
    {
        if (src.StartsWith('/')) return Local(files, src);
        if (src.Contains("://", StringComparison.Ordinal) || src.StartsWith("data:", StringComparison.Ordinal)) return null;
        // From the manifest's folder, its . and .. segments resolved: ../icons/a.png is the folder above's icons.
        var segments = manifestPath[..(manifestPath.LastIndexOf('/') + 1)].Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();
        foreach (var segment in Uri.UnescapeDataString(src.Split('?', '#')[0]).Split('/'))
        {
            if (segment is "" or ".") continue;
            if (segment != "..") segments.Add(segment);
            else if (segments.Count > 0) segments.RemoveAt(segments.Count - 1);
            else return null;
        }
        return segments.Count == 0 ? null : string.Join('/', segments);
    }

    static string Href(Files files, string path) => path.StartsWith(files.WwwRoot, StringComparison.Ordinal) ? path[files.WwwRoot.Length..] : path;

    static byte[]? ReadBytes(ProjectInfo project, string path)
    {
        var full = Path.GetFullPath(Path.Combine(project.Directory!, path));
        return ProjectInfo.Inside(Path.GetFullPath(project.Directory!), full) && ProjectInfo.Existing(full) is { } found ? File.ReadAllBytes(found) : null;
    }

    static JsonObject? Manifest(string? text)
    {
        if (text is null) return null;
        try { return JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject; }
        catch (JsonException) { return null; }
    }

    /// <summary>What an image is (svg, png, ico, jpeg, webp, gif, or null) and its sizes, read from its header: a PNG's IHDR, an ICO's directory.</summary>
    public static (string? Kind, List<(int, int)> Sizes) Sniff(byte[] bytes)
    {
        if (bytes is [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, ..] && bytes.Length >= 24)
            return ("png", [(BigEndian(bytes, 16), BigEndian(bytes, 20))]);
        if (bytes is [0, 0, 1, 0, ..] && bytes.Length >= 6)
        {
            var count = bytes[4] | bytes[5] << 8;
            var sizes = new List<(int, int)>();
            for (var i = 0; i < count && 6 + i * 16 + 1 < bytes.Length; i++)
                sizes.Add((bytes[6 + i * 16] == 0 ? 256 : bytes[6 + i * 16], bytes[7 + i * 16] == 0 ? 256 : bytes[7 + i * 16]));
            return ("ico", [.. sizes.Distinct().OrderBy(s => s.Item1)]);
        }
        if (bytes is [0xFF, 0xD8, 0xFF, ..]) return ("jpeg", []);
        if (bytes is [(byte)'G', (byte)'I', (byte)'F', ..]) return ("gif", []);
        if (bytes is [(byte)'R', (byte)'I', (byte)'F', (byte)'F', _, _, _, _, (byte)'W', (byte)'E', (byte)'B', (byte)'P', ..]) return ("webp", []);
        var start = Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 2048));
        // An SVG starts with its <svg>, after an XML declaration, comments or a doctype: not a file that mentions one.
        if (Regex.IsMatch(start, @"^﻿?\s*(?:<\?xml[^>]*\?>\s*)?(?:(?:<!--[\s\S]*?-->|<!DOCTYPE[^>]*>)\s*)*<svg\b", RegexOptions.IgnoreCase)) return ("svg", []);
        return (null, []);
    }

    static int BigEndian(byte[] b, int at) => b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3];

    static string? MediaType(string? kind) => kind switch
    {
        "svg" => "image/svg+xml", "png" => "image/png", "ico" => "image/x-icon", "jpeg" => "image/jpeg", "webp" => "image/webp", "gif" => "image/gif", _ => null,
    };

    static string? Kind(string href, string? type) => Path.GetExtension(href.Split('?')[0]).ToLowerInvariant() switch
    {
        ".svg" => "svg", ".png" => "png", ".ico" => "ico", _ => type?.Contains("svg", StringComparison.Ordinal) == true ? "svg" : null,
    };

    // ---------------------------------------------------------------- The project file

    internal static string SetProperty(string csproj, string property, string value)
    {
        var nl = csproj.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var escaped = System.Security.SecurityElement.Escape(value);
        if (Regex.Match(csproj, $@"<{property}>[^<]*</{property}>") is { Success: true } m)
        {
            if (value.Length > 0) return csproj[..m.Index] + $"<{property}>{escaped}</{property}>" + csproj[(m.Index + m.Length)..];
            var (start, length, _) = Line(csproj, m.Index, m.Index + m.Length);
            var end = start + length;
            if (end < csproj.Length && csproj[end] == '\r') end++;
            if (end < csproj.Length && csproj[end] == '\n') end++;
            return csproj[..start] + csproj[end..];
        }
        if (value.Length == 0) return csproj;
        // Into the first PropertyGroup with no condition, after its last property.
        if (Regex.Match(csproj, @"<PropertyGroup\s*>(?<body>[\s\S]*?)</PropertyGroup>") is not { Success: true } group)
            return csproj.Replace("</Project>", $"  <PropertyGroup>{nl}    <{property}>{escaped}</{property}>{nl}  </PropertyGroup>{nl}</Project>", StringComparison.Ordinal);
        var close = group.Index + group.Length - "</PropertyGroup>".Length;
        var lineStart = csproj.LastIndexOf('\n', close - 1) + 1;
        // A group on one line (<PropertyGroup><X>1</X></PropertyGroup>): right before its end tag.
        if (lineStart <= group.Index || csproj[lineStart..close].Trim().Length > 0)
            return csproj[..close] + $"<{property}>{escaped}</{property}>" + csproj[close..];
        var indent = Regex.Matches(group.Groups["body"].Value, @"^([ \t]+)<", RegexOptions.Multiline) is { Count: > 0 } lines ? lines[^1].Groups[1].Value : Indent(csproj, close) + "  ";
        return csproj[..lineStart] + $"{indent}<{property}>{escaped}</{property}>{nl}" + csproj[lineStart..];
    }

    // ---------------------------------------------------------------- App.razor's head

    /// <summary>A tag in the head: where it is and its attributes.</summary>
    sealed record HeadTag(int Start, int End, Dictionary<string, string> Attributes)
    {
        public string Rel => Attributes.GetValueOrDefault("rel", "").ToLowerInvariant();
        public string Href => Attributes.GetValueOrDefault("href", "");
        public string? Type => Attributes.GetValueOrDefault("type");
        public string? Sizes => Attributes.GetValueOrDefault("sizes");

        /// <summary>Where each attribute is in the text, name to value's end.</summary>
        public Dictionary<string, (int Start, int Length)> Spans { get; init; } = [];
    }

    /// <summary>App.razor's text, changed in place: its head's meta and link tags read, set, added and taken out.</summary>
    sealed partial class Head(string text)
    {
        public string Text { get; private set; } = text;

        /// <summary>Whether the text has a &lt;head&gt; and its end.</summary>
        public bool Valid => Range() is not null;

        string NewLine => Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

        (int Start, int End)? Range()
        {
            var open = Regex.Match(Text, @"<head\b[^>]*>", RegexOptions.IgnoreCase);
            if (!open.Success) return null;
            var close = Text.IndexOf("</head>", open.Index, StringComparison.OrdinalIgnoreCase);
            return close < 0 ? null : (open.Index + open.Length, close);
        }

        List<HeadTag> Tags(string element)
        {
            if (Range() is not var (start, end)) return [];
            var tags = new List<HeadTag>();
            var comments = RazorPage.Comments(Text);
            foreach (Match m in Regex.Matches(Text[start..end], $@"<{element}\b", RegexOptions.IgnoreCase))
            {
                var at = start + m.Index;
                if (comments.Any(c => at >= c.Start && at < c.End)) continue;
                var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var spans = new Dictionary<string, (int, int)>(StringComparer.OrdinalIgnoreCase);
                var tagEnd = ReadAttributes(Text, at + m.Length, end, attributes, spans);
                if (tagEnd < 0) continue;
                tags.Add(new HeadTag(at, tagEnd, attributes) { Spans = spans });
            }
            return tags;
        }

        /// <summary>
        /// A tag's attributes from after its name, each value as written (decoded when it's text); the index after
        /// its &gt;, or -1 when it doesn't end. A value may hold a Razor expression with quotes of its own, as
        /// href="@Assets["favicon.png"]" and content="@("…")" do: its quotes don't end the value.
        /// </summary>
        static int ReadAttributes(string text, int i, int end, Dictionary<string, string> attributes, Dictionary<string, (int, int)> spans)
        {
            while (i < end)
            {
                while (i < end && char.IsWhiteSpace(text[i])) i++;
                if (i >= end) return -1;
                if (text[i] == '>') return i + 1;
                if (text[i] == '/' && i + 1 < end && text[i + 1] == '>') return i + 2;
                var nameStart = i;
                while (i < end && !char.IsWhiteSpace(text[i]) && text[i] is not ('=' or '>') && !(text[i] == '/' && i + 1 < end && text[i + 1] == '>')) i++;
                if (i == nameStart) { i++; continue; }
                var name = text[nameStart..i];
                var j = i;
                while (j < end && char.IsWhiteSpace(text[j])) j++;
                if (j >= end || text[j] != '=') { attributes.TryAdd(name, ""); spans.TryAdd(name, (nameStart, i - nameStart)); continue; }
                j++;
                while (j < end && char.IsWhiteSpace(text[j])) j++;
                if (j >= end) return -1;
                int valueStart, valueEnd;
                if (text[j] is '"' or '\'')
                {
                    valueStart = j + 1;
                    valueEnd = ValueEnd(text, valueStart, end, text[j]);
                    if (valueEnd < 0) return -1;
                    i = valueEnd + 1;
                }
                else
                {
                    valueStart = j;
                    valueEnd = ValueEnd(text, valueStart, end, null);
                    if (valueEnd < 0) return -1;
                    i = valueEnd;
                }
                var value = text[valueStart..valueEnd];
                attributes.TryAdd(name, Code(value) ? value : Decode(value));
                spans.TryAdd(name, (nameStart, i - nameStart));
            }
            return -1;
        }

        // Whether a value is Razor code (@Assets["…"], @x, @(…)) rather than text, where @@ is an @.
        static bool Code(string value) => Regex.IsMatch(value, @"(?<![@\w])@[\w(]");

        /// <summary>
        /// Where a value ends: its closing quote (or, unquoted, the space or &gt; after it) outside any Razor
        /// expression. An expression is @( … ) or @name followed by [ … ] or ( … ), maybe .name and more of them,
        /// and its C# strings and brackets are skipped whole.
        /// </summary>
        static int ValueEnd(string text, int i, int end, char? quote)
        {
            while (i < end)
            {
                var c = text[i];
                if (quote is { } q ? c == q : char.IsWhiteSpace(c) || c == '>') return i;
                if (c == '@' && i + 1 < end && text[i + 1] == '@') { i += 2; continue; }
                if (c == '@' && i + 1 < end)
                {
                    var j = i + 1;
                    if (text[j] == '(') { j = Balanced(text, j, end); if (j < 0) return -1; i = j; continue; }
                    // @Assets["…"], @Model.Items[0].Name: names, dots and brackets, as long as they go on.
                    while (j < end)
                    {
                        var nameStart = j;
                        while (j < end && (char.IsLetterOrDigit(text[j]) || text[j] == '_')) j++;
                        if (j == nameStart) break;
                        while (j < end && text[j] is '[' or '(') { j = Balanced(text, j, end); if (j < 0) return -1; }
                        if (j + 1 < end && text[j] == '.' && (char.IsLetter(text[j + 1]) || text[j + 1] == '_')) j++;
                        else break;
                    }
                    i = Math.Max(j, i + 1);
                    continue;
                }
                i++;
            }
            return -1;
        }

        // The index after the bracket that closes the one at i, C# strings and characters skipped.
        static int Balanced(string text, int i, int end)
        {
            var depth = 0;
            while (i < end)
            {
                var c = text[i];
                if (c is '"' or '\'')
                {
                    var verbatim = c == '"' && i > 0 && text[i - 1] == '@';
                    i++;
                    while (true)
                    {
                        if (i >= end) return -1;
                        if (text[i] == c)
                        {
                            if (verbatim && i + 1 < end && text[i + 1] == '"') { i += 2; continue; }
                            break;
                        }
                        if (!verbatim && text[i] == '\\') i++;
                        i++;
                    }
                    i++;
                    continue;
                }
                if (c is '(' or '[' or '{') depth++;
                else if (c is ')' or ']' or '}' && --depth == 0) return i + 1;
                i++;
            }
            return -1;
        }

        public List<HeadTag> Links() => Tags("link");

        public bool HasOpenGraph => Tags("meta").Any(t => t.Attributes.GetValueOrDefault("property", "").StartsWith("og:", StringComparison.Ordinal));

        HeadTag? MetaTag(string key, string value) => Tags("meta").FirstOrDefault(t => string.Equals(t.Attributes.GetValueOrDefault(key), value, StringComparison.OrdinalIgnoreCase));

        public string? Meta(string key, string value) => MetaTag(key, value)?.Attributes.GetValueOrDefault("content");

        /// <summary>Sets a meta tag's content, adding the tag after the others izzy writes (else after the viewport's); empty takes it out.</summary>
        public void SetMeta(string key, string value, string content)
        {
            var tag = MetaTag(key, value);
            if (tag is not null)
            {
                if (content.Length == 0) { Remove(tag); return; }
                if (tag.Attributes.GetValueOrDefault("content") == content) return;
                // The attribute as it's written replaced whole, an expression in it too.
                if (tag.Spans.TryGetValue("content", out var span)) Text = Text[..span.Start] + $"content=\"{Encode(content)}\"" + Text[(span.Start + span.Length)..];
                else
                {
                    var old = Text[tag.Start..tag.End];
                    Text = Text[..tag.Start] + old.Insert(old.EndsWith("/>", StringComparison.Ordinal) ? old.Length - 2 : old.Length - 1, $" content=\"{Encode(content)}\" ") + Text[tag.End..];
                }
                return;
            }
            if (content.Length == 0) return;
            var metas = Tags("meta");
            var anchor = metas.LastOrDefault(t => Ours(t)) ?? metas.LastOrDefault(t => t.Attributes.GetValueOrDefault("name") == "viewport") ?? metas.LastOrDefault(t => t.Attributes.ContainsKey("charset"));
            InsertLine(anchor is null ? Range()!.Value.Start : LineEnd(anchor.End), $"<meta {key}=\"{value}\" content=\"{Encode(content)}\" />", anchor?.Start);
        }

        static bool Ours(HeadTag t) =>
            t.Attributes.GetValueOrDefault("name") is "description" or "author" or "twitter:card" || t.Attributes.GetValueOrDefault("property", "").StartsWith("og:", StringComparison.Ordinal);

        /// <summary>Puts these icon links where the app's were (else before HeadOutlet); answers with the hrefs it took out.</summary>
        public List<string> Icons(List<string> links)
        {
            var old = Links().Where(l => IconRels.Contains(l.Rel)).ToList();
            var wanted = links.Select(l => Regex.Replace(l, @"\s+", " ")).ToList();
            if (old.Select(o => Regex.Replace(Text[o.Start..o.End], @"\s+", " ")).SequenceEqual(wanted)) return [];
            int at;
            string indent;
            if (old.Count > 0)
            {
                at = LineStart(old[0].Start);
                indent = Indent(Text, old[0].Start);
                foreach (var tag in Enumerable.Reverse(old)) Remove(tag);
                // What was removed before the first one moved it.
                at = Math.Min(at, Text.Length);
            }
            else (at, indent) = Before();
            Text = Text.Insert(at, string.Concat(links.Select(l => indent + l + NewLine)));
            return [.. old.Select(o => o.Href)];
        }

        /// <summary>The manifest's link, after the icons (else before HeadOutlet).</summary>
        public void ManifestLink(string href)
        {
            var icons = Links().Where(l => IconRels.Contains(l.Rel)).ToList();
            var (at, indent) = icons.Count > 0 ? (LineEnd(icons[^1].End), Indent(Text, icons[^1].Start)) : Before();
            Text = Text.Insert(at, $"{indent}<link rel=\"manifest\" href=\"{Encode(href)}\" />{NewLine}");
        }

        public void Language(string language)
        {
            var html = Regex.Match(Text, @"<html\b(?<a>[^>]*)>", RegexOptions.IgnoreCase);
            if (!html.Success) return;
            var lang = Regex.Match(html.Groups["a"].Value, @"\blang\s*=\s*(?:""[^""]*""|'[^']*')");
            var start = html.Groups["a"].Index;
            Text = lang.Success
                ? Text[..(start + lang.Index)] + $"lang=\"{Encode(language)}\"" + Text[(start + lang.Index + lang.Length)..]
                : Text.Insert(html.Index + "<html".Length, $" lang=\"{Encode(language)}\"");
        }

        // Where a line goes before the head's end: before <HeadOutlet>'s line, else before </head>'s.
        (int, string) Before()
        {
            var (start, end) = Range()!.Value;
            var outlet = Text.IndexOf("<HeadOutlet", start, end - start, StringComparison.Ordinal);
            var target = outlet >= 0 ? outlet : end;
            var lineStart = LineStart(target);
            var indent = outlet >= 0 ? Indent(Text, outlet) : Indent(Text, end) + "    ";
            return (lineStart, indent);
        }

        void InsertLine(int at, string tag, int? beside)
        {
            var indent = beside is { } b ? Indent(Text, b) : Indent(Text, Range()!.Value.Start - 1) + "    ";
            // Right after <head> on its line: a new line first.
            if (at > 0 && Text[at - 1] != '\n') { Text = Text.Insert(at, NewLine + indent + tag); return; }
            Text = Text.Insert(at, indent + tag + NewLine);
        }

        void Remove(HeadTag tag)
        {
            var start = tag.Start;
            var end = tag.End;
            var lineStart = LineStart(start);
            var lineEnd = LineEnd(end);
            if (Text[lineStart..start].Trim().Length == 0 && Text[end..lineEnd].Trim().Length == 0) (start, end) = (lineStart, lineEnd);
            Text = Text[..start] + Text[end..];
        }

        int LineStart(int at) => at == 0 ? 0 : Text.LastIndexOf('\n', at - 1) + 1;

        int LineEnd(int at)
        {
            var n = Text.IndexOf('\n', at);
            return n < 0 ? Text.Length : n + 1;
        }

        // An attribute's text: HTML's escapes, and @@ for an @, which Razor would read as code.
        static string Encode(string value) =>
            value.Replace("&", "&amp;", StringComparison.Ordinal).Replace("\"", "&quot;", StringComparison.Ordinal)
                .Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal).Replace("@", "@@", StringComparison.Ordinal);

        static string Decode(string value) => WebUtility.HtmlDecode(value.Replace("@@", "@", StringComparison.Ordinal));
    }
}
