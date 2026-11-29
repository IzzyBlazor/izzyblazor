using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using {{UserNamespace}};
using {{SecurityNamespace}};

namespace {{RootNamespace}}.Admin;

/// <summary>
/// The app's first Admins, named in its configuration: Users:Admins in appsettings.json, email addresses
/// separated by commas (in production, the Users__Admins environment variable). Someone named there gets
/// the Admin role when they sign in, once their email is confirmed, so an Admin can open the Users page and
/// give everyone else their roles.
/// </summary>
public static class ConfiguredAdmins
{
    /// <summary>Whether Users:Admins names <paramref name="email"/>, in any case.</summary>
    public static bool Names(IConfiguration configuration, string? email) =>
        !string.IsNullOrWhiteSpace(email)
        && (configuration["Users:Admins"] ?? "").Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Contains(email.Trim(), StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Identity's claims for a sign-in (the user's id, name and roles), after giving the Admin role to someone
/// <see cref="ConfiguredAdmins"/> names. A confirmed email is asked for, so nobody becomes an Admin by
/// registering with an address before its owner does.
/// </summary>
public sealed class ConfiguredAdminsClaimsPrincipalFactory(
    UserManager<{{UserType}}> users, RoleManager<IdentityRole> roles, IOptions<IdentityOptions> options, IConfiguration configuration)
    : UserClaimsPrincipalFactory<{{UserType}}, IdentityRole>(users, roles, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync({{UserType}} user)
    {
        if (user.EmailConfirmed && ConfiguredAdmins.Names(configuration, user.Email) && !await UserManager.IsInRoleAsync(user, Roles.Admin))
        {
            if (!await RoleManager.RoleExistsAsync(Roles.Admin)) await RoleManager.CreateAsync(new IdentityRole(Roles.Admin));
            await UserManager.AddToRoleAsync(user, Roles.Admin);
        }
        return await base.GenerateClaimsAsync(user);
    }
}
