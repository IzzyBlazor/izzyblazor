using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;

namespace IzzyBlazor;

/// <summary>
/// The form's DataAnnotations validator: Blazor's own, which it can start over, so that messages about fields a
/// <see cref="ShowIf{TValue}"/> hides are gone before the form's submit handler looks for any.
/// </summary>
internal sealed class FormValidator : ComponentBase, IDisposable
{
    private IDisposable? _validation;

    [CascadingParameter] private EditContext EditContext { get; set; } = default!;

    [Inject] private IServiceProvider Services { get; set; } = default!;

    /// <inheritdoc />
    protected override void OnInitialized() => Start();

    /// <summary>Drops its messages. The next submit checks everything again.</summary>
    public void Reset()
    {
        _validation?.Dispose();
        Start();
        FormFieldDirectory.Of(EditContext)?.RestartedValidator();
    }

    private void Start() => _validation = EditContext.EnableDataAnnotationsValidation(Services);

    /// <inheritdoc />
    public void Dispose() => _validation?.Dispose();
}
