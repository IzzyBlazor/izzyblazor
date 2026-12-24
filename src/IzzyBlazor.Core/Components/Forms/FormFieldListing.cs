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

    [CascadingParameter] private ShowScope? ShowScope { get; set; }

    private EditContext? _listedIn;
    private FieldIdentifier _listedField;

    // Listed again only when the form or the field changes: a new listing goes last, out of the form's order, and
    // the parent's every render sets these parameters again. The id and label are read when the summary draws.
    protected override void OnParametersSet()
    {
        if (ReferenceEquals(EditContext, _listedIn) && Field.Equals(_listedField))
        {
            return;
        }

        Unlist();
        if (EditContext is { } context)
        {
            _listedIn = context;
            _listedField = Field;
            FormFieldDirectory.For(context).Add(new(this, Field, () => Id, () => Label, true, ShowScope));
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
