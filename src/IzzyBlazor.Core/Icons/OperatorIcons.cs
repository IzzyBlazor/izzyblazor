namespace IzzyBlazor;

/// <summary>Icons drawn for IzzyBlazor where Lucide's don't fit, at the default stroke to sit with them.</summary>
internal static class OperatorIcons
{
    /// <summary>
    /// Lucide's <c>funnel</c>, drawn at 7/8 size: it spans nearly the whole box, so at the size of the icons
    /// beside it (a sort arrow), it looks larger than they do. The stroke is scaled back up to match theirs.
    /// </summary>
    public static IconData Filter => new("0 0 24 24", "<g transform=\"translate(1.5 1.5) scale(0.875)\" stroke-width=\"1.714\"><path d=\"M10 20a1 1 0 0 0 .553.895l2 1A1 1 0 0 0 14 21v-7a2 2 0 0 1 .517-1.341L21.74 4.67A1 1 0 0 0 21 3H3a1 1 0 0 0-.742 1.67l7.225 7.989A2 2 0 0 1 10 14z\"/></g>", IconStyle.Stroke, 1.5, "funnel-small");
}
