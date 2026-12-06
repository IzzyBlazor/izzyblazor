using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace IzzyBlazor.Preview;

/// <summary>The app's real accounts, for mapping a persona to a user. Scoped, like <see cref="UserManager{TUser}"/>.</summary>
internal interface IPreviewAccounts
{
    /// <summary>The role's name as the app's role store has it (matched without case), or null when it has none.</summary>
    Task<string?> RoleNameAsync(string role);

    /// <summary>The principal of the first user in <paramref name="role"/> (by user name, ordinal), or null.</summary>
    Task<ClaimsPrincipal?> FindInRoleAsync(string role);

    /// <summary>The principal of the user with <paramref name="email"/>, or null.</summary>
    Task<ClaimsPrincipal?> FindByEmailAsync(string email);
}

/// <summary>An app without Identity accounts: every persona is made up.</summary>
internal sealed class NoPreviewAccounts : IPreviewAccounts
{
    public Task<string?> RoleNameAsync(string role) => Task.FromResult<string?>(null);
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
    // RoleManager<TRole>'s FindByNameAsync (it normalizes the name) and GetRoleNameAsync, for whichever TRole the app has.
    public async Task<string?> RoleNameAsync(string role)
    {
        if (services.RoleManagerType is not { } type || provider.GetService(type) is not { } roleManager
            || type.GetMethod(nameof(RoleManager<object>.FindByNameAsync)) is not { } find
            || type.GetMethod(nameof(RoleManager<object>.GetRoleNameAsync)) is not { } getName
            || find.Invoke(roleManager, [role]) is not Task found)
        {
            return null;
        }

        await found;
        if (found.GetType().GetProperty(nameof(Task<object>.Result))?.GetValue(found) is not { } stored
            || getName.Invoke(roleManager, [stored]) is not Task<string?> name)
        {
            return null;
        }

        return await name;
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
