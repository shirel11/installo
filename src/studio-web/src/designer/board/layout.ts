// Turns the flow model (screens/experience/board.ts) into React Flow nodes and edges: the grid, the install-time lane and, for "both", two stacked lanes.
// Pure: no React, no strings (the labels are made where they are drawn).
import { MarkerType, Position, type Edge, type Node, type NodeHandle } from "@xyflow/react";
import { buildBoard, type BoardEdge, type BoardView } from "../../screens/experience/board";
import type { Step } from "../FlowStrip";
import { CARD_H, CARD_W, COL_GAP, ROW_GAP } from "./types";
import type { ScreenCardData, WorkLaneData } from "./types";

/** Size of the install-time lane: the lane lays its columns out inside it. */
export const WORK_W = 4 * CARD_W + 3 * COL_GAP;
export const WORK_H = 300;
/** Room above a lane for its title (only when both flows are shown) and between two lanes. */
const TITLE_H = 44;
const LANE_GAP = 96;
export const TITLE_W = 240;

/** What a custom edge needs besides the model edge. */
export interface FlowEdgeData extends Record<string, unknown> {
  edge: BoardEdge;
  /** Which of the arrows that go around the cards this one is (they run at different heights). */
  slot: number;
  /** Next edge where a page of your own may be inserted: the index in `pages:`. */
  insertAt?: number;
  rtl: boolean;
}

export interface Lane {
  view: BoardView;
  steps: Step[];
}

export interface BoardLayout {
  nodes: Node[];
  edges: Edge<FlowEdgeData>[];
  /** Node id to the real screen key and the view it was drawn for. */
  refs: Map<string, { key: string; view: BoardView }>;
  /** Where each custom page sits when nobody drags it, by node id. */
  homes: Map<string, { x: number; y: number }>;
}

/** The node id of a screen: the key itself, or prefixed by the view when both flows are drawn. */
export const nodeIdOf = (view: BoardView, key: string, both: boolean): string => (both ? `${view}|${key}` : key);

const handles = (rtl: boolean, w: number, h: number, out: boolean): NodeHandle[] => {
  const left = (rtl ? out : !out) as boolean;
  return [{ id: out ? "out" : "in", type: out ? "source" : "target", position: left ? Position.Left : Position.Right, x: left ? -4 : w - 4, y: h / 2 - 4, width: 8, height: 8 }];
};

const EDGE_COLOR: Record<string, string> = {
  ok: "var(--colorStatusSuccessForeground1)",
  fail: "var(--colorStatusDangerForeground1)",
  cancel: "var(--colorNeutralForeground3)",
};

/** The line style of an edge by kind (Fluent tokens, so both themes work). */
export function edgeLook(e: BoardEdge): { stroke: string; dash?: string; width: number } {
  switch (e.kind) {
    case "skip":
      return { stroke: "var(--colorNeutralForeground3)", dash: "6 4", width: 1.5 };
    case "goto":
      return { stroke: "var(--colorBrandForeground1)", dash: "6 4", width: 2 };
    case "result":
      return { stroke: EDGE_COLOR[e.label ?? "cancel"] ?? EDGE_COLOR.cancel!, width: 2 };
    case "repair":
      return { stroke: "var(--colorNeutralForeground3)", dash: "2 4", width: 1.5 };
    default:
      return { stroke: "var(--colorNeutralForeground2)", width: 1.5 };
  }
}

/** Builds every node and edge of the board for one or two lanes. */
export function layoutBoard(raw: Record<string, unknown>, lanes: Lane[], rtl: boolean, selectedKey: string, selectedEdge: string | undefined, pageCount: number): BoardLayout {
  const both = lanes.length > 1;
  const nodes: Node[] = [];
  const edges: Edge<FlowEdgeData>[] = [];
  const refs: BoardLayout["refs"] = new Map();
  const homes: BoardLayout["homes"] = new Map();
  let top = 0;

  for (const lane of lanes) {
    const model = buildBoard(raw, lane.steps, lane.view);
    const cells = Object.entries(model.cells);
    const maxCol = Math.max(0, ...cells.map(([, c]) => c.col));
    const maxRow = Math.max(0, ...cells.map(([, c]) => c.row));
    const boardW = (maxCol + 1) * (CARD_W + COL_GAP) - COL_GAP;
    const headroom = both ? TITLE_H : 0;
    const px = (col: number) => (rtl ? maxCol - col : col) * (CARD_W + COL_GAP);
    const py = (row: number) => top + headroom + row * (CARD_H + ROW_GAP);
    const id = (key: string) => nodeIdOf(lane.view, key, both);

    if (both) nodes.push({ id: `lane|${lane.view}`, type: "lane", position: { x: rtl ? boardW - TITLE_W : 0, y: top }, width: TITLE_W, height: 28, data: { view: lane.view }, selectable: false, draggable: false, focusable: false });

    for (const step of lane.steps) {
      const cell = model.cells[step.key];
      if (!cell) continue;
      const nid = id(step.key);
      const data: ScreenCardData = { step, branch: model.branches[step.key], checks: model.checks[step.key] ?? [], actions: model.actions[step.key] ?? [], view: lane.view, selected: step.key === selectedKey };
      const position = { x: px(cell.col), y: py(cell.row) };
      refs.set(nid, { key: step.key, view: lane.view });
      if (step.key.startsWith("custom:")) homes.set(nid, position);
      nodes.push({
        id: nid,
        type: "screen",
        position,
        width: CARD_W,
        height: CARD_H,
        data,
        selected: step.key === selectedKey && selectedEdge === undefined,
        draggable: step.key.startsWith("custom:"),
        handles: [...handles(rtl, CARD_W, CARD_H, false), ...handles(rtl, CARD_W, CARD_H, true)],
      });
    }

    // The install-time lane: under the grid, below the Progress column (or at the start when the board is narrow).
    const progress = model.cells.progress;
    const workId = id("work");
    if (progress) {
      const left = Math.min(progress.col * (CARD_W + COL_GAP), Math.max(0, boardW - WORK_W));
      const workData: WorkLaneData = { work: model.work, view: lane.view };
      nodes.push({
        id: workId,
        type: "work",
        position: { x: rtl ? boardW - left - WORK_W : left, y: py(maxRow + 1) },
        width: WORK_W,
        height: WORK_H,
        data: workData,
        selectable: false,
        draggable: false,
        handles: [{ id: "in", type: "target", position: Position.Top, x: WORK_W / 2 - 4, y: -4, width: 8, height: 8 }],
      });
      edges.push({
        id: `${lane.view}|work`,
        source: id("progress"),
        target: workId,
        sourceHandle: "out",
        targetHandle: "in",
        type: "flow",
        data: { edge: { id: "work", from: "progress", to: "work", kind: "skip" }, slot: 0, rtl },
        markerEnd: { type: MarkerType.ArrowClosed, color: "var(--colorNeutralForeground3)" },
        selectable: false,
        focusable: false,
      });
    }

    let slot = 0;
    for (const e of model.edges) {
      const around = e.kind === "skip" || e.kind === "goto";
      const look = edgeLook(e);
      const insertable = e.kind === "next" && !model.branches[e.from] && !model.branches[e.to] && /^(folder|features|custom:\d+)$/.test(e.from) && /^(custom:\d+|ready)$/.test(e.to);
      const eid = `${both ? `${lane.view}|` : ""}${e.id}`;
      edges.push({
        id: eid,
        source: id(e.from),
        target: id(e.to),
        sourceHandle: "out",
        targetHandle: "in",
        type: "flow",
        data: { edge: e, slot: around ? slot++ : 0, rtl, ...(insertable ? { insertAt: e.to.startsWith("custom:") ? Number(e.to.slice("custom:".length)) : pageCount } : {}) },
        markerEnd: { type: MarkerType.ArrowClosed, color: look.stroke },
        selected: eid === selectedEdge,
        selectable: e.kind === "goto",
        deletable: e.kind === "goto",
        focusable: e.kind === "goto",
      });
    }
    top += headroom + (maxRow + 1) * (CARD_H + ROW_GAP) + WORK_H + LANE_GAP;
  }
  return { nodes, edges, refs, homes };
}

