using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.RenderTree;

namespace IzzyBlazor;

/// <summary>
/// The text written in a fragment, read without drawing it: a MenuItem's "Edit" when it's drawn as an
/// icon button, whose name and tooltip are strings. Text and markup at the top level; components are skipped.
/// </summary>
internal static class FragmentText
{
    internal static string Of(RenderFragment? fragment)
    {
        if (fragment is null)
        {
            return "";
        }

#pragma warning disable BL0006
        using var builder = new RenderTreeBuilder();
        fragment(builder);
        var frames = builder.GetFrames();
        var text = new System.Text.StringBuilder();
        for (var i = 0; i < frames.Count; i++)
        {
            ref var frame = ref frames.Array[i];
            if (frame.FrameType == RenderTreeFrameType.Text)
            {
                text.Append(frame.TextContent);
            }
            else if (frame.FrameType == RenderTreeFrameType.Markup)
            {
                text.Append(System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(frame.MarkupContent, "<[^>]*>", "")));
            }
            else if (frame.FrameType is RenderTreeFrameType.Component or RenderTreeFrameType.Region)
            {
                // A component's own frames follow it; skip them. A region's are read in place.
                if (frame.FrameType == RenderTreeFrameType.Component)
                {
                    i += frame.ComponentSubtreeLength - 1;
                }
            }
        }
#pragma warning restore BL0006
        return text.ToString().Trim();
    }
}
