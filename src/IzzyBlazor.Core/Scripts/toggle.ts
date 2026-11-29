/**
 * Reports open and close changes as a bubbling `ibtoggle` event with `{ id, open, seq }`, which
 * Blazor binds as @onibtoggle on interactive pages so `@bind-Open` follows the browser.
 *
 * On interactive pages C# renders the state it wants as data-open, and the script opens or closes
 * to match (sync). Both sides count: `seq` numbers each change reported for an element, and C#
 * renders the last it has handled as data-ib-seq. A render whose count is behind left before the
 * user's latest change, so it's ignored (it would undo it); one that has caught up is applied.
 * What sync applies isn't reported back: the server asked for it.
 *
 * Disclosures (AccordionItem, Collapsible, NavGroup) are a button.ib-disclosure-trigger with
 * aria-expanded and aria-controls naming a panel with hidden="until-found": a click here opens
 * or closes it, and find in page opens it (beforematch). Not <details>: Safari's VoiceOver says
 * nothing when one opens or closes, and ARIA in HTML doesn't allow aria-expanded on its summary.
 * The native `toggle` event doesn't bubble, so one capturing listener on the document covers
 * every [popover].ib-pop outside <ib-popover>. Dialogs and <ib-popover> panels report their own
 * changes (see elements/dialog.ts).
 */
export interface ToggleDetail {
  id: string;
  open: boolean;
  seq: number;
}

// How many changes have been reported for each element.
const reported = new WeakMap<HTMLElement, number>();

export function emitToggle(element: HTMLElement, open: boolean): void {
  const seq = (reported.get(element) ?? 0) + 1;
  reported.set(element, seq);
  element.dispatchEvent(new CustomEvent<ToggleDetail>("ibtoggle", { bubbles: true, detail: { id: element.id, open, seq } }));
}

/**
 * Whether the server's render on `root` (its data-open) is from before the latest change
 * reported for `element`. Only on interactive pages, where a server answers. A change the server
 * never got (the circuit was down) leaves it behind until the user's next one for that element,
 * which C# counts from: until then, its renders for it are ignored.
 */
export function isBehind(root: HTMLElement, element: HTMLElement): boolean {
  if (!root.hasAttribute("data-ib-interactive")) return false;
  return Number(root.getAttribute("data-ib-seq") ?? 0) < (reported.get(element) ?? 0);
}

const TRIGGER = ".ib-disclosure-trigger";
// Disclosures on interactive pages: C# renders data-open, and the script owns aria-expanded and
// hidden, which C# renders once and never patches.
const DISCLOSURE = ".ib-disclosure[data-ib-interactive]";

const triggerOf = (root: Element) => root.querySelector<HTMLElement>(`:scope > ${TRIGGER}`);

/**
 * Opens or closes the disclosure `trigger` controls. Reports it from the component's root
 * (.ib-disclosure, which has the id C# checks) unless the server asked for it; opening one of a
 * named group (an exclusive Accordion) closes the others and reports them.
 */
export function setDisclosure(trigger: HTMLElement, open: boolean, report = true): void {
  const panel = document.getElementById(trigger.getAttribute("aria-controls") ?? "");
  if (!panel || (trigger.getAttribute("aria-expanded") === "true") === open) return;
  trigger.setAttribute("aria-expanded", String(open));
  if (open) panel.removeAttribute("hidden");
  else panel.setAttribute("hidden", "until-found");
  const root = trigger.parentElement;
  // Only a component's own root has an id (ChartTools' data table has none and reports nothing).
  if (!root?.classList.contains("ib-disclosure") || !root.id) return;
  if (report) emitToggle(root, open);
  const name = root.getAttribute("data-ib-name");
  if (!open || !name) return;
  document.querySelectorAll(`.ib-disclosure[data-ib-name="${CSS.escape(name)}"]`).forEach((other) => {
    const t = other !== root && triggerOf(other);
    if (t) setDisclosure(t, false);
  });
}

function syncDisclosure(root: HTMLElement): void {
  const trigger = triggerOf(root);
  if (trigger && !isBehind(root, root)) setDisclosure(trigger, root.hasAttribute("data-open"), false);
}

function syncDisclosuresIn(node: Node): void {
  if (!(node instanceof Element)) return;
  if (node.matches(DISCLOSURE)) syncDisclosure(node as HTMLElement);
  if (node.firstElementChild) node.querySelectorAll<HTMLElement>(DISCLOSURE).forEach(syncDisclosure);
}

let installed = false;

export function installToggleBridge(): void {
  if (installed) return;
  installed = true;

  document.addEventListener("click", (event) => {
    const trigger = !event.defaultPrevented && (event.target as Element | null)?.closest?.<HTMLElement>(TRIGGER);
    if (trigger) setDisclosure(trigger, trigger.getAttribute("aria-expanded") !== "true");
  });
  // Find in page reveals a hidden="until-found" panel: open it properly.
  document.addEventListener(
    "beforematch",
    (event) => {
      const id = (event.target as Element).id;
      const trigger = id && document.querySelector<HTMLElement>(`${TRIGGER}[aria-controls="${CSS.escape(id)}"]`);
      if (trigger) setDisclosure(trigger, true);
    },
    true
  );

  document.addEventListener(
    "toggle",
    (event) => {
      const target = event.target;
      if (target instanceof HTMLElement && target.classList.contains("ib-pop") && target.parentElement?.localName !== "ib-popover") {
        emitToggle(target, (event as Event & { newState?: string }).newState === "open");
      }
    },
    true
  );

  // Interactive Disclosures follow data-open and data-ib-seq, and open as rendered when they arrive.
  // Blazor inserts each element and then its children, so the batch holds every one: look inside
  // only those whose parent isn't in it as well.
  new MutationObserver((records) => {
    const added = new Set<Node>();
    for (const record of records) record.addedNodes.forEach((node) => added.add(node));
    for (const node of added) if (!node.parentNode || !added.has(node.parentNode)) syncDisclosuresIn(node);
    for (const record of records) if (record.type === "attributes") syncDisclosuresIn(record.target);
  }).observe(document.documentElement, { subtree: true, childList: true, attributes: true, attributeFilter: ["data-open", "data-ib-seq"] });
  syncDisclosuresIn(document.documentElement);
}
