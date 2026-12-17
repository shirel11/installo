import { makeStyles, tokens } from "@fluentui/react-components";
import { useRef, type KeyboardEvent, type PointerEvent } from "react";

const useStyles = makeStyles({
  // The handle takes the place of the gap between two panes: a wide target with a thin line that shows on hover, focus and while dragging.
  handle: {
    position: "relative",
    width: "16px",
    cursor: "col-resize",
    touchAction: "none",
    outlineStyle: "none",
    "::after": {
      content: '""',
      position: "absolute",
      insetBlock: "8px",
      insetInlineStart: "7px",
      width: "2px",
      borderRadius: "1px",
      backgroundColor: "transparent",
      transitionProperty: "background-color",
      transitionDuration: "120ms",
    },
    ":hover::after": { backgroundColor: tokens.colorNeutralStroke1 },
    ":focus-visible::after": { backgroundColor: tokens.colorBrandStroke1 },
    ":active::after": { backgroundColor: tokens.colorBrandStroke1 },
    "@media (max-width: 860px)": { display: "none" },
  },
  // A folded pane cannot be resized: the handle keeps the gap only.
  idle: { width: "16px", "@media (max-width: 860px)": { display: "none" } },
});

export interface PaneResizerProps {
  /** Which pane the handle resizes: the one before it (`start`) or the one after it (`end`). */
  side: "start" | "end";
  label: string;
  width: number;
  min: number;
  max: number;
  /** The width a double click goes back to. */
  initial: number;
  enabled: boolean;
  onChange: (width: number) => void;
}

/** A vertical divider that widens or narrows a side pane of the designer: drag it, use the arrow keys, or double click to reset. */
export function PaneResizer({ side, label, width, min, max, initial, enabled, onChange }: PaneResizerProps) {
  const styles = useStyles();
  const start = useRef<{ x: number; width: number; sign: number } | null>(null);
  if (!enabled) return <div className={styles.idle} aria-hidden="true" />;
  const clamp = (n: number) => Math.round(Math.min(max, Math.max(min, n)));
  // Dragging away from the pane makes it wider; in a right-to-left layout the panes swap sides.
  const signOf = (el: Element) => (side === "start" ? 1 : -1) * (getComputedStyle(el).direction === "rtl" ? -1 : 1);

  const down = (e: PointerEvent<HTMLDivElement>) => {
    if (e.button !== 0) return;
    e.preventDefault();
    e.currentTarget.setPointerCapture(e.pointerId);
    start.current = { x: e.clientX, width, sign: signOf(e.currentTarget) };
  };
  const move = (e: PointerEvent<HTMLDivElement>) => {
    const s = start.current;
    if (s) onChange(clamp(s.width + (e.clientX - s.x) * s.sign));
  };
  const up = () => {
    start.current = null;
  };
  const key = (e: KeyboardEvent<HTMLDivElement>) => {
    const dir = e.key === "ArrowRight" ? 1 : e.key === "ArrowLeft" ? -1 : 0;
    if (dir !== 0) {
      e.preventDefault();
      e.stopPropagation();
      onChange(clamp(width + dir * signOf(e.currentTarget) * 16));
    } else if (e.key === "Home" || e.key === "End") {
      e.preventDefault();
      e.stopPropagation();
      onChange(e.key === "Home" ? min : max);
    }
  };

  return (
    <div
      className={styles.handle}
      role="separator"
      aria-orientation="vertical"
      aria-label={label}
      aria-valuenow={width}
      aria-valuemin={min}
      aria-valuemax={max}
      tabIndex={0}
      data-pane-resizer={side}
      onPointerDown={down}
      onPointerMove={move}
      onPointerUp={up}
      onPointerCancel={up}
      onDoubleClick={() => onChange(initial)}
      onKeyDown={key}
    />
  );
}
