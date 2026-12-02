/**
 * Elements the server marks with data-ib-autofocus (FormErrors after a failed post) also carry the
 * native autofocus attribute, which covers full page loads, with or without script. An enhanced
 * form post patches the page in place instead, so autofocus doesn't fire: this moves focus there.
 * It also runs once as the page starts (`started`), for a full page load: autofocus has focused it,
 * but VoiceOver on Safari hasn't read it (below). Then it never moves focus itself: rows marked for
 * Load more have no native autofocus on purpose (a reload starts at the top), and a person may
 * already have moved on.
 */
export function focusMarked(started = false): void {
  // A static list that grew as it was scrolled (data-view.ts): the reader is scrolling, not
  // pressing Load more, so focus stays. A symbol on the document, not an attribute: enhanced
  // navigation resets <html>'s attributes, and the lazy elements have their own copy of modules.
  const skip = Symbol.for("ib.skipFocusMark");
  const flags = document as unknown as Record<symbol, boolean>;
  if (flags[skip]) {
    flags[skip] = false;
    return;
  }

  // The first one that can take focus, as native autofocus does: a group in a closed tab panel
  // is skipped.
  const target = [...document.querySelectorAll<HTMLElement>("[data-ib-autofocus]")].find((el) =>
    el.checkVisibility ? el.checkVisibility() : el.offsetParent !== null
  );
  if (!target) return;
  if (started && document.activeElement !== target) return;
  if (!target.contains(document.activeElement)) target.focus();
  else if (document.activeElement !== target) return;
  // VoiceOver on Safari doesn't follow focus to an element the patch has only just added: it said
  // nothing and stayed on the submit button. Focused again a frame and a task later, it's read.
  // Safari also kept the description it found while the patch was still adding the messages
  // (none): set again, it reads them. Not if the person has moved on by then.
  requestAnimationFrame(() =>
    setTimeout(() => {
      if (document.activeElement !== target) return;
      for (const name of ["aria-labelledby", "aria-describedby"]) {
        const ids = target.getAttribute(name);
        if (ids === null) continue;
        target.removeAttribute(name);
        target.setAttribute(name, ids);
      }
      target.blur();
      target.focus();
    })
  );
}

/**
 * A link or button that toggles something on a static page (a group's row, a row's detail) is
 * patched in place by the enhanced navigation or post it starts: it keeps focus, and its new state
 * or name ("expanded", "Hide details for Order 1001") isn't read, where an interactive render
 * changing the same attributes is. VoiceOver said nothing. When the focused element's state or name
 * changed, rereadFocused() focuses it again so it's read anew. Its text isn't compared: a grid cell
 * whose text changes with the page is announced by the grid's own count.
 */
const STATE = ["aria-expanded", "aria-pressed", "aria-checked", "aria-selected", "aria-current", "aria-label"];
const stateOf = (el: Element) => STATE.map((name) => el.getAttribute(name)).join("\u0000");
let pressed: { el: Element; state: string } | null = null;

export function installRereadFocused(): void {
  const remember = () => {
    const el = document.activeElement;
    pressed = el && el !== document.body ? { el, state: stateOf(el) } : null;
  };
  document.addEventListener("click", remember, true);
  document.addEventListener("submit", remember, true);
}

export function rereadFocused(): void {
  const was = pressed;
  pressed = null;
  const el = document.activeElement;
  if (!was || el !== was.el || !(el instanceof HTMLElement) || stateOf(el) === was.state) return;
  el.blur();
  el.focus({ preventScroll: true });
}

/**
 * A skip link (AppShell's "Skip to content") moves focus to its target natively, but Blazor's
 * enhanced navigation handles the click itself and only scrolls. Focus the target after it, so
 * the next Tab starts in the main area. The target needs tabindex="-1" (AppMain has it). A
 * FormErrors link does the same for the field it names.
 */
export function installSkipLinks(): void {
  document.addEventListener("click", (event) => {
    const link = (event.target as Element | null)?.closest?.<HTMLAnchorElement>("a.ib-skip-link, a.ib-form-errors-link");
    const id = link?.hash.slice(1);
    if (!id) return;
    requestAnimationFrame(() => {
      const target = document.getElementById(decodeURIComponent(id));
      if (target && target !== document.activeElement) target.focus();
    });
  });
}

/**
 * VoiceOver on Safari acts on Home and End too: after the page has moved focus to a widget's first or
 * last item, it moves its own cursor to the first or last item of the nearest named container (a
 * named tab panel, section or article), and focus follows when that item can take it: Home in a menu
 * landed on its trigger, End in a calendar on the form's Book button. It does this to every widget
 * that takes Home and End (grids, lists, trees, menus, toolbars, sliders, a native range), with no
 * IzzyBlazor code on the page; a tab list is spared. PhET's sliders meet the same (reported to Apple
 * in 2021, still open). So after a Home or End the page acted on (its default prevented) or a native
 * range took, focus that leaves the widget within 300 ms goes back where the widget put it, and
 * 50 and 200 ms after the key the focused item is focused again, so VoiceOver reads it and not
 * the container's end. The widget is the nearest one with a role that takes Home and End, else the
 * component's own element; a move the key's own handlers make (to the next month's grid, another
 * row's menu button) changes it. Any other key or a pointer press first cancels it. The refocus
 * runs on Safari only, in a widget with one of the roles: a blur and focus run every blur and focus
 * handler again (a chart's tooltip hides and shows), and other browsers don't need it.
 */
const HOME_END_WIDGETS =
  '[role=grid], [role=treegrid], [role=listbox], [role=tree], [role=menu], [role=menubar], [role=toolbar], ' +
  '[role=radiogroup], [role=slider], [role=spinbutton], [role=separator], input[type=range]';
const TEXT_ENTRY = 'textarea, select, input:not([type=range], [type=checkbox], [type=radio], [type=button], [type=submit], [type=reset])';

function homeEndWidget(target: HTMLElement): Element {
  const byRole = target.closest(HOME_END_WIDGETS);
  if (byRole) return byRole;
  for (let el: Element | null = target; el; el = el.parentElement) if (el.localName.startsWith("ib-")) return el;
  return target;
}

type Held = { key: KeyboardEvent; widget: Element; last: HTMLElement; at: number; restored?: boolean; handling: boolean };

export function installHomeEndGuard(): void {
  let held: Held | null = null;
  const safari = navigator.vendor?.startsWith("Apple") ?? false;
  // Taken first, on the way down, as some widgets stop the key going further (a grid). Whether the
  // page acted on it is read later, once the key's handlers have all run.
  const acted = (h: Held) => h.key.defaultPrevented || h.last.matches("input[type=range]");
  addEventListener(
    "keydown",
    (event) => {
      held = null;
      if (event.key !== "Home" && event.key !== "End") return;
      const target = event.target;
      // In a text box (a grid cell's editor) Home and End move the caret, and a blur could end the edit.
      if (!(target instanceof HTMLElement) || target.isContentEditable || target.matches(TEXT_ENTRY)) return;
      const widget = homeEndWidget(target);
      const mine = (held = { key: event, widget, last: target, at: performance.now(), handling: true });
      // The key's handlers have all run by the next task; VoiceOver moves after that.
      setTimeout(() => (mine.handling = false));
      // Only in a widget with one of those roles, where it was seen: a chart (an application) says
      // its point in a live region, which its focus handler would write again.
      if (!safari || !target.closest(HOME_END_WIDGETS)) return;
      // When the container's end item can't take focus, focus stays in the widget but VoiceOver
      // reads that item ("Alert volume", "Delivery") and not the slider's value or the day, with
      // nothing for the code below to undo. Focused again once VoiceOver has moved, it's read; twice,
      // as its move sometimes comes after the first. Where its cursor is already there, it says nothing.
      for (const ms of [50, 200])
        setTimeout(() => {
          const now = document.activeElement;
          if (held !== mine || !acted(mine) || !(now instanceof HTMLElement) || !mine.widget.contains(now)) return;
          now.blur();
          now.focus({ preventScroll: true });
        }, ms);
    },
    true
  );
  document.addEventListener("pointerdown", () => (held = null), true);
  document.addEventListener("focusin", (event) => {
    const target = event.target;
    if (!held || !(target instanceof HTMLElement)) return;
    if (performance.now() - held.at > 300) {
      held = null;
      return;
    }
    // The widget's own move, made while the key is handled: inside it, or out of it by the key's
    // handlers (the next month's grid), which makes the new place the widget.
    if (held.handling || held.widget.contains(target)) {
      if (!held.widget.contains(target)) held.widget = homeEndWidget(target);
      held.last = target;
      return;
    }
    if (!acted(held)) {
      held = null;
      return;
    }
    // Once, and not at once: focused straight back, VoiceOver still took focus to be on the other
    // element, so a later real move there (Escape to a menu's trigger) wasn't read.
    if (held.restored) return;
    held.restored = true;
    const back = held.last;
    setTimeout(() => {
      if (document.activeElement === target && back.isConnected) back.focus({ preventScroll: true });
    }, 50);
  });
}

const FOCUSABLE =
  'a[href], button:not([disabled]), input:not([disabled]):not([type="hidden"]), select:not([disabled]), ' +
  'textarea:not([disabled]), summary, [tabindex]:not([tabindex="-1"])';

/**
 * When the focused control is removed (a Tag's remove button, a row's Delete, a Restore link that
 * hides itself), the browser drops focus to the page, and keyboard and screen reader users lose
 * their place. On an interactive page Blazor removes it; on a static page an enhanced post or
 * link patches it away. This moves focus to the control that took its place: the first one after
 * where it was in the same container (one the render just added counts), else the last one before
 * it there, else the next one on the page.
 *
 * It acts only when the focused element left the document while it still had focus (a blur
 * first, by the user or by code, clears it), and only on the same page: a navigation elsewhere
 * starts at the top as usual, and code that moves focus itself (dialogs, toasts, menus) has done
 * so before this looks.
 */
export function installFocusRescue(): void {
  let last: HTMLElement | null = null;
  let page = "";
  document.addEventListener(
    "focusin",
    (event) => {
      if (event.target instanceof HTMLElement && event.target !== document.body) {
        last = event.target;
        page = location.pathname;
      }
    },
    true
  );
  // A real blur leaves the element in the document; a removal doesn't. Only the removal counts.
  document.addEventListener(
    "focusout",
    (event) => {
      const target = event.target;
      queueMicrotask(() => {
        if (last === target && last.isConnected) last = null;
      });
    },
    true
  );

  new MutationObserver((records) => {
    if (!last || last.isConnected) return;
    const lost = last;
    last = null;
    const active = document.activeElement;
    if ((active && active !== document.body) || location.pathname !== page) return;
    const record = records.find((r) => [...r.removedNodes].some((n) => n === lost || n.contains(lost)));
    // Toasts move focus themselves, and the region puts its own toasts back.
    // A grid puts focus back in the same row and column itself, and tabs on the selected tab.
    if (!record || (record.target instanceof Element && record.target.closest("ib-toasts, table:is([role=grid], [role=treegrid]), [role=tablist]"))) return;
    rescue(record);
  }).observe(document.documentElement, { childList: true, subtree: true });
}

// The records of one batch are all applied by now, so the removed node's siblings may be gone
// too (Blazor removes its marker comments beside it): search the container as it is now, from a
// sibling still in it.
function rescue(record: MutationRecord): void {
  const container = record.target;
  if (!(container instanceof Element) || !container.isConnected) return;
  const usable = (el: HTMLElement) => !el.closest("template, [inert]") && el.checkVisibility();
  const inside = [...container.querySelectorAll<HTMLElement>(FOCUSABLE)].filter(usable);
  const anchor = [record.previousSibling, record.nextSibling].find((n) => n?.isConnected && n.parentNode === container);
  const isAfter = (el: HTMLElement) =>
    !anchor ||
    (anchor === record.previousSibling
      ? !anchor.contains(el) && !!(anchor.compareDocumentPosition(el) & Node.DOCUMENT_POSITION_FOLLOWING)
      : anchor.contains(el) || !!(anchor.compareDocumentPosition(el) & Node.DOCUMENT_POSITION_FOLLOWING));
  const after = inside.find(isAfter);
  const before = inside.filter((el) => !isAfter(el)).pop();
  // No sibling left to measure from, but it was the last in its container: the last control there
  // took its place (one the render added at the end, or the one before it).
  const target = !anchor && record.nextSibling === null ? inside[inside.length - 1] : after ?? before;
  if (target) {
    target.focus();
    return;
  }
  // Nothing left in its container: the next control after it on the page, without scrolling there.
  [...document.querySelectorAll<HTMLElement>(FOCUSABLE)]
    .find((el) => usable(el) && !container.contains(el) && !!(container.compareDocumentPosition(el) & Node.DOCUMENT_POSITION_FOLLOWING))
    ?.focus({ preventScroll: true });
}
