using MailKit.Security;

namespace {{RootNamespace}}.Email;

/// <summary>
/// The SMTP server the app sends email through: appsettings.json's Email section, the password in user secrets
/// on this machine (Email:Password) and in an environment variable in production (Email__Password).
/// </summary>
public sealed class EmailOptions
{
    public const string Section = "Email";

    /// <summary>The server's name, such as smtp.example.com. Empty: in Development the message goes to the log, elsewhere sending fails.</summary>
    public string Host { get; set; } = "";

    /// <summary>587 for STARTTLS (most providers), 465 for TLS from the start, 25 or 1025 for a server on this machine.</summary>
    public int Port { get; set; } = 587;

    /// <summary>How the connection is secured: Auto (TLS on 465, STARTTLS when the server offers it), StartTls, SslOnConnect or None.</summary>
    public SecureSocketOptions Security { get; set; } = SecureSocketOptions.Auto;

    /// <summary>The account to sign in to the server with. Empty: no sign-in (a server on this machine).</summary>
    public string UserName { get; set; } = "";

    /// <summary>The account's password or API key. Never in appsettings.json.</summary>
    public string Password { get; set; } = "";

    /// <summary>The address email comes from, which the provider must allow: noreply@example.com.</summary>
    public string From { get; set; } = "";

    /// <summary>The name shown beside it, such as the app's name.</summary>
    public string FromName { get; set; } = "";
}
