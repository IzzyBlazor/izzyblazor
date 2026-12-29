using System.Text.RegularExpressions;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

/// <summary>
/// What <c>izzy add page</c> and <c>izzy add razor</c> work out from the app before the generator runs: the
/// file, the route, whether the page names its render mode, the nav link, and the <c>@using</c> a new folder
/// needs. Both refuse a file that is already there, and a page refuses a route another page has.
/// </summary>
static class Pages
{
    /// <param name="routed">A page (<c>izzy add page</c>); false for a component with no route.</param>
    /// <param name="layoutId">The page layout the page is made from (<c>izzy add layout</c>), or null.</param>
    /// <param name="notes">What the person should know, such as a nav that wasn't found.</param>
    public static ProjectInfo Prepare(ProjectInfo project, bool routed, Dictionary<string, string> settings, List<string> notes, string? layoutId = null)
    {
        string? Given(string name) => settings.FirstOrDefault(s => s.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value is { Length: > 0 } value ? value : null;
        var command = layoutId is not null ? $"izzy add layout {layoutId} --name <Name>" : routed ? "izzy add page --name <Name>" : "izzy add razor --name <Name>";
        var name = Given("Name") ?? throw new UsageException($"Give the {(routed ? "page" : "component")} a name: {command}, such as {(routed ? "Orders" : "OrderSummary")}.");
        if (!Regex.IsMatch(name, @"^[A-Z][A-Za-z0-9_]*$"))
            throw new UsageException($"--name is a component's name, such as {(routed ? "Orders" : "OrderSummary")}, not \"{name}\": it starts with a capital letter and has no spaces.");

        var mode = routed ? Given("Mode") ?? "Static" : "Static";
        // The @rendermode names say the same: InteractiveServer is Server (the VS Code extension sends these).
        if (mode.StartsWith("Interactive", StringComparison.OrdinalIgnoreCase) && mode.Length > 11)
        {
            mode = mode[11..];
            foreach (var key in settings.Keys.Where(k => k.Equals("Mode", StringComparison.OrdinalIgnoreCase)).ToList()) settings[key] = mode;
        }
        var program = project.ReadFile(project.Host + "Program.cs") ?? "";
        // An app whose pages all run in the browser, or one whose Routes are interactive: a page says nothing.
        var app = project.ReadFile(project.Host + "Components/App.razor") ?? "";
        var atRoot = project.LayoutInBrowser || Regex.IsMatch(app, @"<Routes\b[^>]*@rendermode");
        var inBrowser = mode.Equals("WebAssembly", StringComparison.OrdinalIgnoreCase) || mode.Equals("Auto", StringComparison.OrdinalIgnoreCase);
        if (inBrowser && project.Client is null)
            throw new UsageException($"--mode {mode.ToLowerInvariant()} is for an app with a .Client project, whose pages can run in the browser. {project.Name} has none: use --mode server, or leave the page static.");
        if (mode.Equals("Server", StringComparison.OrdinalIgnoreCase) && !Regex.IsMatch(program, @"\bAddInteractiveServerComponents\b"))
            throw new UsageException($"--mode server needs interactive server components, and {project.Host}Program.cs doesn't add them (AddInteractiveServerComponents). Leave the page static, or add them first.");
        if (mode.Equals("Auto", StringComparison.OrdinalIgnoreCase) && !Regex.IsMatch(program, @"\bAddInteractiveServerComponents\b"))
            throw new UsageException($"--mode auto starts on a circuit, and {project.Host}Program.cs doesn't add interactive server components. Use --mode webassembly.");

        var folder = (Given("Folder") ?? (!routed ? "Components" : inBrowser && !project.LayoutInBrowser ? project.Client + "Pages" : "Components/Pages")).Replace('\\', '/').Trim('/');
        if (folder.Split('/').Any(part => part is "" or "." or "..") || Path.IsPathRooted(folder))
            throw new UsageException($"--folder is a folder in the project, such as Components/Pages/Admin, not \"{Given("Folder")}\".");
        if (inBrowser && !project.LayoutInBrowser && !folder.StartsWith(project.Client!, StringComparison.Ordinal))
            throw new UsageException($"A page that runs in the browser is in the .Client project: give --folder a folder under {project.Client}, or leave it out.");
        var file = InApp(project, $"{folder}/{name}.razor");
        if (project.ReadFile(file) is not null) throw new UsageException($"{file} is already there. Choose another --name or --folder.");
        // A folder no _Imports.razor with @using IzzyBlazor reaches (Pages/, beside Components/): the tags wouldn't render.
        var importsAbove = new List<string>();
        for (var dir = Path.GetDirectoryName(file)?.Replace('\\', '/'); dir is not null; dir = dir.Length == 0 ? null : Path.GetDirectoryName(dir)?.Replace('\\', '/'))
            importsAbove.Add(project.ReadFile((dir.Length > 0 ? dir + "/" : "") + "_Imports.razor") ?? "");
        if (project.Directory is not null && !importsAbove.Any(i => Regex.IsMatch(i, @"^\s*@using\s+IzzyBlazor\s*;?\s*$", RegexOptions.Multiline)))
        {
            // The project's own _Imports.razor reaches the folder (it's missing, or lacks the line): say to fix that
            // one. Only a folder outside it (Pages/, beside Components/) is told to move.
            var reaching = new[] { project.Host + "Components/_Imports.razor", project.Client is { } c ? c + "_Imports.razor" : null }
                .FirstOrDefault(i => i is not null && file.StartsWith(i[..^"_Imports.razor".Length], StringComparison.Ordinal));
            notes.Add(reaching is not null
                ? project.ReadFile(reaching) is null
                    ? $"{reaching} wasn't found, so IzzyBlazor's tags in {name}.razor won't render. Add it with the line @using IzzyBlazor."
                    : $"{reaching} has no @using IzzyBlazor, so IzzyBlazor's tags in {name}.razor won't render. Add that line to it."
                : $"No _Imports.razor in {folder} or above it has @using IzzyBlazor, so IzzyBlazor's tags in {name}.razor won't render. Put it under Components/ (--folder Components/{folder}), or add an _Imports.razor with the lines of Components/_Imports.razor to {folder}.");
        }

        var facts = new Dictionary<string, object>(project.Facts) { ["Routed"] = routed, ["AddNav"] = false, ["NavIcons"] = false, ["HasLayout"] = false, ["SaysRenderMode"] = false, ["AddUsing"] = false, ["HasRouteParameters"] = false, ["RouteParameters"] = new List<IReadOnlyDictionary<string, object>>() };
        var tokens = new Dictionary<string, string>(project.Tokens) { ["File"] = "~/" + file, ["Title"] = ModelReader.Words(name) };
        settings["Name"] = name;
        if (routed)
        {
            settings["Title"] = Given("Title")?.Trim() is { Length: > 0 } title ? title : tokens["Title"];
            settings["Description"] = Given("Description")?.Trim() ?? "";
        }

        if (!routed)
        {
            // The folder's namespace, and the _Imports.razor of the project the file is in: a line there makes
            // the component usable on every page.
            var inClient = project.Client is { } client && file.StartsWith(client, StringComparison.Ordinal);
            var root = inClient ? project.Client! : project.Host;
            var imports = inClient ? root + "_Imports.razor" : root + "Components/_Imports.razor";
            var ns = NamespaceOf(project, file);
            tokens["Namespace"] = ns;
            tokens["ImportsFile"] = "~/" + imports;
            if (project.ReadFile(imports) is { } text)
                facts["AddUsing"] = !Regex.IsMatch(text, $@"^\s*@using\s+{Regex.Escape(ns)}\s*;?\s*$", RegexOptions.Multiline);
            else notes.Add($"{imports} wasn't found: to use {name} on a page, add @using {ns} there.");
            Members(project, name, Given, facts, tokens, notes);
            return project with { Facts = facts, Tokens = tokens };
        }

        var route = (Given("Route") ?? Kebab(name)).Trim().Trim('/');
        CheckRoute(route, Given("Route"));
        // The router knows a constraint in any case, but converts the value only for its own spelling.
        route = Regex.Replace(route, @"(?<=\{[^}]*:)(?:int|long|bool|decimal|double|float|guid|datetime)(?=[:?}])", m => m.Value.ToLowerInvariant(), RegexOptions.IgnoreCase);
        // One it doesn't know stops every page of the app, not this one alone.
        if (Regex.Matches(route, @"(?<=\{[^}]*:)[A-Za-z]\w*(?=[:?}(])").FirstOrDefault(m => !Constraints.Contains(m.Value)) is { } strange
            && project.ReadFile("Program.cs")?.Contains("ConstraintMap", StringComparison.Ordinal) is not true)
            throw new UsageException($"The router has no constraint {strange.Value}, in /{route}: use int, long, guid, bool, datetime, decimal, double or float, or none for text ({{Id}}).");
        if (RouteOf(project, route) is { } taken) throw new UsageException($"/{route} is already the route of {taken}. Choose another --route.");
        settings["Route"] = route;
        tokens["Route"] = route;
        tokens["NavRoute"] = route;
        // Blazor gives each {parameter} of the address to a [Parameter] of its name, and the page fails without one.
        var routeParameters = RouteParameters(route);
        if (routeParameters.FirstOrDefault(p => p.Name == name) is { Name: not null })
            throw new UsageException($"The address has a parameter {name}, the page's own name, which C# can't have twice. Choose another --name.");
        facts["HasRouteParameters"] = routeParameters.Count > 0;
        facts["RouteParameters"] = routeParameters.Select(p => (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { ["Name"] = p.Name, ["Type"] = p.Type }).ToList();
        // A page in an app that is static unless a page says otherwise says its mode.
        facts["SaysRenderMode"] = !atRoot && !mode.Equals("Static", StringComparison.OrdinalIgnoreCase);
        tokens["RenderMode"] = mode.ToLowerInvariant() switch { "server" => "InteractiveServer", "webassembly" => "InteractiveWebAssembly", "auto" => "InteractiveAuto", _ => "" };
        if (Given("Layout") is { } layout)
        {
            if (!Regex.IsMatch(layout, @"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*$"))
                throw new UsageException($"--layout is a layout component's name, such as EmptyLayout, not \"{layout}\".");
            if (LayoutNote(project, layout) is { } unknown) notes.Add(unknown);
            facts["HasLayout"] = true;
        }

        // Who may open it: [Authorize] (with a policy) or, where every page asks for login, [AllowAnonymous]
        // for --access Everyone. Without --access, no attribute: the page is as the app's other pages are.
        var policies = AppPolicies.Read(project);
        var accessGiven = Given("Access");
        var access = AppPolicies.Parse(accessGiven ?? "Everyone", policies, Crud.SignsIn(program));
        foreach (var key in settings.Keys.Where(k => k.Equals("Access", StringComparison.OrdinalIgnoreCase)).ToList()) settings.Remove(key);
        if (accessGiven is not null) settings["Access"] = access.Shown;
        var accessLines = accessGiven is null ? [] : AppPolicies.PageLines(access, policies, file, AppPolicies.HasFallback(project));
        facts["HasAccess"] = accessLines.Count > 0;
        tokens["AccessLines"] = string.Join("\n", accessLines);
        tokens["NavPolicy"] = "";
        if ("true".Equals(Given("Nav"), StringComparison.OrdinalIgnoreCase))
        {
            var menu = Nav(project);
            var (navFile, nav) = menu;
            tokens["NavAnchor"] = menu.Anchor;
            tokens["NavPolicy"] = AppPolicies.NavAttribute(access, policies, navFile);
            if (tokens["NavPolicy"].Length > 0 && !route.Contains('{') && AppPolicies.WithoutNavPolicy(project) is { } old)
            {
                tokens["NavPolicy"] = "";
                notes.Add(AppPolicies.NavPolicyLeftOff(old, access.Policy!.Name, route));
            }
            tokens["LayoutFile"] = "~/" + navFile;
            if (route.Contains('{')) notes.Add($"/{route} has a parameter, so no nav link was added: a link needs a whole address.");
            else if (nav is null)
                notes.Add(NoMenuNote(project, navFile, route, access.Policy?.Name));
            else if (!Regex.IsMatch(nav, $@"<NavItem\b[^>]*\bHref=""/?{Regex.Escape(route)}""", RegexOptions.IgnoreCase))
            {
                facts["AddNav"] = true;
                facts["NavIcons"] = menu.Icons;
            }
        }
        return project with { Facts = facts, Tokens = tokens };
    }

    /// <summary>
    /// The note when <see cref="Nav"/> found no menu izzy adds links to: names the app's own menu file when it has one
    /// (NavMenu.razor, as .NET's Blazor template makes), else the layout when it's there; only files the app has.
    /// </summary>
    public static string NoMenuNote(ProjectInfo project, string navFile, string route, string? policy)
    {
        var menuFile = NavMenuFile(project, navFile);
        var menu = menuFile is null ? null : project.ReadFile(menuFile);
        // NavItem takes Policy; .NET's NavLink doesn't (it passes the attribute to the HTML and hides nothing).
        var withPolicy = policy is null ? ""
            : menu is not null && !menu.Contains("<NavItem")
                ? $" Put it inside <AuthorizeView Policy=\"@Policies.{policy}\">, so only people who can open the page see it."
                : $" Give it Policy=\"@Policies.{policy}\", so only people who can open the page see it.";
        if (menu is not null)
            return $"izzy adds links to a menu of NavItem tags, and this app's menu in {menuFile} {(menu.Contains("<NavLink", StringComparison.Ordinal) ? "uses NavLink" : "isn't one")}, so no link was added. Add a link to /{route} there.{withPolicy}";
        return project.ReadFile(navFile) is not null
            ? $"izzy didn't find a menu it adds links to in {navFile}, so no link was added. Add a link to /{route} in your app's menu.{withPolicy}"
            : $"izzy didn't find the app's menu, so no link was added. Add a link to /{route} in your app's menu.{withPolicy}";
    }

    /// <summary>The app's own menu file (NavMenu.razor, as .NET's Blazor template makes): beside the layout, else anywhere; null when it has none.</summary>
    public static string? NavMenuFile(ProjectInfo project, string navFile)
    {
        var beside = navFile[..(navFile.LastIndexOf('/') + 1)] + "NavMenu.razor";
        return project.ReadFile(beside) is not null ? beside
            : RazorFiles(project).FirstOrDefault(f => (f == "NavMenu.razor" || f.EndsWith("/NavMenu.razor", StringComparison.Ordinal)) && !IsAccountFile(f));
    }

    /// <summary>
    /// The file holding the menu izzy adds links to, and its text; null text when the app has none (the file is then
    /// the app's layout, which may not be there). <see cref="Menu.Anchor"/> is the line a new link goes after.
    /// </summary>
    /// <param name="File">The file, from the app's folder.</param>
    /// <param name="Text">Its text when it holds the menu; null when no menu was found.</param>
    public sealed record Menu(string File, string? Text)
    {
        /// <summary>A pattern for the line a new link goes after: the home page's NavItem, else the menu's last NavItem.</summary>
        public string Anchor { get; init; } = HomeItem;

        /// <summary>Whether that line's link has an icon, so a new one gets one too.</summary>
        public bool Icons => Text is not null && Regex.Match(Text, Anchor + @"[^\r\n]*", RegexOptions.Multiline).Value.Contains("Icon=", StringComparison.Ordinal);
    }

    /// <summary>The starters' NavItem for the home page, which new links go after.</summary>
    public const string HomeItem = @"<NavItem Href="""" Match=""NavLinkMatch\.All""";

    /// <summary>
    /// The menu a new page's link goes in: in the layout Routes.razor names (DefaultLayout), else in any layout file,
    /// the one with a NavItem for the home page (the starters' menus); else a NavItem menu without one, where links
    /// go after its last NavItem. When there's none, the layout and null text.
    /// </summary>
    public static Menu Nav(ProjectInfo project)
    {
        var files = RazorFiles(project);
        var conventional = project.LayoutInBrowser ? project.Client + "Layout/MainLayout.razor" : project.Host + "Components/Layout/MainLayout.razor";
        var layout = DefaultLayout(project, files) ?? conventional;
        var candidates = new[] { layout }.Concat(files.Where(f => f != layout && !IsAccountFile(f) && IsLayoutFile(f, project.ReadFile(f)))).ToList();
        foreach (var file in candidates)
            if (project.ReadFile(file) is { } text && Regex.IsMatch(text, HomeItem)) return new Menu(file, text);
        foreach (var file in candidates)
            if (project.ReadFile(file) is { } text && LastItem(text) is { } line)
                return new Menu(file, text) { Anchor = $@"^[ \t]*{Regex.Escape(line)}[ \t]*\r?$" };
        return new Menu(layout, null);
    }

    /// <summary>
    /// The layout whose text matches <paramref name="pattern"/> (such as the header's &lt;AccountMenu), looking first in
    /// the layout Routes.razor names, then in the app's other layouts; null when none does.
    /// </summary>
    public static string? LayoutWith(ProjectInfo project, string pattern)
    {
        var files = RazorFiles(project);
        var conventional = project.LayoutInBrowser ? project.Client + "Layout/MainLayout.razor" : project.Host + "Components/Layout/MainLayout.razor";
        var layout = DefaultLayout(project, files) ?? conventional;
        return new[] { layout }.Concat(files.Where(f => f != layout && !IsAccountFile(f) && IsLayoutFile(f, project.ReadFile(f))))
            .FirstOrDefault(f => project.ReadFile(f) is { } text && Regex.IsMatch(text, pattern));
    }

    // The last one-line NavItem among the menu's first level (as indented as its first NavItem: not one in a loop),
    // trimmed: up to the line that closes the menu (one indented less), so not one of a footer's links after it,
    // which may repeat the menu's lines.
    static string? LastItem(string text)
    {
        var item = new Regex(@"^(?<indent>[ \t]*)(?<item><NavItem\b[^\r\n]*?(?:</NavItem>|/>))[ \t]*$");
        string? indent = null, last = null;
        foreach (var line in text.Split('\n').Select(l => l.TrimEnd('\r')))
        {
            var match = item.Match(line);
            if (indent is null)
            {
                if (match.Success) (indent, last) = (match.Groups["indent"].Value, match.Groups["item"].Value);
                continue;
            }
            if (line.Trim().Length > 0 && line.Length - line.TrimStart().Length < indent.Length) break;
            if (match.Success && match.Groups["indent"].Value == indent) last = match.Groups["item"].Value;
        }
        return last;
    }

    // The layout Routes.razor's RouteView names (DefaultLayout="typeof(Layout.MainLayout)"), as a file of the app.
    static string? DefaultLayout(ProjectInfo project, List<string> files)
    {
        foreach (var routes in files.Where(f => f == "Routes.razor" || f.EndsWith("/Routes.razor", StringComparison.Ordinal)))
            if (project.ReadFile(routes) is { } text && Regex.Match(text, @"\bDefaultLayout=""@?(?:typeof\()?\s*(?<t>[\w.]+)\s*\)?""") is { Success: true } m)
            {
                var name = m.Groups["t"].Value[(m.Groups["t"].Value.LastIndexOf('.') + 1)..];
                var matches = files.Where(f => Path.GetFileName(f) == name + ".razor").ToList();
                return matches.FirstOrDefault(f => f.Contains("/Layout/", StringComparison.Ordinal) || f.StartsWith("Layout/", StringComparison.Ordinal)) ?? matches.FirstOrDefault();
            }
        return null;
    }

    // A layout (it inherits LayoutComponentBase) or a file in a Layout folder, as the docs starter's DocsNav.razor is.
    static bool IsLayoutFile(string path, string? text) =>
        path.Contains("/Layout/", StringComparison.Ordinal) || path.StartsWith("Layout/", StringComparison.Ordinal)
        || text is not null && Regex.IsMatch(text, @"^\s*@inherits\s+(?:[\w.]+\.)?LayoutComponentBase\b", RegexOptions.Multiline);

    // Identity's account pages have menus and layouts of their own (ManageNavMenu), which aren't the app's.
    static bool IsAccountFile(string path) => path.Contains("/Account/", StringComparison.Ordinal);

    /// <summary>
    /// The note for a --layout izzy finds no layout of in the app: a .razor file or C# class inheriting
    /// LayoutComponentBase, or a layout class of the app's that does (AppLayoutBase), with that name, the last part of
    /// a dotted one (Layout.MainLayout). Null when it's there, or izzy found no layouts to check against (an app izzy
    /// new is still making). Not a refusal: the layout may be in a library the app references.
    /// </summary>
    public static string? LayoutNote(ProjectInfo project, string layout)
    {
        var razor = RazorFiles(project).Select(f => (Name: Path.GetFileNameWithoutExtension(f), Base: project.ReadFile(f) is { } text
            && Regex.Match(text, @"^\s*@inherits\s+(?:[\w.]+\.)?(?<b>\w+)\b", RegexOptions.Multiline) is { Success: true } m ? m.Groups["b"].Value : null));
        var classes = Crud.SourceFiles(project).Where(f => InProjects(project, f.Path))
            .SelectMany(f => Regex.Matches(f.Text, @"\bclass\s+(?<c>\w+)\b[^{;]*?:\s*(?:[\w.]+\.)?(?<b>\w+)\b").Select(m => (Name: m.Groups["c"].Value, Base: (string?)m.Groups["b"].Value)));
        var all = razor.Concat(classes).Where(x => x.Base is not null).ToList();
        // LayoutComponentBase, and every class of the app's that inherits one of those.
        var bases = new HashSet<string>(StringComparer.Ordinal) { "LayoutComponentBase" };
        while (all.Where(x => bases.Contains(x.Base!) && !bases.Contains(x.Name)).Select(x => x.Name).ToList() is { Count: > 0 } more) bases.UnionWith(more);
        var layouts = all.Where(x => bases.Contains(x.Base!)).Select(x => x.Name).Distinct().Order(StringComparer.Ordinal).ToList();
        var name = layout[(layout.LastIndexOf('.') + 1)..];
        if (layouts.Count == 0 || layouts.Contains(name)) return null;
        // Listed: the layouts a page uses, not the base classes others inherit (AppLayoutBase).
        var used = layouts.Where(l => !all.Any(x => x.Base == l)).ToList();
        var shown = used.Count > 0 ? used : layouts;
        return $"izzy didn't find a layout named {name} in {project.Name} (its layouts: {string.Join(", ", shown)}). Unless {name} is in a library the app references, the build fails.";
    }

    /// <summary>
    /// The app's .razor files, by path from its folder: from memory for an app izzy new is still making, else from disk;
    /// only its projects' (the server's and the .Client's), not another project's in the same folder.
    /// </summary>
    internal static List<string> RazorFiles(ProjectInfo project)
    {
        static bool Kept(string f) => f.EndsWith(".razor", StringComparison.Ordinal) && !Regex.IsMatch(f, @"(^|/)(bin|obj|\.izzy|node_modules|\.git)/");
        if (project.ListFiles is { } list) return [.. list().Where(f => Kept(f) && InProjects(project, f)).Order(StringComparer.Ordinal)];
        if (project.Directory is not { } root || !Directory.Exists(root)) return [];
        return [.. new[] { project.Host, project.Client }.OfType<string>()
            .Where(folder => Directory.Exists(Path.Combine(root, folder)))
            .SelectMany(folder => AppFiles(Path.Combine(root, folder), ".razor").Select(f => folder + f))
            .Where(Kept).Distinct().Order(StringComparer.Ordinal)];
    }

    // Whether a path from the app's folder is in one of its projects: the server's or the .Client's.
    static bool InProjects(ProjectInfo project, string path) =>
        path.StartsWith(project.Host, StringComparison.Ordinal) || project.Client is { } client && path.StartsWith(client, StringComparison.Ordinal);

    /// <summary>
    /// The files under <paramref name="root"/> ending in <paramref name="extension"/>, by path from it: not in what
    /// a build or a package manager makes (bin, obj, node_modules) nor in .git or .izzy, which aren't walked, and
    /// past a folder izzy can't read (a database container's bind mount, such as ./pgdata).
    /// </summary>
    internal static IEnumerable<string> AppFiles(string root, string extension) =>
        new System.IO.Enumeration.FileSystemEnumerable<string>(root, (ref System.IO.Enumeration.FileSystemEntry e) => e.ToFullPath(),
            new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 })
        {
            ShouldIncludePredicate = (ref System.IO.Enumeration.FileSystemEntry e) => !e.IsDirectory && e.FileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase),
            ShouldRecursePredicate = (ref System.IO.Enumeration.FileSystemEntry e) => e.FileName is not ("bin" or "obj" or "node_modules" or ".git" or ".izzy"),
        }.Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'));

    // A component's type parameters (--typeparam TItem), its [Parameter] properties (--parameter Title:string, once
    // each) and ChildContent, as the loops of its files read them; the line that shows how to use it; the class its
    // scoped CSS styles.
    static void Members(ProjectInfo project, string name, Func<string, string?> given, Dictionary<string, object> facts, Dictionary<string, string> tokens, List<string> notes)
    {
        static Dictionary<string, object> Record(params (string Key, object Value)[] fields) => fields.ToDictionary(f => f.Key, f => f.Value);
        bool On(string setting) => "true".Equals(given(setting), StringComparison.OrdinalIgnoreCase);

        var typeParams = (given("TypeParam") ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        foreach (var t in typeParams)
            if (!Regex.IsMatch(t, @"^[A-Z][A-Za-z0-9_]*$"))
                throw new UsageException($"--typeparam is a type parameter's name, such as TItem, not \"{t}\". Separate two with a comma: TKey,TValue.");
        if (typeParams.Distinct().Count() < typeParams.Count) throw new UsageException("--typeparam names a type parameter twice.");

        var members = new List<(string Name, string Type)>();
        foreach (var line in (given("Parameters") ?? "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = line.IndexOf(':');
            var (member, type) = colon < 0 ? (line, "string") : (line[..colon].Trim(), line[(colon + 1)..].Trim());
            if (!Regex.IsMatch(member, @"^[A-Z][A-Za-z0-9_]*$"))
                throw new UsageException($"--parameter is a name and a type, such as Title:string, and the name starts with a capital letter: not \"{line}\".");
            if (!IsType(type)) throw new UsageException($"\"{type}\" isn't a C# type izzy can write for {member}: give one such as string, int, DateTime or List<Order>.");
            if (member == name) throw new UsageException($"A parameter can't have the component's own name, {name}.");
            if (member == "ChildContent") throw new UsageException("ChildContent is the content between the component's tags: ask for it with --child-content.");
            if (typeParams.Contains(member)) throw new UsageException($"{member} is a type parameter's name too. Choose another.");
            if (members.Any(m => m.Name == member)) throw new UsageException($"--parameter names {member} twice.");
            members.Add((member, Nullable(type)));
        }
        var childContent = On("ChildContent");
        // --item-template: a list of a type parameter's items, each drawn by the page's template (RenderFragment<TItem>).
        string? templated = null;
        if (On("ItemTemplate"))
        {
            var list = members.FirstOrDefault(m => typeParams.Any(t => ItemOf(m.Type) == t));
            if (list.Name is null)
                throw new UsageException("--item-template draws each item of a list of a type parameter's: add --typeparam TItem and --parameter \"Items:List<TItem>\".");
            templated = list.Name;
            if (members.Any(m => m.Name == "ItemTemplate")) throw new UsageException("--parameter names ItemTemplate, which --item-template adds.");
            members.Add(("ItemTemplate", $"RenderFragment<{ItemOf(list.Type)}>?"));
        }
        if (childContent) members.Add(("ChildContent", "RenderFragment?"));

        facts["Members"] = members.Select(m => (IReadOnlyDictionary<string, object>)Record(("Name", m.Name), ("Type", m.Type))).ToList();
        facts["TypeParams"] = typeParams.Select(t => (IReadOnlyDictionary<string, object>)Record(("Name", t))).ToList();
        tokens["TypeList"] = typeParams.Count > 0 ? $"<{string.Join(", ", typeParams)}>" : "";
        // A type parameter no parameter uses can't be inferred, so the page names it.
        var unused = typeParams.Where(t => !members.Any(m => Regex.IsMatch(m.Type, $@"\b{t}\b"))).ToList();
        foreach (var t in unused)
            notes.Add($"{t} isn't used by any parameter, so every use has to name it: {t}=\"string\".");
        tokens["Usage"] = Usage(name, unused, members, templated);
        tokens["Body"] = Body(tokens.GetValueOrDefault("Title") ?? name, members, templated);
        tokens["CssClass"] = Kebab(name);

        // Scoped CSS reaches the page through the app's bundle, {assembly}.styles.css, which App.razor links.
        if (On("Css") && project.ReadFile(project.Host + "Components/App.razor") is { } app && !app.Contains(".styles.css", StringComparison.Ordinal))
            notes.Add($"{project.Host}Components/App.razor doesn't link {project.Name}.styles.css, so {name}.razor.css won't reach the page. Add <link rel=\"stylesheet\" href=\"@Assets[\"{project.Name}.styles.css\"]\" /> to its head.");
    }

    // The usage line a new component's file starts with: each parameter with a sample value to replace, a
    // template between the tags, and a type parameter only when no parameter lets Blazor infer it.
    static string Usage(string name, List<string> unused, List<(string Name, string Type)> members, string? templated)
    {
        static string Sample(string type) => type.TrimEnd('?') switch
        {
            "int" or "long" or "short" or "decimal" or "double" or "float" => "0",
            "bool" => "true",
            _ => "…",
        };
        var attributes = string.Concat(unused.Select(t => $" {t}=\"string\""))
            + string.Concat(members.Where(m => !IsFragment(m.Type)).Select(m => $" {m.Name}=\"{Sample(m.Type)}\""));
        var fragments = members.Where(m => IsFragment(m.Type)).ToList();
        if (fragments.Count == 0) return $"<{name}{attributes} />";
        // ChildContent alone is the content between the tags; beside other templates it's named too.
        if (fragments.Count == 1 && fragments[0].Name == "ChildContent") return $"<{name}{attributes}>…</{name}>";
        return $"<{name}{attributes}>{string.Concat(fragments.Select(f => $"<{f.Name}>{(f.Name == "ItemTemplate" && templated is not null ? "@context" : "…")}</{f.Name}>"))}</{name}>";
    }

    // A new component's markup inside its root element: each parameter once, as a start to rewrite. A value in a
    // paragraph, a template in place, a list item by item (by ItemTemplate with --item-template), ChildContent
    // last; an EventCallback has nothing to show.
    static string Body(string title, List<(string Name, string Type)> members, string? templated)
    {
        var lines = new List<string>();
        foreach (var (member, type) in members.Where(m => m.Name is not ("ChildContent" or "ItemTemplate")))
        {
            var bare = type.TrimEnd('?');
            if (bare.StartsWith("EventCallback", StringComparison.Ordinal)) continue;
            if (bare == "RenderFragment") lines.Add($"    @{member}");
            else if (bare.StartsWith("RenderFragment<", StringComparison.Ordinal)) continue;
            else if (ItemOf(type) is not null)
                lines.Add(member == templated
                    ? $"    @foreach (var item in {member} ?? []) {{ @(ItemTemplate?.Invoke(item)) }}"
                    : $"    @foreach (var item in {member} ?? []) {{ <p>@item</p> }}");
            else lines.Add($"    <p>@{member}</p>");
        }
        if (members.Any(m => m.Name == "ChildContent")) lines.Add("    @ChildContent");
        // Nothing to show: its name, so a use on a page shows it's there.
        if (lines.Count == 0) lines.Add($"    <p>{System.Net.WebUtility.HtmlEncode(title)}</p>");
        return string.Join("\n", lines);
    }

    static bool IsFragment(string type) => type.TrimEnd('?') is var bare && (bare == "RenderFragment" || bare.StartsWith("RenderFragment<", StringComparison.Ordinal));

    // The item type of a list a page can loop over (List<T>, IEnumerable<T>, T[] and the like), else null; not a string.
    static string? ItemOf(string type)
    {
        var bare = type.TrimEnd('?');
        if (bare.EndsWith("[]", StringComparison.Ordinal)) return bare[..^2];
        var m = Regex.Match(bare, @"^(?:System\.Collections\.Generic\.)?(List|IList|IEnumerable|ICollection|IReadOnlyList|IReadOnlyCollection|HashSet)<(.+)>$");
        return m.Success ? m.Groups[2].Value.Trim() : null;
    }

    // A type as a parameter's: a name, dotted, with type arguments, an array's brackets or a ?.
    static bool IsType(string type)
    {
        if (!Regex.IsMatch(type, @"^[A-Za-z_][\w.]*(<[\w.,\s<>?\[\]()]*>)?(\[\])*\??$")) return false;
        var depth = 0;
        foreach (var c in type)
            if ((depth += c == '<' ? 1 : c == '>' ? -1 : 0) < 0) return false;
        return depth == 0;
    }

    static readonly HashSet<string> ValueTypes =
    [
        "bool", "byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong", "nint", "nuint", "float", "double", "decimal", "char",
        "DateTime", "DateTimeOffset", "DateOnly", "TimeOnly", "TimeSpan", "Guid",
    ];

    // A parameter that may be left out: a reference type (or a type parameter) takes a ?, a value type keeps its default.
    static string Nullable(string type) =>
        type.EndsWith('?') || ValueTypes.Contains(type) || type == "EventCallback" || type.StartsWith("EventCallback<", StringComparison.Ordinal) ? type : type + "?";

    /// <summary>
    /// The namespace Razor gives a .razor file at a path in the app: the <c>@namespace</c> of the nearest
    /// _Imports.razor at or above its folder, else its project's root namespace, with the folders below that
    /// point after it, each written as an identifier.
    /// </summary>
    public static string NamespaceOf(ProjectInfo project, string file)
    {
        var inClient = project.Client is { } client && file.StartsWith(client, StringComparison.Ordinal);
        var root = (inClient ? project.Client! : project.Host).TrimEnd('/');
        var folders = (Path.GetDirectoryName(file)!.Replace('\\', '/') is var all && all.Length > root.Length ? all[root.Length..].Trim('/') : "")
            .Split('/', StringSplitOptions.RemoveEmptyEntries);
        string Below(int from) => string.Concat(folders.Skip(from).Select(f => "." + Cli.NamespacePart(f)));
        for (var depth = folders.Length; depth >= 0; depth--)
        {
            var imports = string.Join('/', new[] { root }.Concat(folders.Take(depth)).Where(p => p.Length > 0).Append("_Imports.razor"));
            if (project.ReadFile(imports) is { } text && Regex.Match(text, @"^[ \t]*@namespace\s+([\w.]+)", RegexOptions.Multiline) is { Success: true } declared)
                return declared.Groups[1].Value + Below(depth);
        }
        return (inClient ? project.ClientNamespace ?? project.RootNamespace + ".Client" : project.RootNamespace) + Below(0);
    }

    // The path in the app of a path from the project's folder, as the generator places it.
    internal static string InApp(ProjectInfo project, string path) => Generator.ToApp(path, project);

    /// <summary>
    /// The page that has this route already, if one does, from its <c>@page</c> lines: with or without the first slash,
    /// a parameter matching any parameter ("orders/{id:int}" is "orders/{Id}"). <paramref name="except"/> are files
    /// the run writes over, whose routes don't count.
    /// </summary>
    public static string? RouteOf(ProjectInfo project, string route, IReadOnlyCollection<string>? except = null)
    {
        // A new project (izzy new kit's steps) has no folder yet: nothing of the app's own to clash with.
        if (project.Directory is not { } root || !Directory.Exists(root)) return null;
        var wanted = RouteKey(route);
        return AppFiles(root, ".razor")
            .Where(f => except?.Contains(f) != true)
            .FirstOrDefault(f => project.ReadFile(f) is { } text
                && Regex.Matches(text, @"^\s*@page\s+""(?<r>[^""]*)""\s*$", RegexOptions.Multiline).Any(m => RouteKey(m.Groups["r"].Value) == wanted));
    }

    /// <summary>Refuses what isn't a page's address: a quote, a space, a query, or braces that aren't whole segments' parameters.</summary>
    internal static void CheckRoute(string route, string? given)
    {
        if (!Regex.IsMatch(route, @"^(?:(?:[^\s""{}?#\\/]+|\{\*{0,2}[A-Za-z_]\w*(?::[^{}""/\s?]+)*\??\})(?:/|$))*$") || route.EndsWith('/'))
            throw new UsageException($"--route is the page's address, such as orders or orders/{{id:int}}, not \"{given}\".");
        var names = RouteParameters(route).Select(p => p.Name).ToList();
        if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() < names.Count) throw new UsageException($"--route names a parameter twice: /{route}.");
        if (Regex.IsMatch(route, @"\{\*[^}]*\?\}")) throw new UsageException($"In /{route}, the last part takes the rest of the address and an empty one already: leave out its ?.");
        if (Regex.IsMatch(route, @"(\?|\{\*[^}]*)\}/")) throw new UsageException($"In /{route}, only the last part can be left out or take the rest of the address.");
    }

    /// <summary>
    /// The properties a page needs for its address's parameters: each one's name with a capital (Blazor matches in any
    /// case) and the type its constraint gives, as Blazor's router has them; text with none, null when it can be left out.
    /// </summary>
    static readonly HashSet<string> Constraints = new(["int", "long", "bool", "decimal", "double", "float", "guid", "datetime", "alpha", "length", "minlength", "maxlength", "min", "max", "range", "regex", "required", "file", "nonfile"], StringComparer.OrdinalIgnoreCase);

    internal static List<(string Name, string Type)> RouteParameters(string route) =>
        [.. Regex.Matches(route, @"\{(?<all>\*{0,2})(?<n>\w+)(?<c>(?::[^{}?]+)?)(?<o>\??)\}").Select(m =>
        {
            var type = m.Groups["c"].Value.Split(':', StringSplitOptions.RemoveEmptyEntries).Select(c => c.ToLowerInvariant() switch
            {
                "int" or "long" or "bool" or "decimal" or "double" or "float" => c.ToLowerInvariant(),
                "guid" => "Guid",
                "datetime" => "DateTime",
                _ => null,
            }).FirstOrDefault(t => t is not null);
            var name = m.Groups["n"].Value;
            return (char.ToUpperInvariant(name[0]) + name[1..], type is null || m.Groups["all"].Length > 0 ? "string?" : type + m.Groups["o"].Value);
        })];

    internal static string RouteKey(string route) => Regex.Replace(route.Trim().Trim('/'), @"\{[^}]*\}", "{}").ToLowerInvariant();

    static string Kebab(string name) => Regex.Replace(name, @"(?<=[a-z0-9])(?=[A-Z])", "-").ToLowerInvariant();
}
