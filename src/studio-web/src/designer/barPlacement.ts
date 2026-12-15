// Where the floating bar of the selection goes: next to the selected element, inside the canvas, never outside it (so it cannot add a scrollbar).
import { useLayoutEffect, useRef, useState, type CSSProperties, type RefObject } from "react";

export interface Box {
  l: number;
  t: number;
  w: number;
  h: number;
}

const GAP = 4;

/**
 * Position (left, top) of a bar of `bar` size for the selected `sel` box in a content area of `bounds` size. It goes above the element, flips below when
 * there is no room above, and sits inside the top of the element when there is no room either way. It starts at the inline start of the element and is shifted
 * so that it stays inside the area on both sides.
 */
export function placeBar(sel: Box, bar: { w: number; h: number }, bounds: { w: number; h: number }, rtl: boolean, prefer: "above" | "below" = "above"): { left: number; top: number } {
  const above = sel.t - bar.h - GAP;
  const below = sel.t + sel.h + GAP;
  const fitsAbove = above >= 0;
  const fitsBelow = bounds.h <= 0 || below + bar.h <= bounds.h;
  let top: number;
  if (prefer === "above") top = fitsAbove ? above : fitsBelow ? below : Math.max(0, sel.t);
  else top = fitsBelow ? below : fitsAbove ? above : Math.max(0, sel.t);
  const start = rtl ? sel.l + sel.w - bar.w : sel.l;
  const max = bounds.w > 0 ? Math.max(0, bounds.w - bar.w) : Infinity;
  return { left: Math.min(Math.max(0, start), max), top: Math.max(0, top) };
}

/** Measures the bar after it renders and returns the `style` that places it (and the ref to put on it). */
export function useBarPlacement(sel: Box, bounds: { w: number; h: number }, rtl: boolean, prefer: "above" | "below" = "above"): { ref: RefObject<HTMLDivElement | null>; style: CSSProperties } {
  const ref = useRef<HTMLDivElement>(null);
  const [size, setSize] = useState({ w: 0, h: 28 });
  useLayoutEffect(() => {
    const el = ref.current;
    if (!el) return;
    const w = el.offsetWidth;
    const h = el.offsetHeight || 28;
    setSize((o) => (o.w === w && o.h === h ? o : { w, h }));
  });
  const { left, top } = placeBar(sel, size, bounds, rtl, prefer);
  return { ref, style: { left, top } };
}
