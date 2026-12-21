// The flow board: the installer screens as cards on a canvas, with arrows for Next, skips, jumps, results and the maintenance screen.
// It is a second view of the same flow the strip shows: everything it changes goes through `edit` (one user action, one undo).
import { Button, Text, ToggleButton, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { Add16Regular } from "@fluentui/react-icons";
import { Background, BackgroundVariant, Controls, MiniMap, ReactFlow, ReactFlowProvider, useReactFlow, type Connection, type FinalConnectionState, type Node, type NodeProps, type OnNodesChange } from "@xyflow/react";
import "@xyflow/react/dist/style.css";
import { createContext, useContext, useEffect, useMemo, useRef, useState, type KeyboardEvent, type ReactNode } from "react";
import { useStudio, useT } from "../../state/context";
import { canConnect, connectGoto, removeGoto, type Builder } from "../../screens/experience/boardEdits";
import type { BoardEdge } from "../../screens/experience/board";
import type { FlowView } from "../whenEval";
import type { Step } from "../FlowStrip";
import { EdgeActionsContext, FlowEdge, type EdgeActions } from "./FlowEdge";
import { ScreenCard } from "./ScreenCard";
import { WorkLane } from "./WorkLane";
import { TITLE_W, layoutBoard, type Lane } from "./layout";
import { BoardContext, type BoardApi, type ScreenCardData } from "./types";

/** The flow the board draws: one of the two, or both stacked. */
export type BoardFlow = FlowView | "both";

export interface FlowBoardProps {
  /** The screens of a flow: the same items the strip shows for it. */
  stepsFor(view: FlowView): Step[];
  /** The selected screen (its card is highlighted). */
  selected: string;
  view: BoardFlow;
  onView(view: BoardFlow): void;
  onSelect(key: string): void;
  /** Opens the screen in the designer (leaves the board); `view` is the flow of the card that was opened. */
  onOpen(key: string, view: FlowView): void;
  /** Adds a page of your own at `index` of `pages:`, or at the end when there is no index. */
  onAddPage(index?: number): void;
  onMovePage(from: number, to: number): void;
  onDeletePage(index: number): void;
  /** One user action on the document (one undo step). */
  edit(builder: Builder): void;
  notify(message: string, onUndo?: () => void): void;
  undo(): void;
  toast?: { message: string; onUndo(): void } | undefined;
  onDismissToast(): void;
}

const useStyles = makeStyles({
  root: { position: "relative", display: "flex", flexDirection: "column", gap: "8px", flex: "1 1 0", minHeight: 0, minWidth: 0, height: "100%" },
  bar: { display: "flex", alignItems: "center", columnGap: "12px", flexWrap: "wrap", flexShrink: 0 },
  group: { display: "flex", columnGap: "2px", padding: "2px", borderRadius: "6px", backgroundColor: tokens.colorNeutralBackground3 },
  item: { minWidth: "unset", height: "26px", borderRadius: "4px" },
  hint: { flex: "1 1 200px", minWidth: 0, overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap", color: tokens.colorNeutralForeground3, fontSize: "12px", lineHeight: "16px" },
  toast: {
    position: "absolute",
    insetBlockStart: "40px",
    insetInlineStart: 0,
    zIndex: 20,
    display: "flex",
    alignItems: "center",
    gap: "8px",
    paddingInline: "12px",
    paddingBlock: "4px",
    fontSize: "13px",
    color: tokens.colorNeutralForeground1,
    backgroundColor: tokens.colorNeutralBackground1,
    border: `1px solid ${tokens.colorNeutralStroke1}`,
    borderRadius: "4px",
    boxShadow: tokens.shadow8,
  },
  // React Flow runs on left to right coordinates; the cards and labels get the direction of the page back.
  canvas: {
    flex: "1 1 0",
    minHeight: 0,
    direction: "ltr",
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusMedium,
    overflow: "hidden",
    "--xy-background-color": tokens.colorNeutralBackground2,
    "--xy-background-pattern-dots-color": tokens.colorNeutralStroke1,
    "--xy-edge-stroke": tokens.colorNeutralForeground2,
    "--xy-handle-background-color": tokens.colorBrandBackground,
    "--xy-handle-border-color": tokens.colorNeutralBackground1,
    "--xy-minimap-background-color": tokens.colorNeutralBackground1,
    "--xy-minimap-mask-background-color": tokens.colorBackgroundOverlay,
    "--xy-minimap-node-background-color": tokens.colorNeutralStroke1,
    "--xy-controls-button-background-color": tokens.colorNeutralBackground1,
    "--xy-controls-button-background-color-hover": tokens.colorNeutralBackground1Hover,
    "--xy-controls-button-color": tokens.colorNeutralForeground1,
    "--xy-controls-button-color-hover": tokens.colorNeutralForeground1,
    "--xy-controls-button-border-color": tokens.colorNeutralStroke2,
    "--xy-attribution-background-color": "transparent",
    "& .react-flow__node:focus-visible": { outlineStyle: "solid", outlineWidth: "2px", outlineColor: tokens.colorStrokeFocus2, outlineOffset: "2px", borderRadius: tokens.borderRadiusMedium },
    "& .react-flow__controls-button svg": { fill: "currentColor" },
  },
  canvasRtl: { "& .react-flow__node": { direction: "rtl" } },
  laneTitle: { fontWeight: 600, fontSize: "15px", lineHeight: "28px", color: tokens.colorNeutralForeground1 },
});

/** The shell of a screen card: gives the card the API of its own lane (which flow "open" leaves for). */
const LaneApis = createContext<Record<FlowView, BoardApi> | null>(null);
function ScreenNode(props: NodeProps<Node<ScreenCardData, "screen">>) {
  const apis = useContext(LaneApis)!;
  return (
    <BoardContext.Provider value={apis[props.data.view]}>
      <ScreenCard {...props} />
    </BoardContext.Provider>
  );
}

function LaneTitle({ data }: NodeProps<Node<{ view: FlowView }>>) {
  const t = useT();
  const styles = useStyles();
  return <div className={styles.laneTitle} style={{ width: TITLE_W }}>{t(data.view === "upgrade" ? "board.lane.upgrade" : "board.lane.install")}</div>;
}

const nodeTypes = { screen: ScreenNode, work: WorkLane, lane: LaneTitle };
const edgeTypes = { flow: FlowEdge };

/** The flow board (the canvas, its toolbar and the message with Undo). */
export function FlowBoard(props: FlowBoardProps) {
  return (
    <ReactFlowProvider>
      <Board {...props} />
    </ReactFlowProvider>
  );
}

function Board(p: FlowBoardProps) {
  const styles = useStyles();
  const t = useT();
  const s = useStudio();
  const raw = s.project.raw;
  const rtl = typeof document !== "undefined" && document.documentElement.dir === "rtl";
  const rf = useReactFlow();
  const [selectedEdge, setSelectedEdge] = useState<string | undefined>();
  // While a page of your own is dragged its card follows the pointer; the layout is the only place positions come from.
  const [drag, setDrag] = useState<Record<string, { x: number; y: number }>>({});
  const pageCount = Array.isArray(raw.pages) ? raw.pages.length : 0;

  const lanes: Lane[] = (p.view === "both" ? (["install", "upgrade"] as const) : [p.view]).map((view) => ({ view, steps: p.stepsFor(view) }));
  const layout = layoutBoard(raw, lanes, rtl, p.selected, selectedEdge, pageCount);
  const nodes = layout.nodes.map((n) => (drag[n.id] ? { ...n, position: drag[n.id]! } : n));

  const labels = new Map(lanes.flatMap((l) => l.steps).map((x) => [x.key, x.label]));
  const names = (e: BoardEdge) => ({ from: labels.get(e.from) ?? e.from, to: labels.get(e.to) ?? e.to });
  const edges = layout.edges.map((e) => {
    const n = names(e.data!.edge);
    const kind = e.data!.edge.to === "work" ? "board.edge.work" : (`board.edge.${e.data!.edge.kind}` as "board.edge.next");
    return { ...e, ariaLabel: t(kind, n) };
  });

  const removeJump = (edge: BoardEdge) => {
    const b = removeGoto(raw, edge);
    if (!b) return;
    p.edit(b);
    setSelectedEdge(undefined);
    p.notify(t("board.jumpRemoved", names(edge)), p.undo);
  };
  const edgeActions: EdgeActions = { names, removeJump, addPageAt: (i) => p.onAddPage(i), selectEdge: setSelectedEdge };

  const apiFor = (view: FlowView): BoardApi => ({
    raw,
    rtl,
    select: (key) => p.onSelect(key),
    open: (key) => p.onOpen(key, view),
    edit: p.edit,
    notify: p.notify,
  });
  const apis = { install: apiFor("install"), upgrade: apiFor("upgrade") };

  // Fit the whole board when it first shows and when the flow changes.
  const fit = useRef(rf.fitView);
  fit.current = rf.fitView;
  useEffect(() => {
    const id = requestAnimationFrame(() => void fit.current({ padding: 0.12 }));
    return () => cancelAnimationFrame(id);
  }, [p.view]);

  const onNodesChange: OnNodesChange = (changes) => {
    for (const c of changes) if (c.type === "position" && c.dragging === true && c.position) setDrag((d) => ({ ...d, [c.id]: c.position! }));
  };
  // Dropping a page of your own moves it to the slot of the page nearest to where it was dropped.
  const onNodeDragStop = (_: unknown, node: Node) => {
    setDrag({});
    const from = layout.refs.get(node.id);
    if (!from || !from.key.startsWith("custom:")) return;
    const cx = node.position.x;
    const cy = node.position.y;
    let best: { key: string; d: number } | undefined;
    for (const [id, home] of layout.homes) {
      const ref = layout.refs.get(id)!;
      if (ref.view !== from.view) continue;
      const d = (home.x - cx) ** 2 + (home.y - cy) ** 2;
      if (!best || d < best.d) best = { key: ref.key, d };
    }
    const a = Number(from.key.slice("custom:".length));
    const b = best ? Number(best.key.slice("custom:".length)) : a;
    if (a !== b) p.onMovePage(a, b);
  };

  const isValidConnection = (c: { source: string; target: string }) => {
    const a = layout.refs.get(c.source);
    const b = layout.refs.get(c.target);
    return !!a && !!b && a.view === b.view && canConnect(raw, a.key, b.key) === undefined;
  };
  const onConnect = (c: Connection) => {
    const a = layout.refs.get(c.source);
    const b = layout.refs.get(c.target);
    const build = a && b ? connectGoto(raw, a.key, b.key) : undefined;
    if (!build) return;
    p.edit(build);
    p.notify(t("board.connected", { from: labels.get(a!.key) ?? a!.key, to: labels.get(b!.key) ?? b!.key }), p.undo);
  };
  // A drop on a card that does not take the jump says why.
  const onConnectEnd = (_: unknown, state: FinalConnectionState) => {
    if (state.isValid !== false || !state.fromNode || !state.toNode) return;
    const a = layout.refs.get(state.fromNode.id);
    const b = layout.refs.get(state.toNode.id);
    if (!a || !b) return;
    const why = a.view !== b.view ? "noTarget" : canConnect(raw, a.key, b.key);
    if (why) p.notify(t(`board.refuse.${why}`));
  };

  // Delete removes the selected jump, or else the selected page of your own; the document is the only truth, so React Flow itself deletes nothing.
  const onBeforeDelete = async ({ nodes: ns, edges: es }: { nodes: Node[]; edges: Array<{ id: string; selected?: boolean; data?: unknown }> }) => {
    const picked = es.filter((e) => e.selected);
    if (picked.length > 0) {
      for (const e of picked) {
        const edge = (e.data as { edge?: BoardEdge } | undefined)?.edge;
        if (edge) removeJump(edge);
      }
    } else {
      const ref = ns.length === 1 ? layout.refs.get(ns[0]!.id) : undefined;
      if (ref?.key.startsWith("custom:")) p.onDeletePage(Number(ref.key.slice("custom:".length)));
    }
    return false;
  };

  // Enter on a focused card opens it, Space selects it.
  const onKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    const el = e.target as HTMLElement;
    if (!el.classList?.contains("react-flow__node")) return;
    const ref = layout.refs.get(el.dataset.id ?? "");
    if (!ref) return;
    if (e.key === "Enter") p.onOpen(ref.key, ref.view);
    else if (e.key === " ") p.onSelect(ref.key);
  };

  const option = (v: BoardFlow, text: string): ReactNode => (
    <ToggleButton size="small" className={styles.item} appearance="subtle" checked={p.view === v} onClick={() => p.onView(v)} data-board-view={v}>
      {text}
    </ToggleButton>
  );

  return (
    <div className={styles.root} data-flow-board="">
      <div className={styles.bar} role="toolbar" aria-label={t("board.toolbar")}>
        <div className={styles.group} role="group" aria-label={t("designer.flowview.label")}>
          {option("install", t("designer.flowview.install"))}
          {option("upgrade", t("designer.flowview.upgrade"))}
          {option("both", t("board.view.both"))}
        </div>
        <Button size="small" icon={<Add16Regular />} title={t("board.addPageTip")} onClick={() => p.onAddPage()}>
          {t("board.addPage")}
        </Button>
        <Text className={styles.hint} title={t("board.hint")}>
          {t("board.hint")}
        </Text>
      </div>
      {p.toast && (
        <div className={styles.toast} role="status">
          <span>{p.toast.message}</span>
          <Button size="small" appearance="subtle" onClick={() => p.toast!.onUndo()}>
            {t("designer.flow.undo")}
          </Button>
          <Button size="small" appearance="subtle" onClick={p.onDismissToast}>
            {t("designer.flow.dismiss")}
          </Button>
        </div>
      )}
      <div className={mergeClasses(styles.canvas, rtl && styles.canvasRtl)} role="region" aria-label={t("board.label")} onKeyDown={onKeyDown} data-board-canvas="">
        <BoardContext.Provider value={apis.install}>
          <LaneApis.Provider value={apis}>
            <EdgeActionsContext.Provider value={edgeActions}>
              <ReactFlow
                nodes={nodes}
                edges={edges}
                nodeTypes={nodeTypes}
                edgeTypes={edgeTypes}
                onNodesChange={onNodesChange}
                onNodeDragStop={onNodeDragStop}
                onNodeClick={(_, n) => {
                  setSelectedEdge(undefined);
                  const ref = layout.refs.get(n.id);
                  if (ref) p.onSelect(ref.key);
                }}
                onNodeDoubleClick={(_, n) => {
                  const ref = layout.refs.get(n.id);
                  if (ref) p.onOpen(ref.key, ref.view);
                }}
                onEdgeClick={(_, e) => e.selectable !== false && setSelectedEdge(e.id)}
                onPaneClick={() => setSelectedEdge(undefined)}
                isValidConnection={isValidConnection}
                onConnect={onConnect}
                onConnectEnd={onConnectEnd}
                onBeforeDelete={onBeforeDelete}
                deleteKeyCode={["Delete", "Backspace"]}
                zoomOnDoubleClick={false}
                // The card is the one tab stop of a screen (it handles Enter and Space itself); the wrapper of React Flow would be a second one.
                nodesFocusable={false}
                connectionRadius={36}
                fitView
                fitViewOptions={{ padding: 0.12 }}
                minZoom={0.15}
                maxZoom={1.5}
                nodesConnectable
                // The MIT license of React Flow allows hiding its attribution label.
                proOptions={{ hideAttribution: true }}
                ariaLabelConfig={{
                  "controls.ariaLabel": t("board.controls"),
                  "controls.zoomIn.ariaLabel": t("board.zoomIn"),
                  "controls.zoomOut.ariaLabel": t("board.zoomOut"),
                  "controls.fitView.ariaLabel": t("board.fit"),
                  "minimap.ariaLabel": t("board.minimap"),
                  "node.a11yDescription.default": t("board.node.help"),
                  "edge.a11yDescription.default": t("board.edgeHelp"),
                }}
              >
                <Background variant={BackgroundVariant.Dots} gap={20} size={1.5} />
                <Controls showInteractive={false} position="bottom-left" />
                <MiniMap pannable zoomable position="bottom-right" nodeStrokeWidth={2} style={{ width: 140, height: 90 }} ariaLabel={t("board.minimap")} />
              </ReactFlow>
            </EdgeActionsContext.Provider>
          </LaneApis.Provider>
        </BoardContext.Provider>
      </div>
    </div>
  );
}
