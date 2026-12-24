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

    // What else holds messages in a ShowIf (a repeater's list, a file upload): not named in the summary.
    private readonly List<(object Owner, FieldIdentifier Field, ShowScope Scope)> _others = [];

    /// <summary>A field: its owner (the component), what it edits, its control's id, its label, whether it picks from options and the ShowIf it's in.</summary>
    internal sealed record Entry(object Owner, FieldIdentifier Field, Func<string> Id, Func<string?> Label, bool Choice = false, ShowScope? Scope = null);

    /// <summary>Raised when a field comes or goes, so a summary drawn before the fields can draw again.</summary>
    public event Action? Changed;

    /// <summary>Raised when the form's validator starts over, so what runs after it can again be after it.</summary>
    public event Action? ValidatorRestarted;

    public void RestartedValidator() => ValidatorRestarted?.Invoke();

    /// <summary>Lists something in a ShowIf that isn't a field but whose messages are the form's.</summary>
    public void AddOther(object owner, FieldIdentifier field, ShowScope scope)
    {
        RemoveOther(owner);
        _others.Add((owner, field, scope));
    }

    public void RemoveOther(object owner) => _others.RemoveAll(o => ReferenceEquals(o.Owner, owner));

    public static FormFieldDirectory For(EditContext context)
    {
        if (!context.Properties.TryGetValue(Key, out var directory))
        {
            var made = new FormFieldDirectory();
            context.OnFieldChanged += (_, e) => made._skipped.Remove(e.FieldIdentifier);
            directory = made;
            context.Properties[Key] = directory;
        }

        return (FormFieldDirectory)directory;
    }

    public static FormFieldDirectory? Of(EditContext context) =>
        context.Properties.TryGetValue(Key, out var directory) ? (FormFieldDirectory)directory : null;

    public IReadOnlyList<Entry> Entries => _entries;

    /// <summary>Whether a ShowIf hides the field now, everywhere the form has it.</summary>
    public bool IsHidden(FieldIdentifier field)
    {
        var hidden = false;
        foreach (var (entryField, scope) in _entries.Select(e => (e.Field, e.Scope)).Concat(_others.Select(o => (o.Field, (ShowScope?)o.Scope))))
        {
            if (entryField.Equals(field))
            {
                if (scope?.Hidden != true)
                {
                    return false;
                }

                hidden = true;
            }
        }

        return hidden;
    }

    // Hidden when the form was last checked: one that shows since then has no error yet, until it's changed or the
    // form is checked again.
    private readonly HashSet<FieldIdentifier> _skipped = [];

    /// <summary>Called once the form was checked: messages about the fields hidden now don't count.</summary>
    public void Checked()
    {
        _skipped.Clear();
        _skipped.UnionWith(Conditional.Where(IsHidden));
    }

    /// <summary>Whether messages about the field don't count: a ShowIf hides it, or did when the form was checked.</summary>
    public bool Skips(FieldIdentifier field) => _skipped.Contains(field) || IsHidden(field);

    private IEnumerable<FieldIdentifier> Conditional =>
        _entries.Where(e => e.Scope is not null).Select(e => e.Field).Concat(_others.Select(o => o.Field)).Distinct();

    /// <summary>The form's messages, less those that don't count (<see cref="Skips"/>).</summary>
    public static List<string> Messages(EditContext context)
    {
        var messages = context.GetValidationMessages().ToList();
        if (messages.Count > 0 && Of(context) is { } directory)
        {
            foreach (var field in directory.Conditional.Where(directory.Skips))
            {
                foreach (var message in context.GetValidationMessages(field))
                {
                    messages.Remove(message);
                }
            }
        }

        return messages;
    }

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
