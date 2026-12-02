namespace IzzyBlazor;

/// <summary>Where a <see cref="CheckboxCards{TValue, TItem}"/> or <see cref="RadioCards{TValue}"/> card draws its checkbox or radio.</summary>
public enum CardIndicator
{
    /// <summary>Before the card's text, lined up with its name. The default.</summary>
    Start,

    /// <summary>At the card's end, lined up with its name.</summary>
    End,

    /// <summary>
    /// Not drawn: the chosen card is marked by its thicker ring alone. The checkbox or radio is still there,
    /// unseen, so clicking, keys, posting and what screen readers hear don't change.
    /// </summary>
    None,
}
