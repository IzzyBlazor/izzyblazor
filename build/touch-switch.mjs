// The touch switch: data-ib-touch="on|off" on <html>, or IzzyTheme's TouchSizes (a
// <meta name="ib-touch">), forces the touch sizes on or turns them off, whatever the pointer.
//
// The stylesheets write touch sizes once, under @media (pointer: coarse), alone or with a width
// ("(width < 40rem) and (pointer: coarse)"). This rewrites each built sheet:
// - every rule in such a block applies only where the switch isn't "off";
// - a copy of the block follows it with the pointer test taken out (keeping any width), for where
//   the switch is "on".
// Each added condition is in :where(), so no rule's specificity changes, and the copy sits right
// after the original, so the cascade order is the same. Queries that negate the pointer or list it
// with another condition ("not (pointer: coarse)", "(pointer: coarse), (scripting: none)") are about
// what a touch screen does, not its sizes, and stay as they are, as the scripts' checks do.

const has = (value) => `:has(> head > meta[name="ib-touch"][content="${value}"])`;
const OFF = `[data-ib-touch="off"], :not([data-ib-touch])${has("off")}`;
const ON = `[data-ib-touch="on"], :not([data-ib-touch])${has("on")}`;
const NOT_OFF = `:where(:not(${OFF}))`;
const IS_ON = `:where(${ON})`;

const POINTER = /\(\s*pointer\s*:\s*coarse\s*\)/;

/** Splits CSS text into top-level items: { prelude, body } for blocks, { text } for the rest. */
function items(css) {
  const out = [];
  let i = 0;
  let start = 0;
  while (i < css.length) {
    const c = css[i];
    if (c === "/" && css[i + 1] === "*") {
      const end = css.indexOf("*/", i + 2);
      i = end < 0 ? css.length : end + 2;
    } else if (c === '"' || c === "'") {
      i = skipString(css, i);
    } else if (c === ";") {
      out.push({ text: css.slice(start, i + 1) });
      start = ++i;
    } else if (c === "{") {
      const close = matching(css, i);
      out.push({ prelude: css.slice(start, i), body: css.slice(i + 1, close) });
      start = i = close + 1;
    } else {
      i++;
    }
  }
  if (start < css.length) out.push({ text: css.slice(start) });
  return out;
}

function skipString(css, i) {
  const quote = css[i++];
  while (i < css.length && css[i] !== quote) i += css[i] === "\\" ? 2 : 1;
  return i + 1;
}

function matching(css, open) {
  let depth = 0;
  for (let i = open; i < css.length; i++) {
    const c = css[i];
    if (c === "/" && css[i + 1] === "*") { i = css.indexOf("*/", i + 2) + 1; continue; }
    if (c === '"' || c === "'") { i = skipString(css, i) - 1; continue; }
    if (c === "{") depth++;
    else if (c === "}" && --depth === 0) return i;
  }
  throw new Error("touch-switch: unbalanced braces");
}

/** A prelude without its comments (a debug build heads each file with its path). */
const bare = (prelude) => prelude.replace(/\/\*[\s\S]*?\*\//g, "").trim();

/** Splits a selector list at its top-level commas. */
function selectors(list) {
  const parts = [];
  let depth = 0;
  let start = 0;
  for (let i = 0; i < list.length; i++) {
    const c = list[i];
    if (c === "(" || c === "[") depth++;
    else if (c === ")" || c === "]") depth--;
    else if (c === "," && depth === 0) { parts.push(list.slice(start, i)); start = i + 1; }
  }
  parts.push(list.slice(start));
  return parts.map((s) => s.trim()).filter(Boolean);
}

/** Puts the switch's condition on the root: on a leading :root, or as an ancestor. */
function scope(selector, condition) {
  if (selector.includes("&")) throw new Error(`touch-switch: nested selector "${selector}"`);
  return selector.startsWith(":root")
    ? `:root${condition}${selector.slice(5)}`
    : `:where(:root${condition}) ${selector}`;
}

/** Every rule in a block, scoped to the condition; at-rules inside are followed into. */
function scoped(css, condition) {
  return items(css).map((item) => {
    if (item.text !== undefined) return item.text;
    const prelude = bare(item.prelude);
    if (prelude.startsWith("@")) return `${item.prelude}{${scoped(item.body, condition)}}`;
    // Keyframe stops and the like have no selectors to scope.
    if (/^(from|to|\d)/.test(prelude)) return `${item.prelude}{${item.body}}`;
    return `${selectors(prelude).map((s) => scope(s, condition)).join(", ")} {${item.body}}`;
  }).join("");
}

/** The media query with the pointer test taken out, or null when nothing is left. */
function withoutPointer(query) {
  const rest = query
    .replace(new RegExp(`\\s*and\\s*${POINTER.source}`), "")
    .replace(new RegExp(`${POINTER.source}\\s*and\\s*`), "")
    .replace(POINTER, "")
    .trim();
  return rest === "" ? null : rest;
}

/** Rewrites a stylesheet's touch blocks; the rest is left as it is. */
export function touchSwitch(css) {
  return items(css).map((item) => {
    if (item.text !== undefined) return item.text;
    const prelude = bare(item.prelude);
    const media = prelude.match(/^@media\s*(.*)$/s);
    if (media && POINTER.test(media[1])) {
      const query = media[1].trim();
      if (/,|\bnot\b|\bor\b/.test(query)) return `${item.prelude}{${touchSwitch(item.body)}}`;
      const original = `${item.prelude}{${scoped(item.body, NOT_OFF)}}`;
      const forcedRules = scoped(item.body, IS_ON);
      const rest = withoutPointer(query);
      return original + (rest ? `@media ${rest}{${forcedRules}}` : forcedRules);
    }
    if (prelude.startsWith("@")) return `${item.prelude}{${touchSwitch(item.body)}}`;
    return `${item.prelude}{${item.body}}`;
  }).join("");
}
