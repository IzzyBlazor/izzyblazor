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
/// give everyone else their roles. The owner of the address registers it before anyone else: an account
/// someone else made with it is deleted from the database first.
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
/// registering with an address before its owner does. Outside Development, an app that sends no email
/// gives no one the role this way: its Register page hands out the confirmation link to whoever registers.
/// </summary>
public sealed class ConfiguredAdminsClaimsPrincipalFactory(
    UserManager<{{UserType}}> users, RoleManager<{{RoleType}}> roles, IOptions<IdentityOptions> options, IConfiguration configuration,
    IEnumerable<IEmailSender<{{UserType}}>> senders, IHostEnvironment environment, ILogger<ConfiguredAdminsClaimsPrincipalFactory> log)
    : UserClaimsPrincipalFactory<{{UserType}}, {{RoleType}}>(users, roles, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync({{UserType}} user)
    {
        if (user.EmailConfirmed && ConfiguredAdmins.Names(configuration, user.Email) && !await UserManager.IsInRoleAsync(user, Roles.Admin))
        {
            var sendsEmail = senders.LastOrDefault() is { } sender && sender.GetType().Name != "IdentityNoOpEmailSender";
            if (!sendsEmail && !environment.IsDevelopment())
                log.LogWarning("{Email} is in Users:Admins, but the app sends no email, so anyone could have confirmed the address: no Admin role given. Set up an email sender, or give the role with izzy set user {Email} --role Admin.", user.Email, user.Email);
            else
            {
                if (!await RoleManager.RoleExistsAsync(Roles.Admin)) await RoleManager.CreateAsync(new {{RoleType}} { Name = Roles.Admin });
                await UserManager.AddToRoleAsync(user, Roles.Admin);
            }
        }
        return await base.GenerateClaimsAsync(user);
    }
}
