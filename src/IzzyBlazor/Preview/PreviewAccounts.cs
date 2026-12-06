using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace IzzyBlazor.Preview;

/// <summary>The app's real accounts, for mapping a persona to a user. Scoped, like <see cref="UserManager{TUser}"/>.</summary>
internal interface IPreviewAccounts
{
    /// <summary>True when the app's role store has <paramref name="role"/>.</summary>
    Task<bool> RoleExistsAsync(string role);

    /// <summary>The principal of the first user in <paramref name="role"/> (by user name, ordinal), or null.</summary>
    Task<ClaimsPrincipal?> FindInRoleAsync(string role);

    /// <summary>The principal of the user with <paramref name="email"/>, or null.</summary>
    Task<ClaimsPrincipal?> FindByEmailAsync(string email);
}

/// <summary>An app without Identity accounts: every persona is made up.</summary>
internal sealed class NoPreviewAccounts : IPreviewAccounts
{
    public Task<bool> RoleExistsAsync(string role) => Task.FromResult(false);
    public Task<ClaimsPrincipal?> FindInRoleAsync(string role) => Task.FromResult<ClaimsPrincipal?>(null);
    public Task<ClaimsPrincipal?> FindByEmailAsync(string email) => Task.FromResult<ClaimsPrincipal?>(null);
}

/// <summary>The services registered when <c>AddIzzyPreview&lt;TUser&gt;()</c> ran, to find the app's RoleManager.</summary>
internal sealed class PreviewServiceList(IServiceCollection services)
{
    private Type? _roleManager;
    private bool _searched;

    // Read after the app is built, when the list no longer changes.
    public Type? RoleManagerType
    {
        get
        {
            if (!_searched)
            {
                _roleManager = services.Select(d => d.ServiceType)
                    .FirstOrDefault(t => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(RoleManager<>));
                _searched = true;
            }

            return _roleManager;
        }
    }
}

/// <summary>Maps personas to the app's ASP.NET Core Identity users.</summary>
internal sealed class IdentityPreviewAccounts<TUser>(
    UserManager<TUser> users,
    IUserClaimsPrincipalFactory<TUser> principals,
    PreviewServiceList services,
    IServiceProvider provider) : IPreviewAccounts where TUser : class
{
    public async Task<bool> RoleExistsAsync(string role)
    {
        if (services.RoleManagerType is { } type && provider.GetService(type) is { } roleManager
            && type.GetMethod(nameof(RoleManager<object>.RoleExistsAsync)) is { } exists
            && exists.Invoke(roleManager, [role]) is Task<bool> task)
        {
            return await task;
        }

        return false;
    }

    public async Task<ClaimsPrincipal?> FindInRoleAsync(string role)
    {
        if (!users.SupportsUserRole)
        {
            return null;
        }

        var inRole = await users.GetUsersInRoleAsync(role);
        TUser? first = null;
        string? firstName = null;
        foreach (var user in inRole)
        {
            var name = await users.GetUserNameAsync(user) ?? "";
            if (first is null || string.CompareOrdinal(name, firstName) < 0)
            {
                (first, firstName) = (user, name);
            }
        }

        return first is null ? null : await principals.CreateAsync(first);
    }

    public async Task<ClaimsPrincipal?> FindByEmailAsync(string email) =>
        await users.FindByEmailAsync(email) is { } user ? await principals.CreateAsync(user) : null;
}
