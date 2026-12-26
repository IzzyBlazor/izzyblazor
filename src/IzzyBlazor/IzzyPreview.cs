using System.Security.Claims;

namespace IzzyBlazor;

/// <summary>
/// Names and checks for preview as a role: in Development, a request that carries <see cref="AsHeader"/> and
/// <see cref="TokenHeader"/> runs as a role, a policy's holder, a persona from <see cref="PersonaFile"/>, one of the
/// app's accounts, or signed out. The VS Code preview and <c>izzy audit --as</c> add the headers; <c>AddIzzyPreview()</c> and
/// <c>UseIzzyPreview()</c> turn it on.
/// </summary>
public static class IzzyPreview
{
    /// <summary>
    /// The header that names who to preview as: <c>me</c>, <c>signed-out</c>, <c>role:&lt;Role&gt;</c>,
    /// <c>policy:&lt;Policy&gt;</c>, <c>persona:&lt;Name&gt;</c> or <c>user:&lt;email&gt;</c>, an account of the app's.
    /// </summary>
    public const string AsHeader = "X-Izzy-Preview-As";

    /// <summary>The header that carries the run's preview token. A request without the right one is refused.</summary>
    public const string TokenHeader = "X-Izzy-Preview-Token";

    /// <summary>
    /// The environment variable that sets the preview token. When it isn't set, the app makes a random token at startup.
    /// </summary>
    public const string TokenEnvironmentVariable = "IZZY_PREVIEW_TOKEN";

    /// <summary>
    /// Where the app writes the token in use at startup, relative to the content root. Only the account that runs the
    /// app can read it.
    /// </summary>
    public const string TokenFile = "obj/izzy/preview-token";

    /// <summary>The app's custom personas, relative to the content root. Edits apply on the next request.</summary>
    public const string PersonaFile = ".izzy/preview.json";

    /// <summary>
    /// The response header on every response whose request ran as a preview user; its value is the
    /// <see cref="AsHeader"/> value. A tool reads it to confirm the preview took.
    /// </summary>
    public const string AppliedHeader = "X-Izzy-Preview";

    /// <summary>The claim the middleware puts on every user it makes; its value is the <see cref="AsHeader"/> value.</summary>
    internal const string MarkerClaim = "izzy:preview";

    /// <summary>
    /// The marker claim's issuer. Claims loaded from an account store carry another issuer, so a stored claim of the
    /// same type never counts as a preview.
    /// </summary>
    internal const string MarkerIssuer = "IzzyPreview";

    /// <summary>
    /// Returns true when preview made <paramref name="user"/>, so it isn't a signed-in account. An app's revalidating
    /// authentication state provider uses it to keep the preview user instead of signing it out.
    /// </summary>
    public static bool IsPreview(ClaimsPrincipal? user) =>
        user?.HasClaim(c => c.Type == MarkerClaim && c.Issuer == MarkerIssuer) == true;
}
