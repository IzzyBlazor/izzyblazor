using Microsoft.AspNetCore.Components;

namespace IzzyBlazor.Tests;

public class DisclosureRenderTests : BunitContext
{
    public DisclosureRenderTests() => SetRendererInfo(new RendererInfo("Static", isInteractive: false));

    [Fact]
    public void Static_pages_render_open_with_nothing_for_the_script()
    {
        var cut = Render<AccordionItem>(p => p.Add(i => i.Id, "notes").Add(i => i.Title, "Notes").Add(i => i.Open, true));
        var root = cut.Find("#notes");

        Assert.Equal("true", cut.Find("button").GetAttribute("aria-expanded"));
        Assert.Equal("notes-panel", cut.Find("button").GetAttribute("aria-controls"));
        Assert.False(cut.Find("#notes-panel").HasAttribute("hidden"));
        Assert.False(root.HasAttribute("data-open"));
        Assert.False(root.HasAttribute("data-ib-seq"));
        Assert.False(root.HasAttribute("data-ib-interactive"));
    }

    private static RenderFragment Items(params (string Id, string Title, bool Open, bool Disabled)[] items) => builder =>
    {
        foreach (var (id, title, open, disabled) in items)
        {
            builder.OpenComponent<AccordionItem>(0);
            builder.AddComponentParameter(1, nameof(AccordionItem.Id), id);
            builder.AddComponentParameter(2, nameof(AccordionItem.Title), title);
            builder.AddComponentParameter(3, nameof(AccordionItem.Open), open);
            builder.AddComponentParameter(4, nameof(AccordionItem.Disabled), disabled);
            builder.CloseComponent();
        }
    };

    [Fact]
    public void Toggle_event_updates_bound_state()
    {
        bool? reported = null;
        var cut = Render<AccordionItem>(p => p
            .Add(i => i.Id, "notes")
            .Add(i => i.Title, "Notes")
            .Add(i => i.OpenChanged, (bool open) => reported = open));

        Assert.Equal("until-found", cut.Find("#notes-panel").GetAttribute("hidden"));
        cut.Find("#notes").TriggerEvent("onibtoggle", new IzzyToggleEventArgs { Id = "notes", Open = true });

        Assert.True(reported);
        Assert.Equal("true", cut.Find("button").GetAttribute("aria-expanded"));
    }

    [Fact]
    public void Toggle_event_from_a_nested_element_is_ignored()
    {
        bool? reported = null;
        var cut = Render<AccordionItem>(p => p
            .Add(i => i.Id, "outer")
            .Add(i => i.Title, "Outer")
            .Add(i => i.OpenChanged, (bool open) => reported = open));

        cut.Find("#outer").TriggerEvent("onibtoggle", new IzzyToggleEventArgs { Id = "inner", Open = true });

        Assert.Null(reported);
        Assert.Equal("false", cut.Find("button").GetAttribute("aria-expanded"));
    }
}

/// <summary>
/// On interactive pages the script opens and closes a Disclosure to match data-open, and
/// data-ib-seq says which of the browser's toggles C# has handled (toggle.ts).
/// </summary>
public class InteractiveDisclosureRenderTests : BunitContext
{
    public InteractiveDisclosureRenderTests() => SetRendererInfo(new RendererInfo("Server", isInteractive: true));

    [Fact]
    public void Opening_from_C_sharp_renders_data_open_and_leaves_the_script_its_attributes()
    {
        var cut = Render<Collapsible>(p => p.Add(c => c.Id, "more").Add(c => c.Label, "More"));

        cut.Render(p => p.Add(c => c.Open, true));

        Assert.True(cut.Find("#more").HasAttribute("data-open"));
        Assert.Equal("false", cut.Find("button").GetAttribute("aria-expanded"));
        Assert.Equal("until-found", cut.Find("#more-panel").GetAttribute("hidden"));
    }
}
