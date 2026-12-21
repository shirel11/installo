import { Button, Tooltip, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { useDraggable } from "@dnd-kit/core";
import { PanelLeftContract16Regular, PanelLeftExpand16Regular, Button16Regular } from "@fluentui/react-icons";
import { IconButton } from "../components";
import { useT } from "../state/context";
import type { PaletteItem } from "../screens/experience/blocks";
import { startToolButtonDrag } from "./footerDrag";
import { iconOfItem, useNames } from "./names";
import { PALETTE_ID } from "./types";
import { useController } from "./useController";

const useStyles = makeStyles({
  // The pane scrolls inside the workspace; the page does not.
  root: { display: "flex", flexDirection: "column", gap: "4px", minWidth: 0, minHeight: 0, overflowY: "auto", overflowX: "hidden", paddingInlineEnd: "4px", paddingBlockEnd: "4px" },
  head: { margin: 0, fontSize: "12px", lineHeight: "16px", fontWeight: 600, color: tokens.colorNeutralForeground2 },
  hint: { margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground3 },
  list: { display: "flex", flexDirection: "column", gap: "2px", margin: 0, padding: 0, listStyle: "none" },
  group: { display: "flex", flexDirection: "column", gap: "2px", marginBlockStart: "12px" },
  headRow: { display: "flex", alignItems: "center", justifyContent: "space-between", gap: "4px" },
  rail: { display: "flex", flexDirection: "column", alignItems: "center", gap: "2px", minWidth: 0, minHeight: 0, overflowY: "auto" },
  item: { justifyContent: "flex-start", width: "100%", fontWeight: 400, touchAction: "none", cursor: "grab" },
  dragging: { opacity: 0.4 },
});

function Tool({ item }: { item: PaletteItem }) {
  const ctl = useController();
  const names = useNames();
  const styles = useStyles();
  const t = useT();
  // A screen that refuses this kind of element (an input on Progress, a test button on Finish): the item stays, disabled, and the tooltip says why.
  const why = item.disabled ? t(`designer.why.${item.disabled}`) : undefined;
  const { setNodeRef, listeners, isDragging } = useDraggable({ id: PALETTE_ID + item.id, data: { type: "palette", id: item.id }, disabled: why !== undefined });
  const label = names.itemLabel(item);
  return (
    <li>
      <Tooltip content={why ?? names.itemTip(item)} relationship="description" positioning="after">
        <Button
          ref={setNodeRef}
          className={mergeClasses(styles.item, isDragging && styles.dragging)}
          appearance="subtle"
          size="small"
          icon={iconOfItem(item)}
          onPointerDown={why ? undefined : (listeners?.onPointerDown as React.PointerEventHandler<HTMLButtonElement> | undefined)}
          onClick={() => ctl.add(item)}
          disabledFocusable={why !== undefined}
          data-tool={item.id}
          data-tool-disabled={item.disabled}
        >
          {label}
        </Button>
      </Tooltip>
    </li>
  );
}

/** The collapse button: points at the edge the pane folds into (the left in English, the right in Hebrew). */
export function CollapseButton({ open, onToggle, side, labelOpen, labelClose }: { open: boolean; onToggle(): void; side: "start" | "end"; labelOpen: string; labelClose: string }) {
  const rtl = typeof document !== "undefined" && document.documentElement.dir === "rtl";
  const left = (side === "start") !== rtl;
  // There are only left-pointing panel icons: the one for a pane on the right is the same icon turned around.
  const flip = left ? undefined : { transform: "scaleX(-1)" };
  const icon = open ? <PanelLeftContract16Regular style={flip} /> : <PanelLeftExpand16Regular style={flip} />;
  return <IconButton label={open ? labelClose : labelOpen} icon={icon} onClick={onToggle} />;
}

/** The toolbox folded into a rail: a button to open it, and the basic elements as icons. */
function ToolboxRail({ onToggle }: { onToggle(): void }) {
  const ctl = useController();
  const names = useNames();
  const t = useT();
  const styles = useStyles();
  return (
    <section className={styles.rail} aria-label={t("designer.toolbox")} data-designer-rail="toolbox">
      <CollapseButton open={false} onToggle={onToggle} side="start" labelOpen={t("designer.pane.toolbox.expand")} labelClose={t("designer.pane.toolbox.collapse")} />
      {ctl.palette
        .filter((p) => p.simple)
        .map((p) => (
          <IconButton key={p.id} label={names.itemLabel(p)} icon={iconOfItem(p)} disabled={p.disabled !== undefined} onClick={() => ctl.add(p)} />
        ))}
      <IconButton label={t("designer.tool.button")} icon={<Button16Regular />} onClick={() => ctl.addButton()} />
    </section>
  );
}

/** What can be added to the screen. Drag an item onto the screen, or press it to add it after the selection. */
export function Toolbox({ open = true, onToggle }: { open?: boolean; onToggle?: () => void }) {
  const ctl = useController();
  const t = useT();
  const styles = useStyles();
  const basic = ctl.palette.filter((p) => p.simple && p.kind !== "part");
  const more = ctl.palette.filter((p) => !p.simple && p.kind !== "part");
  const parts = ctl.palette.filter((p) => p.kind === "part");
  if (!open) return <ToolboxRail onToggle={() => onToggle?.()} />;
  return (
    <section className={styles.root} aria-label={t("designer.toolbox")}>
      <div className={styles.headRow}>
        <h3 className={styles.head}>{t("designer.toolbox")}</h3>
        {onToggle && <CollapseButton open onToggle={onToggle} side="start" labelOpen={t("designer.pane.toolbox.expand")} labelClose={t("designer.pane.toolbox.collapse")} />}
      </div>
      <p className={styles.hint}>{t("designer.toolbox.hint")}</p>
      <ul className={styles.list}>
        {basic.map((p) => (
          <Tool key={p.id} item={p} />
        ))}
      </ul>
      {more.length > 0 && (
        <div className={styles.group} role="group" aria-label={t("designer.toolbox.more")}>
          <h4 className={styles.head}>{t("designer.toolbox.more")}</h4>
          <ul className={styles.list}>
            {more.map((p) => (
              <Tool key={p.id} item={p} />
            ))}
          </ul>
        </div>
      )}
      <div className={styles.group} role="group" aria-label={t("designer.toolbox.buttons")}>
        <h4 className={styles.head}>{t("designer.toolbox.buttons")}</h4>
        <ul className={styles.list}>
          <li>
            <Tooltip content={t("designer.tool.button.tip")} relationship="description" positioning="after">
              <Button
                className={styles.item}
                appearance="subtle"
                size="small"
                icon={<Button16Regular />}
                // Drag it onto the footer of the screen; a press that does not move still adds it after the selected button.
                onPointerDown={(e) =>
                  startToolButtonDrag(e, {
                    label: t("designer.tool.button"),
                    rtl: ctl.lang === "he",
                    items: () => ctl.model.buttons,
                    onDrop: (d) => ctl.addButtonAt(d.index, d.side),
                    onMiss: () => ctl.announce(t("designer.announce.button.dropMiss")),
                  })
                }
                onClick={() => ctl.addButton()}
                data-tool="button"
              >
                {t("designer.tool.button")}
              </Button>
            </Tooltip>
          </li>
        </ul>
      </div>
      {parts.length > 0 && (
        <div className={styles.group} role="group" aria-label={t("designer.toolbox.parts")}>
          <h4 className={styles.head}>{t("designer.toolbox.parts")}</h4>
          <ul className={styles.list}>
            {parts.map((p) => (
              <Tool key={p.id} item={p} />
            ))}
          </ul>
        </div>
      )}
    </section>
  );
}
