using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace {{RootNamespace}}.Data;

/// <summary>
/// A sign-in link sent to an address, with the code in the same email. Only hashes are kept: the database
/// alone can't sign anyone in. The row is deleted when it's used, and when it's 15 minutes old.
/// </summary>
[Index(nameof(Email))]
public class SignInLink
{
    /// <summary>The SHA-256 of the link's token.</summary>
    [Key, MaxLength(64)]
    public string Id { get; set; } = "";

    /// <summary>The address it went to, trimmed and in lower case.</summary>
    [MaxLength(256)]
    public string Email { get; set; } = "";

    /// <summary>The SHA-256 of the code with the asking browser's secret: the code works in that browser alone.</summary>
    [MaxLength(64)]
    public string Code { get; set; } = "";

    /// <summary>The SHA-256 of the asking browser's secret (its cookie).</summary>
    [MaxLength(64)]
    public string Asker { get; set; } = "";

    public DateTime SentUtc { get; set; }

    public DateTime ExpiresUtc { get; set; }

    /// <summary>The wrong codes typed for it: at five the code stops working, and the link still works.</summary>
    public int Tries { get; set; }

    /// <summary>The page to go to after signing in, on this site.</summary>
    [MaxLength(2048)]
    public string? ReturnUrl { get; set; }
}
