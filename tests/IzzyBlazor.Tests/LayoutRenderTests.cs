namespace IzzyBlazor.Tests;

public class LayoutRenderTests : BunitContext
{
    [Fact]
    public void Invalid_As_throws()
    {
        Assert.Throws<ArgumentException>(() => Render<Box>(p => p.Add(b => b.As, "div onclick=x")));
    }

    [Fact]
    public void Map_adds_one_class_and_variable_per_breakpoint()
    {
        var cut = Render<Box>(p => p.Add(b => b.PaddingX, new Responsive<int> { Base = 4, Md = 10 }));
        var box = cut.Find("div");

        Assert.Equal("ib-box ib-px ib-px-md", box.ClassName);
        Assert.Equal("--ib-px:var(--ib-space-4);--ib-px-md:var(--ib-space-10);", box.GetAttribute("style"));
    }

    [Fact]
    public void Text_wrapping_and_line_limits_change_by_breakpoint()
    {
        var text = Render<TextBlock>(p => p.Add(t => t.LineClamp, new Responsive<int> { Base = 2, Sm = 0 })
            .Add(t => t.Wrap, new Responsive<TextWrap> { Md = TextWrap.NoWrap }));

        Assert.Contains("--ib-tw-md:nowrap;", text.Markup);
        Assert.Contains("--ib-clamp:2;--ib-clamp-sm:none;", text.Markup);
        Assert.Throws<ArgumentOutOfRangeException>(() => Render<TextBlock>(p => p.Add(t => t.LineClamp, -1)));
    }

    [Fact]
    public void Unmatched_attributes_pass_through()
    {
        var cut = Render<Box>(p => p
            .AddUnmatched("id", "hero")
            .AddUnmatched("aria-label", "Hero"));
        var box = cut.Find("div");

        Assert.Equal("hero", box.Id);
        Assert.Equal("Hero", box.GetAttribute("aria-label"));
    }

    [Fact]
    public void A_cards_Padding_replaces_its_own()
    {
        var card = Render<Card>(p => p.Add(c => c.Padding, 3).AddChildContent("Text")).Find(".ib-card");

        // On the parts (the card's styles read these), never on the root as well.
        Assert.Superset(new HashSet<string> { "ib-card-ps", "ib-card-pe", "ib-card-pt", "ib-card-pb" }, card.ClassList.ToHashSet());
        Assert.DoesNotContain(card.ClassList, c => c.StartsWith("ib-p", StringComparison.Ordinal));
    }
}
