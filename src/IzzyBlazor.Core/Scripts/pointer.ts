/**
 * Whether a pointer hovers: a mouse does, and so does a pen on a device whose main pointer hovers (a
 * Windows tablet with a mouse). A finger doesn't, nor a pen on an iPad, whose pointerleave follows the tap
 * at once, so hover-opened panels would close under it. Hover-to-open and hover-to-pause ask this; drags
 * and long presses ask only whether it's a finger.
 */
export const hovers = (event: PointerEvent): boolean =>
  event.pointerType === "mouse" || (event.pointerType === "pen" && matchMedia("(hover: hover)").matches);
