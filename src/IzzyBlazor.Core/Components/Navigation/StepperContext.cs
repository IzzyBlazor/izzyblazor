using Microsoft.AspNetCore.Components;

namespace IzzyBlazor;

/// <summary>What <see cref="Stepper"/> shares with its <see cref="Step"/>s.</summary>
internal sealed class StepperContext(Stepper owner)
{
    private readonly List<Step> _steps = [];

    public int Current => owner.Current;

    public string CompletedLabel => owner.EffectiveCompletedLabel;

    public string StepOf => owner.StepOfText;

    public RenderFragment<StepperCount>? CountTemplate => owner.CountTemplate;

    /// <summary>The phone's dots form, where a step's link is plain text (StepperSmallScreen.Dots).</summary>
    public bool Dots => owner.Dots;

    /// <summary>Raised as steps come and go, so the dots' "Step N of M" line counts them all.</summary>
    public event Action? Changed;

    public int Count => _steps.Count(s => s.Visible);

    /// <summary>The step the dots' line names: the current one, or the last once every step is done; null before the first.</summary>
    public Step? CountedStep => _steps.Where(s => s.Visible).ElementAtOrDefault(CountedNumber - 1);

    public int CountedNumber => Math.Min(owner.Current, Count);

    /// <summary>
    /// The step's position, counting from 1, among the visible steps in the order they were first
    /// rendered. (Blazor renders a step inserted later after the existing ones, so conditional
    /// steps use Step.Visible rather than @if to keep the order.)
    /// </summary>
    public int NumberOf(Step step)
    {
        var number = 0;
        foreach (var other in _steps)
        {
            if (other.Visible)
            {
                number++;
            }

            if (ReferenceEquals(other, step))
            {
                return number;
            }
        }

        return 0;
    }

    public void Register(Step step)
    {
        if (!_steps.Contains(step))
        {
            _steps.Add(step);
            Changed?.Invoke();
        }
    }

    public void Unregister(Step step)
    {
        if (_steps.Remove(step))
        {
            Changed?.Invoke();
        }
    }
}
