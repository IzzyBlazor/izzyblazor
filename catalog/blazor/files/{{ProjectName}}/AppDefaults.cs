using IzzyBlazor;

namespace {{RootNamespace}};

/// <summary>
/// The app's defaults for IzzyBlazor's components: the phone patterns its pages use. Program.cs calls it in
/// AddIzzyBlazor, and so does the .Client project's when the app has one, so a page looks the same whichever
/// renders it. A value written on a component's tag still wins.
/// See https://izzyblazor.com/docs/common/component-defaults.
/// </summary>
public static class AppDefaults
{
    public static void Set(IzzyBlazorOptions o)
    {
        // On a phone: form, dialog and result buttons stack at the full width, the main action on top.
        o.Defaults<FormActions>().Set(a => a.StackBelow, Breakpoint.Sm);
        o.Defaults<DialogFooter>().Set(f => f.StackBelow, Breakpoint.Sm);
        o.Defaults<Result>().Set(r => r.StackBelow, Breakpoint.Sm);

        // On a phone: a page header's buttons share their row, and a page's stats are a list of rows.
        o.Defaults<PageHeaderActions>().Set(a => a.FillBelow, Breakpoint.Sm);
        o.Defaults<StatGroup>().Set(g => g.RowsBelow, Breakpoint.Sm);
    }
}
