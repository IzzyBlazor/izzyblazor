using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace IzzyBlazor;

/// <summary>
/// Whether the signed-in user meets a nav item's or group's <c>Policy</c>, so a link to a page they can't open
/// isn't shown. With no policy, always. With one, the app's <see cref="IAuthorizationService"/> decides against
/// the cascaded <see cref="AuthenticationState"/>; with neither registered (an app without sign-in), the item stays
/// hidden, as it would be from someone who isn't allowed. It only hides the link: the page's own
/// <c>[Authorize]</c> is what keeps people out.
/// </summary>
internal sealed class NavPolicy
{
    private string? _policy;
    private bool _allowed = true;

    /// <summary>Whether to show the item now: false while a new policy is being checked, so nothing flashes.</summary>
    public bool Allowed => _allowed;

    /// <summary>Checks <paramref name="policy"/> for the user; true when the answer changed.</summary>
    public async Task<bool> CheckAsync(string? policy, Task<AuthenticationState>? state, IServiceProvider services)
    {
        var before = _allowed;
        if (string.IsNullOrWhiteSpace(policy))
        {
            (_policy, _allowed) = (null, true);
            return before != _allowed;
        }

        if (_policy != policy)
        {
            (_policy, _allowed) = (policy, false);
        }

        if (state is null || services.GetService<IAuthorizationService>() is not { } authorization)
        {
            _allowed = false;
            return before != _allowed;
        }

        var user = (await state).User;
        _allowed = (await authorization.AuthorizeAsync(user, policy)).Succeeded;
        return before != _allowed;
    }
}
