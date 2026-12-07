using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace IzzyBlazor.Generation;

/// <summary>A stylesheet library an app links: its name, its version when izzy can tell, and the file that links it.</summary>
public sealed record AppStyle(string Name, string? Version, string File);

/// <summary>
/// What <c>izzy init</c> found in an app: its kind (<c>blazor-web-app</c>, <c>razor-pages</c>, <c>mvc</c>,
/// <c>aspnet-core</c>, <c>blazor-wasm</c>, <c>blazor-server</c> or <c>other</c>), its target framework, the
/// stylesheet libraries it links, and, when izzy can't set IzzyBlazor up in it, why.
/// </summary>
public sealed record AppFound(string Kind, string? Framework, IReadOnlyList<AppStyle> Styles, string? Reason);

public static partial class Setup
{
    /// <summary>
    /// What the app is, as <see cref="Inspect"/> reads it: the reason is <see cref="Inspect"/>'s own when it refuses the
    /// app. Bootstrap counts where izzy init looks for it (a Blazor app's Components/App.razor) and, in an MVC or Razor
    /// Pages app, in its shared layout, which init leaves as it is.
    /// </summary>
    public static AppFound Found(ProjectInfo project)
    {
        string? reason = null;
        try { Inspect(project); }
        catch (GenerationException e) { reason = e.Message; }
        var root = project.Directory!;
        var csproj = Path.Combine(root, project.Host, project.Name + ".csproj");
        var xml = File.Exists(csproj) ? XDocument.Load(csproj) : null;
        var sdk = xml?.Root?.Attribute("Sdk")?.Value ?? "";
        var framework = xml?.Descendants().FirstOrDefault(e => e.Name.LocalName is "TargetFramework" or "TargetFrameworks")?.Value;
        var program = project.ReadFile(project.Host + "Program.cs") ?? "";
        var kind = sdk.Contains("BlazorWebAssembly", StringComparison.OrdinalIgnoreCase) ? "blazor-wasm"
            : !sdk.Contains("Microsoft.NET.Sdk.Web", StringComparison.OrdinalIgnoreCase) ? "other"
            : program.Contains("MapRazorComponents<", StringComparison.Ordinal) ? "blazor-web-app"
            : program.Contains("MapBlazorHub", StringComparison.Ordinal) || project.ReadFile(project.Host + "Pages/_Host.cshtml") is not null ? "blazor-server"
            : Regex.IsMatch(program, @"\b(AddControllersWithViews|AddMvc)\b") ? "mvc"
            : program.Contains("AddRazorPages", StringComparison.Ordinal) ? "razor-pages"
            : "aspnet-core";
        string[] layouts = kind switch
        {
            "blazor-web-app" => ["Components/App.razor"],
            "mvc" => ["Views/Shared/_Layout.cshtml", "Pages/Shared/_Layout.cshtml"],
            "razor-pages" => ["Pages/Shared/_Layout.cshtml", "Views/Shared/_Layout.cshtml"],
            _ => [],
        };
        var styles = new List<AppStyle>();
        foreach (var layout in layouts)
            if (project.ReadFile(project.Host + layout) is { } text && LinkedBootstrap().Match(MarkupComment().Replace(text, "")) is { Success: true } link)
            {
                styles.Add(new AppStyle("Bootstrap", BootstrapVersion(project, link.Groups["href"].Value), project.Host + layout));
                break;
            }
        return new AppFound(kind, string.IsNullOrWhiteSpace(framework) ? null : framework.Trim(), styles, reason);
    }

    // Bootstrap's version from its address (a CDN's bootstrap@5.3.3) or the banner of the file in wwwroot; null when neither says.
    static string? BootstrapVersion(ProjectInfo project, string href)
    {
        if (Regex.Match(href, @"bootstrap@(\d+(?:\.\d+)*)") is { Success: true } cdn) return cdn.Groups[1].Value;
        if (href.Contains("://", StringComparison.Ordinal)) return null;
        var path = project.Host + "wwwroot/" + href.TrimStart('~').TrimStart('/');
        return project.ReadFile(path) is { } css && Regex.Match(css.Length > 400 ? css[..400] : css, @"Bootstrap\s+v(\d+(?:\.\d+)*)") is { Success: true } banner
            ? banner.Groups[1].Value
            : null;
    }
}
