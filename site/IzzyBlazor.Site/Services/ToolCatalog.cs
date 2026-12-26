namespace IzzyBlazor.Site.Services;

/// <summary>
/// The tools (design board TL, Nov 30, 2026): the header's Tools menu, the cards on /tools and the Tools sidebar
/// read this list. Each tool's manual is the Tools section's articles with its <see cref="Article.Tool"/>; a
/// planned tool has a page saying what it will do (Tools/PlannedTool.razor) and no manual yet.
/// </summary>
public static class ToolCatalog
{
    public static IReadOnlyList<Tool> All { get; } =
    [
        new("cli", "izzy CLI", "Create apps, add pages and upgrade from the terminal.", "SquareTerminal", ToolStatus.Available),
        // Planned until the extension is published (Israel, Dec 3, 2026: "mark that as planned for now"); its drafts
        // are in Docs/Drafts/VsCode. Then Preview, with a page in the TL2 pattern and its manual.
        new("vscode", "VS Code", "Browse components and generate code in VS Code.", "CodeXml", ToolStatus.Planned)
            { Product = "IzzyBlazor for VS Code", Editor = "VS Code" },
        new("visual-studio", "Visual Studio", "Browse components and generate code in Visual Studio.", "AppWindowMac", ToolStatus.Planned)
            { Product = "IzzyBlazor for Visual Studio", Editor = "Visual Studio" },
        new("rider", "Rider", "Browse components and generate code in Rider.", "Braces", ToolStatus.Planned)
            { Product = "IzzyBlazor for Rider", Editor = "JetBrains Rider", AddOn = "plugin" },
        // One page so far, so its link opens it (an overview when it grows).
        new("mcp", "MCP server", "Your coding agent reads the docs and runs izzy.", "Bot", ToolStatus.Available)
            { Opens = "tools/mcp/ai-assistants" },
    ];

    public static Tool? ById(string id) => All.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Where a page of the old docs/tools section (Developer Tools, Nov 26 to Dec 3, 2026; docs/cli before) is now,
    /// as a path with no leading slash: the redirects (SiteApp) and the MCP server's get_article read it.
    /// </summary>
    public static string NewPath(string slug) => slug switch
    {
        "" or "overview" => "tools",
        "cli" => "tools/cli",
        "crud" => "templates/pages/crud-datagrid",
        "account" or "license" => $"tools/{slug}",
        "ai-assistants" => "tools/mcp/ai-assistants",
        _ when slug.StartsWith("vs-code", StringComparison.Ordinal) => "tools/vscode",
        _ when TemplateGuides.ById(slug) is { } guide => guide.Href,
        _ => $"tools/cli/{Uri.EscapeDataString(slug)}",
    };

    /// <summary>The tool's manual: the Tools section's articles for it, in order.</summary>
    public static IEnumerable<Article> Pages(Tool tool) => Articles.Section("tools")!.Articles.Where(a => a.Tool == tool.Id);
}

public enum ToolStatus
{
    /// <summary>Published: no badge.</summary>
    Available,

    /// <summary>Usable, still changing: an outline "Preview" badge.</summary>
    Preview,

    /// <summary>Not built yet: a neutral "Planned" badge, and a page that says what it will do.</summary>
    Planned,
}

/// <summary>A tool: its id (its address under tools/), name, one line, pictogram (a Lucide name) and status.</summary>
public sealed record Tool(string Id, string Name, string Line, string Icon, ToolStatus Status)
{
    /// <summary>Its page: <c>tools/{Id}</c>, or the one page a small manual has.</summary>
    public string Opens { get; init; } = $"tools/{Id}";

    /// <summary>The product's name on its page, such as "IzzyBlazor for Rider"; else <see cref="Name"/>.</summary>
    public string? Product { get; init; }

    /// <summary>For an editor's plugin, the editor's name as its page writes it.</summary>
    public string? Editor { get; init; }

    public string? Badge => Status switch { ToolStatus.Preview => "Preview", ToolStatus.Planned => "Planned", _ => null };

    /// <summary>The badge's look: outline for Preview, soft for Planned (design board TL).</summary>
    public BadgeVariant BadgeVariant => Status == ToolStatus.Preview ? BadgeVariant.Outline : BadgeVariant.Soft;

    /// <summary>What an editor calls an add-on: "extension" (VS Code, Visual Studio) or "plugin" (Rider).</summary>
    public string AddOn { get; init; } = "extension";
}
