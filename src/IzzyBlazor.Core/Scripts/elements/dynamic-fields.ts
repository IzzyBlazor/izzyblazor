import { IzzyElement, defineElement } from "../izzy-element";

/** A field's ShowIf, as DynamicFields writes it on the field's wrapper: all its conditions hold, or with any, one. */
interface Rule {
  any: boolean;
  conditions: Condition[];
}

/** One of a ShowIf's conditions. */
interface Condition {
  key: string;
  op: "Is" | "IsNot" | "MoreThan" | "LessThan" | "IsSet" | "IsNotSet";
  value: string | null;
  type: string | null;
}

/**
 * <ib-dynamic-fields> shows and hides DynamicFields' fields that have a ShowIf as the answers they
 * depend on change, on a static page: a wrapper whose condition doesn't hold is hidden and disabled,
 * so its field is neither read nor posted, as the server drew it. The server checks the same
 * conditions on the posted answers. On an interactive page Blazor draws the fields that show, and it
 * does nothing.
 */
class DynamicFields extends IzzyElement {
  protected setup(signal: AbortSignal): void {
    if (this.dataset.ibInteractive !== undefined) return;
    const update = (): void => this.update();
    this.addEventListener("input", update, { signal });
    this.addEventListener("change", update, { signal });
    update();
  }

  private update(): void {
    const whens = [...this.querySelectorAll<HTMLFieldSetElement>("fieldset.ib-dynamic-when[data-ib-show-if]")].filter(
      (when) => when.closest("ib-dynamic-fields") === this,
    );
    // A condition can name a field that has one of its own: settle until nothing changes.
    for (let pass = 0; pass <= whens.length; pass++) {
      let changed = false;
      for (const when of whens) {
        const rule = JSON.parse(when.dataset.ibShowIf!) as Rule;
        const one = (condition: Condition): boolean => holds(condition, this.answer(condition.key));
        const shows = rule.conditions.length === 0 || (rule.any ? rule.conditions.some(one) : rule.conditions.every(one));
        if (when.hidden !== !shows) {
          when.hidden = !shows;
          when.disabled = !shows;
          changed = true;
        }
      }
      if (!changed) break;
    }
  }

  /** A field's answer as posted values, or null when it has none or doesn't show. */
  private answer(key: string): string[] | null {
    const field = [...this.querySelectorAll<HTMLElement>(".ib-dynamic-field[data-ib-key]")].find((f) => f.dataset.ibKey === key);
    if (!field || field.closest("fieldset.ib-dynamic-when[hidden]")) return null;
    const values = [...field.querySelectorAll<HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement>("[name]")]
      .filter((control) => !(control instanceof HTMLInputElement && (control.type === "checkbox" || control.type === "radio")) || control.checked)
      .flatMap((control) => (control instanceof HTMLSelectElement ? [...control.selectedOptions].map((o) => o.value) : [control.value]))
      .map((value) => value.trim())
      .filter((value) => value !== "");
    return values.length > 0 ? values : null;
  }
}

/** Whether a condition holds for an answer, as DynamicAnswers.Shows decides on the server. */
function holds(condition: Condition, answer: string[] | null): boolean {
  if (condition.op === "IsSet" || condition.op === "IsNotSet") return (answer !== null) === (condition.op === "IsSet");
  // The server writes the value in one form for the field's type (1000, 2027-01-05, 09:30, true), or null when it
  // doesn't fit, which never holds there either.
  if (condition.value === null || condition.value === undefined) return false;
  if (answer === null) return condition.op === "IsNot";
  const value = condition.value;
  if (condition.type === "MultipleChoice") {
    const has = answer.includes(value);
    return condition.op === "Is" ? has : condition.op === "IsNot" ? !has : false;
  }

  const order = compare(condition.type, answer[0], value);
  switch (condition.op) {
    case "Is":
      return order === 0;
    case "IsNot":
      return order !== 0;
    case "MoreThan":
      return order !== null && order > 0;
    case "LessThan":
      return order !== null && order < 0;
  }
  return false;
}

/** How an answer compares with a condition's value: negative, zero or positive; null when they can't be compared. */
function compare(type: string | null, answer: string, value: string): number | null {
  switch (type) {
    case "Number":
    case "Money": {
      const a = Number(answer);
      const b = Number(value);
      return Number.isNaN(a) || Number.isNaN(b) ? null : Math.sign(a - b);
    }
    case "Date":
    case "Time":
      // yyyy-MM-dd and HH:mm sort as text; a time's seconds don't count.
      return Math.sign(answer.slice(0, type === "Time" ? 5 : 10).localeCompare(value));
    case "YesNo":
      return answer.toLowerCase() === value ? 0 : 1;
    case "DateRange":
    case "Files":
      return null;
    default: {
      const text = answer.trim();
      return text === value ? 0 : text < value ? -1 : 1;
    }
  }
}

defineElement("ib-dynamic-fields", DynamicFields);
