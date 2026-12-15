import { Badge, Button, makeStyles, tokens } from "@fluentui/react-components";
import { Prohibited16Regular, ChevronDown16Regular, ChevronRight16Regular, Document16Regular, Folder16Regular, FolderOpen16Regular, Window16Regular } from "@fluentui/react-icons";
import { useState } from "react";
import { useT } from "../../state/context";
import { space, typeScale } from "../../theme/tokens";
import { IconButton } from "../../components/IconButton";
import { formatSize, type TreeFile, type TreeNode } from "./tree";

const useStyles = makeStyles({
  list: { listStyle: "none", margin: 0, padding: 0, display: "flex", flexDirection: "column" },
  sub: { listStyle: "none", margin: 0, paddingBlock: 0, paddingInlineStart: space.s5, display: "flex", flexDirection: "column", borderInlineStartWidth: "1px", borderInlineStartStyle: "solid", borderInlineStartColor: tokens.colorNeutralStroke2, marginInlineStart: space.s3 },
  row: { display: "flex", alignItems: "center", gap: space.s2, minHeight: "28px", ...typeScale.body, minWidth: 0, "&:hover .leave-out, &:focus-within .leave-out": { opacity: 1 } },
  leave: { opacity: 0, "@media (hover: none)": { opacity: 1 } },
  folderButton: { justifyContent: "flex-start", textAlign: "start", minWidth: 0, flexGrow: 1, paddingInline: space.s1 },
  name: { overflowWrap: "anywhere", minWidth: 0 },
  meta: { marginInlineStart: "auto", color: tokens.colorNeutralForeground3, ...typeScale.caption, flexShrink: 0, paddingInlineStart: space.s3 },
  icon: { display: "flex", color: tokens.colorNeutralForeground3, flexShrink: 0 },
  more: { color: tokens.colorNeutralForeground3, ...typeScale.caption, paddingBlock: space.s1 },
});

const FILE_LIMIT = 100;

function Branch({ node, main, open, toggle, onLeaveOut }: { node: TreeNode; main?: string; open: Set<string>; toggle: (p: string) => void; onLeaveOut?: (f: TreeFile) => void }) {
  const styles = useStyles();
  const t = useT();
  const files = node.files.slice(0, FILE_LIMIT);
  return (
    <>
      {node.folders.map((f) => {
        const isOpen = open.has(f.path);
        return (
          <li key={f.path}>
            <div className={styles.row}>
              <Button appearance="transparent" size="small" className={styles.folderButton} aria-expanded={isOpen} icon={isOpen ? <ChevronDown16Regular /> : <ChevronRight16Regular className="mirror" />} onClick={() => toggle(f.path)}>
                <span className={styles.icon} aria-hidden="true">{isOpen ? <FolderOpen16Regular /> : <Folder16Regular />}</span>
                <span className={`${styles.name} ltr`}>{f.name}</span>
              </Button>
              <span className={styles.meta}>{t("tree.folderMeta", { count: f.count, size: formatSize(f.size) })}</span>
            </div>
            {isOpen && (
              <ul className={styles.sub} aria-label={f.name}>
                <Branch node={f} main={main} open={open} toggle={toggle} onLeaveOut={onLeaveOut} />
              </ul>
            )}
          </li>
        );
      })}
      {files.map((f) => (
        <li key={f.path} className={styles.row}>
          <span className={styles.icon} aria-hidden="true">{f.path === main ? <Window16Regular /> : <Document16Regular />}</span>
          <span className={`${styles.name} ltr`}>{f.name}</span>
          {f.path === main && <Badge appearance="tint" color="brand" size="small">{t("tree.main")}</Badge>}
          <span className={styles.meta}>{formatSize(f.size)}</span>
          {onLeaveOut && f.rule !== undefined && f.rel !== undefined && (
            <span className={`${styles.leave} leave-out`}>
              <IconButton label={t("pick.tree.leaveOut", { path: f.path })} icon={<Prohibited16Regular />} onClick={() => onLeaveOut(f)} />
            </span>
          )}
        </li>
      ))}
      {node.files.length > files.length && <li className={styles.more}>{t("tree.moreFiles", { count: node.files.length - files.length })}</li>}
    </>
  );
}

/** The install folder as the user will find it: folders expand, the main program is marked, sizes are totals. */
export function ResultTree({ root, main, label, onLeaveOut }: { root: TreeNode; main?: string; label: string; /** Context action of a file that comes from a folder rule. */ onLeaveOut?: (f: TreeFile) => void }) {
  const styles = useStyles();
  const [open, setOpen] = useState<Set<string>>(() => new Set());
  const toggle = (p: string) =>
    setOpen((o) => {
      const n = new Set(o);
      if (!n.delete(p)) n.add(p);
      return n;
    });
  return (
    <ul className={styles.list} aria-label={label}>
      <Branch node={root} main={main} open={open} toggle={toggle} onLeaveOut={onLeaveOut} />
    </ul>
  );
}
