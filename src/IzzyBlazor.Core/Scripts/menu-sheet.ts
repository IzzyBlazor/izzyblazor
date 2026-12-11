import { isSheet } from "./sheet-query";

/**
 * A Menu on a phone: its panel doesn't open; its items, written once, move into the ActionSheet drawn
 * beside it (MenuBase) and that opens, as a grid's filters move into its Filters sheet. They go back
 * when it closes. Choosing one closes the sheet, as choosing a menu item closes the menu.
 */
export function setupMenuSheet(panel: HTMLElement, signal: AbortSignal): void {
  const sheet = () => document.getElementById(`${panel.id}-sheet`) as HTMLDialogElement | null;
  const moved: { node: Node; mark: Comment }[] = [];
  const roles: [HTMLElement, string][] = [];

  const choose = (event: Event) => {
    const dialog = event.currentTarget as HTMLDialogElement;
    const item = (event.target as Element).closest?.(".ib-menu-item");
    if (!item || item.matches(":disabled, [aria-disabled='true']")) return;
    if (item.hasAttribute("popovertarget") && item.getAttribute("popovertargetaction") !== "hide") return;
    dialog.close();
  };

  const moveBack = () => {
    sheet()?.removeEventListener("click", choose);
    for (const [item, role] of roles.splice(0)) item.setAttribute("role", role);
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
      // In a dialog the items are buttons and links, not a menu's items; groups stay groups.
      for (const item of list.querySelectorAll<HTMLElement>("[role^='menuitem']")) {
        roles.push([item, item.getAttribute("role")!]);
        item.removeAttribute("role");
      }
      // Choosing an item closes the sheet; not a submenu's trigger, which opens its panel over it.
      dialog.addEventListener("click", choose, { signal });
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
