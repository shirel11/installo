// Dragging in the footer of the replica: a footer button moves along the footer and between its two sides, and a new button
// comes from the toolbox. The footer is measured on the DOM; everything else is plain arithmetic.
import { tokens } from "@fluentui/react-components";
import type { ButtonItem } from "../screens/experience/buttons";

export type Side = "start" | "end";

export interface FooterDrop {
  /** Index of the list the button ends up at (the dragged one taken out first, when there is one). */
  index: number;
  side: Side;
  /** Client x of the insertion line. */
  x: number;
}

const attr = (e: HTMLElement) => e.getAttribute("data-button-path") ?? "";

/**
 * Where a button dropped at `clientX` lands. The footer has two sides: the start side (the left in English) takes the custom buttons set to `start`
 * and the end side the rest, each side in list order. The pointer in the first half of the footer chooses the start side, unless `side` says which one.
 * `exclude` is the key of the button being dragged.
 */
export function footerDropAt(footer: HTMLElement, items: readonly ButtonItem[], rtl: boolean, clientX: number, exclude?: string, side?: Side): FooterDrop {
  const fr = footer.getBoundingClientRect();
  const zoom = fr.width / (footer.offsetWidth || fr.width) || 1;
  const els = Array.from(footer.querySelectorAll<HTMLElement>("[data-button-path]")).filter((e) => attr(e) !== exclude);
  const sideOf = (e: HTMLElement): Side => {
    const it = items.find((x) => x.key === attr(e));
    return it && !it.std && it.side === "start" ? "start" : "end";
  };
  const mid = (e: HTMLElement) => {
    const r = e.getBoundingClientRect();
    return (r.left + r.right) / 2;
  };
  const centre = (fr.left + fr.right) / 2;
  const startHalf = rtl ? clientX > centre : clientX < centre;
  const chosen: Side = side ?? (startHalf ? "start" : "end");
  const mine = els.filter((e) => sideOf(e) === chosen);
  const before = mine.filter((e) => (rtl ? mid(e) > clientX : mid(e) < clientX));
  const ref = before[before.length - 1];
  const next = mine[before.length];
  let index: number;
  if (ref) index = els.indexOf(ref) + 1;
  else if (mine[0]) index = els.indexOf(mine[0]);
  else index = chosen === "start" ? 0 : els.length;
  let x: number;
  if (!rtl) x = ref ? ref.getBoundingClientRect().right + 4 * zoom : next ? next.getBoundingClientRect().left - 6 * zoom : chosen === "start" ? fr.left + 24 * zoom : fr.right - 24 * zoom;
  else x = ref ? ref.getBoundingClientRect().left - 6 * zoom : next ? next.getBoundingClientRect().right + 4 * zoom : chosen === "start" ? fr.right - 24 * zoom : fr.left + 24 * zoom;
  return { index, side: chosen, x };
}

/** The thin insertion line drawn inside the footer while a button is dragged. */
export function footerLine(footer: HTMLElement): { move(x: number): void; remove(): void } {
  const line = document.createElement("div");
  line.setAttribute("data-footer-drop", "");
  Object.assign(line.style, { position: "absolute", top: "8px", width: "2px", height: "46px", background: tokens.colorBrandBackground, borderRadius: "1px", pointerEvents: "none", zIndex: "5" });
  footer.appendChild(line);
  return {
    move(x) {
      const fr = footer.getBoundingClientRect();
      const zoom = fr.width / (footer.offsetWidth || fr.width) || 1;
      line.style.left = `${(x - fr.left) / zoom}px`;
    },
    remove: () => line.remove(),
  };
}

// The click that ends a drag on the same element is swallowed. A drag that ends elsewhere makes no click, so the guard is dropped at once instead of eating the next real click.
export const swallowNextClick = () => {
  const stop = (c: Event) => c.stopPropagation();
  window.addEventListener("click", stop, { capture: true, once: true });
  setTimeout(() => window.removeEventListener("click", stop, { capture: true }), 0);
};

/**
 * Starts the drag of a new button from the toolbox. A press that does not move is a click (left to the button). While the pointer is over the footer a line
 * shows where the button would go; a drop there calls `onDrop`, a drop anywhere else `onMiss`.
 */
export function startToolButtonDrag(
  e: { button: number; clientX: number; clientY: number },
  o: { label: string; rtl: boolean; items: () => readonly ButtonItem[]; onDrop(drop: FooterDrop): void; onMiss(): void },
): void {
  if (e.button !== 0) return;
  const start = { x: e.clientX, y: e.clientY };
  let started = false;
  let ghost: HTMLElement | undefined;
  let line: ReturnType<typeof footerLine> | undefined;
  let lineFooter: HTMLElement | undefined;
  let drop: FooterDrop | undefined;
  const footerAt = (x: number, y: number): HTMLElement | undefined => {
    const f = document.querySelector<HTMLElement>("[data-designer-stage] [data-replica-footer]");
    if (!f) return undefined;
    const r = f.getBoundingClientRect();
    return x >= r.left && x <= r.right && y >= r.top - 8 && y <= r.bottom + 8 ? f : undefined;
  };
  const move = (ev: PointerEvent) => {
    if (!started) {
      if (Math.hypot(ev.clientX - start.x, ev.clientY - start.y) < 4) return;
      started = true;
      ghost = document.createElement("div");
      ghost.setAttribute("data-drag-ghost", "");
      ghost.textContent = o.label;
      Object.assign(ghost.style, { position: "fixed", zIndex: "1000", pointerEvents: "none", padding: "4px 10px", borderRadius: "4px", background: tokens.colorBrandBackground, color: tokens.colorNeutralForegroundOnBrand, fontSize: "12px", opacity: "0.85" });
      document.body.appendChild(ghost);
    }
    if (ghost) {
      ghost.style.left = `${ev.clientX + 12}px`;
      ghost.style.top = `${ev.clientY + 12}px`;
    }
    const footer = footerAt(ev.clientX, ev.clientY);
    if (!footer) {
      line?.remove();
      line = undefined;
      lineFooter = undefined;
      drop = undefined;
      return;
    }
    if (lineFooter !== footer) {
      line?.remove();
      line = footerLine(footer);
      lineFooter = footer;
    }
    drop = footerDropAt(footer, o.items(), o.rtl, ev.clientX);
    line!.move(drop.x);
  };
  const end = () => {
    window.removeEventListener("pointermove", move);
    window.removeEventListener("pointerup", up);
    window.removeEventListener("pointercancel", end);
    ghost?.remove();
    line?.remove();
  };
  const up = () => {
    const d = drop;
    end();
    if (!started) return;
    swallowNextClick();
    if (d) o.onDrop(d);
    else o.onMiss();
  };
  window.addEventListener("pointermove", move);
  window.addEventListener("pointerup", up);
  window.addEventListener("pointercancel", end);
}
