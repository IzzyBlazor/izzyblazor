using IzzyBlazor;

namespace {{RootNamespace}};

/// <summary>
/// The app's defaults for IzzyBlazor's components, such as the phone patterns its pages choose. Program.cs calls it in
/// AddIzzyBlazor, and so does the .Client project's when the app has one, so a page looks the same whichever
/// renders it. A value written on a component's tag still wins.
/// See https://izzyblazor.com/docs/common/component-defaults.
/// </summary>
public static class AppDefaults
{
    public static void Set(IzzyBlazorOptions o)
    {
        // On a phone, form, dialog and result buttons already stack at the full width and stats are rows; set
        // StackBelow or RowsBelow to null here to keep the wide layout. These are this app's own choices:

        // On a phone, a page header's buttons share their row, each as wide as the others.
        o.Defaults<PageHeaderActions>().Set(a => a.FillBelow, Breakpoint.Sm);
    }
}
