using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.WebUtilities;

namespace IzzyBlazor.Site.Services;

/// <summary>
/// The docs' "Touch sizes" switch: ?touch=on in the address shows the page, its examples and their
/// frames as a touch screen draws them (the library's data-ib-touch="on" on html).
/// </summary>
public static class SiteTouch
{
    public static bool IsOn(NavigationManager navigation) =>
        QueryHelpers.ParseQuery(new Uri(navigation.Uri).Query).TryGetValue("touch", out var value) && value == "on";
}
