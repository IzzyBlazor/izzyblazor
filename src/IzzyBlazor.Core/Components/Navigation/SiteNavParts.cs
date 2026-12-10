namespace IzzyBlazor;

/// <summary>
/// Content at the foot of a <see cref="SiteNav"/>'s drawer, under the links, shown below its breakpoint
/// only: Log in and Register, social links, a call to action. (The header's
/// <see cref="ColorSchemeSwitch"/> is there already, above it.) Write it directly in the SiteNav.
/// </summary>
/// <example>
/// <code>
/// &lt;SiteNavFooter&gt;
///     &lt;Button Href="/signup" FullWidth&gt;Sign up&lt;/Button&gt;
/// &lt;/SiteNavFooter&gt;
/// </code>
/// </example>
public sealed class SiteNavFooter : ComponentPart
{
    internal override Type HostType => typeof(SiteNav);
}

/// <summary>
/// Content above the links in a <see cref="SiteNav"/>'s drawer, shown below its breakpoint only: what
/// the header keeps for wide screens, such as a version tag or social links. In an
/// <see cref="AppShell"/> with a sidebar, it shows at the top of the sidebar instead, above the links.
/// Write it directly in the SiteNav.
/// </summary>
/// <example>
/// <code>
/// &lt;SiteNavHeader&gt;
///     &lt;Badge Variant="BadgeVariant.Outline" Pill&gt;v2.1&lt;/Badge&gt;
/// &lt;/SiteNavHeader&gt;
/// </code>
/// </example>
public sealed class SiteNavHeader : ComponentPart
{
    internal override Type HostType => typeof(SiteNav);
}

/// <summary>Cascaded to a <see cref="SiteNav"/>'s row of links (not its drawer, nor the sidebar's copy), where a <see cref="SiteNavMenu"/> is a dropdown.</summary>
internal sealed class SiteNavRow
{
    public static readonly SiteNavRow Instance = new();
}
