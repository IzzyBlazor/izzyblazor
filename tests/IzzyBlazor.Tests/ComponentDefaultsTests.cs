using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace IzzyBlazor.Tests;

// The app's defaults for components (IzzyBlazorOptions.Defaults), as a starter's AppDefaults sets them.
public class ComponentDefaultsTests : BunitContext
{

    [Fact]
    public void An_apps_defaults_reach_every_component_and_a_tag_still_wins()
    {
        Services.AddIzzyBlazorCore(o =>
        {
            o.Defaults<FormActions>().Set(a => a.StackBelow, Breakpoint.Sm);
            o.Defaults<Table<object>>().Set(t => t.Striped, true);
        });
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));

        // Buttons written with nothing set stack; ones that say null stay a row.
        Assert.Contains("ib-actions-stack-sm", Render<FormActions>().Markup);
        Assert.DoesNotContain("ib-actions-stack-sm", Render<FormActions>(p => p.Add(a => a.StackBelow, (Breakpoint?)null)).Markup);

        // A generic component's defaults reach every item type of it, and its tag's own value wins.
        Assert.True(Render<Table<string>>(p => p.Add(t => t.Items, ["a"])).Instance.Striped);
        Assert.False(Render<Table<int>>(p => p.Add(t => t.Items, [1]).Add(t => t.Striped, false)).Instance.Striped);
    }

    [Fact]
    public void The_librarys_own_confirmation_follows_the_apps_dialog_footer()
    {
        Services.AddIzzyBlazorCore(o => o.Defaults<DialogFooter>().Set(f => f.StackBelow, Breakpoint.Sm));
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));

        var confirm = Render<ConfirmDialog>(p => p.Add(c => c.For, "delete-order").Add(c => c.Message, "Delete this order?"));

        Assert.Contains("ib-actions-stack-sm", confirm.Find(".ib-dialog-footer").ClassName);
    }
}
