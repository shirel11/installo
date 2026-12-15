import { makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { useCallback, useEffect, useRef, useState, type KeyboardEvent, type PointerEvent, type ReactNode } from "react";
import { useT } from "../state/context";
import { space } from "../theme/tokens";

const MIN_START = 360;
const MIN_END = 260;
const STEP = 24;
const KEY = "installo.split";

const useStyles = makeStyles({
  root: { display: "flex", alignItems: "stretch", height: "100%", minHeight: 0, minWidth: 0, overflow: "hidden" },
  start: { flexGrow: 1, flexShrink: 1, flexBasis: 0, minWidth: 0, overflowY: "auto", overflowX: "hidden", padding: space.s5 },
  end: { flexGrow: 0, flexShrink: 0, minWidth: 0, overflow: "hidden", padding: space.s3, display: "flex", flexDirection: "column" },
  divider: {
    flexShrink: 0,
    width: "8px",
    cursor: "col-resize",
    touchAction: "none",
    backgroundColor: tokens.colorNeutralStroke2,
    borderInlineWidth: "3px",
    borderInlineStyle: "solid",
    borderInlineColor: tokens.colorNeutralBackground1,
    ":hover": { backgroundColor: tokens.colorNeutralStroke1Hover },
    ":focus-visible": { backgroundColor: tokens.colorBrandStroke1 },
  },
  dragging: { backgroundColor: tokens.colorBrandStroke1 },
});

const clamp = (n: number, total: number): number => Math.max(MIN_END, Math.min(n, Math.max(MIN_END, total - MIN_START - 8)));

function readWidth(): number | undefined {
  try {
    const n = Number(window.localStorage.getItem(KEY));
    return Number.isFinite(n) && n > 0 ? n : undefined;
  } catch {
    return undefined;
  }
}

/**
 * Two panes side by side (the form and the YAML text) with a divider the user can drag or move with the arrow keys.
 * Both panes have a minimum width and scroll on their own, so the page never scrolls sideways.
 */
export function SplitView({ start, end }: { start: ReactNode; end: ReactNode }) {
  const styles = useStyles();
  const t = useT();
  const root = useRef<HTMLDivElement>(null);
  const [width, setWidth] = useState<number | undefined>(readWidth);
  const [drag, setDrag] = useState(false);
  const [total, setTotal] = useState(0);

  useEffect(() => {
    const el = root.current;
    if (!el) return;
    const measure = () => setTotal(el.clientWidth);
    measure();
    if (typeof ResizeObserver === "undefined") return;
    const ro = new ResizeObserver(measure);
    ro.observe(el);
    return () => ro.disconnect();
  }, []);

  // The YAML takes 40 percent until the user moves the divider.
  const endWidth = clamp(width ?? Math.round(total * 0.4), total);
  const save = useCallback((n: number) => {
    setWidth(n);
    try {
      window.localStorage.setItem(KEY, String(Math.round(n)));
    } catch {
      /* storage can be blocked in a webview */
    }
  }, []);

  const move = (e: PointerEvent) => {
    const el = root.current;
    if (!drag || !el) return;
    const r = el.getBoundingClientRect();
    const rtl = getComputedStyle(el).direction === "rtl";
    save(clamp(rtl ? e.clientX - r.left : r.right - e.clientX, total));
  };
  const onKey = (e: KeyboardEvent) => {
    const rtl = root.current ? getComputedStyle(root.current).direction === "rtl" : false;
    // The end pane grows when the divider moves toward the start.
    const towardStart = e.key === (rtl ? "ArrowRight" : "ArrowLeft");
    const towardEnd = e.key === (rtl ? "ArrowLeft" : "ArrowRight");
    if (!towardStart && !towardEnd && e.key !== "Home" && e.key !== "End") return;
    e.preventDefault();
    if (e.key === "Home") save(clamp(total, total));
    else if (e.key === "End") save(MIN_END);
    else save(clamp(endWidth + (towardStart ? STEP : -STEP), total));
  };

  return (
    <div className={styles.root} ref={root}>
      <div className={styles.start}>{start}</div>
      <div
        role="separator"
        aria-orientation="vertical"
        aria-label={t("split.resize")}
        aria-valuemin={MIN_END}
        aria-valuemax={Math.max(MIN_END, total - MIN_START - 8)}
        aria-valuenow={endWidth}
        tabIndex={0}
        className={mergeClasses(styles.divider, drag && styles.dragging)}
        onPointerDown={(e) => {
          e.currentTarget.setPointerCapture?.(e.pointerId);
          setDrag(true);
        }}
        onPointerMove={move}
        onPointerUp={() => setDrag(false)}
        onPointerCancel={() => setDrag(false)}
        onKeyDown={onKey}
      />
      <div className={styles.end} style={{ width: `${endWidth}px` }}>
        {end}
      </div>
    </div>
  );
}
