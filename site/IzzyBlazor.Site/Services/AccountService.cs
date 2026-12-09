using System.Net.Http.Json;

namespace IzzyBlazor.Site.Services;

/// <summary>
/// The account service (account.izzyblazor.com), as far as this site needs it: the pricing page hands it an
/// address that reserves the founding price, and the newsletter form one that subscribes. <c>Account:Service</c> names another one, such as a local copy.
/// </summary>
public sealed class AccountService(HttpClient http, ILogger<AccountService> logger)
{
    public const string Address = "https://account.izzyblazor.com";

    /// <summary>Where a free account is made: the login page, since a first login makes one.</summary>
    public const string SignIn = Address + "/signin";

    /// <summary>Where the header's Log out posts: the service logs the browser out and comes back here.</summary>
    public const string SignOut = Address + "/signout/site";

    /// <summary>
    /// The cookie the account service sets on the domain the two sites share while a browser is logged in:
    /// the email and name to show, each escaped, with a | between. It grants nothing; this site only shows it.
    /// </summary>
    public const string SignedInCookie = "ib-account";

    /// <summary>The account the browser says it's logged in to, for the header; null when it isn't, or the cookie isn't one of ours.</summary>
    public static SignedInAccount? SignedIn(HttpRequest? request)
    {
        // email|name, and since Dec 8, 2026 |plan (free, reserved, pro): an older cookie counts as free.
        if (request?.Cookies[SignedInCookie] is not { Length: > 0 and <= 1024 } value) return null;
        var parts = value.Split('|');
        if (parts is not ([_, _] or [_, _, _])) return null;
        var (email, name) = (parts[0], parts[1]);
        var plan = parts.Length == 3 ? parts[2] switch { "reserved" => AccountPlan.Reserved, "pro" => AccountPlan.Pro, _ => AccountPlan.Free } : AccountPlan.Free;
        try
        {
            email = Uri.UnescapeDataString(email).Trim();
            name = Uri.UnescapeDataString(name).Trim();
        }
        catch (UriFormatException)
        {
            return null;
        }

        return email.Length is 0 or > 254 || !email.Contains('@') || name.Length > 100 ? null : new SignedInAccount(email, name.Length == 0 ? null : name, plan);
    }

    /// <summary>Where a subscriber changes or ends the newsletter: the account's email settings.</summary>
    public const string Email = Address + "/email";

    /// <summary>Reserves the founding price for <paramref name="email"/>. False when the service refused or couldn't be reached.</summary>
    public async Task<bool> ReserveAsync(string email, CancellationToken cancel = default)
    {
        try
        {
            using var response = await http.PostAsJsonAsync("v1/reservations", new { email }, cancel);
            if (!response.IsSuccessStatusCode) logger.LogWarning("The account service answered a reservation with {Status}.", (int)response.StatusCode);
            return response.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(e, "The account service could not be reached for a reservation.");
            return false;
        }
    }

    /// <summary>
    /// Subscribes <paramref name="email"/> to the newsletter: the service sends it a link that confirms, unless it's
    /// subscribed already. <paramref name="source"/> says which form it came from.
    /// </summary>
    public async Task<Subscription> SubscribeAsync(string email, string source, CancellationToken cancel = default)
    {
        try
        {
            using var response = await http.PostAsJsonAsync("v1/subscriptions", new { email, source }, cancel);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("The account service answered a subscription with {Status}.", (int)response.StatusCode);
                return Subscription.Failed;
            }

            var answer = await response.Content.ReadFromJsonAsync<SubscriptionAnswer>(cancel);
            return answer?.Status == "subscribed" ? Subscription.Already : Subscription.Sent;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            logger.LogWarning(e, "The account service could not be reached for a subscription.");
            return Subscription.Failed;
        }
    }

    private sealed record SubscriptionAnswer(string? Status);
}

/// <summary>What the account service did with a newsletter address.</summary>
public enum Subscription
{
    /// <summary>It sent the link that confirms.</summary>
    Sent,

    /// <summary>The address is subscribed already; nothing was sent.</summary>
    Already,

    /// <summary>The service refused or couldn't be reached.</summary>
    Failed,
}

/// <summary>The account a browser is logged in to at the account service, as its cookie names it.</summary>
public sealed record SignedInAccount(string Email, string? Name, AccountPlan Plan = AccountPlan.Free)
{
    /// <summary>Whether the account can use Pro items: bought, or reserved (a labeled preview until Pro is on sale).</summary>
    public bool HasPro => Plan is AccountPlan.Pro or AccountPlan.Reserved;

    /// <summary>The name, or the email where the account has none.</summary>
    public string Display => Name ?? Email;
}

/// <summary>An account's plan, as the account service's cookie says it.</summary>
public enum AccountPlan
{
    /// <summary>The free account.</summary>
    Free,

    /// <summary>Reserved the founding price: Pro as a labeled preview until it's on sale.</summary>
    Reserved,

    /// <summary>Bought Pro.</summary>
    Pro,
}
