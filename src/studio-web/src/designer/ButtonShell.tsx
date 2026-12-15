// Footer buttons on the canvas: selectable, reorderable by pointer and keyboard, text editable in place, with the small floating bar.
import { Button, Tooltip, makeStyles, tokens } from "@fluentui/react-components";
import { ArrowLeft16Regular, ArrowRight16Regular, Delete16Regular, Eye16Regular, EyeOff16Regular, LockClosed16Regular, ReOrderDotsVertical16Regular } from "@fluentui/react-icons";
import { cloneElement, useEffect, useRef, type KeyboardEvent as ReactKeyboardEvent, type PointerEvent as ReactPointerEvent, type ReactElement } from "react";
import { useT } from "../state/context";
import type { ButtonItem } from "../screens/experience/buttons";
import { whyNotHide } from "../screens/experience/buttons";
import { useBarPlacement, type Box } from "./barPlacement";
import { footerDropAt, footerLine } from "./footerDrag";
import type { ButtonRenderInfo } from "./replica";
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
  name: { display: "flex", alignItems: "center", gap: "4px", paddingInline: "4px", maxWidth: "180px", overflow: "hidden", textOverflow: "ellipsis" },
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

/** Wraps the replica's element of one footer button. */
export function ButtonShell({ info, rtl, onEdit }: { info: ButtonRenderInfo; rtl: boolean; onEdit: (key: string) => void }) {
  const ctl = useController();
  const t = useT();
  const { item } = info;
  const selected = ctl.selected === item.key;
  const name = ctl.buttonName(item) + (item.hidden ? `, ${t("designer.button.hidden")}` : "");
  const drag = useRef<{ x: number; started: boolean; line?: ReturnType<typeof footerLine> } | null>(null);
  const cleanup = useRef<() => void>(() => undefined);
  useEffect(() => () => cleanup.current(), []);

  const onPointerDown = (e: ReactPointerEvent<HTMLElement>) => {
    if (e.button !== 0) return;
    const el = e.currentTarget;
    const footer = el.closest<HTMLElement>("[data-replica-footer]");
    if (!footer) return;
    drag.current = { x: e.clientX, started: false };
    // A standard button only moves along its side; a custom one can also cross to the other side of the footer, which changes its `side`.
    const dropAt = (clientX: number) => footerDropAt(footer, ctl.model.buttons, rtl, clientX, item.key, item.std ? "end" : undefined);
    const move = (ev: PointerEvent) => {
      const d = drag.current;
      if (!d) return;
      if (!d.started && Math.abs(ev.clientX - d.x) < 4) return;
      if (!d.started) {
        d.started = true;
        ctl.select(item.key);
        d.line = footerLine(footer);
      }
      d.line?.move(dropAt(ev.clientX).x);
    };
    const up = (ev: PointerEvent) => {
      const d = drag.current;
      cleanup.current();
      if (d?.started) {
        const drop = dropAt(ev.clientX);
        if (item.std) ctl.moveButtonTo(item, drop.index);
        else ctl.moveButtonToSide(item, drop.index, drop.side);
        // The click that follows the drag must not toggle anything.
        window.addEventListener("click", (c) => c.stopPropagation(), { capture: true, once: true });
      }
    };
    cleanup.current = () => {
      window.removeEventListener("pointermove", move);
      window.removeEventListener("pointerup", up);
      drag.current?.line?.remove();
      drag.current = null;
      cleanup.current = () => undefined;
    };
    window.addEventListener("pointermove", move);
    window.addEventListener("pointerup", up);
  };

  const onKeyDown = (e: ReactKeyboardEvent<HTMLElement>) => {
    if (e.target !== e.currentTarget) return;
    const mod = e.ctrlKey || e.metaKey;
    const eat = () => {
      e.preventDefault();
      e.stopPropagation();
    };
    const all = ctl.model.buttons;
    if (e.altKey && (e.key === "ArrowLeft" || e.key === "ArrowRight")) {
      eat();
      // The key points at the screen; in a right to left footer the list runs the other way.
      const dir = (e.key === "ArrowRight") !== rtl ? 1 : -1;
      ctl.stepButton(item, dir);
    } else if (!e.altKey && !mod && (e.key === "ArrowLeft" || e.key === "ArrowRight")) {
      eat();
      const dir = (e.key === "ArrowRight") !== rtl ? 1 : -1;
      const next = all[item.index + dir];
      if (next) ctl.select(next.key, true);
    } else if (e.key === "Delete" || (e.key === "Backspace" && !mod)) {
      eat();
      if (ctl.canDeleteButton(item)) ctl.removeButton(item);
      else ctl.toggleButtonHidden(item);
    } else if (!mod && (e.key === "Enter" || e.key === "F2")) {
      eat();
      onEdit(item.key);
    } else if (e.key === "Escape") {
      eat();
      ctl.select(null, true);
    }
  };

  const current = ctl.selected !== null && ctl.model.buttons.some((b) => b.key === ctl.selected) ? ctl.selected : undefined;
  return cloneElement(info.element as ReactElement<Record<string, unknown>>, {
    role: "button",
    tabIndex: current ? (current === item.key ? 0 : -1) : -1,
    "aria-label": name,
    "aria-current": selected ? "true" : undefined,
    "aria-describedby": undefined,
    onPointerDown,
    onKeyDown,
    onFocus: (e: React.FocusEvent<HTMLElement>) => {
      if (e.target === e.currentTarget && !selected) ctl.select(item.key);
    },
  });
}

/** Name chip and the floating bar of the selected footer button. */
export function ButtonBar({ item, sel, bounds, rtl }: { item: ButtonItem; sel: Box; bounds: { w: number; h: number }; rtl: boolean }) {
  const placed = useBarPlacement(sel, bounds, rtl);
  const ctl = useController();
  const t = useT();
  const styles = useStyles();
  const name = ctl.buttonName(item);
  const total = ctl.model.buttons.length;
  const tool = (label: string, icon: React.ReactElement, onClick: () => void, disabled = false) => (
    <Tooltip content={label} relationship="label">
      <Button className={styles.tool} appearance="transparent" size="small" icon={icon} aria-label={label} disabledFocusable={disabled} onClick={onClick} />
    </Tooltip>
  );
  const why = whyNotHide(item);
  // "Earlier" is the leading side of the footer: the left in English, the right in Hebrew.
  const earlierIcon = rtl ? <ArrowRight16Regular /> : <ArrowLeft16Regular />;
  const laterIcon = rtl ? <ArrowLeft16Regular /> : <ArrowRight16Regular />;
  return (
    <div ref={placed.ref} className={styles.bar} style={placed.style} role="toolbar" aria-label={t("designer.bar", { name })} data-designer-chrome="" data-designer-button-bar="">
      <span className={styles.handle} aria-hidden="true">
        <ReOrderDotsVertical16Regular />
      </span>
      <span className={styles.name} aria-hidden="true">
        {name}
        {why && <LockClosed16Regular />}
      </span>
      <span className={styles.sep} aria-hidden="true" />
      {tool(t("designer.button.moveEarlier"), earlierIcon, () => ctl.stepButton(item, -1), item.index === 0)}
      {tool(t("designer.button.moveLater"), laterIcon, () => ctl.stepButton(item, 1), item.index >= total - 1)}
      {item.std
        ? tool(item.hidden ? t("designer.button.show") : why ? t("designer.button.why.nextHidden") : t("designer.button.hide"), item.hidden ? <Eye16Regular /> : <EyeOff16Regular />, () => ctl.toggleButtonHidden(item), !item.hidden && why !== undefined)
        : tool(t("designer.button.delete"), <Delete16Regular />, () => ctl.removeButton(item))}
    </div>
  );
}
