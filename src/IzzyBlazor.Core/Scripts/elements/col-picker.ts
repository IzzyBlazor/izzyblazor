import { IzzyElement, defineElement } from "../izzy-element";

/**
 * <ib-col-picker> is a DataGrid's column picker, in the popover of its Columns button. Its rows are
 * in the grid's order: a checkbox, a handle and the title, a band's row holding its columns in a
 * list of their own. This element does what's the picker's own: the search, opening and closing
 * bands, the tri-state boxes, moving rows (Alt+arrows, Alt+Home and End, the handle's menu and
 * dragging it), and keeping the search and closed bands across the grid drawing a change.
 *
 * Checks and moves wait for Apply, so a few of them cost one save and one drawing (on a static
 * page, a request each): until then they're only in this list, which counts what's hidden, keeps
 * one column shown and moves a row only among the rows beside it in its frozen zone, as the grid
 * would. Apply puts the list back as the server drew it (Blazor patches what it drew, where it drew
 * it), hands the changes to <ib-grid-columns> (applyPicked) and closes the picker. Closing it any
 * other way drops them.
 */

interface GridColumns extends Element {
  applyPicked(shown: Map<string, boolean>, order: string[] | null): void;
}

// The list as the server drew it: each box's check, and each list's rows in order.
interface Before {
  checks: Map<HTMLInputElement, boolean>;
  orders: Map<Element, Element[]>;
  moved: boolean;
}

const DRAG_START = 6;
const FAR = 1e9;

// Kept across the grid drawing a change (which can replace this element), for each grid by its
// layout key: the search, and the bands closed.
interface Kept {
  query: string;
  closed: Set<string>;
}
const kept = new Map<string, Kept>();

class ColPicker extends IzzyElement {
  #before: Before | null = null;

  protected setup(signal: AbortSignal): void {
    this.#before = null;
    this.#redrawn();

    // Closed without Apply: back as it was. A popover says so with toggle, a dialog with close.
    // Opened: which columns this width hides.
    const panel = this.#panel;
    panel?.addEventListener("toggle", (event) => ((event as ToggleEvent).newState === "closed" ? this.#restore() : this.#widths()), { signal });
    panel?.addEventListener("close", () => this.#restore(), { signal });

    // Capture: a handle menu's move is the picker's, before the grid's own listener takes it.
    this.addEventListener("click", (event) => this.#onClick(event), { signal, capture: true });
    this.addEventListener("change", (event) => this.#onChange(event), { signal });
    this.addEventListener("input", (event) => {
      if (!(event.target as Element).matches("[data-ib-picker-search]")) return;
      this.#kept.query = (event.target as HTMLInputElement).value;
      this.#search();
    }, { signal });
    this.addEventListener("keydown", (event) => this.#onKey(event), { signal });
    this.addEventListener("pointerdown", (event) => {
      const handle = (event.target as Element).closest<HTMLElement>("[data-ib-picker-handle]");
      if (handle && event.button === 0 && event.pointerType !== "touch") this.#drag(event, handle, signal);
    }, { signal });

    const changes = new MutationObserver(() => this.#redrawn());
    changes.observe(this, { childList: true, subtree: true, attributes: true, attributeFilter: ["data-ib-picker-item", "data-ib-mixed"] });
    signal.addEventListener("abort", () => changes.disconnect());
  }

  get #kept(): Kept {
    // By the grid's layout key, or its id: two grids with neither would share what's typed in one picker.
    const key = this.#grid?.getAttribute("data-ib-layout-key") ?? this.#grid?.id ?? "";
    let state = kept.get(key);
    if (!state) kept.set(key, (state = { query: "", closed: new Set() }));
    return state;
  }

  get #grid(): GridColumns | null {
    // Its grid's, or outside it (a tile's header), the grid its part names.
    const part = this.closest<HTMLElement>(".ib-part")?.dataset.ibGrid;
    const table = this.closest("ib-table") ?? (part ? document.querySelector(`ib-table[data-ib-grid-id="${CSS.escape(part)}"]`) : null);
    return table?.querySelector<GridColumns>("ib-grid-columns") ?? null;
  }

  #name(el: Element): string | null {
    return el.closest<HTMLElement>("[data-ib-picker-item]")?.dataset.ibPickerItem ?? null;
  }

  // The popover or dialog the picker is in.
  get #panel(): HTMLElement | null {
    return this.closest<HTMLElement>("[popover], dialog");
  }

  #row(name: string): HTMLElement | null {
    return this.querySelector<HTMLElement>(`[data-ib-picker-item="${CSS.escape(name)}"]`);
  }

  // After each drawing: the tri-state boxes, closed bands and the search.
  #redrawn(): void {
    for (const box of this.querySelectorAll<HTMLInputElement>("[data-ib-picker-all], [data-ib-picker-keys]")) box.indeterminate = box.hasAttribute("data-ib-mixed");
    for (const toggle of this.querySelectorAll<HTMLElement>("[data-ib-picker-toggle]")) {
      const name = this.#name(toggle);
      if (name) this.#expand(toggle, !this.#kept.closed.has(name), false);
    }
    const search = this.querySelector<HTMLInputElement>("[data-ib-picker-search]");
    const state = this.#kept;
    if (search && search.value !== state.query) search.value = state.query;
    this.#search();
    this.#widths();
  }

  // A column that's on but hidden at this width to fit (DataGridSmallScreen.HideColumns): its header is
  // there, at no width. Its row says it shows on wider screens.
  #widths(): void {
    const table = this.#grid?.closest("ib-table");
    for (const note of this.querySelectorAll<HTMLElement>("[data-ib-picker-note]")) {
      const key = note.closest<HTMLElement>("[data-ib-picker-item]")?.dataset.ibPickerItem;
      const th = key ? table?.querySelector<HTMLElement>(`thead th[data-ib-col="${CSS.escape(key)}"]`) : null;
      note.hidden = !th || th.getBoundingClientRect().width >= 1;
    }
  }

  get #boxes(): HTMLInputElement[] {
    return [...this.querySelectorAll<HTMLInputElement>("[data-ib-col-show]")];
  }

  #handle(row: Element): HTMLElement | null {
    return row.querySelector<HTMLElement>(":scope > .ib-col-picker-row [data-ib-picker-handle]");
  }

  // Before the first change since the server drew it: what to go back to. The box just clicked has
  // changed already, so its check before was the other one.
  #begin(changed: HTMLInputElement | null): Before {
    if (this.#before) return this.#before;
    const checks = new Map<HTMLInputElement, boolean>();
    for (const box of this.querySelectorAll<HTMLInputElement>("input[type=checkbox]")) checks.set(box, box === changed ? !box.checked : box.checked);
    const orders = new Map<Element, Element[]>();
    for (const list of this.querySelectorAll(".ib-col-picker-list, .ib-col-picker-list ul")) orders.set(list, [...list.children]);
    return (this.#before = { checks, orders, moved: false });
  }

  // Back as the server drew it.
  #restore(): void {
    const before = this.#before;
    if (!before) return;
    this.#before = null;
    for (const [list, rows] of before.orders) list.append(...rows);
    for (const [box, checked] of before.checks) box.checked = checked;
    this.#tally();
    this.#fixMenus();
  }

  // The boxes after a change: one column stays shown, its box can't be cleared, and each band's box
  // and Show all say whether all, some or none of theirs are; with the count of hidden ones.
  #tally(): void {
    const boxes = this.#boxes;
    if (boxes.length > 0 && !boxes.some((b) => b.checked)) boxes[0].checked = true;
    const shown = boxes.filter((b) => b.checked).length;
    for (const box of boxes) box.disabled = box.checked && shown === 1;
    const sum = (box: HTMLInputElement, of: HTMLInputElement[]) => {
      const on = of.filter((b) => b.checked).length;
      box.checked = on === of.length;
      box.toggleAttribute("data-ib-mixed", on > 0 && on < of.length);
      box.indeterminate = box.hasAttribute("data-ib-mixed");
    };
    for (const band of this.querySelectorAll<HTMLInputElement>("[data-ib-picker-keys]")) {
      const keys = new Set(JSON.parse(band.dataset.ibPickerKeys!) as string[]);
      sum(band, boxes.filter((b) => keys.has(b.dataset.ibColShow!)));
    }
    const all = this.querySelector<HTMLInputElement>("[data-ib-picker-all]");
    if (all) sum(all, boxes);
    const count = this.querySelector<HTMLElement>("[data-ib-picker-hidden]");
    const hidden = boxes.length - shown;
    if (count) count.textContent = hidden > 0 ? count.dataset.ibPickerHidden!.replace("{0}", String(hidden)).replace("{1}", String(boxes.length)) : "";
  }

  // The rows a row moves among: those beside it with a handle, in its frozen zone.
  #movers(row: Element): Element[] {
    const zone = this.#handle(row)?.dataset.ibPickerHandle;
    return [...row.parentElement!.children].filter((li) => this.#handle(li)?.dataset.ibPickerHandle === zone);
  }

  // Each handle's menu: no Move up or To top on the first row it moves among, nor down on the last.
  #fixMenus(): void {
    for (const handle of this.querySelectorAll<HTMLElement>("[data-ib-picker-handle]")) {
      const row = handle.closest("li")!;
      const movers = this.#movers(row);
      const at = movers.indexOf(row);
      for (const item of row.querySelectorAll<HTMLButtonElement>(":scope > .ib-col-picker-row [data-ib-col-action]")) {
        const action = item.dataset.ibColAction;
        item.disabled = action === "left" || action === "first" ? at === 0 : action === "right" || action === "last" ? at === movers.length - 1 : item.disabled;
      }
    }
  }

  // Moves a row in the list: a step, an end, or to another row's place. Focus stays on its handle.
  #move(name: string, to: number | string): void {
    const row = this.#row(name);
    if (!row || !this.#handle(row)) return;
    const movers = this.#movers(row);
    const from = movers.indexOf(row);
    const target = typeof to === "number" ? Math.max(0, Math.min(movers.length - 1, from + to)) : movers.findIndex((li) => li === this.#row(to));
    if (target < 0 || target === from) return;
    this.#begin(null).moved = true;
    const focused = row.contains(document.activeElement);
    if (target > from) movers[target].after(row);
    else movers[target].before(row);
    this.#fixMenus();
    if (focused) this.#handle(row)?.focus();
  }

  // The changes go to the grid, from the list as the server drew it.
  #apply(): void {
    const before = this.#before;
    let shown: Map<string, boolean> | null = null;
    let order: string[] | null = null;
    if (before) {
      shown = new Map();
      for (const box of this.#boxes) if (before.checks.get(box) !== box.checked) shown.set(box.dataset.ibColShow!, box.checked);
      if (before.moved) order = this.#boxes.map((box) => box.dataset.ibColShow!);
      this.#restore();
    }
    const grid = this.#grid;
    const panel = this.#panel;
    if (panel?.matches("dialog")) (panel as HTMLDialogElement).close();
    else if (panel?.matches(":popover-open")) panel.hidePopover();
    if (grid && ((shown && shown.size > 0) || order)) grid.applyPicked(shown ?? new Map(), order);
  }

  #onClick(event: Event): void {
    const target = event.target as Element;
    if (target.closest("[data-ib-picker-apply]")) return this.#apply();
    const action = target.closest<HTMLElement>("[data-ib-col-action]");
    // Reset goes on to the grid, from the list as the server drew it.
    if (action?.dataset.ibColAction === "reset") return this.#restore();
    const step = ({ left: -1, right: 1, first: -FAR, last: FAR } as Record<string, number>)[action?.dataset.ibColAction ?? ""];
    const name = action && this.#name(action);
    if (step !== undefined && name) {
      event.stopPropagation();
      this.#move(name, step);
      return;
    }
    const toggle = target.closest<HTMLElement>("[data-ib-picker-toggle]");
    if (toggle) return this.#expand(toggle, toggle.getAttribute("aria-expanded") !== "true", true);
    const all = target.closest<HTMLElement>("[data-ib-picker-expand-all]");
    if (all) {
      const open = !all.hasAttribute("data-ib-open");
      for (const each of this.querySelectorAll<HTMLElement>("[data-ib-picker-toggle]")) this.#expand(each, open, true);
    }
  }

  #expand(toggle: HTMLElement, open: boolean, keep: boolean): void {
    toggle.setAttribute("aria-expanded", String(open));
    const list = this.querySelector<HTMLElement>(`#${CSS.escape(toggle.getAttribute("aria-controls") ?? "")}`);
    if (list) list.hidden = !open;
    const name = this.#name(toggle);
    if (keep && name) {
      if (open) this.#kept.closed.delete(name);
      else this.#kept.closed.add(name);
    }
    // Expand all is named for what it does next: open them all if any is closed.
    const all = this.querySelector<HTMLElement>("[data-ib-picker-expand-all]");
    if (all) {
      const anyClosed = [...this.querySelectorAll("[data-ib-picker-toggle]")].some((t) => t.getAttribute("aria-expanded") !== "true");
      all.toggleAttribute("data-ib-open", !anyClosed);
      all.setAttribute("aria-label", (anyClosed ? all.dataset.ibTextOpen : all.dataset.ibTextClose) ?? "");
    }
  }

  #onChange(event: Event): void {
    const box = event.target as HTMLInputElement;
    if (!box.matches("input[type=checkbox]") || box.matches("[data-ib-picker-search]")) return;
    this.#begin(box);
    let boxes: HTMLInputElement[] = [];
    // Show all acts on the rows a search leaves.
    if (box.matches("[data-ib-picker-all]")) boxes = this.#boxes.filter((b) => !b.closest("li[hidden]"));
    else if (box.dataset.ibPickerKeys) {
      const keys = new Set(JSON.parse(box.dataset.ibPickerKeys) as string[]);
      boxes = this.#boxes.filter((b) => keys.has(b.dataset.ibColShow!));
    }
    for (const b of boxes) b.checked = box.checked;
    this.#tally();
  }

  // By title: a band shows when its title matches (with all its columns) or any of its columns
  // does, and opens while it holds a match.
  #search(): void {
    const text = this.#kept.query.trim().toLowerCase();
    const visit = (row: HTMLElement, matched: boolean): boolean => {
      const match = matched || (row.dataset.ibTitle ?? "").toLowerCase().includes(text);
      const any = [...row.querySelectorAll<HTMLElement>(":scope > ul > li")].map((child) => visit(child, match)).some(Boolean);
      row.hidden = !(match || any);
      const toggle = row.querySelector<HTMLElement>(":scope > .ib-col-picker-row [data-ib-picker-toggle]");
      if (toggle && text && any) this.#expand(toggle, true, false);
      return !row.hidden;
    };
    for (const row of this.querySelectorAll<HTMLElement>(".ib-col-picker-list > li")) visit(row, text === "");
  }

  #onKey(event: KeyboardEvent): void {
    const step = event.altKey ? ({ ArrowUp: -1, ArrowDown: 1, Home: -FAR, End: FAR } as Record<string, number>)[event.key] : undefined;
    if (step === undefined) return;
    const row = (event.target as Element).closest("li");
    const name = row && this.#name(row);
    if (!name || !row.querySelector(":scope > .ib-col-picker-row [data-ib-picker-handle]")) return;
    event.preventDefault();
    this.#move(name, step);
  }

  // Dragging a handle: a line shows where the row would land among the rows beside it that move.
  #drag(down: PointerEvent, handle: HTMLElement, signal: AbortSignal): void {
    const row = handle.closest("li")!;
    const rows = [...row.parentElement!.children].filter((li) => !(li as HTMLElement).hidden && li.querySelector(":scope > .ib-col-picker-row [data-ib-picker-handle]")) as HTMLElement[];
    const from = rows.indexOf(row);
    let to = from;
    let dragging = false;
    const abort = new AbortController();
    signal.addEventListener("abort", () => abort.abort(), { once: true, signal: abort.signal });
    const options = { signal: abort.signal };
    const mark = () => {
      for (const [i, li] of rows.entries()) {
        if (i === to && to !== from) li.dataset.ibDrop = to > from ? "after" : "before";
        else delete li.dataset.ibDrop;
      }
    };
    document.addEventListener("pointermove", (event) => {
      if (!dragging) {
        if (Math.abs(event.clientY - down.clientY) < DRAG_START) return;
        dragging = true;
        row.toggleAttribute("data-ib-dragging", true);
      }
      const index = rows.findIndex((li) => event.clientY < li.getBoundingClientRect().top + li.getBoundingClientRect().height / 2);
      to = index < 0 ? rows.length - 1 : index > from ? index - 1 : index;
      mark();
    }, options);
    const finish = (commit: boolean) => {
      abort.abort();
      row.removeAttribute("data-ib-dragging");
      const target = rows[to];
      to = from;
      mark();
      if (!dragging) return;
      // The click a drag ends with doesn't open the handle's menu.
      const swallow = (event: Event) => {
        event.preventDefault();
        event.stopPropagation();
      };
      document.addEventListener("click", swallow, { capture: true, once: true });
      setTimeout(() => document.removeEventListener("click", swallow, { capture: true }), 0);
      const name = this.#name(row);
      const over = target && target !== row ? this.#name(target) : null;
      if (commit && name && over) this.#move(name, over);
    };
    document.addEventListener("pointerup", () => finish(true), options);
    document.addEventListener("pointercancel", () => finish(false), options);
    document.addEventListener("keydown", (event) => {
      if (event.key !== "Escape") return;
      event.preventDefault();
      finish(false);
    }, { ...options, capture: true });
  }
}

defineElement("ib-col-picker", ColPicker);
