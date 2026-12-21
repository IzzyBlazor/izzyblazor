import { setDisclosure } from "./toggle";
/**
 * Opens any NavGroup that contains the current page, so the active link is visible.
 * Runs on load and after every enhanced navigation. NavGroup can also open itself on the
 * server through its ActivePrefix parameter, which covers the no-JavaScript case.
 */
export function openActiveNavGroups(root: ParentNode = document): void {
  root.querySelectorAll<HTMLElement>(".ib-nav-group").forEach((group) => {
    const trigger = group.querySelector<HTMLElement>(':scope > [aria-expanded="false"]');
    if (trigger && group.querySelector('[aria-current="page"]')) setDisclosure(trigger, true, false);
  });
}

/**
 * Since .NET 10, Blazor's enhanced navigation scrolls to the top as soon as a link to another page
 * is followed, before that page arrives, so the old page shows from its top until then
 * (dotnet/aspnetcore#64015). Its handler is on the document: after it, this puts the place back,
 * and keepPlaceArrived() goes to the top once the new page is patched in. Once Blazor scrolls
 * after the patch instead, neither does anything.
 */
let from: { path: string; y: number } | null = null;
let leaving = false;

export function installKeepPlace(): void {
  document.addEventListener(
    "click",
    (event) => {
      from = { path: location.pathname, y: window.scrollY };
      // A link on this page to an element it's inside, such as a chart's drill-down and its
      // breadcrumb: the #fragment brings a full load back to the chart; followed here, the page
      // stays where it is rather than putting the chart at the top. Before Blazor reads the link.
      const a = (event.target as Element).closest?.<HTMLAnchorElement>("a[href*='#']");
      if (a?.pathname === location.pathname && document.getElementById(decodeURIComponent(a.hash.slice(1)))?.contains(a)) a.hash = "";
    },
    true
  );
  window.addEventListener("click", (event) => {
    // Only Blazor's own scroll as it followed the link: the interactive router scrolls after it
    // renders, and a link a script handled leaves the address alone.
    if (!from || !event.defaultPrevented || location.pathname === from.path || window.scrollY === from.y) return;
    window.scrollTo(0, from.y);
    leaving = true;
  });
  window.addEventListener("popstate", () => {
    leaving = false;
  });
}

export function keepPlaceArrived(): void {
  if (!leaving) return;
  leaving = false;
  // A link to a #fragment: Blazor has scrolled to it.
  const id = location.hash && decodeURIComponent(location.hash.slice(1));
  if (!id || !document.getElementById(id)) window.scrollTo(0, 0);
}

/**
 * After enhanced navigation to a #fragment Blazor scrolls to it at once, but a component's own
 * stylesheet (a <link> in the page, such as CheckboxGrid's) can still be loading: the page is shorter
 * or laid out differently, and when it arrives the target moves. Once it has, and Blazor has
 * scrolled, this scrolls to the target again, unless the reader has moved the page themselves.
 */
export function refindFragment(): void {
  const target = location.hash && document.getElementById(decodeURIComponent(location.hash.slice(1)));
  const pending = [...document.querySelectorAll<HTMLLinkElement>('link[rel="stylesheet"]')].filter((link) => !link.sheet && !link.disabled);
  if (!target || !pending.length) return;
  let moved = false;
  const move = () => (moved = true);
  const inputs = ["wheel", "touchmove", "keydown", "pointerdown"];
  inputs.forEach((name) => addEventListener(name, move, { once: true, passive: true }));
  const once = (on: EventTarget, ...names: string[]) =>
    new Promise((done) => names.forEach((name) => on.addEventListener(name, done, { once: true })));
  // Blazor scrolls just after this event: its scroll, or a moment without one.
  const scrolled = Promise.race([once(window, "scroll"), new Promise((done) => setTimeout(done, 150))]);
  // A link that failed before this ran fires neither again: give up on it after a few seconds.
  const loaded = Promise.race([Promise.all(pending.map((link) => once(link, "load", "error"))), new Promise((done) => setTimeout(done, 3000))]);
  Promise.all([loaded, scrolled]).then(() => {
    inputs.forEach((name) => removeEventListener(name, move));
    if (!moved && target.isConnected) target.scrollIntoView();
  });
}
