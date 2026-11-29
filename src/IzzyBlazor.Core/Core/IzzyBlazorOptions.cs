namespace IzzyBlazor;

/// <summary>
/// The app's own settings for IzzyBlazor's components, given to <c>AddIzzyBlazor</c> on the server and
/// <c>AddIzzyBlazorCore</c> in a WebAssembly (<c>.Client</c>) project. Set the same values in both, so a page
/// reads the same whether the server or the browser renders it.
/// </summary>
/// <example>
/// <code>
/// builder.Services.AddIzzyBlazor(o => o.AppName = "Izzy CRM");
/// </code>
/// </example>
public sealed class IzzyBlazorOptions
{
    /// <summary>
    /// The app's name, such as <c>Izzy CRM</c>. <see cref="AppTitle"/> adds it to each page's title, so a browser tab
    /// reads "Deals · Izzy CRM".
    /// </summary>
    public string? AppName { get; set; }

    /// <summary>
    /// Whether <see cref="AppTitle"/> adds <see cref="AppName"/> to page titles. True by default; false keeps each
    /// title to the page's own words, with the name still set for anything else that reads it.
    /// </summary>
    public bool AppNameInTitle { get; set; } = true;

    /// <summary>
    /// How a page's title and the app's name are joined: <c>{0}</c> is the page's title and <c>{1}</c> the app's
    /// name. <c>"{0} · {1}"</c> by default; <c>"{1}: {0}"</c> puts the name first. Everything else is written as it is.
    /// </summary>
    public string TitleFormat { get; set; } = "{0} · {1}";

    /// <summary>
    /// A page's full title as <see cref="AppTitle"/> writes it: <paramref name="page"/> with the app's name, as
    /// <see cref="TitleFormat"/> joins them, for a tag that wants the same words, such as <c>og:title</c>. The
    /// page's title alone when there's no name or <see cref="AppNameInTitle"/> is false, and the name alone when
    /// <paramref name="page"/> is empty, as a home page's is.
    /// </summary>
    public string Title(string? page)
    {
        var name = string.IsNullOrWhiteSpace(AppName) ? null : AppName;
        if (string.IsNullOrEmpty(page)) return name ?? "";
        if (name is null || !AppNameInTitle) return page;
        return string.Concat(TitleParts(TitleFormat).Select(part => part switch { "{0}" => page, "{1}" => name, _ => part }));
    }

    // "{0} · {1}" as "{0}", " · ", "{1}": the two places and the text between and around them. Anything else,
    // a stray brace included, is text, so a format never throws.
    internal static IEnumerable<string> TitleParts(string? format)
    {
        format ??= "{0}";
        var start = 0;
        for (var i = 0; i < format.Length - 2; i++)
        {
            if (format[i] == '{' && (format[i + 1] == '0' || format[i + 1] == '1') && format[i + 2] == '}')
            {
                if (i > start) yield return format[start..i];
                yield return format.Substring(i, 3);
                start = i + 3;
                i += 2;
            }
        }
        if (start < format.Length) yield return format[start..];
    }
}
