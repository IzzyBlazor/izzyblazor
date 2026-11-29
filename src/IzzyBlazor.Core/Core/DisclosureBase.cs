namespace IzzyBlazor;

/// <summary>
/// Base class for AccordionItem and Collapsible: a button with <c>aria-expanded</c> that shows and
/// hides the panel it controls.
/// </summary>
/// <remarks>
/// A button, not a native <c>details</c>: Safari's VoiceOver says nothing when a <c>details</c>
/// opens or closes, and ARIA in HTML doesn't allow <c>aria-expanded</c> on its <c>summary</c>.
/// IzzyBlazor's script opens and closes it (toggle.ts). With script off every panel shows.
/// </remarks>
public abstract class DisclosureBase : ToggleComponentBase
{
    private bool? _firstOpen;

    /// <summary>The panel's id, which the trigger's <c>aria-controls</c> names.</summary>
    protected string PanelId => ElementId + "-panel";

    /// <summary>
    /// The state written to <c>aria-expanded</c> and <c>hidden</c>. On interactive pages it stays
    /// as first rendered, so Blazor never patches them: the script owns them from then on and
    /// follows <c>data-open</c>, as it would a native <c>details</c>.
    /// </summary>
    protected bool RenderedOpen => IsInteractive ? _firstOpen ??= IsOpen : IsOpen;
}
