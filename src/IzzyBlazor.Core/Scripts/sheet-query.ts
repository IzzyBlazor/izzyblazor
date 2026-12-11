/**
 * Whether a menu shows as a bottom sheet now (overlay.css, .ib-menu-sheet below 40rem). Apart from
 * sheet.ts, which listens for Back, so an element bundle that only asks doesn't carry that listener.
 */

const PHONE = matchMedia("(width < 40rem)");

/** The panel shows as a bottom sheet now. */
export function isSheet(panel: HTMLElement): boolean {
  return PHONE.matches && panel.classList.contains("ib-menu-sheet");
}
