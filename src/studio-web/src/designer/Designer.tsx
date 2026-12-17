import {
  DndContext,
  DragOverlay,
  KeyboardSensor,
  PointerSensor,
  useSensor,
  useSensors,
  type DragEndEvent,
  type DragMoveEvent,
  type DragStartEvent,
  type KeyboardCoordinateGetter,
} from "@dnd-kit/core";
import { makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { Prohibited16Regular } from "@fluentui/react-icons";
import { useCallback, useId, useRef, useState, type KeyboardEvent } from "react";
import { useT } from "../state/context";
import { findNode, type Drop, type Placement } from "../screens/experience/blocks";
import { Canvas } from "./Canvas";
import { DragContext, type DragState } from "./dragContext";
import { findDrop, listGaps, measure, type DropTarget, type Gap } from "./geometry";
import { iconOfItem, iconOfNode, useNames } from "./names";
import { PaneResizer } from "./PaneResizer";
import { PageActionsContext, Properties, type PageActions } from "./Properties";
import { Toolbox } from "./Toolbox";
import { BLOCK_ID, PALETTE_ID, type DragSource, type EditorTarget } from "./types";
import { ControllerContext, useControllerState } from "./useController";
import type { TextHistory } from "./useTextHistory";
import type { FlowView } from "./whenEval";

const useStyles = makeStyles({
  // The side panes fold into a rail, so the canvas keeps its room on a small screen (1280 wide and up works without sideways scrolling).
  root: {
    display: "grid",
    // no gap: the two resize handles between the panes are the gap
    alignItems: "stretch",
    minWidth: 0,
    // The workspace fills the height it is given: the three panes scroll inside, the page does not.
    minHeight: 0,
    height: "100%",
    gridTemplateRows: "minmax(0, 1fr)",
    "@media (max-width: 860px)": { gridTemplateColumns: "minmax(0, 1fr) !important" },
  },
  live: { position: "absolute", width: "1px", height: "1px", overflow: "hidden", clipPath: "inset(50%)", whiteSpace: "nowrap" },
  ghost: {
    display: "inline-flex",
    flexDirection: "column",
    gap: "2px",
    maxWidth: "260px",
    padding: "4px 10px",
    borderRadius: "4px",
    backgroundColor: tokens.colorBrandBackground,
    color: tokens.colorNeutralForegroundOnBrand,
    fontSize: "12px",
    opacity: 0.85,
    cursor: "grabbing",
    pointerEvents: "none",
  },
  ghostRow: { display: "flex", alignItems: "center", gap: "6px", overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" },
  ghostInvalid: { backgroundColor: tokens.colorNeutralBackground1, color: tokens.colorPaletteRedForeground1, border: `1px solid ${tokens.colorPaletteRedBorder2}`, cursor: "not-allowed" },
});

const sameTarget = (a: DropTarget | null, b: DropTarget | null) =>
  a === b || (!!a && !!b && a.container.key === b.container.key && a.index === b.index && a.invalid === b.invalid && a.noop === b.noop && a.line?.y === b.line?.y && a.zone?.top === b.zone?.top && a.zone?.bottom === b.zone?.bottom);

const placementOf = (src: DragSource): Placement => (src.type === "palette" ? { kind: src.item.kind, part: src.item.part } : { kind: src.node.kind, part: src.node.part, node: src.node });

const PANES_KEY = "installo.designer.panes";
const SIZES_KEY = "installo.designer.paneSizes";
const TOOLS = { initial: 200, min: 160, max: 360 };
const PROPS = { initial: 300, min: 260, max: 720 };
function loadSizes(): { tools: number; props: number } {
  try {
    const v = JSON.parse(localStorage.getItem(SIZES_KEY) ?? "null") as { tools?: unknown; props?: unknown } | null;
    const ok = (n: unknown, r: typeof TOOLS) => (typeof n === "number" && n >= r.min && n <= r.max ? n : r.initial);
    if (v) return { tools: ok(v.tools, TOOLS), props: ok(v.props, PROPS) };
  } catch {
    /* no saved state */
  }
  return { tools: TOOLS.initial, props: PROPS.initial };
}
const RAIL = 40;
function loadPanes(): { tools: boolean; props: boolean } {
  try {
    const v = JSON.parse(localStorage.getItem(PANES_KEY) ?? "null") as { tools?: unknown; props?: unknown } | null;
    if (v && typeof v.tools === "boolean" && typeof v.props === "boolean") return { tools: v.tools, props: v.props };
  } catch {
    /* no saved state */
  }
  // First time on a small desktop window (about 1280 wide): the toolbox starts as a rail.
  const w = typeof window === "undefined" ? 1920 : window.innerWidth;
  return { tools: !(w >= 1100 && w < 1400), props: true };
}

/** The WYSIWYG designer of one screen: toolbox, canvas with the installer replica, properties. */
export function Designer({ target, history, pageActions, notify, flowView = "install" }: { target: EditorTarget; history: TextHistory; pageActions?: PageActions; /** Shows a message with a way back (the screen strip keeps it). */ notify?: (message: string, onUndo?: () => void) => void; /** The flow the canvas previews. */ flowView?: FlowView }) {
  const t = useT();
  const styles = useStyles();
  const names = useNames();
  const stageRef = useRef<HTMLDivElement>(null);
  const ctl = useControllerState(target, history, stageRef, notify, flowView);
  const instructionsId = useId();
  const [panes, setPanes] = useState(loadPanes);
  const [sizes, setSizes] = useState(loadSizes);
  const setSize = (key: "tools" | "props", value: number) =>
    setSizes((s) => {
      const next = { ...s, [key]: value };
      try {
        localStorage.setItem(SIZES_KEY, JSON.stringify(next));
      } catch {
        /* storage can be blocked in a webview */
      }
      return next;
    });
  const setPane = (key: "tools" | "props", value: boolean) =>
    setPanes((p) => {
      const next = { ...p, [key]: value };
      try {
        localStorage.setItem(PANES_KEY, JSON.stringify(next));
      } catch {
        /* a private window keeps it in memory only */
      }
      return next;
    });
  const listeners = useRef(new Map<string, Record<string, ((e: never) => void) | undefined>>());
  const [drag, setDrag] = useState<DragState | null>(null);
  // The drag as the handlers see it (state is for drawing only).
  const cur = useRef<{ source: DragSource; target: DropTarget | null; point: { x: number; y: number } | null; keyboard: boolean } | null>(null);
  const raf = useRef(0);

  const update = (next: DropTarget | null) => {
    const c = cur.current;
    if (!c) return;
    if (sameTarget(c.target, next)) return;
    c.target = next;
    setDrag({ source: c.source, target: next });
  };
  const recompute = () => {
    const c = cur.current;
    const stage = stageRef.current;
    if (!c || !c.point || !stage) return;
    update(findDrop(ctl.model, measure(stage, ctl.model), c.point.x, c.point.y, placementOf(c.source)));
  };

  const recomputeRef = useRef(recompute);
  recomputeRef.current = recompute;

  // Scrolls the page host (and the surface) while a pointer drag is near their edges.
  const autoScroll = useCallback(() => {
    const c = cur.current;
    const stage = stageRef.current;
    if (!c || !stage) return;
    const p = c.point;
    if (p && !c.keyboard) {
      const edge = (el: HTMLElement | null): boolean => {
        if (!el) return false;
        const r = el.getBoundingClientRect();
        if (p.x < r.left || p.x > r.right || p.y < r.top - 20 || p.y > r.bottom + 20) return false;
        const zone = 36;
        const dy = p.y < r.top + zone ? -Math.ceil(((r.top + zone - p.y) / zone) * 14) : p.y > r.bottom - zone ? Math.ceil(((p.y - (r.bottom - zone)) / zone) * 14) : 0;
        if (dy === 0) return false;
        const before = el.scrollTop;
        el.scrollTop = before + dy;
        return el.scrollTop !== before;
      };
      const moved = edge(stage.querySelector<HTMLElement>("[data-replica-host]")) || edge(stage);
      if (moved) recomputeRef.current();
    }
    raf.current = requestAnimationFrame(autoScroll);
  }, [stageRef]);

  const stop = () => {
    cancelAnimationFrame(raf.current);
    cur.current = null;
    setDrag(null);
  };

  const sourceOf = (id: string): DragSource | undefined => {
    if (id.startsWith(PALETTE_ID)) {
      const item = ctl.palette.find((p) => p.id === id.slice(PALETTE_ID.length));
      return item ? { type: "palette", item } : undefined;
    }
    const node = id.startsWith(BLOCK_ID) ? findNode(ctl.model, id.slice(BLOCK_ID.length)) : undefined;
    return node ? { type: "move", node } : undefined;
  };

  const describe = (tg: DropTarget | null, src: DragSource | undefined): string => {
    if (!tg) return t("designer.drop.none");
    if (tg.invalid) return t(`designer.why.${tg.invalid}` as never);
    if (tg.noop) return t("designer.announce.over.same");
    const where = tg.container.owner ? names.blockName(tg.container.owner) : t("designer.screenLevel");
    void src;
    return t("designer.announce.over", { n: tg.index + 1, total: tg.container.nodes.length + 1, where });
  };

  const onDragStart = (e: DragStartEvent) => {
    const source = sourceOf(String(e.active.id));
    if (!source) return;
    const kb = !("clientX" in (e.activatorEvent as object));
    cur.current = { source, target: null, point: null, keyboard: kb };
    if (source.type === "move") ctl.select(source.node.key);
    setDrag({ source, target: null });
    if (kb) ctl.announce(t("designer.announce.pickedUp", { name: source.type === "palette" ? names.itemLabel(source.item) : names.blockName(source.node) }));
    history.boundary();
    if (!kb) raf.current = requestAnimationFrame(autoScroll);
  };
  const onDragMove = (e: DragMoveEvent) => {
    const c = cur.current;
    if (!c || c.keyboard) return;
    const ev = e.activatorEvent as PointerEvent;
    c.point = { x: ev.clientX + e.delta.x, y: ev.clientY + e.delta.y };
    recompute();
  };
  const onDragEnd = (_e: DragEndEvent) => {
    const c = cur.current;
    const tg = c?.target ?? null;
    const source = c?.source;
    stop();
    if (!source || !tg) {
      // Dropped over nothing that takes elements: say so instead of silently doing nothing.
      ctl.announce(source ? t("designer.drop.none") : t("designer.announce.cancelled"));
      return;
    }
    if (tg.invalid) {
      ctl.announce(t(`designer.why.${tg.invalid}` as never));
      return;
    }
    if (tg.noop) {
      ctl.announce(t("designer.announce.cancelled"));
      return;
    }
    const to: Drop = { container: tg.container.path, index: tg.index };
    if (source.type === "palette") ctl.add(source.item, to);
    else ctl.move(source.node, to);
  };
  const onDragCancel = () => {
    stop();
    ctl.announce(t("designer.announce.cancelled"));
  };

  // Keyboard drag: the arrow keys step through the places the block can go, in reading order.
  const coordinateGetter: KeyboardCoordinateGetter = (event, { currentCoordinates }) => {
    const c = cur.current;
    const stage = stageRef.current;
    if (!c || !stage || !["ArrowUp", "ArrowDown", "ArrowLeft", "ArrowRight"].includes(event.code)) return undefined;
    event.preventDefault();
    const geo = measure(stage, ctl.model);
    const gaps = listGaps(ctl.model, geo, placementOf(c.source));
    if (gaps.length === 0) return undefined;
    const from = c.point ?? currentCoordinates;
    let pick: Gap | undefined;
    if (event.code === "ArrowDown") pick = gaps.find((g) => g.point.y > from.y + 1) ?? gaps[gaps.length - 1];
    else if (event.code === "ArrowUp") pick = [...gaps].reverse().find((g) => g.point.y < from.y - 1) ?? gaps[0];
    else {
      const right = event.code === "ArrowRight";
      pick = gaps
        .filter((g) => Math.abs(g.point.y - from.y) < 60 && (right ? g.point.x > from.x + 4 : g.point.x < from.x - 4))
        .sort((a, b) => Math.abs(a.point.x - from.x) - Math.abs(b.point.x - from.x))[0];
    }
    if (!pick) return undefined;
    c.point = pick.point;
    recompute();
    // The live region of the designer says where the block is now, on every step of the keyboard drag.
    ctl.announce(describe(c.target, c.source));
    return { x: pick.point.x, y: pick.point.y };
  };

  const sensors = useSensors(
    useSensor(PointerSensor, { activationConstraint: { distance: 4 } }),
    useSensor(KeyboardSensor, { keyboardCodes: { start: ["Space"], cancel: ["Escape"], end: ["Space", "Enter"] }, coordinateGetter }),
  );

  // Undo and redo anywhere in the designer, except while typing in a field (which has its own).
  const onKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    const el = e.target as HTMLElement;
    if (el.closest("input, textarea, select, [contenteditable='true']")) return;
    if (!(e.ctrlKey || e.metaKey) || e.altKey) return;
    const k = e.key.toLowerCase();
    if (k === "z" && !e.shiftKey) {
      e.preventDefault();
      history.undo();
    } else if (k === "y" || (k === "z" && e.shiftKey)) {
      e.preventDefault();
      history.redo();
    }
  };

  const ghostLabel = drag ? (drag.source.type === "palette" ? names.itemLabel(drag.source.item) : names.blockName(drag.source.node)) : "";
  const ghostInvalid = drag?.target?.invalid;

  return (
    <DndContext
      sensors={sensors}
      autoScroll={false}
      onDragStart={onDragStart}
      onDragMove={onDragMove}
      onDragEnd={onDragEnd}
      onDragCancel={onDragCancel}
      accessibility={{
        screenReaderInstructions: { draggable: t("designer.drag.instructions") },
        announcements: {
          // The designer speaks through its own live region (ctl.announce), once per step; the library stays quiet so nothing is said twice.
          onDragStart: () => undefined,
          onDragMove: () => undefined,
          onDragOver: () => undefined,
          onDragEnd: () => undefined,
          onDragCancel: () => undefined,
        },
      }}
    >
      <ControllerContext.Provider value={ctl}>
        <PageActionsContext.Provider value={pageActions ?? null}>
        <DragContext.Provider value={{ drag, listeners, instructionsId }}>
          <div
            className={styles.root}
            style={{ gridTemplateColumns: `${panes.tools ? sizes.tools : RAIL}px 16px minmax(0, 1fr) 16px ${panes.props ? sizes.props : RAIL}px` }}
            onKeyDown={onKeyDown}
            data-designer=""
          >
            <Toolbox open={panes.tools} onToggle={() => setPane("tools", !panes.tools)} />
            <PaneResizer side="start" label={t("designer.resize.toolbox")} width={sizes.tools} {...TOOLS} enabled={panes.tools} onChange={(w) => setSize("tools", w)} />
            <Canvas />
            <PaneResizer side="end" label={t("designer.resize.props")} width={sizes.props} {...PROPS} enabled={panes.props} onChange={(w) => setSize("props", w)} />
            <Properties open={panes.props} onToggle={() => setPane("props", !panes.props)} />
            <div className={styles.live} role="status" aria-live="polite" aria-atomic="true" data-designer-live="">
              {ctl.announcement}
            </div>
          </div>
          <DragOverlay dropAnimation={null}>
            {drag && (
              <div className={mergeClasses(styles.ghost, ghostInvalid && styles.ghostInvalid)} data-drag-ghost="">
                <span className={styles.ghostRow}>
                  {ghostInvalid ? <Prohibited16Regular /> : drag.source.type === "palette" ? iconOfItem(drag.source.item) : iconOfNode(drag.source.node)}
                  {ghostLabel}
                </span>
                {ghostInvalid && <span className={styles.ghostRow}>{t(`designer.why.${ghostInvalid}` as never)}</span>}
              </div>
            )}
          </DragOverlay>
        </DragContext.Provider>
        </PageActionsContext.Provider>
      </ControllerContext.Provider>
    </DndContext>
  );
}
