// The arrow of the flow board: a smooth path, or a bridge over the cards for skips and jumps, with its label (and the "+" or "x" button) in the middle.
import { Button, makeStyles, mergeClasses, shorthands, tokens } from "@fluentui/react-components";
import { Add12Regular, Dismiss12Regular } from "@fluentui/react-icons";
import { BaseEdge, EdgeLabelRenderer, getSmoothStepPath, type Edge, type EdgeProps } from "@xyflow/react";
import { createContext, useContext } from "react";
import { useT } from "../../state/context";
import type { BoardEdge } from "../../screens/experience/board";
import { edgeLook, type FlowEdgeData } from "./layout";
import { CARD_H } from "./types";

/** What an arrow may ask the board for. */
export interface EdgeActions {
  /** The two ends of an edge, as the words a person reads. */
  names(edge: BoardEdge): { from: string; to: string };
  removeJump(edge: BoardEdge): void;
  addPageAt(index: number): void;
  selectEdge(id: string): void;
}

export const EdgeActionsContext = createContext<EdgeActions | null>(null);

const useStyles = makeStyles({
  chip: {
    position: "absolute",
    pointerEvents: "all",
    display: "flex",
    alignItems: "center",
    gap: "2px",
    maxWidth: "220px",
    paddingInline: "6px",
    paddingBlock: "1px",
    fontSize: "11px",
    lineHeight: "16px",
    color: tokens.colorNeutralForeground2,
    backgroundColor: tokens.colorNeutralBackground1,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: "10px",
    boxShadow: tokens.shadow2,
    whiteSpace: "nowrap",
  },
  chipSelected: { ...shorthands.borderColor(tokens.colorBrandStroke1), color: tokens.colorNeutralForeground1 },
  text: { overflow: "hidden", textOverflow: "ellipsis" },
  tiny: { minWidth: "unset", width: "18px", height: "18px", padding: 0 },
  plus: { opacity: 0.85 },
});

const R = 8;
/** A path through the points with rounded corners. */
function rounded(pts: Array<[number, number]>): string {
  let d = `M ${pts[0]![0]} ${pts[0]![1]}`;
  for (let i = 1; i < pts.length - 1; i++) {
    const [px, py] = pts[i - 1]!;
    const [x, y] = pts[i]!;
    const [nx, ny] = pts[i + 1]!;
    const a = Math.min(R, Math.hypot(x - px, y - py) / 2);
    const b = Math.min(R, Math.hypot(nx - x, ny - y) / 2);
    const k1 = Math.hypot(x - px, y - py) || 1;
    const k2 = Math.hypot(nx - x, ny - y) || 1;
    d += ` L ${x + ((px - x) / k1) * a} ${y + ((py - y) / k1) * a} Q ${x} ${y} ${x + ((nx - x) / k2) * b} ${y + ((ny - y) / k2) * b}`;
  }
  const [lx, ly] = pts[pts.length - 1]!;
  return `${d} L ${lx} ${ly}`;
}

/** The arrows that go around the cards: out of the source, up into the gap above its row, across, and down into the target. */
function bridge(sx: number, sy: number, tx: number, ty: number, rtl: boolean, slot: number): { path: string; x: number; y: number } {
  const dir = rtl ? -1 : 1;
  const y = Math.min(sy, ty) - CARD_H / 2 - 16 - slot * 22;
  const x1 = sx + dir * 16;
  const x2 = tx - dir * 16;
  return { path: rounded([[sx, sy], [x1, sy], [x1, y], [x2, y], [x2, ty], [tx, ty]]), x: (x1 + x2) / 2, y };
}

/** The text on an arrow and the full text for its tooltip, or undefined for an arrow without a label. */
function useLabel(e: BoardEdge): { text: string; title: string } | undefined {
  const t = useT();
  if (e.kind === "skip") return e.to === "work" ? undefined : lab(e.when ? t("board.skipWhen", { when: e.when }) : t("board.skipNotShown"));
  if (e.kind === "next" && e.label) return lab(t("board.branch", { side: t(e.label === "yes" ? "board.yes" : "board.no"), when: e.when ?? "" }));
  if (e.kind === "result") return lab(t(`board.result.${e.label ?? "cancel"}` as "board.result.ok"));
  if (e.kind === "repair") return lab(t("board.repair"));
  if (e.kind === "goto") {
    const trigger = e.label === "click" ? t("board.goto.click", { element: e.element ?? "" }) : e.label === "button" ? t("board.goto.button", { element: e.element ?? "" }) : e.label === "enter" ? t("board.goto.enter") : t("board.goto.next");
    return lab(e.when ? t("board.goto.when", { trigger, when: e.when }) : trigger);
  }
  return undefined;
}
const lab = (text: string) => ({ text: text.length > 34 ? `${text.slice(0, 33)}...` : text, title: text });

/** The custom edge of the flow board. */
export function FlowEdge(p: EdgeProps<Edge<FlowEdgeData>>) {
  const styles = useStyles();
  const t = useT();
  const actions = useContext(EdgeActionsContext);
  const data = p.data!;
  const e = data.edge;
  const look = edgeLook(e);
  const label = useLabel(e);
  let path: string;
  let lx: number;
  let ly: number;
  if ((e.kind === "skip" || e.kind === "goto") && e.to !== "work") {
    const b = bridge(p.sourceX, p.sourceY, p.targetX, p.targetY, data.rtl, data.slot);
    ({ path, x: lx, y: ly } = b);
  } else {
    [path, lx, ly] = getSmoothStepPath({ sourceX: p.sourceX, sourceY: p.sourceY, sourcePosition: p.sourcePosition, targetX: p.targetX, targetY: p.targetY, targetPosition: p.targetPosition, borderRadius: R });
  }
  const selected = p.selected === true;
  const style = { stroke: selected ? "var(--colorBrandStroke1)" : look.stroke, strokeWidth: selected ? look.width + 1 : look.width, strokeDasharray: look.dash };
  const insertAt = data.insertAt;
  const showChip = label !== undefined || insertAt !== undefined;
  return (
    <>
      <BaseEdge id={p.id} path={path} markerEnd={p.markerEnd} style={style} interactionWidth={e.kind === "goto" ? 20 : 0} />
      {showChip && (
        <EdgeLabelRenderer>
          <div
            className={mergeClasses(styles.chip, "nodrag", "nopan", selected && styles.chipSelected)}
            style={{ transform: `translate(-50%, -50%) translate(${lx}px, ${ly}px)`, direction: data.rtl ? "rtl" : "ltr" }}
            data-edge-label={p.id}
            onClick={() => e.kind === "goto" && actions?.selectEdge(p.id)}
          >
            {label && (
              <span className={styles.text} title={label.title} style={{ color: e.kind === "result" || e.kind === "goto" ? look.stroke : undefined }}>
                {label.text}
              </span>
            )}
            {e.kind === "goto" && (
              <Button size="small" appearance="subtle" className={styles.tiny} icon={<Dismiss12Regular />} title={t("board.removeJump")} aria-label={t("board.removeJump")} onClick={(ev) => { ev.stopPropagation(); actions?.removeJump(e); }} />
            )}
            {insertAt !== undefined && (
              <Button size="small" appearance="subtle" className={mergeClasses(styles.tiny, styles.plus)} icon={<Add12Regular />} title={t("board.addPageHere")} aria-label={t("board.addPageHere")} data-add-at={insertAt} onClick={() => actions?.addPageAt(insertAt)} />
            )}
          </div>
        </EdgeLabelRenderer>
      )}
    </>
  );
}
