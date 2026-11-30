using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using {{RootNamespace}}.Data;

namespace {{RootNamespace}}.Components.Account;

/// <summary>
/// Log in by email, with no passwords: a link that works once, for 15 minutes, and a code of six digits in the
/// same email. The link opens a page whose button signs in, since mail scanners open links before people do.
/// The code is for mail read on another device: it works in the browser that asked for it, and only there.
/// </summary>
/// <remarks>
/// Every address gets the same answer, so asking tells nobody whether it has an account.
#if (Registration)
/// An address with no account is sent a link too, and its first sign-in makes the account.
#else
/// An address with no account is sent nothing: accounts here are made for people.
#endif
/// Only hashes are stored (Data/SignInLink.cs). An address is sent one link a minute, a link takes five
/// codes, and an address ten an hour.
/// </remarks>
public sealed class SignInLinks(
    ApplicationDbContext db,
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    ISignInEmailSender sender,
    SignInGuard guard,
    ILogger<SignInLinks> logger)
{
    /// <summary>How long a link and its code work.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    /// <summary>The digits of a code.</summary>
    public const int CodeLength = 6;

    /// <summary>The rate limit the log-in pages share (Program.cs).</summary>
    public const string RateLimit = "sign-in";

    const int CodeTries = 5;
    static readonly TimeSpan Between = TimeSpan.FromMinutes(1);
    const string AskerCookie = ".SignIn.Asker";

    /// <summary>A link and code that were sent, for the log-in page to show in Development when no email goes out.</summary>
    public sealed record Sent(string Link, string Code);

    /// <summary>An address as links keep it: trimmed and in lower case; null when it isn't one.</summary>
    public static string? Normalize(string? email) =>
        email?.Trim().ToLowerInvariant() is { Length: > 2 and <= 256 } address && address.IndexOf('@') is > 0 and var at && at < address.Length - 1 ? address : null;

    /// <summary>
    /// Sends the address a link and code, unless it was sent one in the last minute. Returns what was sent;
    /// null when nothing was.
    /// </summary>
    public async Task<Sent?> SendAsync(HttpContext context, string email, string? returnUrl, string loginLinkUri)
    {
        if (Normalize(email) is not { } address) return null;
        // Every browser that asks gets the cookie, whatever the address, so its Set-Cookie says nothing about the address.
        var asker = Asker(context);
        var now = DateTime.UtcNow;
        await db.SignInLinks.Where(l => l.ExpiresUtc < now).ExecuteDeleteAsync();
        var recent = now - Between;
        if (await db.SignInLinks.AnyAsync(l => l.Email == address && l.SentUtc > recent)) return null;
#if (!Registration)
        // Accounts here are made for people: an address with no account is sent nothing.
        if (await userManager.FindByEmailAsync(address) is null) return null;
#endif

        var token = Secret();
        var code = RandomNumberGenerator.GetString("0123456789", CodeLength);
        db.SignInLinks.Add(new SignInLink
        {
            Id = Hash(token), Email = address, Code = Hash($"{code}:{asker}"), Asker = Hash(asker),
            SentUtc = now, ExpiresUtc = now + Lifetime, ReturnUrl = Local(returnUrl),
        });
        await db.SaveChangesAsync();
        var link = $"{loginLinkUri}?token={token}";
        // Not awaited: the time a mail server takes would tell who has an account. The page says "check your
        // email" either way; a failure is the app's to see, in the log.
        var encoded = HtmlEncoder.Default.Encode(link);
        _ = Task.Run(async () =>
        {
            try
            {
                await sender.SendSignInLinkAsync(address, encoded, code);
            }
            catch (Exception e)
            {
                logger.LogError(e, "The sign-in email could not be sent.");
            }
        });
        return new Sent(link, code);
    }

    /// <summary>The link a token names, while it works.</summary>
    public async Task<SignInLink?> FindAsync(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 64) return null;
        var link = await db.SignInLinks.FindAsync(Hash(token));
        return link is not null && link.ExpiresUtc >= DateTime.UtcNow ? link : null;
    }

    /// <summary>
    /// The link a code names, used up: typed in the browser that asked, for the address the email went to, while
    /// the link works. Null for anything else; a wrong code counts against the address's links and the address.
    /// </summary>
    public async Task<SignInLink?> UseCodeAsync(HttpContext context, string? email, string? typed)
    {
        var code = new string((typed ?? "").Where(char.IsAsciiDigit).ToArray());
        if (Normalize(email) is not { } address || code.Length != CodeLength) return null;
        // Each try counts before it's checked, so tries sent at once can't get past the limits.
        if (context.Request.Cookies[AskerCookie] is not { Length: > 0 } asker || !guard.TryAttempt(address)) return null;

        var now = DateTime.UtcNow;
        var from = Hash(asker);
        var open = db.SignInLinks.Where(l => l.Email == address && l.Asker == from && l.ExpiresUtc >= now && l.Tries < CodeTries);
        var ids = await open.Select(l => l.Id).ToListAsync();
        // A link's try is taken in the database (Tries < 5 in the same statement): the links that took it are compared.
        await db.SignInLinks.Where(l => ids.Contains(l.Id) && l.Tries < CodeTries).ExecuteUpdateAsync(u => u.SetProperty(l => l.Tries, l => l.Tries + 1));
        var waiting = await db.SignInLinks.AsNoTracking().Where(l => ids.Contains(l.Id) && l.Tries <= CodeTries).ToListAsync();
        var wanted = Encoding.ASCII.GetBytes(Hash($"{code}:{asker}"));
        if (waiting.FirstOrDefault(l => CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(l.Code), wanted)) is { } link)
            return await UseAsync(link) ? link : null;
        return null;
    }

    /// <summary>Uses a link up. False when it was used already: of two presses at once, one wins.</summary>
    public async Task<bool> UseAsync(SignInLink link) =>
        await db.SignInLinks.Where(l => l.Id == link.Id).ExecuteDeleteAsync() == 1;

    /// <summary>
    /// Signs this browser in as the address a used link was for, with its account's lockout and sign-in rules.
    /// The email shows the address is theirs, so it's confirmed.
#if (Registration)
    /// An address with no account gets one, with no password.
#endif
    /// The address's other links stop working.
    /// </summary>
    public async Task<SignInResult> SignInAsync(SignInLink link)
    {
        var user = await userManager.FindByEmailAsync(link.Email);
        if (user is null)
        {
#if (Registration)
            user = new ApplicationUser { UserName = link.Email, Email = link.Email, EmailConfirmed = true };
            var created = await userManager.CreateAsync(user);
            if (!created.Succeeded)
            {
                logger.LogWarning("An account for a sign-in link could not be made: {Errors}", string.Join(" ", created.Errors.Select(e => e.Description)));
                return SignInResult.Failed;
            }
            logger.LogInformation("A sign-in link made an account.");
#else
            return SignInResult.Failed;
#endif
        }
        else if (!await userManager.IsEmailConfirmedAsync(user))
        {
            // The email shows the address is theirs, and nothing else about the account does: whoever made it
            // unconfirmed (with someone else's address, through their own Google login, say) may have added a
            // password, a login or a passkey. They go, and every other sign-in of the account ends.
            if (await userManager.HasPasswordAsync(user)) await userManager.RemovePasswordAsync(user);
            foreach (var login in await userManager.GetLoginsAsync(user))
                await userManager.RemoveLoginAsync(user, login.LoginProvider, login.ProviderKey);
            foreach (var passkey in await userManager.GetPasskeysAsync(user))
                await userManager.RemovePasskeyAsync(user, passkey.CredentialId);
            user.EmailConfirmed = true;
            await userManager.UpdateAsync(user);
            await userManager.UpdateSecurityStampAsync(user);
        }

        if (await userManager.IsLockedOutAsync(user)) return SignInResult.LockedOut;
        if (!await signInManager.CanSignInAsync(user)) return SignInResult.NotAllowed;
        await db.SignInLinks.Where(l => l.Email == link.Email).ExecuteDeleteAsync();
        await signInManager.SignInAsync(user, isPersistent: true, authenticationMethod: "email");
        logger.LogInformation("User logged in with a sign-in link.");
        return SignInResult.Success;
    }

    /// <summary>Where to go after signing in: a path on this site only (one slash, then no slash, backslash or control character).</summary>
    public static string Local(string? returnUrl) =>
        returnUrl is { Length: > 1 and <= 2048 } url && url[0] == '/' && url[1] is not ('/' or '\\') && !url.Any(c => c == '\\' || char.IsControl(c) || char.IsWhiteSpace(c))
            && Uri.IsWellFormedUriString(url, UriKind.Relative) ? url : "";

    // The asking browser's secret, from its cookie, or a new one it's given.
    static string Asker(HttpContext context)
    {
        if (context.Request.Cookies[AskerCookie] is { Length: >= 40 and <= 64 } has) return has;
        var secret = Secret();
        context.Response.Cookies.Append(AskerCookie, secret, new CookieOptions
        {
            HttpOnly = true, Secure = context.Request.IsHttps, SameSite = SameSiteMode.Lax, MaxAge = TimeSpan.FromHours(1), Path = "/Account", IsEssential = true,
        });
        return secret;
    }

    static string Secret() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    static string Hash(string secret) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
}

/// <summary>
/// How many codes an address takes in an hour, whoever types them: a link takes five and a new one can be
/// asked for each minute, so without this an address could be guessed at all day. Kept in memory: a restart
/// forgets the count, and the links' own counts are in the database.
/// </summary>
public sealed class SignInGuard
{
    const int AnHour = 10;
    readonly ConcurrentDictionary<string, (int Tries, DateTime Since)> tries = new(StringComparer.Ordinal);

    /// <summary>Counts a try for the address; false once it has had ten this hour.</summary>
    public bool TryAttempt(string email)
    {
        var now = DateTime.UtcNow;
        // Addresses with no try in the last hour are let go, so the list stays as long as the hour's tries.
        if (tries.Count > 10_000)
            foreach (var old in tries.Where(m => now - m.Value.Since >= TimeSpan.FromHours(1)).ToList()) tries.TryRemove(old.Key, out _);
        var count = tries.AddOrUpdate(email, (1, now), (_, count) => now - count.Since >= TimeSpan.FromHours(1) ? (1, now) : (count.Tries + 1, count.Since));
        return count.Tries <= AnHour;
    }
}
