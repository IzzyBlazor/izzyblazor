using System.Linq.Expressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Rendering;

namespace IzzyBlazor;

/// <summary>
/// Shows part of a form only when another field has a given answer, on static pages too: a field, a card or a
/// whole group appears as the answer changes.
/// </summary>
/// <remarks>
/// <para>It goes in the same form as the field.</para>
/// <para>While it's hidden, its fields aren't posted, and their checks don't stop the form's
/// <see cref="Form.OnValidSubmit"/>. The model can still hold a hidden field's old value: what the record had, or
/// on an interactive page what was typed. Clear it when you save.</para>
/// <para>The checks it skips are those of IzzyBlazor's fields. A field drawn with Blazor's own inputs, such as
/// <c>InputText</c>, still has to be valid.</para>
/// <para>On an interactive page, <c>@if</c> takes any C# condition and draws nothing while it's false. Use
/// <c>ShowIf</c> there when the hidden fields have checks to skip, such as <c>[Required]</c>.</para>
/// <para>Accessibility: screen readers aren't told when something appears, so put it after the field it depends on.
/// Keep what appears short, and put a longer set of questions on the form's next page.</para>
/// </remarks>
/// <example>
/// <code>
/// &lt;Select @bind-Value="Input.Type" Label="Answer type" /&gt;
/// &lt;ShowIf Field="() =&gt; Input.Type" In="[AnswerType.Choice, AnswerType.MultipleChoice]"&gt;
///     &lt;TextArea @bind-Value="Input.Choices" Label="Choices" /&gt;
/// &lt;/ShowIf&gt;
/// </code>
/// </example>
/// <typeparam name="TValue">The field's type, read from <see cref="Field"/>.</typeparam>
[ModeSupport(NoScript = ModeLevel.Partial, NoScriptNotes = "With JavaScript off, it shows or hides when the page is drawn, so a changed answer counts after the next post.")]
[ImportantParameters(nameof(Field), nameof(Is), nameof(In), nameof(MoreThan), nameof(IsSet), nameof(Or))]
public sealed class ShowIf<TValue> : IzzyPartBase, IDisposable
{
    /// <summary>
    /// The field it depends on, as the form binds it: <c>() =&gt; Input.Type</c>. A field that's hidden itself counts
    /// as unanswered. With more than one condition below, all must hold; for either of two fields, use
    /// <see cref="Or"/>.
    /// </summary>
    [Parameter, EditorRequired] public Expression<Func<TValue>> Field { get; set; } = default!;

    /// <summary>Shows for this answer. For a field with several answers, when this is one of them.</summary>
    [Parameter] public object? Is { get; set; }

    /// <summary>Shows for any other answer, and for none.</summary>
    [Parameter] public object? IsNot { get; set; }

    /// <summary>Shows for any of these answers.</summary>
    [Parameter] public IEnumerable<object>? In { get; set; }

    /// <summary>Shows for an answer that's none of these, and for no answer.</summary>
    [Parameter] public IEnumerable<object>? NotIn { get; set; }

    /// <summary>
    /// Shows for an answer over this number, or after this date or time. A <c>DateTime</c> is compared as the field
    /// shows it, so not in a field with a <c>TimeZone</c>; a <c>DateTimeOffset</c> takes only <see cref="IsSet"/>.
    /// </summary>
    [Parameter] public object? MoreThan { get; set; }

    /// <summary>Shows for an answer under this number, or before this date or time.</summary>
    [Parameter] public object? LessThan { get; set; }

    /// <summary>True shows it once the field has any answer; false, while it has none. A checkbox always has one: use <see cref="Is"/>.</summary>
    [Parameter] public bool? IsSet { get; set; }

    /// <summary>
    /// Shows for this rule too, about another field: <c>Or="ShowRule.When(() =&gt; Input.Rush).Is(true)"</c>. For both
    /// of two fields, put one ShowIf in another.
    /// </summary>
    [Parameter] public ShowRule? Or { get; set; }

    /// <summary>What it shows: fields, or anything else in the form.</summary>
    [Parameter] public RenderFragment? ChildContent { get; set; }

    [CascadingParameter] private EditContext? EditContext { get; set; }

    [CascadingParameter] private FieldRepeaterRow? RepeaterRow { get; set; }

    [CascadingParameter] private ShowScope? Parent { get; set; }

    private ShowRule _rule = null!;
    private ShowScope _scope = null!;
    private FormFieldDirectory? _directory;
    private bool? _shown;
    private bool _changed;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        _scope = new ShowScope(Parent, () => _rule.Holds(EditContext));
        RepeaterRow?.Reserve(_scope);
        if (EditContext is not null)
        {
            _directory = FormFieldDirectory.For(EditContext);
            _directory.Changed += OnFieldsChanged;
        }
    }

    // The field it depends on may be in a ShowIf that hides it, which is known only once that field is drawn.
    private void OnFieldsChanged()
    {
        if (_shown is { } was && was == _scope.Hidden)
        {
            See();
            StateHasChanged();
        }
    }

    private void See()
    {
        var shown = !_scope.Hidden;
        _changed |= _shown is { } was && was != shown;
        _shown = shown;
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (Field is null)
        {
            throw new InvalidOperationException("ShowIf needs a Field: the field it depends on, such as () => Input.Type.");
        }

        var test = ShowRule.When(Field).Test;
        test.Add("in", Is);
        test.Add("not", IsNot);
        test.AddAny("in", In);
        test.AddAny("not", NotIn);
        test.Add("more", MoreThan);
        test.Add("less", LessThan);
        test.AddSet(IsSet);
        if (test.Conditions.Count == 0)
        {
            throw new InvalidOperationException($"ShowIf on {test.Label} needs a condition: Is, IsNot, In, NotIn, MoreThan, LessThan or IsSet.");
        }

        _rule = new ShowRule([test, .. Or?.Tests ?? []]);
        See();
    }

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        var holds = _rule.Holds(EditContext);
        builder.OpenElement(0, "ib-show-if");
        builder.AddAttribute(1, "data-ib-rule", RendererInfo.IsInteractive ? null : _rule.ToJson(RepeaterRow));
        // A disabled fieldset's controls aren't posted. It draws no box or group of its own.
        builder.OpenElement(2, "fieldset");
        builder.AddAttribute(3, "class", "ib-show-if");
        builder.AddAttribute(4, "role", "none");
        builder.AddAttribute(5, "hidden", !holds);
        builder.AddAttribute(6, "disabled", !holds);
        builder.OpenComponent<CascadingValue<ShowScope>>(7);
        builder.AddComponentParameter(8, "Value", _scope);
        builder.AddComponentParameter(9, "IsFixed", true);
        builder.AddComponentParameter(10, "ChildContent", ChildContent);
        builder.CloseComponent();
        builder.CloseElement();
        builder.CloseElement();
    }

    /// <inheritdoc />
    protected override void OnAfterRender(bool firstRender)
    {
        // An error summary or a tab's count may hold messages of fields that just came or went.
        if (_changed)
        {
            _changed = false;
            EditContext?.NotifyValidationStateChanged();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _scope.Close();
        if (_directory is not null)
        {
            _directory.Changed -= OnFieldsChanged;
        }
    }
}

/// <summary>The ShowIf a field is in, cascaded to it: whether it's hidden now, by that one or one around it.</summary>
internal sealed class ShowScope(ShowScope? parent, Func<bool> holds)
{
    private bool _closed;

    public bool Hidden => !_closed && (parent?.Hidden == true || !holds());

    public void Close() => _closed = true;
}
