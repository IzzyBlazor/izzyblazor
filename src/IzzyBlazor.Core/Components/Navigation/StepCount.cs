using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace IzzyBlazor;

/// <summary>
/// What a <see cref="Stepper"/>'s <see cref="Stepper.CountTemplate"/> draws from: the current step's number among
/// the steps that show, how many show, and its label.
/// </summary>
/// <param name="Current">The current step's number, counting from 1; the last step's once every step is done.</param>
/// <param name="Total">How many steps there are (those with Visible false don't count).</param>
/// <param name="Label">The current step's label.</param>
public sealed record StepperCount(int Current, int Total, string? Label);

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
        if (Context?.CountedStep is not { } step)
        {
            return;
        }

        builder.OpenElement(0, "li");
        builder.AddAttribute(1, "class", "ib-steps-count");
        builder.AddAttribute(2, "aria-hidden", "true");
        if (Context.CountTemplate is { } template)
        {
            builder.AddContent(3, template(new StepperCount(Context.CountedNumber, Context.Count, step.Label)));
        }
        else
        {
            builder.AddContent(4, string.Format(System.Globalization.CultureInfo.CurrentCulture, Context.StepOf, Context.CountedNumber, Context.Count) + " · ");
            builder.OpenElement(5, "strong");
            builder.AddContent(6, step.Label);
            builder.CloseElement();
        }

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
