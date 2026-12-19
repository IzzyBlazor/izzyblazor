global using IzzyBlazor.Internal;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;

namespace IzzyBlazor.Internal;

// The library's own parts: the buttons, icons, badges and fields a component draws inside itself, such as a dialog's
// footer buttons, a pager's arrows or a toolbar's "…". The app's defaults (IzzyBlazorOptions.Defaults<T>) reach a
// component of exactly that type, so these take none: a part's look comes from the component that draws it, and
// defaults reach only what the developer writes. Library markup draws these in place of the public types.
//
// They are public only because Razor finds public components alone: the library's _Imports.razor brings in this
// namespace, an app's doesn't, and the docs leave them out (EditorBrowsable Never).
//
// Containers that carry a phone pattern or layout, such as Menu, Popover and DialogFooter, have none: an app that turns
// a menu's sheet off or keeps dialog buttons in a row wants the library's own menus and dialogs to match. MenuItem has
// none either: Razor doesn't find a component built on it (a C# or .razor subclass alike), and an item's look comes
// from its menu.

#pragma warning disable CS1591 // Not documented: not for apps.

[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class OwnButton : Button;

[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class OwnIconButton : IconButton;

[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class OwnToggleButton : ToggleButton;

[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class OwnButtonGroup : ButtonGroup;

[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class OwnIcon : Icon;

[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class OwnBadge : Badge;

[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class OwnTag : Tag;

[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class OwnAvatar : Avatar;

[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class OwnSpinner : Spinner;

[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class OwnTextField : TextField;

[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class OwnSelect<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TValue> : Select<TValue>;

[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class OwnCheckbox : Checkbox;
