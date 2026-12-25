using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.RenderTree;

namespace IzzyBlazor;

/// <summary>
/// A delete from a <c>DataGrid</c>, for its <c>OnDelete</c>. With no error added, the dialog closes and
/// the rows load again.
/// </summary>
/// <typeparam name="TItem">The type of the rows.</typeparam>
public sealed class DataGridDelete<TItem>
{
    private readonly Action<string> _addError;

    internal DataGridDelete(TItem item, Action<string> addError) => (Item, _addError) = (item, addError);

    /// <summary>The row to delete.</summary>
    public TItem Item { get; }

    internal bool HasErrors { get; private set; }

    /// <summary>Reports why it can't be deleted, shown in the dialog, which stays open.</summary>
    public void AddError(string message)
    {
        _addError(message);
        HasErrors = true;
    }
}

/// <summary>Where a row's action shows in a <c>DataGrid</c>'s <see cref="ActionColumn{TItem}"/>.</summary>
public enum RowActionOverflow
{
    /// <summary>
    /// A button in the row, until the grid hides columns to fit (on a phone, unless <c>SmallScreen</c> is Scroll);
    /// then in the row's ⋯ menu. The default.
    /// </summary>
    Auto,

    /// <summary>A button in the row, always.</summary>
    Never,

    /// <summary>In the row's ⋯ menu.</summary>
    Always,
}

/// <summary>
/// The column that holds a row's actions, at the end of a <c>DataGrid</c>. A grid with editing has one
/// by itself, with Edit and Delete; write one to set their order, or to add your own actions.
/// It stays in view at the grid's end while the rest scrolls sideways, on a phone too.
/// </summary>
/// <example>
/// <code>
/// &lt;ActionColumn Context="o"&gt;
///     &lt;EditAction /&gt;
///     &lt;MenuItem Icon="Lucide.Copy" Href="@($"/orders/new?from={o.Id}")"&gt;Duplicate&lt;/MenuItem&gt;
///     &lt;DeleteAction /&gt;
/// &lt;/ActionColumn&gt;
/// </code>
/// </example>
[ImportantParameters(nameof(Overflow), nameof(VisibleFrom))]
public sealed class ActionColumn<TItem> : IzzyPartBase
{
    /// <summary>
    /// The row's actions: <see cref="EditAction"/>, <see cref="DeleteAction"/>, and <see cref="MenuItem"/>s of your
    /// own, each an icon button with its text as the tooltip, or an item in the row's ⋯ menu; a
    /// <see cref="MenuDivider"/> is a line in the menu only, and a <see cref="MenuGroup"/>'s heading is the menu's. <c>context</c> is the row.
    /// </summary>
    [Parameter] public RenderFragment<TItem>? ChildContent { get; set; }

    /// <summary>
    /// Where its actions show, unless an <see cref="EditAction"/>, <see cref="DeleteAction"/> or other of the grid's own actions sets its <c>Overflow</c>. <see cref="RowActionOverflow.Always"/> makes it
    /// a ⋯ menu. The default, <see cref="RowActionOverflow.Auto"/>, is buttons, which move into the menu
    /// once the grid hides columns to fit (on a phone, unless <c>SmallScreen</c> is Scroll).
    /// </summary>
    [Parameter] public RowActionOverflow Overflow { get; set; }

    /// <summary>
    /// Shows the column only from this breakpoint up. Below it, such as <c>Breakpoint.Sm</c> on a phone, its actions leave the grid:
    /// for rows that open their record (<c>RowHref</c>), whose page has the same actions, so a tap on a phone
    /// has one meaning. Not while a row is being edited in place. Off by default.
    /// </summary>
    [Parameter] public Breakpoint? VisibleFrom { get; set; }

    [CascadingParameter] internal TableViewBase<TItem>? Table { get; set; }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        if (Table is not GridViewBase<TItem> grid)
        {
            throw new InvalidOperationException("An ActionColumn must be inside a DataGrid or a TreeList.");
        }

        grid.ActionColumn = this;
    }

    /// <inheritdoc />
    protected override bool ShouldRender() => false;
}

/// <summary>What a row's actions draw: as buttons, or in its menu.</summary>
/// <remarks><see cref="Placed"/>: inside an action the grid draws, so its own menu items aren't placed again.</remarks>
internal sealed record RowActionScope(bool InMenu, RowActionOverflow Overflow, bool Folds, Func<bool, string?, RenderFragment?> Edit, Func<bool, string?, RenderFragment?> Delete, Func<bool, RenderFragment?> AddUnder, Func<bool, RenderFragment?> Move)
{
    internal bool Placed { get; init; }

    /// <summary>
    /// Draws an action where it shows: a button in the row or an item in its menu, or both while columns
    /// can fold (the grid's style shows the button while every column shows, the menu's item once one is hidden).
    /// </summary>
    internal RenderFragment Place(RowActionOverflow? overflow, RenderFragment draw) => builder =>
    {
        var placed = this with { Placed = true };
        var shown = overflow ?? Overflow;
        if (shown == RowActionOverflow.Auto && Folds)
        {
            builder.OpenElement(0, "span");
            builder.AddAttribute(1, "class", InMenu ? "ib-fold-off" : "ib-fold-on");
            Cascade(builder, 2, placed, draw);
            builder.CloseElement();
        }
        else if ((shown == RowActionOverflow.Always) == InMenu)
        {
            Cascade(builder, 3, placed, draw);
        }
    };

    private static void Cascade(RenderTreeBuilder builder, int sequence, RowActionScope scope, RenderFragment draw)
    {
        builder.OpenComponent<CascadingValue<RowActionScope>>(sequence);
        builder.AddComponentParameter(sequence + 10, "Value", scope);
        builder.AddComponentParameter(sequence + 11, "ChildContent", draw);
        builder.CloseComponent();
    }
}

/// <summary>An action in a <c>DataGrid</c>'s <see cref="ActionColumn{TItem}"/>: drawn once as a button or a menu item, by where it shows.</summary>
public abstract class RowActionBase : IzzyPartBase
{
    /// <summary>Whether this row has it.</summary>
    [Parameter] public bool Visible { get; set; } = true;

    /// <summary>Where it shows. Defaults to the column's <c>Overflow</c>.</summary>
    [Parameter] public RowActionOverflow? Overflow { get; set; }

    [CascadingParameter] private RowActionScope? Scope { get; set; }

    private protected abstract void Draw(RenderTreeBuilder builder, RowActionScope scope);

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        if (Scope is not { } scope)
        {
            throw new InvalidOperationException($"{GetType().Name} must be inside an ActionColumn.");
        }

        if (!Visible)
        {
            return;
        }

        builder.AddContent(0, scope.Place(Overflow, b => Draw(b, scope)));
    }

    // What a row's actions come to, read without drawing them, as a toolbar's items are.
    // Folding: the grid hides columns, so Auto ones move into the menu then (Auto counts them).
    internal static (int Buttons, bool Menu, int Auto) Count(RenderFragment content, RowActionOverflow fallback, bool canEdit, bool canDelete, bool folds)
    {
#pragma warning disable BL0006
        var (buttons, menu, auto) = (0, false, 0);
        Tally(content);
        return (buttons, menu, auto);

        void Tally(RenderFragment fragment)
        {
            using var builder = new RenderTreeBuilder();
            fragment(builder);
            var frames = builder.GetFrames();
            for (var i = 0; i < frames.Count; i++)
            {
                ref var frame = ref frames.Array[i];
                // A group's items are actions of their own (its heading is the menu's).
                if (frame.FrameType == RenderTreeFrameType.Component && frame.ComponentType == typeof(MenuGroup))
                {
                    for (var a = i + 1; a < frames.Count && frames.Array[a].FrameType == RenderTreeFrameType.Attribute; a++)
                    {
                        if (frames.Array[a].AttributeName == nameof(MenuGroup.ChildContent) && frames.Array[a].AttributeValue is RenderFragment inner)
                        {
                            Tally(inner);
                        }
                    }
                    continue;
                }

                // A divider is a line in the menu, not an action: it makes no button and no menu of its own.
                var own = frame.FrameType == RenderTreeFrameType.Component && frame.ComponentType.IsAssignableTo(typeof(RowActionBase));
                if (!own && !(frame.FrameType == RenderTreeFrameType.Component && frame.ComponentType == typeof(MenuItem)))
                {
                    continue;
                }

                var (visible, overflow, reason) = (true, fallback, false);
                // A MenuItem takes the column's Overflow; only the grid's own actions set theirs.
                for (var a = i + 1; own && a < frames.Count && frames.Array[a].FrameType == RenderTreeFrameType.Attribute; a++)
                {
                    ref var attribute = ref frames.Array[a];
                    if (attribute.AttributeName == nameof(Visible) && attribute.AttributeValue is bool shown)
                    {
                        visible = shown;
                    }
                    else if (attribute.AttributeName == nameof(Overflow) && attribute.AttributeValue is RowActionOverflow set)
                    {
                        overflow = set;
                    }
                    else if (attribute.AttributeName == nameof(EditAction.DisabledReason) && attribute.AttributeValue is string)
                    {
                        reason = true;
                    }
                }

                // One the row can't use shows only if it says why.
                if ((frame.ComponentType == typeof(EditAction) && !canEdit && !reason) || (frame.ComponentType == typeof(DeleteAction) && !canDelete && !reason))
                {
                    continue;
                }

                if (visible && overflow == RowActionOverflow.Always)
                {
                    menu = true;
                }
                else if (visible && overflow == RowActionOverflow.Auto && folds)
                {
                    auto++;
                }
                else if (visible)
                {
                    buttons++;
                }
            }
        }
#pragma warning restore BL0006
    }
}

/// <summary>The row's edit action: a pencil, or an item in its menu. Drawn only where the row can be edited.</summary>
[ImportantParameters]
public sealed class EditAction : RowActionBase
{
    /// <summary>
    /// Where <c>ItemEditable</c> says no, the action stays, disabled, with this as its tooltip, in place
    /// of leaving a gap. The reason can depend on the row.
    /// </summary>
    [Parameter] public string? DisabledReason { get; set; }

    private protected override void Draw(RenderTreeBuilder builder, RowActionScope scope) =>
        builder.AddContent(0, scope.Edit(scope.InMenu, DisabledReason));
}

/// <summary>The row's delete action, which asks first: a trash can, or an item in its menu. Drawn only where the row can be deleted.</summary>
[ImportantParameters]
public sealed class DeleteAction : RowActionBase
{
    /// <summary>
    /// Where <c>ItemDeletable</c> says no, the action stays, disabled, with this as its tooltip, in place
    /// of leaving a gap. The reason can depend on the row.
    /// </summary>
    [Parameter] public string? DisabledReason { get; set; }

    private protected override void Draw(RenderTreeBuilder builder, RowActionScope scope) =>
        builder.AddContent(0, scope.Delete(scope.InMenu, DisabledReason));
}

/// <summary>
/// A TreeList row's Add child action: adds a row under it, from the tree list's <c>NewChild</c>, in
/// the edit dialog or in place under it, and opens it so the new row shows.
/// </summary>
[ImportantParameters]
public sealed class AddChildAction : RowActionBase
{
    private protected override void Draw(RenderTreeBuilder builder, RowActionScope scope) =>
        builder.AddContent(0, scope.AddUnder(scope.InMenu));
}

/// <summary>
/// A TreeList row's Move action: a dialog to choose the row it goes under, or the top level, for the
/// tree list's <c>OnReparent</c> to save. Its own branch can't be chosen. Works on static pages and
/// with the keyboard alone.
/// </summary>
[ImportantParameters]
public sealed class MoveAction : RowActionBase
{
    private protected override void Draw(RenderTreeBuilder builder, RowActionScope scope) =>
        builder.AddContent(0, scope.Move(scope.InMenu));
}

/// <summary>A row's field in the editor, for a column's <c>EditTemplate</c>.</summary>
/// <typeparam name="TItem">The type of the rows.</typeparam>
public sealed class DataGridEditField<TItem>
{
    internal DataGridEditField(TItem item, string name, IReadOnlyDictionary<string, object> attributes) => (Item, Name, Attributes) = (item, name, attributes);

    /// <summary>The copy of the row being edited, to bind the field to.</summary>
    public TItem Item { get; }

    /// <summary>The name the field posts under.</summary>
    public string Name { get; }

    /// <summary>What a library field needs to fit in: its name, label, hint and span. Pass them with <c>@attributes</c>.</summary>
    public IReadOnlyDictionary<string, object> Attributes { get; }
}

/// <summary>What a <c>DataGrid</c>'s <c>EditDialogForm</c> gets.</summary>
/// <typeparam name="TItem">The type of the rows.</typeparam>
public sealed class DataGridEditFormContext<TItem>
{
    private readonly Func<Task> _close;

    internal DataGridEditFormContext(TItem? item, bool isNew, RenderFragment cancel, Func<Task> close) => (Item, IsNew, Cancel, _close) = (item, isNew, cancel, close);

    /// <summary>The row as loaded, which isn't a copy, or the default for a new one.</summary>
    public TItem? Item { get; }

    /// <summary>Whether it's a new row.</summary>
    public bool IsNew { get; }

    /// <summary>The Cancel button, for your <c>DialogFooter</c>.</summary>
    public RenderFragment Cancel { get; }

    /// <summary>Closes the dialog and loads the rows again, once your form has saved.</summary>
    public Task CloseAsync() => _close();
}

/// <summary>Finds a column's field for an <see cref="EditField"/>.</summary>
internal sealed record DataGridEditFields(Func<EditField, RenderFragment?> Field);

/// <summary>A column's generated field, placed in a <c>DataGrid</c>'s <c>EditDialog</c>.</summary>
[ImportantParameters(nameof(ColSpan), nameof(Label))]
public sealed class EditField : IzzyPartBase
{
    /// <summary>The column's key: its <c>SortKey</c>, or its property's name in lower case, as in the address.</summary>
    [Parameter, EditorRequired] public string Key { get; set; } = "";

    /// <summary>The field's label, if not the column's title.</summary>
    [Parameter] public string? Label { get; set; }

    /// <summary>The field's hint.</summary>
    [Parameter] public string? Hint { get; set; }

    /// <summary>The columns of the form the field spans, such as 2 or <c>GridSpan.Full</c>.</summary>
    [Parameter] public Responsive<int> ColSpan { get; set; }

    [CascadingParameter] private DataGridEditFields? Fields { get; set; }

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        if (Fields is null)
        {
            throw new InvalidOperationException("An EditField must be inside a DataGrid's EditDialog.");
        }

        builder.AddContent(0, Fields.Field(this) ?? throw new InvalidOperationException($"An EditField names \"{Key}\", which isn't an editable column of this DataGrid."));
    }

#pragma warning disable BL0006
    // The attribute's owner: the nearest frame before it that isn't an attribute.
    private static bool IsEditField(ArrayRange<RenderTreeFrame> frames, int attribute)
    {
        var i = attribute - 1;
        while (i >= 0 && frames.Array[i].FrameType == RenderTreeFrameType.Attribute)
        {
            i--;
        }

        return i >= 0 && frames.Array[i].FrameType == RenderTreeFrameType.Component && frames.Array[i].ComponentType == typeof(EditField);
    }
#pragma warning restore BL0006

    // The keys a layout places, in order, read without drawing it.
    internal static List<string> KeysIn(RenderFragment? layout)
    {
        var keys = new List<string>();
        if (layout is null)
        {
            return keys;
        }

#pragma warning disable BL0006
        using var builder = new RenderTreeBuilder();
        layout(builder);
        var frames = builder.GetFrames();
        for (var i = 0; i < frames.Count; i++)
        {
            if (frames.Array[i].FrameType != RenderTreeFrameType.Attribute)
            {
                continue;
            }

            // In order, and into what's written inside other components, such as a Fieldset. Inside a
            // component of your own that draws them itself, the grid can't see them.
            if (frames.Array[i].AttributeValue is RenderFragment inner)
            {
                keys.AddRange(KeysIn(inner));
            }
            else if (frames.Array[i].AttributeName == nameof(Key) && frames.Array[i].AttributeValue is string key && IsEditField(frames, i))
            {
                keys.Add(key);
            }
        }
#pragma warning restore BL0006
        return keys;
    }
}
