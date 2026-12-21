import { Button, makeStyles, tokens, Tooltip } from "@fluentui/react-components";
import { ArrowDown16Regular, ArrowMoveRegular, ArrowUp16Regular, Copy16Regular, Delete16Regular, LockClosed16Regular, ReOrderDotsVertical16Regular } from "@fluentui/react-icons";
import type { PointerEvent } from "react";
import { useT } from "../state/context";
import { stepTarget, type BlockNode } from "../screens/experience/blocks";
import { useBarPlacement, type Box } from "./barPlacement";
import { useDrag } from "./dragContext";
import { MoveMenu } from "./MoveMenu";
import { iconOfNode } from "./names";
import { isolateRuns } from "./replica";
import { useController } from "./useController";

const useStyles = makeStyles({
  bar: {
    position: "absolute",
    display: "flex",
    alignItems: "center",
    gap: "2px",
    height: "28px",
    paddingInline: "2px",
    backgroundColor: tokens.colorBrandBackground,
    color: tokens.colorNeutralForegroundOnBrand,
    borderRadius: "4px",
    fontSize: "12px",
    whiteSpace: "nowrap",
    pointerEvents: "auto",
    zIndex: 3,
  },
  handle: { display: "grid", placeItems: "center", width: "20px", height: "24px", cursor: "grab", touchAction: "none", borderRadius: "3px", ":hover": { backgroundColor: tokens.colorBrandBackgroundHover } },
  name: { display: "flex", alignItems: "center", gap: "4px", paddingInline: "4px", maxWidth: "200px", overflow: "hidden", textOverflow: "ellipsis" },
  nameText: { overflow: "hidden", textOverflow: "ellipsis" },
  sep: { width: "1px", height: "16px", backgroundColor: tokens.colorNeutralForegroundOnBrand, opacity: 0.4, marginInline: "2px" },
  tool: {
    minWidth: "24px",
    height: "24px",
    padding: 0,
    color: "inherit",
    ":hover": { backgroundColor: tokens.colorBrandBackgroundHover, color: "inherit" },
    ":hover:active": { backgroundColor: tokens.colorBrandBackgroundPressed, color: "inherit" },
  },
});

/** Name chip with a drag handle and the floating toolbar of the selected block. */
export function SelectionBar({ node, sel, bounds, rtl }: { node: BlockNode; sel: Box; bounds: { w: number; h: number }; rtl: boolean }) {
  const placed = useBarPlacement(sel, bounds, rtl);
  const ctl = useController();
  const drag = useDrag();
  const t = useT();
  const styles = useStyles();
  const locked = ctl.model.screen !== "custom" && node.kind === "part" && !ctl.canDelete(node);
  const name = ctl.blockName(node);
  const up = stepTarget(ctl.model, node, -1);
  const down = stepTarget(ctl.model, node, 1);
  const tool = (label: string, icon: React.ReactElement, onClick: () => void, disabled = false) => (
    <Tooltip content={label} relationship="label">
      <Button className={styles.tool} appearance="transparent" size="small" icon={icon} aria-label={label} disabledFocusable={disabled} onClick={onClick} />
    </Tooltip>
  );
  // The handle starts the drag of the block it belongs to, through the listeners the block registered.
  const startDrag = (e: PointerEvent<HTMLElement>) => drag.listeners.current.get(node.key)?.onPointerDown?.(e as never);
  return (
    <div ref={placed.ref} className={styles.bar} style={placed.style} dir={rtl ? "rtl" : "ltr"} role="toolbar" aria-label={t("designer.bar", { name })} data-designer-chrome="">
      <span className={styles.handle} onPointerDown={startDrag} aria-hidden="true" data-designer-handle="">
        <ReOrderDotsVertical16Regular />
      </span>
      <span className={styles.name} aria-hidden="true">
        {iconOfNode(node)}
        <span className={styles.nameText}>{isolateRuns(name)}</span>
        {locked && <LockClosed16Regular />}
      </span>
      <span className={styles.sep} aria-hidden="true" />
      {tool(t("designer.moveUp"), <ArrowUp16Regular />, () => up && ctl.move(node, up), !up)}
      {tool(t("designer.moveDown"), <ArrowDown16Regular />, () => down && ctl.move(node, down), !down)}
      <MoveMenu
        node={node}
        trigger={({ disabled }) => (
          <Tooltip content={t("designer.moveTo")} relationship="label">
            <Button className={styles.tool} appearance="transparent" size="small" icon={<ArrowMoveRegular />} aria-label={t("designer.moveTo")} disabled={disabled} />
          </Tooltip>
        )}
      />
      {tool(t("designer.duplicate"), <Copy16Regular />, () => ctl.duplicate(node), !ctl.canDuplicate(node))}
      {tool(locked ? t("designer.deleteLocked") : t("designer.delete"), <Delete16Regular />, () => ctl.remove(node), !ctl.canDelete(node))}
    </div>
  );
}
