/**
 * FormErrors' messages, in the order their fields are on the page. The server lists fields as they
 * render, and one inside a layout component (a Grid) renders after a later one outside it. The
 * list and the sentences that describe the group are moved the same way, before the next paint and
 * again when the messages change. Messages with no field on the page keep their places.
 */
import { defineElement, IzzyElement } from "../izzy-element";

class FormErrorsElement extends IzzyElement {
  protected setup(signal: AbortSignal): void {
    const observer = new MutationObserver(() => {
      this.#sort();
      observer.takeRecords();
    });
    this.#sort();
    observer.observe(this, { childList: true, subtree: true, characterData: true, attributes: true, attributeFilter: ["href"] });
    signal.addEventListener("abort", () => observer.disconnect());
  }

  #sort(): void {
    const list = this.querySelector("ul");
    const sentences = this.querySelector(":scope > [hidden]");
    if (!list || !sentences || list.children.length !== sentences.children.length) return;
    const lines = [...list.children].map((line, i) => {
      const id = line.querySelector<HTMLAnchorElement>("a.ib-form-errors-link")?.hash.slice(1);
      return { line, sentence: sentences.children[i], field: id ? document.getElementById(decodeURIComponent(id)) : null };
    });
    const sorted = lines
      .filter((l) => l.field)
      .sort((a, b) => (a.field === b.field ? 0 : a.field!.compareDocumentPosition(b.field!) & Node.DOCUMENT_POSITION_FOLLOWING ? -1 : 1));
    const placed = lines.map((l) => (l.field ? sorted.shift()! : l));
    if (placed.every((l, i) => l === lines[i])) return;
    list.append(...placed.map((l) => l.line));
    sentences.append(...placed.map((l) => l.sentence));
  }
}

defineElement("ib-form-errors", FormErrorsElement);
