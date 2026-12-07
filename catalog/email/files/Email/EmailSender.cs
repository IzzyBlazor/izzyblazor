using MailKit.Net.Smtp;
using Microsoft.Extensions.Options;
using MimeKit;

namespace {{RootNamespace}}.Email;

/// <summary>
/// An email to send: the same words as HTML and as plain text, for mail apps that show only text. FromName is the
/// name beside the address when Email:FromName isn't set.
/// </summary>
public sealed record EmailMessage(string To, string Subject, string Html, string Text, string? FromName = null);

/// <summary>
/// Sends the app's email through the SMTP server in <see cref="EmailOptions"/>, one connection per message.
/// In Development with no server set, the message is written to the log instead, so links in it can be
/// followed from the console; outside Development, sending without a server throws.
/// </summary>
public sealed class EmailSender(IOptionsMonitor<EmailOptions> options, IHostEnvironment environment, ILogger<EmailSender> log)
{
    /// <summary>Whether messages go to the log rather than a server: Development, with no Email:Host.</summary>
    public bool LogsOnly => string.IsNullOrWhiteSpace(options.CurrentValue.Host) && environment.IsDevelopment();

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        var settings = options.CurrentValue;
        if (string.IsNullOrWhiteSpace(settings.Host))
        {
            if (!environment.IsDevelopment())
                throw new InvalidOperationException("Email:Host isn't set, so the app can't send email. Set the Email section (izzy email set --host …), with the password in Email__Password.");
            log.LogWarning("No SMTP server is set (Email:Host), so this email wasn't sent.\nTo: {To}\nSubject: {Subject}\n\n{Text}", message.To, message.Subject, message.Text);
            return;
        }
        if (string.IsNullOrWhiteSpace(settings.From))
            throw new InvalidOperationException("Email:From isn't set: the address email comes from, which your provider allows.");

        var mail = new MimeMessage();
        mail.From.Add(new MailboxAddress(settings.FromName is { Length: > 0 } name ? name : message.FromName ?? "", settings.From));
        mail.To.Add(MailboxAddress.Parse(message.To));
        mail.Subject = message.Subject;
        mail.Body = new BodyBuilder { HtmlBody = message.Html, TextBody = message.Text }.ToMessageBody();

        using var client = new SmtpClient();
        await client.ConnectAsync(settings.Host, settings.Port, settings.Security, cancellationToken);
        if (!string.IsNullOrEmpty(settings.UserName))
            await client.AuthenticateAsync(settings.UserName, settings.Password, cancellationToken);
        await client.SendAsync(mail, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
        log.LogInformation("Sent \"{Subject}\" to {To}.", message.Subject, message.To);
    }
}
