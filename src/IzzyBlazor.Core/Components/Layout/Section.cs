using Microsoft.AspNetCore.Components;

namespace IzzyBlazor;

/// <summary>Vertical padding for a <see cref="Section"/>.</summary>
public enum SectionSpacing
{
    /// <summary>No padding: the content sets its own.</summary>
    None,

    /// <summary>32px.</summary>
    Sm,

    /// <summary>48px, 64px from 768px up (the default).</summary>
    Md,

    /// <summary>64px, 96px from 768px up, for a hero or a closing call to action.</summary>
    Lg,
}

/// <summary>
/// A band of a page, such as a hero, a feature row or a newsletter sign-up: a <c>section</c> with
/// vertical padding and an optional background. Inside an <see cref="AppMain"/> with a
/// <c>ContentWidth</c>, it spans the whole main area (full bleed) while its content stays on the
/// column, lined up with the rest of the page.
/// </summary>
/// <remarks>
/// It works out the bleed from the main area and the column, so put it at the page's top level or
/// in containers without side padding of their own. It works with no script.
/// </remarks>
/// <example>
/// <code>
/// &lt;Section Bg="Color.FillSubtle" ContentWidth="ContainerSize.Lg" Gap="8" aria-labelledby="plans"&gt;
///     &lt;SectionHeader Title="Plans for every team" TitleId="plans" /&gt;
///     ...
/// &lt;/Section&gt;
/// </code>
/// </example>
/// <phones>
/// <list type="bullet">
/// <item>Medium and large sections have more room above and below on a screen 768px or wider.</item>
/// </list>
/// </phones>
/// <accessibility>
/// <list type="bullet">
/// <item>It renders a <c>section</c>, which screen readers list as a region only when it has a name: point <c>aria-labelledby</c> at its heading's <c>id</c>.</item>
/// </list>
/// </accessibility>
/// <seealso cref="Container"/>
/// <seealso cref="Heading"/>
/// <seealso cref="Box"/>
/// <seealso cref="AppShell"/>
[ModeSupport]
[ImportantParameters(nameof(Spacing), nameof(ContentWidth), nameof(Gap), nameof(Align), nameof(Bg), nameof(FullBleed))]
public class Section : Box
{
    /// <summary>Creates a section, rendered as a <c>section</c> element.</summary>
    public Section() => As = "section";

    /// <summary>Vertical padding. Defaults to <see cref="SectionSpacing.Md"/>.</summary>
    [Parameter] public SectionSpacing Spacing { get; set; } = SectionSpacing.Md;

    /// <summary>
    /// Spans the whole main area when the page has a content width. Defaults to true; set false
    /// for a band that stays on the column (rounded, for instance).
    /// </summary>
    [Parameter] public bool FullBleed { get; set; } = true;

    /// <summary>
    /// The widest its content gets, centered in the band, while <c>Bg</c> still fills the band: a
    /// <see cref="ContainerSize"/> such as <see cref="ContainerSize.Lg"/> (64rem). By default the content is as wide
    /// as the page's column. It needs no <see cref="Container"/> inside.
    /// </summary>
    [Parameter] public ContainerSize? ContentWidth { get; set; }

    /// <summary>
    /// Space between its children, in spacing steps (0 to 16). With this or <see cref="Align"/> set, they're laid out
    /// in a column, as in a <see cref="Column"/>.
    /// </summary>
    [Parameter] public Responsive<int> Gap { get; set; }

    /// <summary>
    /// Where its children sit across the band when they're narrower than it, such as <see cref="IzzyBlazor.Align.Center"/>
    /// for a centered hero. Defaults to stretch. It doesn't center the text itself: that's each component's own <c>Align</c>.
    /// </summary>
    [Parameter] public Responsive<Align> Align { get; set; }

    /// <inheritdoc />
    protected override string BaseClass => "ib-section";

    /// <inheritdoc />
    private protected override void BuildAttributes(ClassBuilder classes, StyleBuilder styles)
    {
        base.BuildAttributes(classes, styles);
        classes.Add(Spacing switch
        {
            SectionSpacing.None => null,
            SectionSpacing.Sm => "ib-section-sm",
            SectionSpacing.Lg => "ib-section-lg",
            _ => "ib-section-md",
        });
        classes.Add("ib-section-bleed", FullBleed);
        if (ContentWidth is { } size && size.Width() is { } width)
        {
            classes.Add("ib-section-fit");
            styles.AddVar("section-w", width);
        }

        classes.Add("ib-stack", !Gap.IsEmpty || !Align.IsEmpty);
        ApplyResponsive(classes, styles, Gap, "ib-gap", "gap", StyleValues.Spacing);
        ApplyResponsive(classes, styles, Align, "ib-align", "align", StyleValues.Align);
    }
}
