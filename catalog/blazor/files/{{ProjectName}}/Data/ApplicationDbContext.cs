using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace {{RootNamespace}}.Data;

public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : IdentityDbContext<ApplicationUser>(options)
{
#if (EmailLogin)
    /// <summary>The sign-in links and codes sent and not used yet (Components/Account/SignInLinks.cs).</summary>
    public DbSet<SignInLink> SignInLinks => Set<SignInLink>();
#endif
}
