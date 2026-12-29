using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace IzzyBlazor;

/// <summary>
/// The top of a section of a landing or marketing page: an optional eyebrow, a heading and a
/// sentence under it. For the top of an app page, with actions at the end, use <see cref="PageHeader"/>.
/// </summary>
/// <example>
/// <code>
/// &lt;SectionHeader Title="Everything you need" Description="The parts every app needs." /&gt;
/// </code>
/// </example>
/// <accessibility>
/// <list type="bullet">
/// <item><see cref="Title"/> is a heading, an <c>h2</c> by default, so the page's outline goes h1, then a heading per section.</item>
/// <item>Give the section a name with <c>aria-labelledby</c> pointing at <see cref="TitleId"/>.</item>
/// <item>The eyebrow comes before the heading and is read before it. Its capitals are only a style, so write it in normal case.</item>
/// </list>
/// </accessibility>
/// <seealso cref="Section"/>
/// <seealso cref="PageHeader"/>
/// <seealso cref="Heading"/>
[ModeSupport]
[ImportantParameters(nameof(Description), nameof(Eyebrow), nameof(EyebrowVariant), nameof(Align), nameof(TitleLevel), nameof(TitleSize), nameof(DescriptionSize))]
public class SectionHeader : StyledComponentBase
{
    /// <summary>The heading, such as "Everything you need to run your work".</summary>
    [Parameter, EditorRequired] public string Title { get; set; } = "";

    /// <summary>The heading level of <see cref="Title"/>, 1 to 6. Defaults to 2, a section under the page's h1.</summary>
    [Parameter] public int TitleLevel { get; set; } = 2;

    /// <summary>The heading's <c>id</c>, for the section's <c>aria-labelledby</c>.</summary>
    [Parameter] public string? TitleId { get; set; }

    /// <summary>A muted sentence under the heading: what the section is about.</summary>
    [Parameter] public string? Description { get; set; }

    /// <summary>A word or two above the heading in the primary color, such as "Pricing". <see cref="EyebrowVariant"/> sets its look.</summary>
    [Parameter] public string? Eyebrow { get; set; }

    /// <summary>
    /// How <see cref="Eyebrow"/> looks. Defaults to <see cref="EyebrowVariant.Text"/>, small capitals
    /// quiet enough for every section of a page. <see cref="EyebrowVariant.Pill"/> stands out more: keep it for one or two.
    /// </summary>
    [Parameter] public EyebrowVariant EyebrowVariant { get; set; } = EyebrowVariant.Text;

    /// <summary>
    /// Your own eyebrow, such as text with an icon or a line beside it. It replaces <see cref="Eyebrow"/>,
    /// and follows <see cref="Align"/>. With it set, content under the sentence goes in a <c>ChildContent</c> element.
    /// </summary>
    [Parameter] public RenderFragment? EyebrowTemplate { get; set; }

    /// <summary>
    /// Where the text sits, per breakpoint. Defaults to <see cref="TextAlign.Start"/>, in line with
    /// the content under it. Over centered content, such as a closing call to action, use
    /// <see cref="TextAlign.Center"/>; to center it on wide screens only, use
    /// <c>new() { Base = TextAlign.Start, Md = TextAlign.Center }</c>.
    /// </summary>
    [Parameter] public Responsive<TextAlign> Align { get; set; } = TextAlign.Start;

    /// <summary>
    /// The heading's size, when <see cref="TitleLevel"/>'s isn't right. By default the size follows
    /// the level and grows from phones to wide screens: an h1 is 36px to 48px, an h2 30px to 36px,
    /// an h3 24px to 30px, an h4 20px to 24px. Changes only the look, never the heading level:
    /// a section in a card keeps its <c>h2</c> and takes <c>TitleSize="TextSize.Xl"</c>.
    /// </summary>
    [Parameter] public Responsive<TextSize> TitleSize { get; set; }

    /// <summary>
    /// The sentence's size. Defaults to 16px on phones, growing to 18px on wide screens; under a
    /// smaller heading, such as an <c>h3</c> or a section in a card, <c>TextSize.Md</c> (16px) reads better.
    /// </summary>
    [Parameter] public Responsive<TextSize> DescriptionSize { get; set; }

    /// <summary>Anything under the sentence, such as a link or buttons.</summary>
    [Parameter] public RenderFragment? ChildContent { get; set; }

    /// <inheritdoc />
    private protected override void BuildAttributes(ClassBuilder classes, StyleBuilder styles)
    {
        classes.Add("ib-section-header");
        ApplyResponsive(classes, styles, Align, "ib-ta", "ta", StyleValues.TextAlign);
        ApplyResponsive(classes, styles, Align.Select<Align>(a => a switch
        {
            TextAlign.Center => IzzyBlazor.Align.Center,
            TextAlign.End => IzzyBlazor.Align.End,
            _ => IzzyBlazor.Align.Start,
        }), "ib-align", "align", StyleValues.Align);
        base.BuildAttributes(classes, styles);
    }

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        var (cssClass, style) = BuildRootAttributes();
        builder.OpenElement(0, "div");
        builder.AddMultipleAttributes(1, AdditionalAttributes);
        builder.AddAttribute(2, "class", cssClass);
        builder.AddAttribute(3, "style", style);
        if (EyebrowTemplate is not null)
        {
            builder.OpenElement(9, "div");
            builder.AddAttribute(10, "class", "ib-section-header-eyebrow");
            builder.AddContent(11, EyebrowTemplate);
            builder.CloseElement();
        }
        else if (!string.IsNullOrEmpty(Eyebrow) && EyebrowVariant == EyebrowVariant.Text)
        {
            builder.OpenElement(12, "p");
            builder.AddAttribute(13, "class", "ib-section-header-eyebrow ib-section-header-eyebrow-text");
            builder.AddContent(14, Eyebrow);
            builder.CloseElement();
        }
        else if (!string.IsNullOrEmpty(Eyebrow))
        {
            builder.OpenComponent<OwnTag>(4);
            builder.AddComponentParameter(5, nameof(Tag.Label), Eyebrow);
            builder.AddComponentParameter(6, nameof(Tag.Accent), (Accent?)Accent.Primary);
            builder.AddComponentParameter(7, nameof(Tag.Pill), true);
            builder.AddComponentParameter(8, nameof(Tag.MarginBottom), (Responsive<int>)1);
            builder.CloseComponent();
        }
        builder.OpenElement(17, $"h{Math.Clamp(TitleLevel, 1, 6)}");
        var (titleClass, titleStyle) = TextAttributes("ib-section-header-title", TitleSize, DefaultTitleSize(TitleLevel));
        builder.AddAttribute(18, "class", titleClass);
        builder.AddAttribute(25, "style", titleStyle);
        builder.AddAttribute(19, "id", TitleId);
        builder.AddContent(20, Title);
        builder.CloseElement();
        if (!string.IsNullOrEmpty(Description))
        {
            builder.OpenElement(21, "p");
            var (textClass, textStyle) = TextAttributes("ib-section-header-description", DescriptionSize, StyleValues.FluidTextSize(TextSize.Md, TextSize.Lg));
            builder.AddAttribute(22, "class", textClass);
            builder.AddAttribute(26, "style", textStyle);
            builder.AddContent(23, Description);
            builder.CloseElement();
        }
        builder.AddContent(24, ChildContent);
        builder.CloseElement();
    }
    // Phones get a Heading's size for the level; wide screens one step larger, as section headings on landing pages are.
    private static string DefaultTitleSize(int level) => level switch
    {
        1 => StyleValues.FluidTextSize(TextSize.Xl4, TextSize.Xl5),
        2 => StyleValues.FluidTextSize(TextSize.Xl3, TextSize.Xl4),
        3 => StyleValues.FluidTextSize(TextSize.Xl2, TextSize.Xl3),
        4 => StyleValues.FluidTextSize(TextSize.Xl, TextSize.Xl2),
        5 => StyleValues.FluidTextSize(TextSize.Lg, TextSize.Xl),
        _ => StyleValues.FluidTextSize(TextSize.Md, TextSize.Lg),
    };

    // A size that's set goes on the element as the ib-fs utilities; otherwise the default fluid size.
    private static (string? Class, string? Style) TextAttributes(string cssClass, Responsive<TextSize> size, string fallback)
    {
        var classes = new ClassBuilder().Add(cssClass);
        var styles = new StyleBuilder();
        if (size.IsEmpty)
        {
            styles.AddVar("fs", fallback);
            classes.Add("ib-fs");
        }
        else
        {
            ApplyResponsive(classes, styles, size, "ib-fs", "fs", StyleValues.TextSize);
        }

        return (classes.Build(), styles.Build());
    }
}
