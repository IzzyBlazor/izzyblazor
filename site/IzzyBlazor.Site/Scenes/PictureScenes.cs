namespace IzzyBlazor.Site.Scenes;

/// <summary>A picture scene that needs a circuit to draw (its picture is taken once the circuit has drawn it).</summary>
public interface IInteractivePicture;

/// <summary>
/// A picture scene that needs a window of its own (a drawer, a floating button, an app's shell): it's drawn as a page
/// in a BrowserFrame over the safe area, whose address bar shows the scene's <c>public const string Address</c>.
/// </summary>
public interface IViewportPicture;

/// <summary>
/// A viewport scene that lays out a whole page (an app's shell, a site's header): its window is laid out 1080 wide, as
/// the page templates' screens are, and drawn scaled down to fit the frame, so it shows the desktop layout.
/// </summary>
public interface IPagePicture : IViewportPicture;

/// <summary>
/// Each component's picture scene: Scenes/&lt;Name&gt;Picture.razor, made for the picture's 640 by 320 frame and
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

    /// <summary>Every component id with a scene.</summary>
    public static IEnumerable<string> Ids => Types.Keys;

    // "AppShell" → "app-shell", "QrCode" → "qr-code".
    private static string IdOf(string name) => string.Concat(name.Select((c, i) => char.IsUpper(c) && i > 0 ? "-" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
}
