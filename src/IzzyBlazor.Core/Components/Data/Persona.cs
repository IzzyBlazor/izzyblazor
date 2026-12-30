using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace IzzyBlazor;

/// <summary>
/// Use it where a person is named with a detail under it, such as the people in a table or the customer on an order.
/// </summary>
/// <remarks>
/// Each line stays on one line: text too long for its place ends in an ellipsis. For an icon in the avatar
/// or more than two lines, use an <see cref="Avatar"/> in a <see cref="Row"/>.
/// </remarks>
/// <accessibility>
/// <list type="bullet">
/// <item>The avatar is hidden from screen readers, so the name is read once.</item>
/// <item>With an <see cref="Href"/>, only the name is a link, named by the name alone.</item>
/// </list>
/// </accessibility>
/// <seealso cref="Avatar"/>
/// <seealso cref="SidebarAccount"/>
/// <seealso cref="Comment"/>
[ModeSupport]
[ImportantParameters(nameof(Name), nameof(Description), nameof(Href), nameof(Src), nameof(Size))]
public class Persona : LayoutItemBase
{
    /// <summary>The person's name: shown, and the source of the avatar's initials and their color.</summary>
    [Parameter, EditorRequired] public string Name { get; set; } = "";

    /// <summary>A second, quieter line under the name, such as an email address or a role.</summary>
    [Parameter] public string? Description { get; set; }

    /// <summary>The second line as markup, in place of <see cref="Description"/>, such as text with a color of its own.</summary>
    [Parameter] public RenderFragment? DescriptionTemplate { get; set; }

    /// <summary>Where the name links, such as the person's page.</summary>
    [Parameter] public string? Href { get; set; }

    /// <summary>The person's photo. Without one, or if it fails to load, their initials show.</summary>
    [Parameter] public string? Src { get; set; }

    /// <summary>The avatar's size. Defaults to <see cref="AvatarSize.Md"/>; <see cref="AvatarSize.Sm"/> suits a table.</summary>
    [Parameter] public AvatarSize Size { get; set; } = AvatarSize.Md;

    /// <inheritdoc />
    private protected override void BuildAttributes(ClassBuilder classes, StyleBuilder styles)
    {
        classes.Add("ib-persona");
        base.BuildAttributes(classes, styles);
    }

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        var (cls, style) = BuildRootAttributes();

        builder.OpenElement(0, "div");
        builder.AddMultipleAttributes(1, AdditionalAttributes);
        builder.AddAttribute(2, "class", cls);
        builder.AddAttribute(3, "style", style);

        builder.OpenComponent<OwnAvatar>(4);
        builder.AddComponentParameter(5, nameof(Avatar.Name), Name);
        builder.AddComponentParameter(6, nameof(Avatar.Src), Src);
        builder.AddComponentParameter(7, nameof(Avatar.Size), (AvatarSize?)Size);
        builder.AddComponentParameter(8, nameof(Avatar.Decorative), true);
        builder.CloseComponent();

        builder.OpenElement(9, "div");
        builder.AddAttribute(10, "class", "ib-persona-text");

        // The link is the element that's cut short, so its focus ring isn't cut off with the text.
        builder.OpenElement(11, Href is null ? "div" : "a");
        builder.AddAttribute(12, "class", Href is null ? "ib-persona-name" : "ib-persona-name ib-anchor ib-anchor-inherit ib-anchor-hover");
        builder.AddAttribute(13, "href", Href);
        builder.AddContent(14, Name);
        builder.CloseElement();

        if (DescriptionTemplate is not null || !string.IsNullOrEmpty(Description))
        {
            builder.OpenElement(15, "div");
            builder.AddAttribute(16, "class", "ib-persona-description");
            if (DescriptionTemplate is not null)
            {
                builder.AddContent(17, DescriptionTemplate);
            }
            else
            {
                builder.AddContent(18, Description);
            }

            builder.CloseElement();
        }

        builder.CloseElement();
        builder.CloseElement();
    }
}
