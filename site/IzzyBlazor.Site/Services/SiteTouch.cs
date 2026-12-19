using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.WebUtilities;

namespace IzzyBlazor.Site.Services;

/// <summary>
/// The docs' "Touch sizes" switch, one example at a time: ?touch-on= and ?touch-off= list the examples shown with
/// touch sizes on or off, whatever the pointer. Such an example runs in a frame of its own, whose address has
/// ?touch=on or off (the library's data-ib-touch on its html), so the rest of the page keeps the device's sizes.
/// </summary>
public static class SiteTouch
{
    /// <summary>A frame's switch, from its address: "on", "off", or null when it doesn't say.</summary>
    public static string? State(NavigationManager navigation) =>
        QueryHelpers.ParseQuery(new Uri(navigation.Uri).Query).TryGetValue("touch", out var value) && value is { Count: 1 } v && (v[0] == "on" || v[0] == "off") ? v[0] : null;

    /// <summary>An example's switch on a docs page: "on", "off", or null when the page's address doesn't name it.</summary>
    public static string? Of(NavigationManager navigation, string example)
    {
        var query = QueryHelpers.ParseQuery(new Uri(navigation.Uri).Query);
        return query.TryGetValue("touch-on", out var on) && on.Contains(example) ? "on"
            : query.TryGetValue("touch-off", out var off) && off.Contains(example) ? "off"
            : null;
    }

    /// <summary>The page's address with this example's touch sizes on or off; the other examples keep theirs.</summary>
    public static string Href(NavigationManager navigation, string example, bool on)
    {
        var query = QueryHelpers.ParseQuery(new Uri(navigation.Uri).Query);
        string[]? List(string key, bool add)
        {
            var list = query.TryGetValue(key, out var values) ? values.OfType<string>().Where(e => e != example).ToList() : [];
            if (add) list.Add(example);
            return list.Count == 0 ? null : [.. list];
        }

        return navigation.GetUriWithQueryParameters(new Dictionary<string, object?>
        {
            ["touch-on"] = List("touch-on", on),
            ["touch-off"] = List("touch-off", !on),
        });
    }
}
