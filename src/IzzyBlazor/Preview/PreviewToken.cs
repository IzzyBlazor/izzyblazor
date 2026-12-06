using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace IzzyBlazor.Preview;

/// <summary>
/// The run's preview token: <see cref="IzzyPreview.TokenEnvironmentVariable"/> when set, else 32 random bytes
/// (base64url) made once per run.
/// </summary>
internal sealed class PreviewToken
{
    private readonly byte[] _bytes;

    public PreviewToken()
    {
        var configured = Environment.GetEnvironmentVariable(IzzyPreview.TokenEnvironmentVariable);
        Value = string.IsNullOrEmpty(configured)
            ? WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32))
            : configured;
        _bytes = Encoding.UTF8.GetBytes(Value);
    }

    public string Value { get; }

    /// <summary>Compares in constant time, so the answer's speed says nothing about the token.</summary>
    public bool Matches(string? candidate) =>
        candidate is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(candidate), _bytes);

    /// <summary>Writes the token to <see cref="IzzyPreview.TokenFile"/> under <paramref name="contentRoot"/>, owner-only.</summary>
    public void Write(string contentRoot)
    {
        var path = Path.Combine(contentRoot, IzzyPreview.TokenFile);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            const UnixFileMode ownerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            options.UnixCreateMode = ownerOnly;

            // An existing file keeps its mode when it's overwritten: narrow it before the new token goes in.
            if (File.Exists(path))
            {
                File.SetUnixFileMode(path, ownerOnly);
            }
        }

        using var stream = new FileStream(path, options);
        stream.Write(_bytes);
    }
}
