/**
 * Dragging a bottom sheet down on a touch screen, loaded by <ib-dialog> the first time a finger presses
 * a sheet's header (not an element). The sheet follows the finger; let go past a quarter of its height,
 * or with a flick down, and it closes, otherwise it springs back.
 */
export function dragSheet(dialog: HTMLDialogElement, press: PointerEvent): void {
  try {
    dialog.setPointerCapture(press.pointerId);
  } catch {
    return; // The finger lifted while the code loaded.
  }
  const start = press.clientY;
  let last = start, at = press.timeStamp, speed = 0;
  const done = new AbortController();
  dialog.style.transition = "none";
  dialog.addEventListener("pointermove", (event) => {
    if (event.pointerId !== press.pointerId) return;
    speed = (event.clientY - last) / Math.max(1, event.timeStamp - at);
    last = event.clientY;
    at = event.timeStamp;
    dialog.style.translate = `0 ${Math.max(0, event.clientY - start)}px`;
  }, { signal: done.signal });
  const end = (event: PointerEvent) => {
    if (event.pointerId !== press.pointerId) return;
    done.abort();
    const moved = Math.max(0, event.clientY - start);
    // Cleared together with close(), so the sheet slides on from where the finger left it.
    dialog.style.transition = "";
    dialog.style.translate = "";
    if (event.type === "pointerup" && (moved > dialog.offsetHeight / 4 || (moved > 16 && speed > 0.5))) dialog.close();
  };
  dialog.addEventListener("pointerup", end, { signal: done.signal });
  dialog.addEventListener("pointercancel", end, { signal: done.signal });
}
