import { IzzyElement, defineElement } from "../izzy-element";

/**
 * <ib-site-nav> upgrades SiteNav's drawer. The drawer is a native popover toggled by its menu
 * button, so it opens, closes on Escape, its close button or the dimmed page with no script.
 * With script, opening moves focus to the close button and makes the rest of the page inert, so
 * focus and screen readers stay in the drawer; closing lifts that and puts focus back on the menu
 * button. It also closes when a link in it is followed (enhanced navigation keeps the page, so
 * the popover would stay open), and when the screen grows past the breakpoint and the row of
 * links comes back.
 */
class SiteNav extends IzzyElement {
  /** What opening made inert, to be lifted on close (not what was inert already). */
  #inert: Element[] = [];

  private get panel(): HTMLElement | null {
    return this.querySelector<HTMLElement>(":scope > .ib-site-nav-panel");
  }

  private get toggle(): HTMLElement | null {
    return this.querySelector<HTMLElement>(":scope > .ib-site-nav-toggle");
  }

  private get isOpen(): boolean {
    return !!this.panel?.matches(":popover-open");
  }

  protected setup(signal: AbortSignal): void {
    this.addEventListener(
      "click",
      (event) => {
        const link = (event.target as Element).closest("a[href]");
        if (link && this.isOpen && this.panel?.contains(link)) this.panel.hidePopover();
      },
      { signal }
    );

    // toggle doesn't bubble; listening in the capture phase still sees the panel's.
    this.addEventListener(
      "toggle",
      (event) => {
        const panel = event.target as HTMLElement;
        if (panel !== this.panel) return;
        if ((event as ToggleEvent).newState === "open") {
          this.setInert(panel, true);
          panel.querySelector<HTMLElement>(".ib-site-nav-close")?.focus();
        } else {
          const inside = panel.contains(document.activeElement) || document.activeElement === document.body;
          this.setInert(panel, false);
          if (inside) this.toggle?.focus();
        }
      },
      { signal, capture: true }
    );

    window.addEventListener(
      "resize",
      () => {
        const toggle = this.toggle;
        if (this.isOpen && toggle && getComputedStyle(toggle).display === "none") this.panel?.hidePopover();
      },
      { signal }
    );

    signal.addEventListener("abort", () => this.setInert(null, false), { once: true });
  }

  /** Everything but the drawer and its ancestors: their siblings, up to the body. */
  private setInert(panel: HTMLElement | null, on: boolean): void {
    for (const el of this.#inert) el.removeAttribute("inert");
    this.#inert = [];
    if (!on || !panel) return;
    for (let node: Element = panel; node.parentElement && node !== document.body; node = node.parentElement) {
      for (const sibling of node.parentElement.children) {
        if (sibling === node || sibling.hasAttribute("inert") || sibling instanceof HTMLScriptElement) continue;
        sibling.setAttribute("inert", "");
        this.#inert.push(sibling);
      }
    }
  }
}

defineElement("ib-site-nav", SiteNav);
