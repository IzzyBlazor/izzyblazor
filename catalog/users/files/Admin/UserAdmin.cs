using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using {{UserNamespace}};
using {{SecurityNamespace}};

namespace {{RootNamespace}}.Admin;

/// <summary>One person with an account, as the Users page lists them.</summary>
public sealed class UserRow
{
    public string Id { get; init; } = "";

    public string Email { get; init; } = "";

    /// <summary>Their roles, in the order <see cref="Roles.All"/> has them, then any the app's code doesn't name.</summary>
    public List<string> Roles { get; init; } = [];

    /// <summary>The roles in a line, which the page's search looks in.</summary>
    public string RoleNames => string.Join(", ", Roles);

    public bool EmailConfirmed { get; init; }

    public bool LockedOut { get; init; }

    /// <summary>Named in Users:Admins, so they have Admin from the app's settings, not from this page.</summary>
    public bool ConfiguredAdmin { get; init; }
}

/// <summary>
/// What the Users page does: lists everyone with their roles, and changes a person's roles. Only the roles in
/// <see cref="Roles.All"/> are given or taken here; a role the app's code doesn't name stays as it is. Only an
/// Admin changes roles, and two rules keep someone able to manage users: nobody takes Admin from themselves,
/// and the last Admin keeps it.
/// </summary>
public sealed class UserAdmin(UserManager<{{UserType}}> users, RoleManager<{{RoleType}}> roles, IConfiguration configuration)
{
    private const string OnlyAdmin = "They're the only Admin. Give someone else the Admin role first.";

    /// <summary>Everyone, by email. An app's users are read at once: tens or hundreds of people.</summary>
    public async Task<List<UserRow>> ListAsync()
    {
        var byUser = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var names = await roles.Roles.Select(r => r.Name!).ToListAsync();
        foreach (var role in Ordered(names))
            foreach (var user in await users.GetUsersInRoleAsync(role))
            {
                if (!byUser.TryGetValue(user.Id.ToString(), out var list)) byUser[user.Id.ToString()] = list = [];
                list.Add(role);
            }
        var everyone = await users.Users.AsNoTracking().OrderBy(u => u.Email).ToListAsync();
        return [.. everyone.Select(u => new UserRow
        {
            Id = u.Id.ToString(),
            Email = u.Email ?? u.UserName ?? u.Id.ToString(),
            Roles = byUser.GetValueOrDefault(u.Id.ToString()) ?? [],
            EmailConfirmed = u.EmailConfirmed,
            LockedOut = u.LockoutEnd > DateTimeOffset.UtcNow,
            ConfiguredAdmin = ConfiguredAdmins.Names(configuration, u.Email),
        })];
    }

    /// <summary>
    /// Gives <paramref name="user"/> the roles of <see cref="Roles.All"/> in <paramref name="chosen"/> and takes
    /// the others away; returns why it couldn't. <paramref name="me"/> is the signed-in person's id.
    /// </summary>
    public async Task<string?> SetRolesAsync({{UserType}} user, IReadOnlyCollection<string> chosen, string? me)
    {
        // Only someone who is an Admin now, in the database: not by a sign-in made before they lost the role.
        if (await FindAsync(me) is not { } acting || !await users.IsInRoleAsync(acting, Roles.Admin))
            return "Only an Admin can change roles.";
        var current = await users.GetRolesAsync(user);
        var give = Roles.All.Where(r => chosen.Contains(r) && !current.Contains(r)).ToList();
        var take = Roles.All.Where(r => !chosen.Contains(r) && current.Contains(r)).ToList();
        if (take.Contains(Roles.Admin))
        {
            if (user.Id.ToString() == me) return "You can't take away your own Admin role: ask another Admin.";
            if (ConfiguredAdmins.Names(configuration, user.Email))
                return $"{user.Email} is an Admin by the app's settings (Users:Admins), so they'd have it again at their next sign-in. Take them out of Users:Admins first.";
            if ((await users.GetUsersInRoleAsync(Roles.Admin)).All(u => u.Id == user.Id)) return OnlyAdmin;
        }
        await EnsureRolesAsync(give);
        var result = give.Count > 0 ? await users.AddToRolesAsync(user, give) : IdentityResult.Success;
        if (result.Succeeded && take.Count > 0) result = await users.RemoveFromRolesAsync(user, take);
        if (!result.Succeeded) return string.Join(" ", result.Errors.Select(e => e.Description));
        // A role given counts from their next page: the sign-in is checked against the database on every request
        // (Program.cs, SecurityStampValidatorOptions). A role taken also ends their sessions, so a page open over a
        // circuit closes too. Not your own, which the page refreshes.
        if (user.Id.ToString() != me && take.Count > 0) await users.UpdateSecurityStampAsync(user);
        return null;
    }

    /// <summary>
    /// The person with this id, or null: also for an id that isn't one of the app's keys (a Guid or a number),
    /// such as a changed link, which Identity can't read.
    /// </summary>
    public async Task<{{UserType}}?> FindAsync(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        try { return await users.FindByIdAsync(id); }
        catch (Exception e) when (e is FormatException or ArgumentException) { return null; }
    }

    /// <summary>Makes the roles the database doesn't have yet: a role exists once someone is given it.</summary>
    private async Task EnsureRolesAsync(IEnumerable<string> names)
    {
        foreach (var name in names)
            if (!await roles.RoleExistsAsync(name))
            {
                var made = await roles.CreateAsync(new {{RoleType}} { Name = name });
                if (!made.Succeeded) throw new InvalidOperationException(string.Join(" ", made.Errors.Select(e => e.Description)));
            }
    }

    // The app's roles first, as Roles.All orders them, then any other the database has.
    private static IEnumerable<string> Ordered(List<string> names) =>
        Roles.All.Where(names.Contains).Concat(names.Where(n => !Roles.All.Contains(n)).Order(StringComparer.Ordinal));
}
