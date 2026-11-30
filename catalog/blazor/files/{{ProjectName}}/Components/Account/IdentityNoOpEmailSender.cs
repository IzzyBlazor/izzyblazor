using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using {{RootNamespace}}.Data;

namespace {{RootNamespace}}.Components.Account;

#if (EmailLogin)
// Sends nothing. In Development the log-in page shows the link and code instead; anywhere else nobody can sign in
// by email until the app has a real sender (izzy email add smtp), so each email that wasn't sent is logged as an error.
internal sealed class IdentityNoOpEmailSender(IHostEnvironment environment, ILogger<IdentityNoOpEmailSender> logger) : IEmailSender<ApplicationUser>, ISignInEmailSender
#else
// Remove the "else if (EmailSender is IdentityNoOpEmailSender)" block from RegisterConfirmation.razor after updating with a real implementation.
internal sealed class IdentityNoOpEmailSender : IEmailSender<ApplicationUser>
#endif
{
    private readonly IEmailSender emailSender = new NoOpEmailSender();

    public Task SendConfirmationLinkAsync(ApplicationUser user, string email, string confirmationLink) =>
        emailSender.SendEmailAsync(email, "Confirm your email", $"Please confirm your account by <a href='{confirmationLink}'>clicking here</a>.");

    public Task SendPasswordResetLinkAsync(ApplicationUser user, string email, string resetLink) =>
        emailSender.SendEmailAsync(email, "Reset your password", $"Please reset your password by <a href='{resetLink}'>clicking here</a>.");

    public Task SendPasswordResetCodeAsync(ApplicationUser user, string email, string resetCode) =>
        emailSender.SendEmailAsync(email, "Reset your password", $"Please reset your password using the following code: {resetCode}");
#if (EmailLogin)

    public Task SendSignInLinkAsync(string email, string signInLink, string code)
    {
        if (!environment.IsDevelopment())
            logger.LogError("The app has no email sender, so the sign-in email to {Email} wasn't sent and they can't log in. izzy email add smtp adds one.", email);
        return Task.CompletedTask;
    }
#endif
}
