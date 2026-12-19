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
            o.Defaults<FormActions>().Set(a => a.StackBelow, null);
            o.Defaults<Table<object>>().Set(t => t.Striped, true);
        });
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));

        // The app keeps buttons in a row (the library stacks them on phones); a tag that asks still stacks.
        Assert.DoesNotContain("ib-actions-stack", Render<FormActions>().Markup);
        Assert.Contains("ib-actions-stack-md", Render<FormActions>(p => p.Add(a => a.StackBelow, Breakpoint.Md)).Markup);

        // A generic component's defaults reach every item type of it, and its tag's own value wins.
        Assert.True(Render<Table<string>>(p => p.Add(t => t.Items, ["a"])).Instance.Striped);
        Assert.False(Render<Table<int>>(p => p.Add(t => t.Items, [1]).Add(t => t.Striped, false)).Instance.Striped);
    }

    [Fact]
    public void The_librarys_own_confirmation_follows_the_apps_dialog_footer()
    {
        Services.AddIzzyBlazorCore(o => o.Defaults<DialogFooter>().Set(f => f.StackBelow, null));
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));

        var confirm = Render<ConfirmDialog>(p => p.Add(c => c.For, "delete-order").Add(c => c.Message, "Delete this order?"));

        Assert.DoesNotContain("ib-actions-stack", confirm.Find(".ib-dialog-footer").ClassName);
    }

    [Fact]
    public void Button_defaults_reach_the_apps_buttons_not_the_ones_a_component_draws()
    {
        Services.AddIzzyBlazorCore(o => o.Defaults<Button>().Set(b => b.Size, ControlSize.Lg));
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));

        Assert.Contains("ib-btn-lg", Render<Button>(p => p.AddChildContent("Save")).Find("button").ClassName);

        var confirm = Render<ConfirmDialog>(p => p.Add(c => c.For, "delete-order").Add(c => c.Message, "Delete this order?"));
        Assert.NotEmpty(confirm.FindAll(".ib-dialog-footer .ib-btn"));
        Assert.All(confirm.FindAll(".ib-dialog-footer .ib-btn"), b => Assert.DoesNotContain("ib-btn-lg", b.ClassName));
    }

    [Fact]
    public void A_fields_defaults_reach_it_and_its_tag_still_wins()
    {
        Services.AddIzzyBlazorCore(o => o.Defaults<TextField>().Set(t => t.Size, ControlSize.Lg));
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));

        var model = new Person();
        var context = new Microsoft.AspNetCore.Components.Forms.EditContext(model);
        IRenderedComponent<TextField> Field(ControlSize? size) => Render<TextField>(p =>
        {
            p.AddCascadingValue(context);
            p.Add(f => f.ValueExpression, () => model.Name);
            if (size is { } s) p.Add(f => f.Size, s);
        });

        Assert.Equal(ControlSize.Lg, Field(null).Instance.Size);
        Assert.Equal(ControlSize.Sm, Field(ControlSize.Sm).Instance.Size);
    }

    private sealed class Person { public string? Name { get; set; } }

    [Fact]
    public void Every_public_component_takes_the_apps_defaults()
    {
        var missing = typeof(IzzyPartBase).Assembly.GetExportedTypes()
            .Where(t => !t.IsAbstract && typeof(IComponent).IsAssignableFrom(t) && !ComponentDefaults.TakesDefaults(t))
            .Select(t => t.Name).Order().ToList();

        Assert.Empty(missing);
    }
}
