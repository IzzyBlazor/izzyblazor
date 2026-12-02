using Microsoft.AspNetCore.Identity;
using System.ComponentModel.DataAnnotations;

namespace {{RootNamespace}}.Data;

// Add profile data for application users by adding properties to the ApplicationUser class
public class ApplicationUser : IdentityUser
{
    /// <summary>The name the app shows; the email when there's none. People set it on their Profile page.</summary>
    [StringLength(100)]
    public string? Name { get; set; }

    /// <summary>When the account was made, in UTC; null for one made before the column was.</summary>
    public DateTime? Created { get; set; } = DateTime.UtcNow;

    /// <summary>The last time they signed in, in UTC; null if they never have. Kept by the Users pages (izzy add page users).</summary>
    public DateTime? LastSignIn { get; set; }
}
