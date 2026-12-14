namespace IzzyBlazor.Site.Scenes;

/// <summary>A picture scene that needs a circuit to draw (its picture is taken once the circuit has drawn it).</summary>
public interface IInteractivePicture;

/// <summary>
/// A picture scene that needs a window of its own (a drawer, a floating button, an app's shell): it's drawn as a page
/// in a BrowserFrame over the safe area, whose address bar shows the scene's <c>public const string Address</c>.
/// The window's page is 574px wide, under the phone width, so a component draws its phone form there (an
/// ActionSheet's sheet). A scene that should show its desktop form sets <c>public const double WindowScale</c>
/// (0.75): its page is laid out that much larger (about 765px) and shrunk to fit.
/// </summary>
public interface IViewportPicture;

/// <summary>
/// A scene that is a whole page (an app's shell, its sidebar, a site's header): its picture is the page itself in the
/// page frame, a 1280 by 800 viewport, top-aligned and cut at the bottom with a fade, as the page templates' screens
/// are, instead of the 640 by 320 component frame.
/// </summary>
public interface IPagePicture;

/// <summary>
/// Each component's picture scene: Scenes/&lt;Name&gt;Picture.razor, made for the picture's 640 by 320 frame (a page
/// scene, <see cref="IPagePicture"/>, for the 1280 by 800 page frame) and
/// kept apart from the docs examples, so a picture shows the component at its best whatever its first example is.
/// </summary>
public static class PictureScenes
{
    private static readonly Dictionary<string, Type> Types = typeof(PictureScenes).Assembly.GetTypes()
        .Where(t => t.Namespace == typeof(PictureScenes).Namespace && t.Name.EndsWith("Picture", StringComparison.Ordinal)
            && typeof(Microsoft.AspNetCore.Components.IComponent).IsAssignableFrom(t))
        .ToDictionary(t => IdOf(t.Name[..^"Picture".Length]), StringComparer.Ordinal);

    /// <summary>The scene for a component's id in components.json ("app-shell"), or null.</summary>
    public static Type? TypeOf(string id) => Types.GetValueOrDefault(id);

    /// <summary>A viewport scene's address bar: its <c>Address</c> constant.</summary>
    public static string AddressOf(Type scene) =>
        scene.GetField("Address", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)?.GetValue(null) as string ?? "northwind.example.com";

    /// <summary>A viewport scene's <c>WindowScale</c> constant: 1 without one.</summary>
    public static double WindowScaleOf(Type scene) =>
        scene.GetField("WindowScale", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)?.GetValue(null) as double? ?? 1;

    /// <summary>Every component id with a scene.</summary>
    public static IEnumerable<string> Ids => Types.Keys;

    // "AppShell" → "app-shell", "QrCode" → "qr-code".
    private static string IdOf(string name) => string.Concat(name.Select((c, i) => char.IsUpper(c) && i > 0 ? "-" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
}
