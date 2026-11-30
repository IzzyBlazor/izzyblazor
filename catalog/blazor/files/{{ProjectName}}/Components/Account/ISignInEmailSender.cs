namespace {{RootNamespace}}.Components.Account;

/// <summary>Sends the email that signs a person in: a link to open, and the same sign-in as a code to type.</summary>
public interface ISignInEmailSender
{
    /// <param name="email">The address to send to.</param>
    /// <param name="signInLink">The link, HTML-encoded, as Identity's email methods take theirs.</param>
    /// <param name="code">The six digits to type in the browser that asked.</param>
    Task SendSignInLinkAsync(string email, string signInLink, string code);
}
