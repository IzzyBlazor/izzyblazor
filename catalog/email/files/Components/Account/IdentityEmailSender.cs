using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using {{UserNamespace}};
using {{RootNamespace}}.Email;

namespace {{RootNamespace}}.Components.Account;

/// <summary>
/// Identity's emails (confirm an address, reset a password), sent through <see cref="EmailSender"/>. The account
/// pages hand the links over HTML-encoded, as Identity's templates do. A message that can't be sent is logged
/// and the page goes on: it says "check your email" either way, so a failure tells nobody whether an address
/// has an account.
/// </summary>
#if (SignInLinks)
internal sealed class IdentityEmailSender(EmailSender sender, IOptions<EmailOptions> options, ILogger<IdentityEmailSender> log) : IEmailSender<{{UserType}}>, ISignInEmailSender
#else
internal sealed class IdentityEmailSender(EmailSender sender, IOptions<EmailOptions> options, ILogger<IdentityEmailSender> log) : IEmailSender<{{UserType}}>
#endif
{
    /// <summary>Whether the page after Register shows the confirmation link itself: in Development, with no SMTP server set.</summary>
    public bool ShowsLinks => sender.LogsOnly;

    public Task SendConfirmationLinkAsync({{UserType}} user, string email, string confirmationLink) =>
        SendAsync(email, "Confirm your email", "Confirm your email address to finish making your account.", confirmationLink, "Confirm your email");

    public Task SendPasswordResetLinkAsync({{UserType}} user, string email, string resetLink) =>
        SendAsync(email, "Reset your password", "Someone asked to reset the password of the account with this email address.", resetLink, "Reset your password");

    public Task SendPasswordResetCodeAsync({{UserType}} user, string email, string resetCode) =>
        SendAsync(email, "Your password reset code", "Someone asked to reset the password of the account with this email address.", null, null, resetCode);

#if (SignInLinks)
    public Task SendSignInLinkAsync(string email, string signInLink, string code) =>
        SendAsync(email, "Your log-in link", "Someone asked to log in with this email address. The link works once, for 15 minutes.", signInLink, "Log in", code);

#endif
    async Task SendAsync(string to, string subject, string lead, string? encodedLink, string? button, string? code = null)
    {
        var link = encodedLink is null ? null : WebUtility.HtmlDecode(encodedLink);
        var name = options.Value.FromName is { Length: > 0 } fromName ? fromName : null;
        const string ignore = "If you didn't ask for this, ignore this email: nothing changes without it.";
        // A link, a code, or both: the code then is for the browser that asked, when the mail is read on another device.
        var codeLead = link is not null ? "Or type this code in the browser where you asked:" : "Your code:";
        var text = $"{lead}\n\n{(link is not null ? $"Open this link:\n\n{link}\n\n" : "")}{(code is not null ? $"{codeLead} {code}\n\n" : "")}{ignore}\n{(name is null ? "" : $"\n{name}\n")}";
        var html = $"""
            <!doctype html>
            <html lang="en">
            <head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>{WebUtility.HtmlEncode(subject)}</title></head>
            <body style="margin: 0; padding: 24px; font-family: system-ui, -apple-system, 'Segoe UI', Roboto, sans-serif; font-size: 16px; line-height: 1.6; color: #18181b">
            <p style="margin: 0 0 20px">{WebUtility.HtmlEncode(lead)}</p>
            {(link is not null
                ? $"""<p style="margin: 0 0 20px"><a href="{encodedLink}" style="display: inline-block; padding: 10px 18px; border-radius: 6px; border: 1px solid #a1a1aa; background: #18181b; color: #ffffff; text-decoration: none; font-weight: 600">{WebUtility.HtmlEncode(button)}</a></p><p style="margin: 0 0 20px; font-size: 14px; color: #52525b; word-break: break-all">Or open this link: {encodedLink}</p>"""
                : "")}
            {(code is not null
                ? $"""{(link is not null ? $"""<p style="margin: 0 0 8px">{WebUtility.HtmlEncode(codeLead)}</p>""" : "")}<p style="margin: 0 0 20px; font-size: 24px; font-weight: 600; letter-spacing: 0.12em">{WebUtility.HtmlEncode(code)}</p>"""
                : "")}
            <p style="margin: 0; font-size: 14px; color: #52525b">{WebUtility.HtmlEncode(ignore)}</p>
            </body>
            </html>
            """;
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await sender.SendAsync(new EmailMessage(to, subject, html, text), limit.Token);
        }
        catch (Exception e)
        {
            log.LogError(e, "The email \"{Subject}\" could not be sent.", subject);
        }
    }
}
