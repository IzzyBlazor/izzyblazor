import { IzzyElement, defineElement } from "../izzy-element";
import { TypingGuard, changedFromServer, isPageKey, navigateTo } from "../filtering";

/**
 * <ib-filter-form> makes a FilterForm live: the search box applies after a pause in typing,
 * selects and checkboxes apply when they change, other inputs of your own (a date) after a pause,
 * and Enter applies at once. It builds the URL
 * from the current one plus the form's fields (as a normal submit would), drops page numbers,
 * and navigates through Blazor, which keeps the page in place.
 *
 * While someone keeps typing, a response for an earlier value can arrive and reset the box;
 * the element puts back what they typed. Text being composed with an input method (Chinese,
 * Japanese, Korean) is left alone until it's committed.
 *
 * A form that collapses (CollapseBelow) has a sheet of fields (a modal dialog) on a narrow screen.
 * While it's open its fields wait for Apply, which closes it, as Clear does.
 *
 * In a grid's toolbar the form is apart from its fields (data-ib-detached): they name it with form=,
 * as the grid may be in a form of the page's. Events are heard on this element, for that form's fields.
 */
class FilterForm extends IzzyElement {
  #timer = 0;
  /** The last key pressed on a choice's radio, so arrows only move the choice, as in a select's open list. */
  #arrowed = false;
  #typing = new TypingGuard();

  private get form(): HTMLFormElement | null {
    return this.querySelector(":scope > form");
  }

  /** The form's field an event is from, or null for another control (a toolbar's button, a grid's own). */
  private field(target: EventTarget | null): HTMLElement | null {
    const form = this.form;
    return form && target instanceof HTMLElement && "form" in target && (target as HTMLInputElement).form === form ? target : null;
  }

  private get live(): boolean {
    return this.hasAttribute("data-live");
  }

  /** The sheet of a form that collapses, while it's open: on a wide screen it's never open. */
  private get openPanel(): HTMLDialogElement | null {
    return this.querySelector<HTMLDialogElement>("dialog.ib-filter-more[open]");
  }

  /** Whether a field waits for Apply: it's in the open panel. */
  private waits(target: EventTarget | null): boolean {
    return !!this.openPanel?.contains(target as Node);
  }

  protected setup(signal: AbortSignal): void {
    const form = this.form;
    if (!form) return;

    form.addEventListener(
      "submit",
      (event) => {
        event.preventDefault();
        clearTimeout(this.#timer);
        this.apply(false, (event as SubmitEvent).submitter);
      },
      { signal }
    );

    this.addEventListener("compositionstart", (event) => this.field(event.target) && (this.#typing.composing = true), { signal });
    this.addEventListener(
      "compositionend",
      (event) => {
        if (!this.field(event.target)) return;
        this.#typing.composing = false;
        this.typed(event.target as HTMLInputElement);
      },
      { signal }
    );

    this.addEventListener(
      "input",
      (event) => {
        if (!this.field(event.target)) return;
        if ((event as InputEvent).isComposing || this.#typing.composing) return;
        this.typed(event.target as HTMLInputElement);
      },
      { signal }
    );

    this.addEventListener(
      "change",
      (event) => {
        if (!this.field(event.target)) return;
        // A FilterSelect's chips are checkboxes of which one at most is checked: checking one unchecks the rest.
        const one = event.target as HTMLInputElement;
        if (one.matches("input[data-ib-one-of]") && one.checked) {
          for (const other of this.querySelectorAll<HTMLInputElement>("input[data-ib-one-of]")) {
            if (other !== one && other.name === one.name && other.form === one.form) other.checked = false;
          }
        }
        // Text boxes apply as they're typed in. A select, checkbox or radio applies when it
        // changes; any other input of your own (a date, a number) after a pause, since typing a
        // date with the keyboard changes it once per part.
        // A combobox's text applies through its select; on an interactive page a date range's months
        // change a hidden input and have already written both dates.
        const target = event.target as HTMLElement;
        if (!this.live || typedIn(target) || this.waits(target)) return;
        // A date range's choice: a period empties the custom days, so only the period posts; Custom
        // range shows them, and its days apply as they're set.
        const period = target.matches("input[type=radio]") ? target.closest<HTMLElement>(".ib-filter-period") : null;
        if (period) {
          const days = [...period.querySelectorAll<HTMLInputElement>(".ib-filter-dates input")];
          if (target.hasAttribute("data-ib-custom")) {
            days[0]?.focus();
            return;
          }
          for (const day of days) day.value = "";
        }
        // A choice's radio: a click applies it and closes the list; an arrow key only moves the choice,
        // which applies on Enter or Space, or when the list closes.
        const panel = target.matches("input[type=radio]") ? target.closest<HTMLElement>("[popover]") : null;
        if (panel) {
          if (this.#arrowed) {
            panel.dataset.ibPending = "";
            return;
          }
          panel.hidePopover();
          this.apply(false);
          return;
        }
        // A record picker's pick (its select changes) applies and closes its list, as a choice does.
        if (target.matches(".ib-filter-pick select")) target.closest<HTMLElement>("[popover]")?.hidePopover();
        if (target.matches("select, input[type=checkbox], input[type=radio]")) this.apply(false);
        else if (target instanceof HTMLInputElement && (target.hasAttribute("data-ib-range-value") || (!!target.name && target.type !== "hidden"))) {
          clearTimeout(this.#timer);
          this.#timer = window.setTimeout(() => this.apply(false), 350);
        }
      },
      { signal }
    );

    // Clear: what's waiting to apply, or to be put back while typing, is for the old filter.
    // Clear goes once nothing is filtered, so focus would fall to the next control on the page:
    // send it to the first filter instead, before the link navigates (not after a tap, which
    // would open the on-screen keyboard).
    this.addEventListener(
      "click",
      (event) => {
        if (event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
        if (!(event.target as Element).closest?.(".ib-filter-clear")) return;
        clearTimeout(this.#timer);
        this.#typing.clear();
        this.openPanel?.close();
        if ((event as PointerEvent).pointerType === "touch") return;
        const first =
          [...form.elements].filter((el): el is HTMLElement => el.matches("input:not([type=hidden], :disabled), select:not(:disabled), textarea:not(:disabled)")).find(
            (el) => el.checkVisibility?.() ?? true
          ) ?? null;
        first?.focus({ preventScroll: true });
        // A search box shows the old filter until the page updates: empty it, so typing starts a
        // new one, and keep what's typed from being reset by the cleared page arriving.
        if (typedIn(first)) {
          first.value = "";
          this.#typing.typed(first);
          // A live form records typing itself; without Live, record it until the page arrives.
          if (!this.live) first.addEventListener("input", () => this.#typing.typed(first), { signal: AbortSignal.timeout(3000) });
          this.#typing.guard();
        }
      },
      { signal }
    );

    this.addEventListener(
      "keydown",
      (event) => {
        const target = event.target as HTMLElement;
        if (!this.field(target) || !target.matches("input[type=radio]")) return;
        this.#arrowed = event.key.startsWith("Arrow");
        const panel = target.closest<HTMLElement>("[popover][data-ib-pending]");
        if (panel && (event.key === "Enter" || event.key === " ")) {
          event.preventDefault();
          panel.hidePopover();
        }
      },
      { signal }
    );
    this.addEventListener("pointerdown", () => (this.#arrowed = false), { signal, capture: true });

    this.addEventListener("focusout", (event) => this.field(event.target) && this.#typing.forget(event.target as HTMLInputElement), { signal });

    // The fields are the row's, outside the sheet, so a wide screen has no dialog around them. While
    // the sheet is open they're in it: moved in on the button's click, before its command opens the
    // sheet, and back before the button, where they're rendered, when it closes (Apply and Clear
    // close it first). The page's update can replace the sheet and the button, so they're found
    // each time, and the listeners are this element's (toggle and close don't bubble: capture).
    const parts = () => {
      const sheet = this.querySelector<HTMLDialogElement>("dialog.ib-filter-more");
      const more = this.querySelector<HTMLElement>(".ib-filter-more-button");
      const fields = this.querySelector<HTMLElement>(".ib-filter-more-fields");
      return sheet && more && fields ? { sheet, more, fields } : null;
    };
    // In a toolbar each field is in a box of its own (.ib-filter-sheet-field): its contents move into the
    // sheet's fields, and back into the box, which stays in the toolbar.
    const moved = new Map<HTMLElement, Node[]>();
    const moveIn = () => {
      const p = parts();
      if (!p) return;
      const boxes = [...this.querySelectorAll<HTMLElement>(".ib-filter-sheet-field")].filter((box) => !p.sheet.contains(box));
      if (boxes.length) {
        for (const box of boxes) {
          if (moved.has(box)) continue;
          const nodes = [...box.childNodes];
          moved.set(box, nodes);
          p.fields.append(...nodes);
        }
      } else if (!p.sheet.contains(p.fields)) p.sheet.querySelector(".ib-dialog-body")?.prepend(p.fields);
    };
    const moveBack = () => {
      if (moved.size) {
        for (const [box, nodes] of moved) box.append(...nodes);
        moved.clear();
        return;
      }
      const p = parts();
      if (p && p.sheet.contains(p.fields) && !this.hasAttribute("data-ib-detached")) p.more.before(p.fields);
    };
    this.addEventListener("click", (event) => (event.target as Element).closest?.(".ib-filter-more-button") && moveIn(), { signal });
    const toggled = (event: Event) => {
      const sheet = event.target;
      if (sheet instanceof HTMLDialogElement && sheet.matches(".ib-filter-more")) sheet.open ? moveIn() : moveBack();
      // A filter's list that's a box to type or pick in (a search, a day, a number) opens with the
      // box focused, as a search panel does: marked [autofocus] here, before the popover's own
      // toggle (on the panel, after this capture) focuses it. Not in the markup, where a sheet's
      // dialog would focus it too, opening a phone's keyboard.
      if (sheet instanceof HTMLElement && sheet.matches(".ib-filter-panel") && event.type === "toggle" && (event as ToggleEvent).newState === "open") {
        sheet.querySelector<HTMLElement>(".ib-filter-pick input[role=combobox], .ib-filter-day input, .ib-filter-ends input")?.setAttribute("autofocus", "");
      }
      // A choice moved by arrow keys applies when its list closes.
      if (sheet instanceof HTMLElement && sheet.hasAttribute("data-ib-pending") && !sheet.matches(":popover-open")) {
        delete sheet.dataset.ibPending;
        if (this.live && !this.waits(sheet)) this.apply(false);
      }
    };
    this.addEventListener("toggle", toggled, { signal, capture: true });
    this.addEventListener("close", toggled, { signal, capture: true });
    // Wider than the sheet's width while it's open: the row has its fields again.
    window.addEventListener(
      "resize",
      () => {
        const p = parts();
        if (p?.sheet.open && !p.more.checkVisibility()) p.sheet.close();
      },
      { signal }
    );
    signal.addEventListener("abort", moveBack);
    signal.addEventListener("abort", () => clearTimeout(this.#timer));

    // Back and Forward show another filter: what was being typed no longer applies.
    window.addEventListener(
      "popstate",
      () => {
        clearTimeout(this.#timer);
        this.#typing.clear();
      },
      { signal }
    );

    // A filter changed before this script arrived (the page shows no Apply button where script
    // runs): apply it now rather than drop it. Not while it's still being typed in. An
    // interactive render sets values as properties, not attributes, so the defaults it leaves
    // can't tell a change; and it replaced whatever was changed before it.
    if (this.live && !this.hasAttribute("data-ib-interactive") && changedFromServer(form.elements)) {
      const active = document.activeElement;
      if (active instanceof HTMLInputElement && form.contains(active) && typedIn(active)) this.typed(active);
      else this.apply(false);
    }
  }

  private typed(input: HTMLInputElement): void {
    if (!this.live || !typedIn(input) || this.waits(input)) return;
    this.#typing.typed(input);
    clearTimeout(this.#timer);
    this.#timer = window.setTimeout(() => this.apply(true), 350);
  }

  /** Navigates to the current URL with this form's values, without page numbers. */
  private apply(replace: boolean, submitter?: HTMLElement | null): void {
    const form = this.form;
    if (!form || this.#typing.composing) return;
    this.#typing.restore();
    // A sort in the sheet applies only from the sheet: the headers sort on a wide screen.
    const fromSheet = !!this.openPanel;
    this.openPanel?.close();

    // The same values a native submit would send (disabled fields out, the submitter's
    // name=value in), minus the hidden fields that only carry the rest of the URL over.
    let data: FormData;
    try {
      data = submitter ? new FormData(form, submitter) : new FormData(form);
    } catch {
      data = new FormData(form);
    }
    // A column's operator (data-ib-op-for) is a field too, sent only with a value for its column.
    const hidden = [...form.elements].filter((el): el is HTMLInputElement => el instanceof HTMLInputElement && el.type === "hidden" && !!el.name);
    const ops = hidden.filter((input) => input.hasAttribute("data-ib-op-for"));
    const carried = new Set(hidden.filter((input) => !input.hasAttribute("data-ib-op-for")).map((input) => input.name));
    const names = new Set(
      [...form.elements]
        .filter((el): el is HTMLInputElement => "name" in el && !!(el as HTMLInputElement).name && (el as HTMLInputElement).type !== "hidden")
        .map((el) => el.name)
        .concat(ops.map((op) => op.name))
    );
    const sheetOnly = new Set(
      fromSheet ? [] : [...form.elements].filter((el) => el.hasAttribute("data-ib-sheet-only")).map((el) => (el as HTMLInputElement).name)
    );
    for (const name of sheetOnly) names.delete(name);
    const valued = (key: string) => [...data].some(([k, v]) => (k === key || k === `${key}-to`) && typeof v === "string" && v !== "");
    const unsent = new Set(ops.filter((op) => !valued(op.dataset.ibOpFor!)).map((op) => op.name));

    const url = new URL(location.href);
    for (const name of names) url.searchParams.delete(name);
    for (const [key, value] of data) {
      if ((carried.has(key) && !names.has(key)) || unsent.has(key) || sheetOnly.has(key)) continue;
      if (typeof value === "string" && value !== "") url.searchParams.append(key, value);
    }
    for (const key of [...url.searchParams.keys()]) {
      if (isPageKey(key)) url.searchParams.delete(key);
    }

    if (navigateTo(url, replace)) this.#typing.guard();
  }
}

/**
 * Inputs that apply as they're typed in: text-like types (an input with no type is text) with a
 * name. A combobox's text has none: it finds options, and its select holds the value.
 */
function typedIn(target: EventTarget | null): target is HTMLInputElement {
  return target instanceof HTMLInputElement && !!target.name && /^(text|search|email|tel|url)$/.test(target.type);
}

defineElement("ib-filter-form", FilterForm);
