import { BREAKPOINTS } from "./breakpoints";

/** Whether a menu opens as its action sheet now: the screen is narrower than its SheetBelow (MenuBase's ib-menu-sheet-{bp}). */

const BELOW: Record<string, MediaQueryList> = Object.fromEntries(
  Object.entries(BREAKPOINTS).map(([bp, w]) => [bp, matchMedia(`(width < ${w})`)])
);

/** The panel shows as a bottom sheet now. */
export function isSheet(panel: HTMLElement): boolean {
  if (!panel.classList.contains("ib-menu-sheet")) return false;
  for (const bp in BELOW) if (panel.classList.contains(`ib-menu-sheet-${bp}`)) return BELOW[bp].matches;
  return false;
}
