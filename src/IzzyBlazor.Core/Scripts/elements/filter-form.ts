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
 */
class FilterForm extends IzzyElement {
  #timer = 0;
  #typing = new TypingGuard();

  private get form(): HTMLFormElement | null {
    return this.querySelector("form");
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

    form.addEventListener("compositionstart", () => (this.#typing.composing = true), { signal });
    form.addEventListener(
      "compositionend",
      (event) => {
        this.#typing.composing = false;
        this.typed(event.target as HTMLInputElement);
      },
      { signal }
    );

    form.addEventListener(
      "input",
      (event) => {
        if ((event as InputEvent).isComposing || this.#typing.composing) return;
        this.typed(event.target as HTMLInputElement);
      },
      { signal }
    );

    form.addEventListener(
      "change",
      (event) => {
        // Text boxes apply as they're typed in. A select, checkbox or radio applies when it
        // changes; any other input of your own (a date, a number) after a pause, since typing a
        // date with the keyboard changes it once per part.
        // A combobox's text applies through its select; on an interactive page a date range's months
        // change a hidden input and have already written both dates.
        const target = event.target as HTMLElement;
        if (!this.live || typedIn(target) || this.waits(target)) return;
        // A multi-select's ticks apply together, when its list closes.
        const list = target.closest<HTMLElement>("[data-ib-apply-on-close]");
        if (list) {
          list.dataset.ibChanged = "";
          return;
        }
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
    form.addEventListener(
      "click",
      (event) => {
        if (event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
        if (!(event.target as Element).closest?.(".ib-filter-clear")) return;
        clearTimeout(this.#timer);
        this.#typing.clear();
        this.openPanel?.close();
        if ((event as PointerEvent).pointerType === "touch") return;
        const first =
          [...form.querySelectorAll<HTMLElement>("input:not([type=hidden], :disabled), select:not(:disabled), textarea:not(:disabled)")].find(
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

    form.addEventListener("focusout", (event) => this.#typing.forget(event.target as HTMLInputElement), { signal });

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
    const moveIn = () => {
      const p = parts();
      if (p && !p.sheet.contains(p.fields)) p.sheet.querySelector(".ib-dialog-body")?.prepend(p.fields);
    };
    const moveBack = () => {
      const p = parts();
      if (p && p.sheet.contains(p.fields)) p.more.before(p.fields);
    };
    this.addEventListener("click", (event) => (event.target as Element).closest?.(".ib-filter-more-button") && moveIn(), { signal });
    const toggled = (event: Event) => {
      const sheet = event.target;
      if (sheet instanceof HTMLDialogElement && sheet.matches(".ib-filter-more")) sheet.open ? moveIn() : moveBack();
      // A multi-select's list closing applies what was ticked in it, if anything was.
      const list = sheet instanceof HTMLElement && !sheet.matches(":popover-open") ? sheet.querySelector<HTMLElement>("[data-ib-apply-on-close][data-ib-changed]") : null;
      if (list && this.live && !this.waits(list)) {
        delete list.dataset.ibChanged;
        this.apply(false);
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
    const ops = [...form.querySelectorAll<HTMLInputElement>("input[type=hidden][data-ib-op-for]")];
    const carried = new Set(
      [...form.querySelectorAll<HTMLInputElement>("input[type=hidden][name]:not([data-ib-op-for])")].map((input) => input.name)
    );
    const names = new Set(
      [...form.elements]
        .filter((el): el is HTMLInputElement => "name" in el && !!(el as HTMLInputElement).name && (el as HTMLInputElement).type !== "hidden")
        .map((el) => el.name)
        .concat(ops.map((op) => op.name))
    );
    const valued = (key: string) => [...data].some(([k, v]) => (k === key || k === `${key}-to`) && typeof v === "string" && v !== "");
    const unsent = new Set(ops.filter((op) => !valued(op.dataset.ibOpFor!)).map((op) => op.name));

    const url = new URL(location.href);
    for (const name of names) url.searchParams.delete(name);
    for (const [key, value] of data) {
      if ((carried.has(key) && !names.has(key)) || unsent.has(key)) continue;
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
