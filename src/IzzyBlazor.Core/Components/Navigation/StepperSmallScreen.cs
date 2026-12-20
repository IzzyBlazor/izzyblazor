namespace IzzyBlazor;

/// <summary>How a horizontal <see cref="Stepper"/> draws itself on a screen under 640px.</summary>
public enum StepperSmallScreen
{
    /// <summary>
    /// A row of dots, the current step a wider pill and finished ones in the accent, with "Step 2 of 3 ·
    /// Attachments" under them: a wizard's progress at a glance. The steps aren't links here. The default.
    /// </summary>
    Dots,

    /// <summary>
    /// Every step's marker, joined by lines, with only the current step's label: for a stepper whose
    /// finished steps people go back to by tapping them.
    /// </summary>
    Markers,
}
