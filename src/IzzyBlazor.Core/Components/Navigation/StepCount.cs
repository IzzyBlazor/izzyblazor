using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace IzzyBlazor;

/// <summary>
/// A <see cref="Stepper"/>'s line under its dots on a phone: "Step 2 of 3 · Attachments". It renders again as
/// steps come and go, so it counts them all. A repeat of what the list says (screen readers hear "2 of 3"
/// from the list), so it's hidden from them.
/// </summary>
internal sealed class StepCount : ComponentBase, IDisposable
{
    [CascadingParameter] internal StepperContext? Context { get; set; }

    private StepperContext? _watched;

    protected override void OnParametersSet()
    {
        if (ReferenceEquals(_watched, Context))
        {
            return;
        }

        if (_watched is not null)
        {
            _watched.Changed -= Refresh;
        }

        _watched = Context;
        if (_watched is not null)
        {
            _watched.Changed += Refresh;
        }
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        if (Context?.CurrentStep is not { } step)
        {
            return;
        }

        builder.OpenElement(0, "li");
        builder.AddAttribute(1, "class", "ib-steps-count");
        builder.AddAttribute(2, "aria-hidden", "true");
        builder.AddContent(3, string.Format(System.Globalization.CultureInfo.CurrentCulture, Context.StepOf, Context.Current, Context.Count) + " · ");
        builder.OpenElement(4, "strong");
        builder.AddContent(5, step.Label);
        builder.CloseElement();
        builder.CloseElement();
    }

    private void Refresh() => InvokeAsync(StateHasChanged);

    public void Dispose()
    {
        if (_watched is not null)
        {
            _watched.Changed -= Refresh;
        }
    }
}
