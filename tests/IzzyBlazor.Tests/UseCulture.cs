using System.Globalization;

namespace IzzyBlazor.Tests;

/// <summary>
/// Sets the culture until disposed, for a test that reads dates or numbers as one culture writes them: CI's
/// Linux runs in the invariant culture ("19 December 2026"), a Mac in the machine's.
/// </summary>
internal sealed class UseCulture : IDisposable
{
    private readonly CultureInfo _was = CultureInfo.CurrentCulture;
    private readonly CultureInfo _wasUi = CultureInfo.CurrentUICulture;

    public UseCulture(string name = "en-US")
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _was;
        CultureInfo.CurrentUICulture = _wasUi;
    }
}
