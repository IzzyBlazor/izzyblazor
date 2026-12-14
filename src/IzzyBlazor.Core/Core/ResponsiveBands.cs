namespace IzzyBlazor;

/// <summary>
/// A responsive setting as classes, one for each band of widths where it's on: <c>-base</c>
/// (below 640px), <c>-sm</c> (640 to 767), <c>-md</c>, <c>-lg</c>, <c>-xl</c> (1280 to 1535) and <c>-xxl</c> (1536 and up). A band
/// takes the value of the last breakpoint at or under it, so the CSS needs no order between bands.
/// </summary>
internal static class ResponsiveBands
{
    private static readonly (Breakpoint? Breakpoint, string Name)[] Bands =
        [(null, "base"), (Breakpoint.Sm, "sm"), (Breakpoint.Md, "md"), (Breakpoint.Lg, "lg"), (Breakpoint.Xl, "xl"), (Breakpoint.Xxl, "xxl")];

    /// <summary>Adds <c>{prefix}-{band}</c> for each band where the setting is <paramref name="when"/>.</summary>
    public static void Add(ClassBuilder classes, Responsive<bool> value, string prefix, bool when = true) =>
        Add<bool>(classes, value, prefix, when);

    /// <summary>Adds <c>{prefix}-{band}</c> for each band where the setting is <paramref name="when"/>.</summary>
    public static void Add<T>(ClassBuilder classes, Responsive<T> value, string prefix, T when) where T : struct
    {
        T? current = null;
        foreach (var band in Bands)
        {
            foreach (var (breakpoint, on) in value.Entries)
            {
                if (breakpoint == band.Breakpoint)
                {
                    current = on;
                }
            }

            classes.Add($"{prefix}-{band.Name}", current is { } v && EqualityComparer<T>.Default.Equals(v, when));
        }
    }
}
