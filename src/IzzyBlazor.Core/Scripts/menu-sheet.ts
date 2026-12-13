import { isSheet } from "./sheet-query";

/**
 * A Menu on a phone: its panel doesn't open; its items, written once, move into the ActionSheet drawn
 * beside it (MenuBase) and that opens, as a grid's filters move into its Filters sheet. They go back
 * when it closes. Choosing one closes the sheet, as choosing a menu item closes the menu,
 * unless it's a KeepOpen item.
 */
export function setupMenuSheet(panel: HTMLElement, signal: AbortSignal): void {
  const sheet = () => document.getElementById(`${panel.id}-sheet`) as HTMLDialogElement | null;
  const moved: { node: Node; mark: Comment }[] = [];
  const roles: [HTMLElement, string][] = [];

  // Buttons and links don't take aria-checked: in the sheet a checked button says so with aria-pressed and
  // a link with aria-current, as with JavaScript off. The value waits in data-ib-sheet-checked until the items go back.
  const syncPressed = (item: HTMLElement) => {
    const checked = item.getAttribute("aria-checked");
    if (checked === null) return;
    item.dataset.ibSheetChecked = checked;
    item.removeAttribute("aria-checked");
    if (item instanceof HTMLAnchorElement) {
      if (checked === "true") item.setAttribute("aria-current", "true");
      else item.removeAttribute("aria-current");
    } else {
      item.setAttribute("aria-pressed", checked);
    }
  };
  const restoreChecked = (item: HTMLElement) => {
    const checked = item.dataset.ibSheetChecked;
    if (checked === undefined) return;
    delete item.dataset.ibSheetChecked;
    item.removeAttribute(item instanceof HTMLAnchorElement ? "aria-current" : "aria-pressed");
    item.setAttribute("aria-checked", checked);
  };
  // A KeepOpen item ticked in the sheet is checked again by a render: its pressed state follows.
  const checks = new MutationObserver((records) => {
    for (const r of records) if (r.target instanceof HTMLElement && !r.target.hasAttribute("role")) syncPressed(r.target);
  });

  const choose = (event: Event) => {
    const dialog = event.currentTarget as HTMLDialogElement;
    const item = (event.target as Element).closest?.(".ib-menu-item");
    if (!item || item.matches(":disabled, [aria-disabled='true']")) return;
    if (item.hasAttribute("popovertarget") && item.getAttribute("popovertargetaction") !== "hide") return;
    if (item.hasAttribute("data-ib-keep-open")) return;
    dialog.close();
  };

  const moveBack = () => {
    sheet()?.removeEventListener("click", choose);
    checks.disconnect();
    for (const [item, role] of roles.splice(0)) {
      item.setAttribute("role", role);
      restoreChecked(item);
    }
    for (const { node, mark } of moved.splice(0)) {
      if (mark.isConnected) mark.replaceWith(node);
      else if (node instanceof Element) node.remove();
    }
  };

  panel.addEventListener(
    "beforetoggle",
    (event) => {
      const e = event as ToggleEvent;
      const dialog = sheet();
      if (e.newState !== "open" || !dialog || !isSheet(panel)) return;
      e.preventDefault();
      const list = dialog.querySelector(".ib-action-sheet-list");
      if (!list || dialog.open) return;
      for (const node of [...panel.childNodes]) {
        const mark = document.createComment("");
        node.before(mark);
        list.append(node);
        moved.push({ node, mark });
      }
      // A destructive item comes last, as an action sheet's does: moved in the page, so the order read and
      // tabbed through is the one shown. Its mark puts it back.
      for (const danger of list.querySelectorAll(":scope > :is(.ib-menu-item-danger, :has(> .ib-menu-item-danger))")) list.append(danger);
      // In a dialog the items are buttons and links, not a menu's items; groups stay groups.
      for (const item of list.querySelectorAll<HTMLElement>("[role^='menuitem']")) {
        roles.push([item, item.getAttribute("role")!]);
        item.removeAttribute("role");
        syncPressed(item);
      }
      // Choosing an item closes the sheet; not a submenu's trigger, which opens its panel over it.
      dialog.addEventListener("click", choose, { signal });
      checks.observe(list, { subtree: true, attributes: true, attributeFilter: ["aria-checked"] });
      dialog.showModal();
    },
    { signal }
  );

  // Close doesn't bubble: caught on the way down.
  document.addEventListener(
    "close",
    (event) => {
      if (event.target === sheet()) moveBack();
    },
    { capture: true, signal }
  );
  signal.addEventListener("abort", moveBack);
}
