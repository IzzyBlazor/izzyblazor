import { IzzyElement, defineElement } from "../izzy-element";

/** A field and the conditions its answer must meet, as ShowRule.cs writes them. */
interface Test {
  name: string;
  kind: "Text" | "Number" | "Date" | "DateTime" | "Time" | "Bool" | "Offset" | "Range";
  conditions: { op: "in" | "not" | "more" | "less" | "set" | "unset"; values: string[] }[];
}

type Control = HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement;

const handled = new WeakSet<Event>();

/**
 * <ib-show-if> shows and hides part of a form as the answers it depends on change, on a static page: the fieldset in
 * it is hidden and disabled while no test holds, so its fields are neither read nor posted, as the server drew it.
 * The server decides the same way (ShowRule.cs) on the post. On an interactive page Blazor does it, and there's no rule.
 */
class ShowIf extends IzzyElement {
  protected setup(signal: AbortSignal): void {
    const form = this.closest("form");
    if (!form || this.dataset.ibRule === undefined) return;
    // The form's first one to hear an event settles them all.
    const changed = (event: Event): void => {
      if (handled.has(event)) return;
      handled.add(event);
      if (event.type === "reset") setTimeout(() => update(form));
      else update(form);
    };
    for (const type of ["input", "change", "reset"]) form.addEventListener(type, changed, { signal });
    update(form);
  }
}

function update(form: HTMLFormElement): void {
  const parts = [...form.querySelectorAll<HTMLElement>("ib-show-if[data-ib-rule]")];
  // One can depend on a field in another: settle until nothing changes.
  for (let pass = 0; pass <= parts.length; pass++) {
    let changed = false;
    for (const part of parts) {
      const body = part.querySelector<HTMLFieldSetElement>(":scope > fieldset");
      const tests = JSON.parse(part.dataset.ibRule!) as Test[];
      const results = tests.map((test) => holds(form, test));
      // A field that isn't on the page: the server's answer stands.
      if (!body || results.includes(null)) continue;
      const shows = results.includes(true);
      if (body.hidden === shows) {
        body.hidden = body.disabled = !shows;
        changed = true;
      }
    }
    if (!changed) break;
  }
}

function holds(form: HTMLFormElement, test: Test): boolean | null {
  const controls = [...form.elements].filter((c): c is Control => "name" in c && "value" in c && (c.name === test.name || (test.kind === "Range" && String(c.name).startsWith(`${test.name}.`))));
  if (controls.length === 0) return null;
  const answers = read(controls.filter((c) => !c.closest("fieldset.ib-show-if[hidden]")), test.kind);
  return test.conditions.every(({ op, values }) => {
    switch (op) {
      case "in":
        return answers.some((a) => values.includes(a));
      case "not":
        return !answers.some((a) => values.includes(a));
      case "more":
        return answers.length > 0 && compare(test.kind, answers[0], values[0]) > 0;
      case "less":
        return answers.length > 0 && compare(test.kind, answers[0], values[0]) < 0;
      case "set":
        return answers.length > 0;
      case "unset":
        return answers.length === 0;
    }
  });
}

/** The controls' answers, each in the form ShowTest.Text writes for the field's type. */
function read(controls: Control[], kind: Test["kind"]): string[] {
  const values = controls
    .filter((c) => !(c instanceof HTMLInputElement && (c.type === "checkbox" || c.type === "radio")) || c.checked)
    .flatMap((c) => (c instanceof HTMLSelectElement ? [...c.selectedOptions].map((o) => o.value) : [c.value]))
    .map((value) => value.trim())
    .filter((value) => value !== "");
  switch (kind) {
    case "Bool": {
      // A checkbox posts "true" beside a hidden "false", and an unticked one is an answer: false.
      const bools = values.map((v) => v.toLowerCase());
      if (bools.includes("true")) return ["true"];
      return bools.length > 0 || controls.some((c) => c.type === "checkbox") ? ["false"] : [];
    }
    case "Number":
      return values.map(Number).filter((n) => !Number.isNaN(n)).map(String);
    case "Date":
      // A month field's value is 2027-01: its first day, as it binds.
      return values.map((v) => (v + "0000-01-01".slice(v.length)).slice(0, 10));
    case "DateTime":
      return values.map((v) => (v + "0000-01-01T00:00:00".slice(v.length)).slice(0, 19));
    case "Time":
      return values.map((v) => v.slice(0, 5));
    default:
      return values;
  }
}

function compare(kind: Test["kind"], a: string, b: string): number {
  return kind === "Number" ? Number(a) - Number(b) : a < b ? -1 : a > b ? 1 : 0;
}

defineElement("ib-show-if", ShowIf);
