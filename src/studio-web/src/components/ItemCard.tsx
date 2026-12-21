import { Button, Menu, MenuItem, MenuList, MenuPopover, MenuTrigger, Tooltip, makeStyles, tokens } from "@fluentui/react-components";
import { Add16Regular, ArrowDown16Regular, ArrowUp16Regular, ChevronDown16Regular, ChevronRight16Regular, MoreHorizontal16Regular } from "@fluentui/react-icons";
import { Children, useId, useState, type ReactElement, type ReactNode } from "react";
import { useT } from "../state/context";
import { space, typeScale } from "../theme/tokens";
import { EmptyState } from "./EmptyState";
import { IconButton } from "./IconButton";

const useStyles = makeStyles({
  card: { display: "flex", flexDirection: "column", gap: space.s4, padding: space.s4, border: `1px solid ${tokens.colorNeutralStroke2}`, borderRadius: tokens.borderRadiusMedium, backgroundColor: tokens.colorNeutralBackground1, minWidth: 0 },
  nested: { border: "none", padding: 0, paddingBlockStart: space.s3, borderRadius: 0, borderTop: `1px solid ${tokens.colorNeutralStroke2}`, backgroundColor: "transparent" },
  head: { display: "flex", alignItems: "center", gap: space.s2, minWidth: 0 },
  toggle: { display: "flex", alignItems: "center", gap: space.s2, minWidth: 0, flexGrow: 1, justifyContent: "flex-start", textAlign: "start", paddingInline: space.s1, minHeight: "32px" },
  titles: { display: "flex", alignItems: "baseline", gap: space.s3, minWidth: 0, flexWrap: "wrap" },
  title: { ...typeScale.bodyStrong, overflowWrap: "anywhere" },
  summary: { ...typeScale.body, color: tokens.colorNeutralForeground2, overflowWrap: "anywhere" },
  actions: { display: "flex", alignItems: "center", gap: space.s1, flexShrink: 0, marginInlineStart: "auto" },
  body: { display: "flex", flexDirection: "column", gap: space.s4 },
  list: { listStyle: "none", margin: 0, padding: 0, display: "flex", flexDirection: "column", gap: space.s3 },
  footer: { display: "flex", gap: space.s2, alignItems: "center", flexWrap: "wrap" },
});

export interface ItemAction {
  id: string;
  /** Tooltip, accessible name and menu text. */
  label: string;
  icon?: ReactElement;
  onClick: () => void;
  disabled?: boolean;
  /** Put it in the "more actions" menu instead of a button on the card. */
  menu?: boolean;
}

export interface ItemCardProps {
  title: string;
  /** One line that tells the state without opening the card. */
  summary?: string;
  /** Titles such as paths and names are left to right. */
  ltrTitle?: boolean;
  actions?: readonly ItemAction[];
  /** Body can be collapsed with the header. Default true; set false for an always open card. */
  collapsible?: boolean;
  defaultExpanded?: boolean;
  /** Controlled: the page decides whether the card is open (for example one open card at a time). `onExpandedChange` is told about a click on the header. */
  expanded?: boolean;
  onExpandedChange?: (open: boolean) => void;
  /** Inside another item: no border of its own, only a divider. A card never sits in a card. */
  nested?: boolean;
  /** Accessible name of the "more actions" menu. */
  moreLabel?: string;
  children?: ReactNode;
}

/** The one bordered container for list items: title, summary line, actions, and an expandable body. Never put a card in a card. */
export function ItemCard({ title, summary, ltrTitle, actions = [], collapsible = true, defaultExpanded = true, expanded: controlled, onExpandedChange, nested, moreLabel, children }: ItemCardProps) {
  const styles = useStyles();
  const t = useT();
  const [open, setOpen] = useState(defaultExpanded);
  const body = useId();
  const isOpen = controlled ?? open;
  const expanded = !collapsible || isOpen;
  const direct = actions.filter((a) => !a.menu);
  const menu = actions.filter((a) => a.menu);
  const heading = (
    <span className={styles.titles}>
      <span className={`${styles.title} ${ltrTitle ? "ltr" : ""}`}>{title}</span>
      {summary && <span className={styles.summary}>{summary}</span>}
    </span>
  );
  return (
    <div className={`${styles.card} ${nested ? styles.nested : ""}`} role="group" aria-label={title}>
      <div className={styles.head}>
        {collapsible ? (
          <Button appearance="transparent" className={styles.toggle} aria-expanded={expanded} aria-controls={body} icon={expanded ? <ChevronDown16Regular /> : <ChevronRight16Regular className="mirror" />} onClick={() => {
            setOpen(!isOpen);
            onExpandedChange?.(!isOpen);
          }}>
            {heading}
          </Button>
        ) : (
          <div className={styles.toggle}>{heading}</div>
        )}
        <div className={styles.actions}>
          {direct.map((a) => (
            <IconButton key={a.id} label={a.label} icon={a.icon ?? <MoreHorizontal16Regular />} disabled={a.disabled} onClick={a.onClick} />
          ))}
          {menu.length > 0 && (
            <Menu>
              <MenuTrigger disableButtonEnhancement>
                <Tooltip content={moreLabel ?? t("item.moreActions", { name: title })} relationship="label">
                  <Button appearance="subtle" size="small" icon={<MoreHorizontal16Regular />} aria-label={moreLabel ?? t("item.moreActions", { name: title })} />
                </Tooltip>
              </MenuTrigger>
              <MenuPopover>
                <MenuList>
                  {menu.map((a) => (
                    <MenuItem key={a.id} icon={a.icon} disabled={a.disabled} onClick={a.onClick}>
                      {a.label}
                    </MenuItem>
                  ))}
                </MenuList>
              </MenuPopover>
            </Menu>
          )}
        </div>
      </div>
      {expanded && children !== undefined && children !== null && <div id={body} className={styles.body}>{children}</div>}
    </div>
  );
}

/** "Move up" and "Move down" menu actions for item `index` of `count`. Empty when there is nothing to reorder. */
export function moveActions(index: number, count: number, onMove: (from: number, to: number) => void, t: ReturnType<typeof useT>, name: string): ItemAction[] {
  if (count < 2) return [];
  return [
    { id: "up", label: t("item.moveUp", { name }), icon: <ArrowUp16Regular />, menu: true, disabled: index === 0, onClick: () => onMove(index, index - 1) },
    { id: "down", label: t("item.moveDown", { name }), icon: <ArrowDown16Regular />, menu: true, disabled: index === count - 1, onClick: () => onMove(index, index + 1) },
  ];
}

export interface ItemListProps {
  /** Accessible name of the list. */
  label: string;
  addLabel: string;
  onAdd: () => void;
  /** One sentence that teaches what belongs in the list. Shown instead of the list while it is empty. */
  empty: string;
  /** The ItemCards. */
  children?: ReactNode;
  /** Optional sentence that applies to every item. */
  note?: string;
}

/** A list of ItemCards with one add button and an empty state. Reordering comes from `moveActions` on each card (offered when there is more than one). */
export function ItemList({ label, addLabel, onAdd, empty, children, note }: ItemListProps) {
  const styles = useStyles();
  const items = Children.toArray(children);
  const add = (
    <Button icon={<Add16Regular />} onClick={onAdd}>
      {addLabel}
    </Button>
  );
  return (
    <>
      {note && <p className={styles.summary}>{note}</p>}
      {items.length === 0 ? (
        <EmptyState text={empty} action={add} />
      ) : (
        <>
          <ul className={styles.list} aria-label={label}>
            {items.map((c, i) => (
              <li key={i}>{c}</li>
            ))}
          </ul>
          <div className={styles.footer}>{add}</div>
        </>
      )}
    </>
  );
}
