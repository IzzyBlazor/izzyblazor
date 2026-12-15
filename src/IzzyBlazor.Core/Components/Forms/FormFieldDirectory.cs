using Microsoft.AspNetCore.Components.Forms;

namespace IzzyBlazor;

/// <summary>
/// The fields of a form, in the order they render, with their labels and the ids a link focuses:
/// <see cref="FormErrors"/> names each message's field and links to it. Kept in the edit context.
/// </summary>
internal sealed class FormFieldDirectory
{
    private static readonly object Key = new();

    private readonly List<Entry> _entries = [];

    /// <summary>A field: its owner (the component), what it edits, its control's id, its label and whether it picks from options.</summary>
    internal sealed record Entry(object Owner, FieldIdentifier Field, Func<string> Id, Func<string?> Label, bool Choice = false);

    /// <summary>Raised when a field comes or goes, so a summary drawn before the fields can draw again.</summary>
    public event Action? Changed;

    public static FormFieldDirectory For(EditContext context)
    {
        if (!context.Properties.TryGetValue(Key, out var directory))
        {
            directory = new FormFieldDirectory();
            context.Properties[Key] = directory;
        }

        return (FormFieldDirectory)directory;
    }

    public static FormFieldDirectory? Of(EditContext context) =>
        context.Properties.TryGetValue(Key, out var directory) ? (FormFieldDirectory)directory : null;

    public IReadOnlyList<Entry> Entries => _entries;

    public void Add(Entry entry)
    {
        _entries.RemoveAll(e => ReferenceEquals(e.Owner, entry.Owner));
        _entries.Add(entry);
        Changed?.Invoke();
    }

    public void Remove(object owner)
    {
        if (_entries.RemoveAll(e => ReferenceEquals(e.Owner, owner)) > 0)
        {
            Changed?.Invoke();
        }
    }
}
