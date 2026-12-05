/**
 * Reads a status message that appears after the page loads: an Alert or announced Banner with
 * role="status" (info, success, neutral) and a Spinner. Screen readers read changes inside a live
 * region they already know, not one added with its text in it: Safari's VoiceOver says nothing
 * when an enhanced post or an interactive render adds a "Saved" alert, though it reads a
 * role="alert" one. So the text goes through the page's polite region (announce.ts), which is
 * there from the first load. Text that changes inside a message already on the page is left to
 * the message's own role.
 *
 * Only on the same page: a navigation that lands on another page with an info alert on it
 * doesn't read it, as a full page load doesn't.
 *
 * Only new words: an interactive component that attaches renders its prerendered messages again
 * as new elements, and the same text where it was isn't new.
 */
const STATUS = '.ib-alert[role="status"], .ib-banner-body[role="status"], .ib-spinner[role="status"]';
const DISMISS = "input.ib-alert-dismiss, input.ib-banner-dismiss";

type Say = (text: string) => void;

const said = new WeakSet<Element>();
/** Messages to read whether or not they were seen: shown again after a post. */
const queued = new Set<Element>();
/** Messages closed when their form posted: the post's answer shows them again with no DOM change. */
const closed = new Set<HTMLInputElement>();
/** The messages' words at the last look, to tell a re-render from a new message. */
let shown = new Set<string>();
/** The page as the last flush saw it (interactive navigations) and as the last enhanced load left it. */
let path = "";
let loaded = "";
let timer = 0;
let say: Say = () => {};

export function installStatusMessages(speak: Say): void {
  say = speak;
  if (document.readyState === "loading") {
    document.addEventListener("DOMContentLoaded", () => installStatusMessages(speak), { once: true });
    return;
  }
  path = loaded = location.pathname;
  // What the first load rendered isn't new: the screen reader reads it with the page.
  seeAll();

  // Any change can make one: Blazor's patch may turn an element already on the page into the message.
  new MutationObserver(() => {
    if (!timer) timer = window.setTimeout(flush, 50);
  }).observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ["role", "class"] });

  document.addEventListener(
    "submit",
    (event) => {
      if (!(event.target instanceof HTMLFormElement)) return;
      for (const input of event.target.querySelectorAll<HTMLInputElement>(DISMISS)) {
        const message = input.parentElement;
        if (input.checked && message && (message.matches(STATUS) || message.querySelector(STATUS))) closed.add(input);
      }
    },
    true
  );
}

/** After an enhanced load: reads a message in the posted form that was closed and shows again. */
export function statusMessagesArrived(): void {
  // Another page: Blazor changes the URL before the fetch, so a flush in between may have seen
  // the new path already; the page itself arrives only now.
  if (location.pathname !== loaded) {
    path = loaded = location.pathname;
    closed.clear();
    queued.clear();
    seeAll();
    return;
  }
  for (const input of closed) {
    const message = input.parentElement;
    if (input.isConnected && !input.checked && message) {
      const status = message.matches(STATUS) ? message : message.querySelector(STATUS);
      if (status) queued.add(status);
    }
  }
  closed.clear();
  if (!timer) timer = window.setTimeout(flush, 50);
}

function flush(): void {
  timer = 0;
  const before = shown;
  const fresh = [...document.querySelectorAll(STATUS)].filter(
    (message) => queued.has(message) || (!said.has(message) && !before.has(textOf(message)))
  );
  queued.clear();
  seeAll();
  // A navigation: the new page's messages are read with it.
  if (location.pathname !== path) {
    path = location.pathname;
    return;
  }
  for (const message of fresh) {
    const text = message.checkVisibility() ? textOf(message) : "";
    if (text) say(text);
  }
}

function seeAll(): void {
  shown = new Set();
  for (const message of document.querySelectorAll(STATUS)) {
    said.add(message);
    shown.add(textOf(message));
  }
}

// The message's words without its buttons ("Dismiss", actions), a space between its lines.
function textOf(message: Element): string {
  const body =
    message.querySelector(":scope > .ib-alert-body") ?? message.querySelector(":scope > .ib-banner-text") ?? message;
  return ((body as HTMLElement).innerText ?? body.textContent ?? "").replace(/\s+/g, " ").trim();
}
