using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.WebUtilities;

namespace IzzyBlazor.Site.Services;

/// <summary>
/// The docs' "Touch sizes" switch: ?touch=on or ?touch=off in the address shows the page, its examples and their
/// frames with touch sizes on or off, whatever the pointer (the library's data-ib-touch on html). With neither,
/// the device decides: a touch screen draws them.
/// </summary>
public static class SiteTouch
{
    /// <summary>"on", "off", or null when the address doesn't say.</summary>
    public static string? State(NavigationManager navigation) =>
        QueryHelpers.ParseQuery(new Uri(navigation.Uri).Query).TryGetValue("touch", out var value) && value is { Count: 1 } v && (v[0] == "on" || v[0] == "off") ? v[0] : null;
}
