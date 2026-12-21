using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;

namespace IzzyBlazor;

/// <summary>
/// Lists a field that isn't a FieldBase (DynamicFields' file upload) for its form's error summary, where it's drawn,
/// so a message on <see cref="Field"/> links to the control with <see cref="Id"/>, in the form's order.
/// </summary>
internal sealed class FormFieldListing : ComponentBase, IDisposable
{
    [Parameter] public FieldIdentifier Field { get; set; }

    [Parameter] public string Id { get; set; } = "";

    [Parameter] public string? Label { get; set; }

    [CascadingParameter] private EditContext? EditContext { get; set; }

    private EditContext? _listedIn;

    protected override void OnParametersSet()
    {
        Unlist();
        if (EditContext is { } context)
        {
            _listedIn = context;
            FormFieldDirectory.For(context).Add(new(this, Field, () => Id, () => Label, true));
        }
    }

    public void Dispose() => Unlist();

    private void Unlist()
    {
        if (_listedIn is not null)
        {
            FormFieldDirectory.Of(_listedIn)?.Remove(this);
            _listedIn = null;
        }
    }
}
