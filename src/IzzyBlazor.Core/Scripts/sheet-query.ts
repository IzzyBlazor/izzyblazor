/** Whether a menu shows as a bottom sheet now (overlay.css, .ib-menu-sheet below 40rem). */

const PHONE = matchMedia("(width < 40rem)");

/** The panel shows as a bottom sheet now. */
export function isSheet(panel: HTMLElement): boolean {
  return PHONE.matches && panel.classList.contains("ib-menu-sheet");
}
