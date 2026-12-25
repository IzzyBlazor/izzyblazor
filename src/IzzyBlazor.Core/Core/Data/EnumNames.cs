using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace IzzyBlazor;

/// <summary>
/// An enum value's text for people: its <c>[Display(Name)]</c>, else its name in words ("In progress" for
/// <c>InProgress</c>). Only ever shown: addresses, forms and filters carry the name itself.
/// </summary>
internal static partial class EnumNames
{
    // Each value's name, [Display] and words, in the enum's order. The attribute is kept rather than its text, which can
    // come from resources and change with the culture.
    private static readonly ConditionalWeakTable<Type, List<(string Name, DisplayAttribute? Display, string Words)>> Read = [];

    /// <summary>Each name of an enum, with its text.</summary>
    public static IEnumerable<(string Value, string Text)> Of(Type type) => Values(type).Select(v => (v.Name, v.Display?.GetName() ?? v.Words));

    /// <summary>A value's text. Flags read as each one's, "Email, In person"; a number the enum has no name for stays a number.</summary>
    public static string Text(Enum value)
    {
        var name = value.ToString();
        var values = Values(value.GetType());
        return name.Contains(", ", StringComparison.Ordinal) ? string.Join(", ", name.Split(", ").Select(One)) : One(name);

        string One(string part)
        {
            foreach (var v in values)
            {
                if (v.Name == part)
                {
                    return v.Display?.GetName() ?? v.Words;
                }
            }

            return part;
        }
    }

    /// <summary>
    /// "InProgress" is "In progress", "On_Hold" "On hold", "Net30" "Net 30", "GradeA" "Grade A" and "Q1" itself;
    /// acronyms keep their capitals, and the common ones written as words get them: "Vip" is "VIP". izzy's generated
    /// pages name an enum's values by the same rules (ModelReader.Words): keep the two in step.
    /// </summary>
    internal static string Words(string name)
    {
        var words = Parts().Matches(name).Select(m => m.Value).ToList();
        return words.Count == 0
            ? name
            : string.Join(' ', words.Select((w, i) => Acronyms.Contains(w) ? w.ToUpperInvariant() : i == 0 || !w.Any(char.IsLower) ? w : w.ToLowerInvariant()));
    }

    // Capitals with their digits (USA, Q1), a word with its capital, or digits.
    [GeneratedRegex(@"\p{Lu}+(?!\p{Ll})\d*|\p{Lu}?[^\p{Lu}\d_\s]+|\d+", RegexOptions.CultureInvariant)]
    private static partial Regex Parts();

    // ModelReader's, without "Ein", which is a word as a value (German's on, beside Aus).
    private static readonly HashSet<string> Acronyms = new(StringComparer.OrdinalIgnoreCase)
    {
        "Id", "Vip", "Url", "Uri", "Api", "Sku", "Vat", "Iban", "Bic", "Ssn", "Html", "Json", "Xml", "Csv", "Pdf", "Sms", "Ip", "Gps", "Faq", "Ceo", "Cto", "Cfo",
    };

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "The trimmer keeps every field of an enum it keeps, and their [Display] attributes when DisplayAttribute is kept, which this method's use of it ensures.")]
    private static List<(string Name, DisplayAttribute? Display, string Words)> Values(Type type) => Read.GetValue(type, static t =>
        [.. t.GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (f.Name, f.GetCustomAttribute<DisplayAttribute>(), Words(f.Name)))]);
}

/// <summary>
/// An enum value's text, as the library's own fields, filters and grids show it, for text the app writes itself, such
/// as a Badge: <c>&lt;Badge&gt;@EnumText.Of(order.Status)&lt;/Badge&gt;</c>.
/// </summary>
public static class EnumText
{
    /// <summary>
    /// The value's <c>[Display(Name)]</c>, else its name in words: "In progress" for <c>InProgress</c>. Null for null, so
    /// <c>EnumText.Of(order.Status) ?? "Not set"</c> works. Flags read as each one's, with commas.
    /// </summary>
    [return: NotNullIfNotNull(nameof(value))]
    public static string? Of(Enum? value) => value is null ? null : EnumNames.Text(value);
}
