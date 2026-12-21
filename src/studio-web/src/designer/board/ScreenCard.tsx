// One screen of the flow as a card on the board: icon and name, a small live picture, badges, and chips for the condition, checks and actions.
// Click selects, double click (or the pencil) opens the screen in the designer. The two handles are where the canvas draws the arrows.
import { Button, Tooltip, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { Apps16Regular, Edit16Regular, EyeOff16Regular, LockClosed16Regular } from "@fluentui/react-icons";
import { Handle, type Node, type NodeProps } from "@xyflow/react";
import { useMemo, useState, type KeyboardEvent, type ReactElement } from "react";
import { whyThenNot } from "../../screens/experience/actions";
import { modelOf } from "../../screens/experience/board";
import { readPages } from "../../screens/experience/flow";
import { useT } from "../../state/context";
import { ActionsChip, BranchAdd, BranchChip, ChecksChip, ConditionChip } from "./card/Chips";
import { JumpMenu } from "./card/JumpMenu";
import { kindIcon } from "./card/kindIcon";
import { Thumb } from "./card/Thumb";
import { CARD_H, CARD_W, inSide, outSide, useBoard, type ScreenCardData } from "./types";

export type ScreenNode = Node<ScreenCardData, "screen">;

const useStyles = makeStyles({
  card: {
    boxSizing: "border-box",
    width: `${CARD_W}px`,
    height: `${CARD_H}px`,
    display: "flex",
    flexDirection: "column",
    gap: "4px",
    padding: "6px",
    borderRadius: tokens.borderRadiusLarge,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    backgroundColor: tokens.colorNeutralBackground1,
    color: tokens.colorNeutralForeground1,
    boxShadow: tokens.shadow4,
    cursor: "pointer",
    ":hover": { boxShadow: tokens.shadow8 },
    ":focus-visible": { outline: `2px solid ${tokens.colorStrokeFocus2}`, outlineOffset: "2px" },
  },
  selected: { border: `1px solid ${tokens.colorBrandStroke1}`, boxShadow: `0 0 0 2px ${tokens.colorBrandStroke1}, ${tokens.shadow8}` },
  dimmed: { opacity: 0.55 },
  head: { display: "flex", alignItems: "center", columnGap: "4px", height: "24px", flexShrink: 0, minWidth: 0 },
  kind: { display: "inline-flex", color: tokens.colorNeutralForeground3, flexShrink: 0 },
  label: { flex: "1 1 0", minWidth: 0, overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap", fontSize: "13px", fontWeight: 600 },
  badge: { display: "inline-flex", color: tokens.colorNeutralForeground3, flexShrink: 0 },
  pencil: { minWidth: "24px", width: "24px", height: "24px", padding: 0, flexShrink: 0 },
  // The "not in this view" text badge floats over the picture, like the badge of the flow strip.
  off: {
    position: "absolute",
    insetBlockStart: "4px",
    insetInlineStart: "4px",
    fontSize: "11px",
    lineHeight: "16px",
    paddingInline: "6px",
    borderRadius: "8px",
    color: tokens.colorNeutralForeground2,
    backgroundColor: tokens.colorNeutralBackground1,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
  },
  thumbBox: { position: "relative", flex: "1 1 0", minHeight: 0, display: "flex" },
  foot: { display: "flex", alignItems: "center", columnGap: "4px", height: "24px", flexShrink: 0, minWidth: 0, justifyContent: "flex-start" },
  grow: { flex: "1 1 0" },
});

/** Screens that cannot jump to another screen (their source handle is not connectable). */
const canJump = (screen: Parameters<typeof whyThenNot>[0] | undefined): boolean => screen !== undefined && whyThenNot(screen, "goto") === undefined;

/** The card of one screen on the flow board. */
export function ScreenCard({ data }: NodeProps<ScreenNode>) {
  const t = useT();
  const styles = useStyles();
  const { raw, rtl, select, open } = useBoard();
  const { step, branch, checks, actions, selected } = data;
  const [near, setNear] = useState(false);
  const page = step.page !== undefined ? readPages(raw)[step.page] : undefined;
  const when = page?.when.trim() ?? "";
  const model = useMemo(() => modelOf(step.key, raw, readPages(raw)), [step.key, raw]);
  const dimmed = step.off !== undefined || step.hidden === true;

  const onKeyDown = (e: KeyboardEvent<HTMLElement>) => {
    if (e.target !== e.currentTarget) return;
    if (e.key === "Enter") {
      e.preventDefault();
      open(step.key);
    } else if (e.key === " ") {
      e.preventDefault();
      select(step.key);
    }
  };
  // The target dot only anchors arrows; the source dot is where a jump is drawn from, so it stays visible (and large enough to grab) on screens that can jump.
  const jumps = canJump(model?.screen);
  const dot = { width: "14px", height: "14px", border: `2px solid ${tokens.colorNeutralBackground1}`, transition: "opacity 120ms" };
  const targetStyle = { ...dot, opacity: 0 };
  const sourceStyle = { ...dot, backgroundColor: tokens.colorBrandBackground, opacity: jumps ? (near ? 1 : 0.55) : 0 };
  const stop = { onDoubleClick: (e: { stopPropagation(): void }) => e.stopPropagation() };

  return (
    <div
      className={mergeClasses(styles.card, selected && styles.selected, dimmed && styles.dimmed)}
      role="group"
      aria-label={step.label}
      aria-current={selected ? "step" : undefined}
      tabIndex={0}
      data-board-card={step.key}
      onClick={() => select(step.key)}
      onDoubleClick={() => open(step.key)}
      onKeyDown={onKeyDown}
      onMouseEnter={() => setNear(true)}
      onMouseLeave={() => setNear(false)}
      onFocus={() => setNear(true)}
      onBlur={(e) => !e.currentTarget.contains(e.relatedTarget as globalThis.Node | null) && setNear(false)}
    >
      <Handle type="target" id="in" position={inSide(rtl)} style={targetStyle} />
      <div className={styles.head}>
        <span className={styles.kind} aria-hidden="true">
          {kindIcon(step.key)}
        </span>
        <Tooltip content={step.tip !== "" ? `${step.label}: ${step.tip}` : step.label} relationship="description">
          <span className={styles.label} data-board-label="">
            {step.label}
          </span>
        </Tooltip>
        {step.hidden && <Badge label={t("board.card.hidden")} icon={<EyeOff16Regular />} kind="hidden" />}
        {step.locked && <Badge label={t("board.card.locked", { why: step.tip })} tip={step.tip} icon={<LockClosed16Regular />} kind="locked" />}
        {step.external && <Badge label={t("board.card.external")} icon={<Apps16Regular />} kind="external" />}
        <Tooltip content={t("board.card.edit", { name: step.label })} relationship="label">
          <Button
            size="small"
            appearance="subtle"
            className={mergeClasses(styles.pencil, "nodrag")}
            icon={<Edit16Regular />}
            aria-label={t("board.card.edit", { name: step.label })}
            data-board-edit=""
            onClick={(e) => {
              e.stopPropagation();
              open(step.key);
            }}
            {...stop}
          />
        </Tooltip>
      </div>
      <div className={styles.thumbBox}>
        <Thumb screenKey={step.key} raw={raw} />
        {step.off !== undefined && (
          <span className={styles.off} data-board-badge="off">
            {step.off}
          </span>
        )}
      </div>
      <div className={styles.foot} role="group" aria-label={t("board.card.chips", { name: step.label })} {...stop}>
        {branch ? <BranchChip branch={branch} /> : when !== "" && step.page !== undefined ? <ConditionChip page={step.page} when={when} /> : null}
        {checks.length > 0 && <ChecksChip checks={checks} />}
        {actions.length > 0 && <ActionsChip rules={actions} screenKey={step.key} screen={model?.screen} />}
        <span className={styles.grow} />
        <JumpMenu screenKey={step.key} name={step.label} />
        {step.page !== undefined && !branch && <BranchAdd page={step.page} pageId={page?.id ?? ""} name={step.label} />}
      </div>
      <Handle type="source" id="out" position={outSide(rtl)} isConnectable={jumps} style={sourceStyle} data-board-dot="" />
    </div>
  );
}

/** An icon badge of the header: a tooltip with the reason, and the same text for assistive technology. */
function Badge({ label, tip, icon, kind }: { label: string; tip?: string; icon: ReactElement; kind: string }) {
  const styles = useStyles();
  return (
    <Tooltip content={tip && tip !== "" ? tip : label} relationship="label">
      <span className={styles.badge} role="img" aria-label={label} tabIndex={-1} data-board-badge={kind}>
        {icon}
      </span>
    </Tooltip>
  );
}
