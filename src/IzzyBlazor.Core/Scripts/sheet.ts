/**
 * On a phone a menu is a bottom sheet (overlay.css, .ib-menu-sheet below 40rem), and the browser's
 * Back closes it, as it does a sheet in a native app. A popover has no address of its own, so
 * opening one adds a history entry for the same address; Back takes it away and closes the sheet.
 * Closing it any other way (Cancel, a choice, Escape, a tap outside) goes back over that entry, so
 * the next Back leaves the page as usual. A choice that leaves the page (a link, a form post)
 * keeps the entry: going back over it would undo the navigation it starts.
 *
 * Blazor reads every Back as a navigation, and enhanced navigation would fetch the page again, so
 * the Back that closes a sheet, or that undoes its entry, is stopped before Blazor hears it:
 * capture listeners on the window run first.
 */

const PHONE = matchMedia("(width < 40rem)");

let open: HTMLElement | null = null;
let leaving: HTMLElement | null = null;
let swallow = false;

/** The panel shows as a bottom sheet now. */
export function isSheet(panel: HTMLElement): boolean {
  return PHONE.matches && panel.classList.contains("ib-menu-sheet");
}

export function sheetOpened(panel: HTMLElement): void {
  if (!isSheet(panel) || open) return;
  open = panel;
  leaving = null;
  history.pushState({ ...history.state, ibSheet: panel.id }, "");
}

/** A choice in the sheet starts a navigation: keep the entry when the sheet closes. */
export function sheetLeaving(panel: HTMLElement): void {
  if (open === panel) leaving = panel;
}

export function sheetClosed(panel: HTMLElement): void {
  if (open !== panel) return;
  open = null;
  const stay = leaving === panel;
  leaving = null;
  if (stay || history.state?.ibSheet !== panel.id) return;
  swallow = true;
  history.back();
}

addEventListener(
  "popstate",
  (event) => {
    if (swallow) {
      swallow = false;
      event.stopImmediatePropagation();
      return;
    }
    // Gone with the page it was on (an enhanced navigation replaced it): nothing to close.
    if (!open?.isConnected) {
      open = null;
      return;
    }
    const panel = open;
    open = null;
    event.stopImmediatePropagation();
    if (panel.matches(":popover-open")) panel.hidePopover();
  },
  { capture: true }
);
