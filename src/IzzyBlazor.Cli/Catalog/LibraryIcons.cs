using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace IzzyBlazor.Cli;

/// <summary>One icon as izzy list icons gives it: its member (Pencil), what an option takes (Lucide.Pencil) and its SVG.</summary>
sealed record LibraryIcon(string Set, string Class, string Name, string Id, string ViewBox, string Body, IReadOnlyList<string> Keywords)
{
    /// <summary>The C# an IconData option takes: <c>Lucide.Pencil</c>.</summary>
    public string Write => Class + "." + Name;
}

/// <summary>
/// One class of icons: an icon set (Lucide, which IconSet maps the components' own icons to) or the brand logos,
/// which no component draws on its own.
/// </summary>
sealed record LibraryIconSet(string Id, string Name, string? License, string Style, bool? Current, string? Note, IReadOnlyList<LibraryIcon> Icons);

/// <summary>
/// The icons of a loaded IzzyBlazor.Core, read from its static icon classes (each property an IconData), with each
/// Lucide icon's keywords from the XML docs beside the dll (the build writes Lucide's tags into the summaries).
/// </summary>
sealed class LibraryIcons
{
    // The icon classes, with their licenses (THIRD-PARTY-NOTICES.md) and what a picker says of one that isn't a set.
    static readonly (string Class, string License, string? Note)[] Classes =
    [
        ("Lucide", "ISC", null),
        ("Brands", "MIT", "Brand logos, not an icon set: Tabler's (MIT), with NuGet and .NET drawn for IzzyBlazor. The logos are trademarks of their owners; IconSet never draws them."),
    ];

    public LibraryIcons(Assembly library, string folder)
    {
        var keywords = Keywords(Path.Combine(folder, "IzzyBlazor.Core.xml"));
        var data = library.GetType("IzzyBlazor.IconData");
        var iconSet = library.GetType("IzzyBlazor.IconSet");
        var current = iconSet?.GetProperty("Current", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
        var sets = new List<LibraryIconSet>();
        foreach (var (name, license, note) in Classes)
        {
            if (data is null || library.GetType("IzzyBlazor." + name) is not { } type) continue;
            string Read(object icon, string property) => (string)data.GetProperty(property)!.GetValue(icon)!;
            var icons = type.GetProperties(BindingFlags.Public | BindingFlags.Static)
                .Where(p => p.PropertyType == data && p.GetIndexParameters().Length == 0)
                .OrderBy(p => p.Name, StringComparer.Ordinal)
                .Select(p => (Property: p.Name, Icon: p.GetValue(null)!))
                .Select(i => new LibraryIcon(name.ToLowerInvariant(), name, i.Property, Read(i.Icon, "Name"), Read(i.Icon, "ViewBox"), Read(i.Icon, "Body"),
                    keywords.TryGetValue($"{name}.{i.Property}", out var words) ? words : []))
                .ToList();
            var styles = type.GetProperties(BindingFlags.Public | BindingFlags.Static).Where(p => p.PropertyType == data)
                .Select(p => data.GetProperty("Style")!.GetValue(p.GetValue(null))!.ToString()!.ToLowerInvariant()).Distinct().ToList();
            // A set IconSet maps the components' icons to says whether it's the one they use; the logos aren't a set.
            bool? isCurrent = iconSet?.GetProperty(name, BindingFlags.Public | BindingFlags.Static) is { } mapping && mapping.PropertyType == iconSet
                ? ReferenceEquals(mapping.GetValue(null), current) : null;
            sets.Add(new LibraryIconSet(name.ToLowerInvariant(), name, license, styles.Count == 1 ? styles[0] : "mixed", isCurrent, note, icons));
        }
        Sets = sets;
    }

    public IReadOnlyList<LibraryIconSet> Sets { get; }

    /// <summary>
    /// The icons a word finds, best first: the name itself, then names that start or end with it, a keyword, names
    /// that have it, and keywords that have it. "arrow right" finds ArrowRight.
    /// </summary>
    public static IEnumerable<LibraryIcon> Search(IEnumerable<LibraryIcon> icons, string word)
    {
        var text = word.Trim().ToLowerInvariant();
        var squeezed = Regex.Replace(text, @"[\s_-]+", "");
        int? Rank(LibraryIcon i)
        {
            var name = i.Name.TrimStart('_').ToLowerInvariant();
            if (name == squeezed || i.Id == text) return 0;
            // A name that starts or ends with the word: "cart" finds Carton and ShoppingCart.
            if (name.StartsWith(squeezed, StringComparison.Ordinal) || name.EndsWith(squeezed, StringComparison.Ordinal)) return 1;
            if (i.Keywords.Any(k => k.Equals(text, StringComparison.OrdinalIgnoreCase))) return 2;
            if (name.Contains(squeezed, StringComparison.Ordinal)) return 3;
            if (i.Keywords.Any(k => k.Contains(text, StringComparison.OrdinalIgnoreCase))) return 4;
            return null;
        }
        return icons.Select(i => (Icon: i, Rank: Rank(i))).Where(r => r.Rank is not null)
            .OrderBy(r => r.Rank).ThenBy(r => r.Icon.Name.Length).ThenBy(r => r.Icon.Name, StringComparer.Ordinal).Select(r => r.Icon);
    }

    public static JsonObject Json(LibraryIconSet set) => new()
    {
        ["id"] = set.Id, ["name"] = set.Name, ["license"] = set.License, ["count"] = set.Icons.Count, ["style"] = set.Style,
        ["current"] = set.Current, ["note"] = set.Note,
    };

    public static JsonObject Json(LibraryIcon icon) => new()
    {
        ["name"] = icon.Name, ["write"] = icon.Write, ["set"] = icon.Set,
        ["keywords"] = new JsonArray(icon.Keywords.Select(k => (JsonNode)k).ToArray()),
        ["viewBox"] = icon.ViewBox, ["body"] = icon.Body,
    };

    // "<c>pencil</c>. Also: write, edit, change." as [write, edit, change], by member (Lucide.Pencil).
    static Dictionary<string, IReadOnlyList<string>> Keywords(string xml)
    {
        var found = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        if (!File.Exists(xml)) return found;
        try
        {
            foreach (var member in XDocument.Load(xml).Descendants("member"))
            {
                if ((string?)member.Attribute("name") is not { } name || !name.StartsWith("P:IzzyBlazor.", StringComparison.Ordinal)) continue;
                var summary = member.Element("summary")?.Value ?? "";
                var also = summary.IndexOf("Also: ", StringComparison.Ordinal);
                if (also < 0) continue;
                found[name["P:IzzyBlazor.".Length..]] = [.. summary[(also + "Also: ".Length)..].Trim().TrimEnd('.')
                    .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)];
            }
        }
        catch (Exception e) when (e is IOException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            // Names only.
        }
        return found;
    }
}
