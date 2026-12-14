/**
 * Stacked actions read in the order they're drawn. Below its StackBelow width a FormActions or DialogFooter whose
 * main action is written last (an end-packed row: Cancel, Save) stacks it on top. CSS alone (column-reverse) would
 * draw it there while Tab and a screen reader still reach Cancel first, so this moves the buttons themselves, as
 * WCAG's C27 has it, and puts them back when the row returns. Without script, column-reverse still draws it on top.
 *
 * Blazor keeps its own list of what it drew and goes on updating moved buttons, but it places a new one next to
 * its neighbor in that list, so after it adds one the stack is sorted again: each button moves with the comment
 * that marks its component, so a new button lands just before the one that follows it in the written order, and
 * that is where it goes. An enhanced navigation that replaces the footer drops the flag, and the order starts over.
 */
const BOX = ":is(.ib-form-actions, .ib-dialog-footer)[class*='ib-actions-stack-']:not(.ib-actions-stack-first)";
const FLIP = "data-ib-flipped";

/** A box's elements in the written order, each with the comments and text before it. */
const written = new WeakMap<Element, Node[][]>();
let watch: MutationObserver;

/** The box's elements as they stand, each with the comments and text before it (a component's marker). */
function units(box: Element): Node[][] {
  const out: Node[][] = [];
  let run: Node[] = [];
  for (const node of box.childNodes) {
    run.push(node);
    if (node instanceof Element) {
      out.push(run);
      run = [];
    }
  }
  return out;
}

/** Puts the box's elements in this order. Nothing moves when they're in it already, and a moved button that had
 * focus gets it back: a node taken out of the page loses focus, which would drop it out of a modal. */
function place(box: Element, order: Node[][]): void {
  const now = [...box.children];
  if (order.length === now.length && order.every((unit, i) => unit.at(-1) === now[i])) return;
  const focused = document.activeElement;
  const tail = box.lastElementChild?.nextSibling ?? null;
  for (const unit of order) for (const node of unit) box.insertBefore(node, tail);
  if (focused instanceof HTMLElement && box.contains(focused) && document.activeElement !== focused) focused.focus({ preventScroll: true });
}

/** The written order after Blazor added or removed buttons in a flipped box. */
function rewrite(box: Element): Node[][] {
  const rank = new Map((written.get(box) ?? []).map((unit, i) => [unit.at(-1), i]));
  const now = units(box);
  const order = now.filter((unit) => rank.has(unit.at(-1))).sort((a, b) => rank.get(a.at(-1))! - rank.get(b.at(-1))!);
  now.forEach((unit, i) => {
    if (rank.has(unit.at(-1))) return;
    const next = now.slice(i + 1).find((later) => rank.has(later.at(-1)));
    order.splice(next ? order.indexOf(next) : order.length, 0, unit);
  });
  return order;
}

function sync(box: Element, changed = false): void {
  const stacked = getComputedStyle(box).flexDirection.startsWith("column");
  const flipped = box.hasAttribute(FLIP);
  if (!flipped) written.set(box, units(box));
  else if (changed) written.set(box, rewrite(box));
  const order = written.get(box)!;
  if (stacked) place(box, [...order].reverse());
  else if (flipped) place(box, order);
  box.toggleAttribute(FLIP, stacked);
  watch.observe(box, { childList: true, attributes: true, attributeFilter: [FLIP] });
  watch.takeRecords();
}

const syncAll = () => document.querySelectorAll(BOX).forEach((box) => sync(box));

export function installStackOrder(): void {
  if (watch) return;
  watch = new MutationObserver((records) => {
    const boxes = new Set(records.map((record) => record.target as Element));
    for (const box of boxes) sync(box, true);
  });
  new MutationObserver((records) => {
    for (const record of records)
      for (const node of record.addedNodes)
        if (node instanceof Element) for (const box of [...(node.matches(BOX) ? [node] : []), ...node.querySelectorAll(BOX)]) sync(box);
  }).observe(document.documentElement, { childList: true, subtree: true });
  let frame = 0;
  addEventListener("resize", () => {
    cancelAnimationFrame(frame);
    frame = requestAnimationFrame(syncAll);
  });
  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", syncAll, { once: true });
  else syncAll();
}
