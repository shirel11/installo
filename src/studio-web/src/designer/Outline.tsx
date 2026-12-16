// The outline of a screen: its parts from top to bottom, built-in ones (logo, title, subtitle, hint, manufacturer, footer buttons) and the person's own
// blocks. A row selects the same element as a click on the canvas; the own blocks can be dragged (or moved with the buttons) to a new place.
import { Button, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { ArrowDown16Regular, ArrowUp16Regular, Button16Regular, Building16Regular, CheckmarkCircle16Regular, ChevronDown16Regular, ChevronRight16Regular, Image16Regular, Info16Regular, LockClosed12Regular, TextDescription16Regular, TextFont16Regular } from "@fluentui/react-icons";
import { useRef, useState, type DragEvent, type KeyboardEvent, type ReactElement } from "react";
import { useStudio, useT } from "../state/context";
import { locate, whyNot, type BlockNode, type Container, type Drop } from "../screens/experience/blocks";
import { builtinKey, headParts, type BuiltinId } from "./builtinParts";
import { iconOfNode, useNames } from "./names";
import { isolateRuns } from "./replica";
import { useController } from "./useController";

const useStyles = makeStyles({
  root: { display: "flex", flexDirection: "column", gap: "4px", minWidth: 0 },
  head: { display: "flex", alignItems: "center", gap: "4px" },
  title: { margin: 0, flexGrow: 1, fontSize: "12px", lineHeight: "16px", fontWeight: 600, color: tokens.colorNeutralForeground2 },
  hint: { margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground3 },
  list: { display: "flex", flexDirection: "column", margin: 0, padding: 0, listStyle: "none", maxHeight: "148px", overflowY: "auto", border: `1px solid ${tokens.colorNeutralStroke2}`, borderRadius: tokens.borderRadiusMedium, backgroundColor: tokens.colorNeutralBackground1 },
  row: {
    position: "relative",
    display: "flex",
    alignItems: "center",
    gap: "6px",
    minHeight: "28px",
    paddingBlock: "2px",
    paddingInlineEnd: "4px",
    fontSize: "12px",
    lineHeight: "16px",
    color: tokens.colorNeutralForeground1,
    cursor: "default",
    ":hover": { backgroundColor: tokens.colorNeutralBackground1Hover },
  },
  selected: { backgroundColor: tokens.colorBrandBackground2, color: tokens.colorBrandForeground2, ":hover": { backgroundColor: tokens.colorBrandBackground2Hover } },
  main: {
    display: "flex",
    alignItems: "center",
    gap: "6px",
    flexGrow: 1,
    minWidth: 0,
    textAlign: "start",
    background: "none",
    border: "none",
    padding: 0,
    paddingBlock: "3px",
    font: "inherit",
    color: "inherit",
    cursor: "inherit",
    ":focus-visible": { outline: `2px solid ${tokens.colorStrokeFocus2}`, outlineOffset: "-2px" },
  },
  name: { overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap", minWidth: 0 },
  fixed: { color: tokens.colorNeutralForeground3, flexShrink: 0, display: "inline-flex" },
  yours: { cursor: "grab" },
  actions: { display: "inline-flex", flexShrink: 0 },
  above: { "::before": { content: '""', position: "absolute", insetInline: 0, top: "-1px", height: "2px", backgroundColor: tokens.colorBrandBackground } },
  below: { "::after": { content: '""', position: "absolute", insetInline: 0, bottom: "-1px", height: "2px", backgroundColor: tokens.colorBrandBackground } },
  refused: { "::after": { content: '""', position: "absolute", insetInline: 0, bottom: "-1px", height: "2px", backgroundColor: tokens.colorPaletteRedBorder2 } },
  empty: { margin: 0, padding: "6px 8px", fontSize: "12px", color: tokens.colorNeutralForeground3 },
  foot: { color: tokens.colorNeutralForeground2, fontWeight: 600 },
});

/** Icon of a built-in part. */
export function BuiltinIcon({ id }: { id: BuiltinId }): ReactElement {
  switch (id) {
    case "logo":
      return <Image16Regular />;
    case "title":
      return <TextFont16Regular />;
    case "subtitle":
      return <TextDescription16Regular />;
    case "hint":
      return <Info16Regular />;
    case "manufacturer":
      return <Building16Regular />;
    case "status":
      return <CheckmarkCircle16Regular />;
  }
}

type Entry =
  | { type: "builtin"; id: BuiltinId; key: string }
  | { type: "node"; node: BlockNode; depth: number; key: string }
  | { type: "footer"; key: string }
  | { type: "button"; key: string; index: number };

const OPEN_KEY = "installo.designer.outline";
const loadOpen = (): boolean => {
  try {
    return localStorage.getItem(OPEN_KEY) !== "closed";
  } catch {
    return true;
  }
};

/** The entries of the outline of the current screen, in the order of the screen. Pure of the DOM, for tests. */
export function outlineEntries(ctl: Pick<ReturnType<typeof useController>, "model" | "target">, manufacturer: boolean): Entry[] {
  const { model } = ctl;
  const out: Entry[] = headParts(model.screen).map((id) => ({ type: "builtin", id, key: builtinKey(id) }));
  const walk = (nodes: BlockNode[], depth: number) => {
    for (const n of nodes) {
      out.push({ type: "node", node: n, depth, key: n.key });
      if (n.kind === "group") walk(n.children, depth + 1);
      if (n.kind === "columns") for (const c of n.columns) walk(c, depth + 1);
    }
  };
  walk(model.nodes, 0);
  if (model.screen === "welcome" && manufacturer) out.push({ type: "builtin", id: "manufacturer", key: builtinKey("manufacturer") });
  out.push({ type: "footer", key: "footer" });
  model.buttons.forEach((b, index) => out.push({ type: "button", key: b.key, index }));
  return out;
}

/** The outline of the screen in the properties pane: select, reorder by dragging or with the arrows. */
export function Outline() {
  const ctl = useController();
  const t = useT();
  const names = useNames();
  const styles = useStyles();
  const { project } = useStudio();
  const { model } = ctl;
  const [open, setOpen] = useState(loadOpen);
  const [over, setOver] = useState<{ key: string; after: boolean; refused: boolean } | null>(null);
  const dragKey = useRef<string | null>(null);
  const entries = outlineEntries(ctl, (project.product.manufacturer ?? "") !== "");
  const screenName = ctl.target.kind === "page" ? ctl.target.page.title || ctl.target.page.id : t(`experience.page.${ctl.target.name}`);

  const toggle = () => {
    const next = !open;
    setOpen(next);
    try {
      localStorage.setItem(OPEN_KEY, next ? "open" : "closed");
    } catch {
      /* kept in memory only */
    }
  };

  // Where a drop on `entry` (above or below its middle) puts the dragged block: inside the list of that block, or at the start / end of the screen for a built-in row.
  const dropFor = (entry: Entry, after: boolean): { drop: Drop; container: Container } | undefined => {
    const top = ctl.containers[0]!;
    if (entry.type === "node") {
      const at = locate(model, entry.node);
      if (!at) return undefined;
      return { drop: { container: at.container.path, index: at.index + (after ? 1 : 0) }, container: at.container };
    }
    // Built-in rows above the blocks put the block first; the manufacturer and the footer put it last.
    const head = entry.type === "builtin" && entry.id !== "manufacturer";
    return { drop: { container: top.path, index: head ? 0 : top.nodes.length }, container: top };
  };

  const dragged = (): BlockNode | undefined => (dragKey.current ? ctl.containers.flatMap((c) => c.nodes).find((n) => n.key === dragKey.current) : undefined);

  const onDragOver = (e: DragEvent<HTMLElement>, entry: Entry) => {
    const node = dragged();
    if (!node) return;
    const r = e.currentTarget.getBoundingClientRect();
    const after = e.clientY > r.top + r.height / 2;
    const target = dropFor(entry, after);
    if (!target) return;
    const refused = whyNot(model, { kind: node.kind, part: node.part, node }, target.container) !== undefined;
    e.preventDefault();
    e.dataTransfer.dropEffect = refused ? "none" : "move";
    setOver((o) => (o && o.key === entry.key && o.after === after && o.refused === refused ? o : { key: entry.key, after, refused }));
  };
  const onDrop = (e: DragEvent<HTMLElement>, entry: Entry) => {
    const node = dragged();
    const state = over;
    dragKey.current = null;
    setOver(null);
    if (!node || !state) return;
    e.preventDefault();
    const target = dropFor(entry, state.after);
    if (!target) return;
    if (state.refused) {
      ctl.announce(t("designer.outline.dropNone"));
      return;
    }
    const at = locate(model, node);
    const same = at && at.container.key === target.container.key;
    // Dropping where the block already is changes nothing.
    if (same && (target.drop.index === at.index || target.drop.index === at.index + 1)) return;
    ctl.move(node, target.drop);
  };

  const rowKeys = (e: KeyboardEvent<HTMLElement>, node?: BlockNode) => {
    if (node && e.altKey && (e.key === "ArrowUp" || e.key === "ArrowDown")) {
      e.preventDefault();
      ctl.step(node, e.key === "ArrowUp" ? -1 : 1);
    }
  };

  const row = (entry: Entry): ReactElement => {
    const selected = ctl.selected === entry.key || (entry.type === "builtin" && ctl.selected === entry.key);
    const cls = mergeClasses(styles.row, selected && styles.selected, over?.key === entry.key && (over.refused ? styles.refused : over.after ? styles.below : styles.above));
    if (entry.type === "builtin") {
      const label = t(`designer.builtin.${entry.id}` as never);
      return (
        <li key={entry.key} className={cls} style={{ paddingInlineStart: 8 }} onDragOver={(e) => onDragOver(e, entry)} onDrop={(e) => onDrop(e, entry)} data-outline={entry.key}>
          <button type="button" data-outline-main="" className={styles.main} aria-label={`${label}, ${t("designer.outline")}`} aria-current={selected ? "true" : undefined} onClick={() => ctl.select(entry.key, true)}>
            <BuiltinIcon id={entry.id} />
            <span className={styles.name}>{label}</span>
          </button>
          <span className={styles.fixed} role="img" title={t("designer.outline.fixed")} aria-label={t("designer.outline.fixed")}>
            <LockClosed12Regular />
          </span>
        </li>
      );
    }
    if (entry.type === "footer") {
      return (
        <li key={entry.key} className={mergeClasses(styles.row, styles.foot)} style={{ paddingInlineStart: 8 }} onDragOver={(e) => onDragOver(e, entry)} onDrop={(e) => onDrop(e, entry)} data-outline="footer">
          <Button16Regular />
          <span className={styles.name}>{t("designer.outline.footer")}</span>
        </li>
      );
    }
    if (entry.type === "button") {
      const item = model.buttons[entry.index]!;
      return (
        <li key={entry.key} className={cls} style={{ paddingInlineStart: 22 }} data-outline={entry.key}>
          <button type="button" data-outline-main="" className={styles.main} aria-label={`${ctl.buttonName(item)}, ${t("designer.outline")}`} aria-current={selected ? "true" : undefined} onClick={() => ctl.select(entry.key, true)}>
            <Button16Regular />
            <span className={styles.name}>{isolateRuns(ctl.buttonName(item))}</span>
          </button>
        </li>
      );
    }
    const n = entry.node;
    const at = locate(model, n);
    const locked = !ctl.canDelete(n) && n.kind === "part";
    const first = at?.index === 0;
    const last = at ? at.index === at.container.nodes.length - 1 : true;
    return (
      <li
        key={entry.key}
        className={cls}
        style={{ paddingInlineStart: 8 + entry.depth * 14 }}
        draggable
        onDragStart={(e) => {
          dragKey.current = n.key;
          e.dataTransfer.effectAllowed = "move";
          e.dataTransfer.setData("text/plain", n.key);
        }}
        onDragEnd={() => {
          dragKey.current = null;
          setOver(null);
        }}
        onDragOver={(e) => onDragOver(e, entry)}
        onDragLeave={() => setOver((o) => (o?.key === entry.key ? null : o))}
        onDrop={(e) => onDrop(e, entry)}
        data-outline={entry.key}
        data-outline-yours=""
      >
        <button type="button" data-outline-main="" className={mergeClasses(styles.main, styles.yours)} aria-current={selected ? "true" : undefined} aria-label={`${names.blockName(n)}, ${t("designer.outline")}`} onClick={() => ctl.select(entry.key, true)} onKeyDown={(e) => rowKeys(e, n)} title={t("designer.outline.yours")}>
          {iconOfNode(n)}
          <span className={styles.name}>{isolateRuns(names.blockName(n))}</span>
        </button>
        {locked && (
          <span className={styles.fixed} aria-hidden="true">
            <LockClosed12Regular />
          </span>
        )}
        {selected && (
          <span className={styles.actions}>
            <Button size="small" appearance="subtle" icon={<ArrowUp16Regular />} aria-label={t("designer.outline.up")} disabledFocusable={first} onClick={() => ctl.step(n, -1)} />
            <Button size="small" appearance="subtle" icon={<ArrowDown16Regular />} aria-label={t("designer.outline.down")} disabledFocusable={last} onClick={() => ctl.step(n, 1)} />
          </span>
        )}
      </li>
    );
  };

  return (
    <section className={styles.root} aria-label={t("designer.outline")} data-designer-outline="">
      <div className={styles.head}>
        <Button size="small" appearance="transparent" icon={open ? <ChevronDown16Regular /> : <ChevronRight16Regular />} aria-expanded={open} onClick={toggle}>
          {t("designer.outline")}
        </Button>
      </div>
      {open && (
        <>
          <ul className={styles.list} aria-label={t("designer.outline.list", { name: screenName })} title={t("designer.outline.hint")}>
            {entries.map(row)}
            {model.nodes.length === 0 && <li className={styles.empty}>{t("designer.outline.empty")}</li>}
          </ul>
        </>
      )}
    </section>
  );
}
