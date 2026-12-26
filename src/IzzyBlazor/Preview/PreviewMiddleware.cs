using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IzzyBlazor.Preview;

/// <summary>
/// Replaces the request's user with the one <see cref="IzzyPreview.AsHeader"/> names. Added by
/// <c>UseIzzyPreview()</c> in Development only, after authentication and before authorization.
/// </summary>
internal sealed class PreviewMiddleware(
    RequestDelegate next,
    PreviewToken token,
    IWebHostEnvironment environment,
    IAuthorizationPolicyProvider policies,
    IOptions<AuthorizationOptions> authorization,
    IServiceProvider services,
    ILogger<PreviewMiddleware> logger)
{
    private const string AuthenticationType = "IzzyPreview";

    // In a container or WSL the preview's requests reach the app through a virtual network, not loopback: the token
    // alone lets them in.
    private static readonly bool TokenAlone =
        string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase)
        || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WSL_DISTRO_NAME"));

    public async Task InvokeAsync(HttpContext context)
    {
        var value = context.Request.Headers[IzzyPreview.AsHeader].ToString().Trim();
        if (value.Length == 0 || value == "me")
        {
            await next(context);
            return;
        }

        var refusal = Refuse(context) ?? await OwnSchemeAsync(context) ?? await ReplaceUserAsync(context, value);
        if (refusal is not null)
        {
            logger.LogWarning("Preview as {Value} refused: {Reason}", value, refusal);
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.WriteAsync($"Preview refused: {refusal}\n");
            return;
        }

        // Says the preview took, so a tool can tell a preview page from the real user's.
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[IzzyPreview.AppliedHeader] = value;
            return Task.CompletedTask;
        });

        var level = IsPageOrCircuit(context.Request) ? LogLevel.Information : LogLevel.Debug;
        logger.Log(level, "Preview as {Value}: {Method} {Path}", value, context.Request.Method, context.Request.Path);
        await next(context);
    }

    /// <summary>The token and the address check, or null when the request may preview.</summary>
    private string? Refuse(HttpContext context)
    {
        var sent = context.Request.Headers[IzzyPreview.TokenHeader].ToString();
        if (sent.Length == 0)
        {
            return $"the {IzzyPreview.TokenHeader} header is missing.";
        }

        if (!token.Matches(sent))
        {
            return $"the {IzzyPreview.TokenHeader} header doesn't match this run's token ({IzzyPreview.TokenFile}).";
        }

        return TokenAlone || FromThisMachine(context) ? null : "the request didn't come from this machine.";
    }

    /// <summary>
    /// Why the matched endpoint can't be previewed, or null. An endpoint whose authorization names authentication
    /// schemes signs in again with them (PolicyEvaluator), which would put the real user back in place of the preview.
    /// </summary>
    private async Task<string?> OwnSchemeAsync(HttpContext context)
    {
        // As AuthorizationMiddleware combines it: the endpoint's [Authorize] and policies, else the fallback policy.
        var metadata = context.GetEndpoint()?.Metadata;
        var policy = await AuthorizationPolicy.CombineAsync(policies,
            metadata?.GetOrderedMetadata<IAuthorizeData>() ?? [],
            metadata?.GetOrderedMetadata<AuthorizationPolicy>() ?? []);
        return policy is { AuthenticationSchemes.Count: > 0 }
            ? $"this page authenticates with its own scheme ({string.Join(", ", policy.AuthenticationSchemes)}), so the preview can't replace its user."
            : null;
    }

    /// <summary>
    /// True when the peer is a loopback address. Forwarded headers may have rewritten
    /// <see cref="ConnectionInfo.RemoteIpAddress"/> from the request's own X-Forwarded-For, so the real peer they saved in
    /// X-Original-For must be loopback too. Both are checked: a client can send X-Original-For itself.
    /// </summary>
    private static bool FromThisMachine(HttpContext context)
    {
        if (!IsLoopback(context.Connection.RemoteIpAddress))
        {
            return false;
        }

        var original = context.Request.Headers["X-Original-For"].ToString();
        if (original.Length == 0)
        {
            return true;
        }

        return (IPEndPoint.TryParse(original, out var endPoint) && IsLoopback(endPoint.Address))
            || (IPAddress.TryParse(original, out var address) && IsLoopback(address));
    }

    private static bool IsLoopback(IPAddress? address) =>
        address is not null && IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);

    private static bool IsPageOrCircuit(HttpRequest request) =>
        request.Headers["Sec-Fetch-Dest"] == "document"
        || request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase)
        || request.Path.StartsWithSegments("/_blazor/negotiate");

    /// <summary>Sets <see cref="HttpContext.User"/> for <paramref name="value"/>, or returns why it can't.</summary>
    private async Task<string?> ReplaceUserAsync(HttpContext context, string value)
    {
        var accounts = context.RequestServices.GetRequiredService<IPreviewAccounts>();
        var marker = new Claim(IzzyPreview.MarkerClaim, value, ClaimValueTypes.String, IzzyPreview.MarkerIssuer);

        if (value == "signed-out")
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity([marker]));
            return null;
        }

        var colon = value.IndexOf(':');
        var kind = colon < 0 ? value : value[..colon];
        var name = colon < 0 ? "" : value[(colon + 1)..].Trim();
        if (name.Length == 0 || kind is not ("role" or "policy" or "persona" or "user"))
        {
            return $"'{value}' isn't a preview value. Use me, signed-out, role:<Role>, policy:<Policy>, persona:<Name> or user:<email>.";
        }

        if (kind == "user")
        {
            if (await accounts.FindByEmailAsync(name) is not { } account)
            {
                return $"no account {name}.";
            }

            context.User = Mark(account, marker);
            return null;
        }

        IReadOnlyList<PreviewPersona> personas;
        try
        {
            personas = PreviewPersonaFile.Read(environment.ContentRootPath);
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            return $"{IzzyPreview.PersonaFile} can't be read: {e.Message.ReplaceLineEndings(" ")}";
        }

        switch (kind)
        {
            case "role":
                if (await KnownRoleAsync(name, accounts, personas) is not { } role)
                {
                    return $"there's no role named '{name}' (in the role store, a policy, a page's [Authorize] or {IzzyPreview.PersonaFile}).";
                }

                context.User = Mark(await accounts.FindInRoleAsync(role) ?? MadeUp(role, [role], new Dictionary<string, string>()), marker);
                return null;

            case "policy":
                var policy = await policies.GetPolicyAsync(name);
                if (policy is null)
                {
                    return $"there's no policy named '{name}'.";
                }

                if (policy.AuthenticationSchemes.Count > 0)
                {
                    return $"the policy '{name}' authenticates with its own scheme ({string.Join(", ", policy.AuthenticationSchemes)}), so the preview can't replace its user.";
                }

                context.User = Mark(await ForPolicyAsync(name, policy, accounts), marker);
                return null;

            default:
                var persona = personas.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
                if (persona is null)
                {
                    return $"there's no persona named '{name}' in {IzzyPreview.PersonaFile}.";
                }

                var user = persona.User is { Length: > 0 } email ? await accounts.FindByEmailAsync(email) : null;
                context.User = Mark(
                    user is null
                        ? MadeUp(persona.Name, persona.Roles, persona.Claims)
                        : AddOnTop(user, persona.Roles, persona.Claims),
                    marker);
                return null;
        }
    }

    /// <summary>A principal meant to satisfy <paramref name="policy"/>, from the requirements it can read.</summary>
    private static async Task<ClaimsPrincipal> ForPolicyAsync(string name, AuthorizationPolicy policy, IPreviewAccounts accounts)
    {
        var roles = new List<string>();
        var claims = new Dictionary<string, string>();
        string? userName = null;
        foreach (var requirement in policy.Requirements)
        {
            switch (requirement)
            {
                case RolesAuthorizationRequirement r when r.AllowedRoles.FirstOrDefault() is { } role:
                    roles.Add(role);
                    break;
                case ClaimsAuthorizationRequirement c:
                    claims[c.ClaimType] = c.AllowedValues?.FirstOrDefault() ?? "preview";
                    break;
                case NameAuthorizationRequirement n:
                    userName = n.RequiredName;
                    break;
            }
        }

        // The first role's real user when there is one; the policy's other roles and claims go on top.
        var user = roles.Count > 0 ? await accounts.FindInRoleAsync(roles[0]) : null;
        var principal = user is null ? MadeUp(name, roles, claims) : AddOnTop(user, roles.Skip(1), claims);
        if (userName is not null && principal.Identity is ClaimsIdentity identity)
        {
            foreach (var existing in identity.FindAll(identity.NameClaimType).ToList())
            {
                identity.RemoveClaim(existing);
            }

            identity.AddClaim(new Claim(identity.NameClaimType, userName));
        }

        return principal;
    }

    /// <summary>
    /// The role as the app names it, matched without case: from the role store, a registered policy, a page's
    /// [Authorize(Roles)] or a persona, in that order. Null when nothing names it.
    /// </summary>
    private async Task<string?> KnownRoleAsync(string role, IPreviewAccounts accounts, IReadOnlyList<PreviewPersona> personas)
    {
        if (await accounts.RoleNameAsync(role) is { } stored)
        {
            return stored;
        }

        var policyRoles = (await RegisteredPoliciesAsync())
            .SelectMany(p => p.Requirements.OfType<RolesAuthorizationRequirement>())
            .SelectMany(r => r.AllowedRoles);

        // A page's [Authorize(Roles = "...")]: the role only shows up there in many apps.
        var pageRoles = (services.GetService<EndpointDataSource>()?.Endpoints ?? [])
            .SelectMany(e => e.Metadata.GetOrderedMetadata<IAuthorizeData>())
            .SelectMany(a => a.Roles?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) ?? []);

        return policyRoles.Concat(pageRoles).Concat(personas.SelectMany(p => p.Roles))
            .FirstOrDefault(r => string.Equals(r, role, StringComparison.OrdinalIgnoreCase));
    }

    // AuthorizationOptions keeps its named policies private: read them, or none when that changes.
    private static readonly PropertyInfo? PolicyMap =
        typeof(AuthorizationOptions).GetProperty("PolicyMap", BindingFlags.Instance | BindingFlags.NonPublic);

    private async Task<IEnumerable<AuthorizationPolicy>> RegisteredPoliciesAsync()
    {
        var found = new List<AuthorizationPolicy>();
        if (PolicyMap?.GetValue(authorization.Value) is IDictionary<string, Task<AuthorizationPolicy?>> map)
        {
            foreach (var policy in map.Values)
            {
                if (await policy is { } p)
                {
                    found.Add(p);
                }
            }
        }

        return found;
    }

    private static ClaimsPrincipal MadeUp(string name, IEnumerable<string> roles, IReadOnlyDictionary<string, string> claims)
    {
        var identity = new ClaimsIdentity(AuthenticationType, ClaimTypes.Name, ClaimTypes.Role);
        identity.AddClaim(new Claim(ClaimTypes.Name, $"Preview: {name}"));
        return AddOnTop(new ClaimsPrincipal(identity), roles, claims);
    }

    private static ClaimsPrincipal AddOnTop(ClaimsPrincipal principal, IEnumerable<string> roles, IReadOnlyDictionary<string, string> claims)
    {
        var identity = (ClaimsIdentity)principal.Identity!;
        // Without case, as the role was matched: a role the user has in another casing isn't added twice.
        var has = principal.Claims.Where(c => c.Type == identity.RoleClaimType).Select(c => c.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var role in roles.Where(has.Add))
        {
            identity.AddClaim(new Claim(identity.RoleClaimType, role));
        }

        foreach (var (type, value) in claims)
        {
            identity.AddClaim(new Claim(type, value));
        }

        return principal;
    }

    private static ClaimsPrincipal Mark(ClaimsPrincipal principal, Claim marker)
    {
        ((ClaimsIdentity)principal.Identity!).AddClaim(marker);
        return principal;
    }
}
