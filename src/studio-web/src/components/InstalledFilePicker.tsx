import { Button, Input, Popover, PopoverSurface, PopoverTrigger, Text, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import {
  Archive16Regular,
  ArrowLeft16Regular,
  ArrowRight16Regular,
  ChevronRight16Regular,
  Code16Regular,
  Database16Regular,
  Document16Regular,
  DocumentText16Regular,
  Folder16Regular,
  FolderOpen16Regular,
  Globe16Regular,
  Image16Regular,
  Search16Regular,
  Settings16Regular,
  Window16Regular,
} from "@fluentui/react-icons";
import { useEffect, useId, useMemo, useRef, useState, type KeyboardEvent, type ReactElement, type ReactNode } from "react";
import { formatSize } from "../screens/content/tree";
import { fileKind, parentOf, treeOf, useInstalledFiles, visibleRows, type FileKind, type FileRow } from "../state/installedFiles";
import { useStudio, useT } from "../state/context";

/** Height of one row and how many rows are drawn at most: a project with thousands of files still draws a few dozen rows. */
const ROW_H = 30;
const VIEW_H = 270;
const MAX_RENDERED = 50;

const useStyles = makeStyles({
  panel: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalS, width: "380px", maxWidth: "90vw" },
  head: { display: "flex", alignItems: "center", gap: tokens.spacingHorizontalXS, minWidth: 0 },
  title: { flexGrow: 1, fontWeight: tokens.fontWeightSemibold },
  scroller: {
    position: "relative",
    overflowY: "auto",
    overflowX: "hidden",
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusMedium,
    backgroundColor: tokens.colorNeutralBackground1,
  },
  canvas: { position: "relative", width: "100%" },
  row: {
    position: "absolute",
    insetInline: 0,
    height: `${ROW_H}px`,
    display: "flex",
    alignItems: "center",
    gap: tokens.spacingHorizontalXS,
    paddingInlineEnd: tokens.spacingHorizontalS,
    cursor: "pointer",
    boxSizing: "border-box",
    ":hover": { backgroundColor: tokens.colorNeutralBackground1Hover },
  },
  active: { backgroundColor: tokens.colorNeutralBackground1Selected, outline: `2px solid ${tokens.colorStrokeFocus2}`, outlineOffset: "-2px" },
  chevron: { width: "16px", flexShrink: 0, display: "inline-flex", color: tokens.colorNeutralForeground3, transitionProperty: "transform", transitionDuration: tokens.durationFaster, ":dir(rtl)": { transform: "scaleX(-1)" } },
  chevronOpen: { transform: "rotate(90deg)", ":dir(rtl)": { transform: "rotate(90deg)" } },
  icon: { flexShrink: 0, display: "inline-flex", color: tokens.colorNeutralForeground2 },
  folderIcon: { color: tokens.colorPaletteMarigoldForeground2 },
  programIcon: { color: tokens.colorBrandForeground1 },
  name: { flexGrow: 1, minWidth: 0, overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap", unicodeBidi: "plaintext", textAlign: "start" },
  dir: { color: tokens.colorNeutralForeground3, fontSize: tokens.fontSizeBase200, marginInlineStart: tokens.spacingHorizontalXS },
  meta: { flexShrink: 0, color: tokens.colorNeutralForeground3, fontSize: tokens.fontSizeBase200 },
  note: { padding: tokens.spacingHorizontalM, color: tokens.colorNeutralForeground3 },
  status: { color: tokens.colorNeutralForeground3, fontSize: tokens.fontSizeBase200 },
});

const ICONS: Record<FileKind, ReactElement> = {
  program: <Window16Regular />,
  library: <Code16Regular />,
  image: <Image16Regular />,
  document: <DocumentText16Regular />,
  web: <Globe16Regular />,
  config: <Settings16Regular />,
  archive: <Archive16Regular />,
  data: <Database16Regular />,
  other: <Document16Regular />,
};

export interface InstalledFilePanelProps {
  /** Called with the install-relative path (forward slashes, for example `bin/App.exe`) of the file the user chose. */
  onPick: (path: string) => void;
  /** Escape was pressed. */
  onClose?: () => void;
  /** Shows a back arrow in the header (when the panel is one view of a larger floating window). */
  onBack?: () => void;
  /** Only show files with these extensions (`.exe` or `exe`). Folders without a match are hidden. */
  extensions?: readonly string[];
}

/**
 * The content of the "Installed file" picker: a search box and the files the installer puts in the install folder, as a folder tree
 * (collapsed at first) or, while searching, a flat list. Only about 50 rows are drawn at a time, whatever the number of files.
 * Keyboard: Up/Down/Home/End move, Right/Left open and close folders (swapped in Hebrew), Enter chooses or toggles, Esc closes.
 */
export function InstalledFilePanel({ onPick, onClose, onBack, extensions }: InstalledFilePanelProps) {
  const t = useT();
  const styles = useStyles();
  const { locale } = useStudio();
  const rtl = locale === "he";
  const files = useInstalledFiles(true);
  const [query, setQuery] = useState("");
  const [expanded, setExpanded] = useState<ReadonlySet<string>>(new Set());
  const [active, setActive] = useState(0);
  const [top, setTop] = useState(0);
  const scroller = useRef<HTMLDivElement>(null);
  const id = useId();
  const root = useMemo(() => (files.state === "ok" ? treeOf(files.entries) : undefined), [files]);
  const { rows, more } = useMemo(() => (root ? visibleRows(root, expanded, query, extensions) : { rows: [] as FileRow[], more: 0 }), [root, expanded, query, extensions]);
  const searching = query.trim() !== "";
  const extKey = extensions?.join("|") ?? "";

  useEffect(() => {
    setActive(0);
    setTop(0);
    if (scroller.current) scroller.current.scrollTop = 0;
  }, [query, extKey]);

  const viewH = Math.min(VIEW_H, Math.max(rows.length, 1) * ROW_H);
  const first = Math.max(0, Math.min(Math.floor(top / ROW_H) - 10, Math.max(0, rows.length - MAX_RENDERED)));
  const shown = rows.slice(first, first + MAX_RENDERED);

  /** Keeps the active row in view (the row may not be drawn, so the scroll position is set directly). */
  const reveal = (i: number) => {
    const el = scroller.current;
    if (!el) return;
    if (i * ROW_H < el.scrollTop) el.scrollTop = i * ROW_H;
    else if ((i + 1) * ROW_H > el.scrollTop + viewH) el.scrollTop = (i + 1) * ROW_H - viewH;
    setTop(el.scrollTop);
  };
  const move = (i: number) => {
    const n = Math.max(0, Math.min(i, rows.length - 1));
    setActive(n);
    reveal(n);
  };

  const toggle = (path: string, want?: boolean) =>
    setExpanded((prev) => {
      const next = new Set(prev);
      const open = want ?? !prev.has(path);
      if (open) next.add(path);
      else next.delete(path);
      return next;
    });

  const choose = (row: FileRow) => (row.kind === "folder" ? toggle(row.path) : onPick(row.path));

  const onKey = (e: KeyboardEvent) => {
    const row = rows[active];
    const openKey = rtl ? "ArrowLeft" : "ArrowRight";
    const closeKey = rtl ? "ArrowRight" : "ArrowLeft";
    if (e.key === "ArrowDown") {
      e.preventDefault();
      move(active + 1);
    } else if (e.key === "ArrowUp") {
      e.preventDefault();
      move(active - 1);
    } else if (e.key === "Home" && !query) {
      e.preventDefault();
      move(0);
    } else if (e.key === "End" && !query) {
      e.preventDefault();
      move(rows.length - 1);
    } else if (e.key === "Enter") {
      e.preventDefault();
      if (row) choose(row);
    } else if (e.key === "Escape") {
      e.preventDefault();
      e.stopPropagation();
      onClose?.();
    } else if (!searching && row && e.key === openKey) {
      e.preventDefault();
      if (row.kind === "folder") {
        if (!row.expanded) toggle(row.path, true);
        else move(active + 1);
      }
    } else if (!searching && row && e.key === closeKey) {
      e.preventDefault();
      if (row.kind === "folder" && row.expanded) toggle(row.path, false);
      else {
        const parent = parentOf(row.path);
        const at = parent === "" ? -1 : rows.findIndex((r) => r.kind === "folder" && r.path === parent);
        if (at >= 0) move(at);
      }
    }
  };

  const body: ReactNode = (() => {
    if (files.state === "loading") return <div className={styles.note}>{t("inputs.file.loading")}</div>;
    if (files.state === "unavailable") return <div className={styles.note}>{t("inputs.file.unavailable")}</div>;
    if (files.state === "error") return <div className={styles.note}>{t("inputs.file.error", { message: files.message })}</div>;
    if (files.entries.length === 0) return <div className={styles.note}>{t("inputs.file.empty")}</div>;
    if (rows.length === 0) return <div className={styles.note}>{t("inputs.file.noMatch", { query })}</div>;
    return (
      <div
        ref={scroller}
        className={styles.scroller}
        style={{ height: viewH }}
        onScroll={(e) => setTop(e.currentTarget.scrollTop)}
      >
        <div className={styles.canvas} role="tree" id={`${id}-tree`} aria-label={t("inputs.file.treeLabel")} style={{ height: rows.length * ROW_H }}>
          {shown.map((row, k) => {
            const i = first + k;
            const kind = row.kind === "file" ? fileKind(row.name) : undefined;
            return (
              <div
                key={row.path}
                id={`${id}-${i}`}
                role="treeitem"
                aria-level={row.depth + 1}
                aria-selected={i === active}
                aria-expanded={row.kind === "folder" ? !!row.expanded : undefined}
                className={mergeClasses(styles.row, i === active && styles.active)}
                style={{ top: i * ROW_H, paddingInlineStart: `calc(${row.depth} * 16px + 8px)` }}
                onMouseMove={() => i !== active && setActive(i)}
                onClick={() => choose(row)}
                title={row.path}
              >
                {row.kind === "folder" ? (
                  <span className={mergeClasses(styles.chevron, row.expanded && styles.chevronOpen)} aria-hidden>
                    <ChevronRight16Regular />
                  </span>
                ) : (
                  <span className={styles.chevron} aria-hidden />
                )}
                <span className={mergeClasses(styles.icon, row.kind === "folder" && styles.folderIcon, kind === "program" && styles.programIcon)} aria-hidden>
                  {row.kind === "folder" ? row.expanded ? <FolderOpen16Regular /> : <Folder16Regular /> : ICONS[kind!]}
                </span>
                <Text className={styles.name} size={200}>
                  {row.name}
                  {row.dir ? <bdi dir="ltr" className={styles.dir}>{row.dir}</bdi> : null}
                </Text>
                <span className={styles.meta}>{row.kind === "folder" ? t("inputs.file.folderCount", { count: row.count }) : <bdi dir="ltr">{formatSize(row.size)}</bdi>}</span>
              </div>
            );
          })}
        </div>
      </div>
    );
  })();

  const status =
    files.state !== "ok" || files.entries.length === 0
      ? undefined
      : more > 0
        ? t("inputs.file.more", { shown: rows.length })
        : files.truncated
          ? t("inputs.file.truncated")
          : t("inputs.file.total", { count: files.total });

  return (
    <div className={styles.panel}>
      <div className={styles.head}>
        {onBack && <Button appearance="subtle" size="small" icon={rtl ? <ArrowRight16Regular /> : <ArrowLeft16Regular />} aria-label={t("inputs.file.back")} onClick={onBack} />}
        <Text className={styles.title}>{t("inputs.file.title")}</Text>
      </div>
      <Input
        autoFocus
        size="small"
        value={query}
        onChange={(_, d) => setQuery(d.value)}
        onKeyDown={onKey}
        placeholder={t("inputs.file.search")}
        aria-label={t("inputs.file.searchLabel")}
        aria-controls={`${id}-tree`}
        aria-activedescendant={rows[active] ? `${id}-${active}` : undefined}
        contentBefore={<Search16Regular />}
      />
      {body}
      {status && (
        <Text className={styles.status} role="status">
          {status}
        </Text>
      )}
    </div>
  );
}

export interface InstalledFilePickerProps extends Omit<InstalledFilePanelProps, "onBack" | "onClose"> {
  /** The button that opens the panel. Default: a small subtle button "Installed file...". */
  trigger?: ReactElement;
  disabled?: boolean;
}

/**
 * A button that opens the "Installed file" panel as a floating window (a popover, not a dialog) next to the button.
 * Choosing a file closes the window and calls `onPick` with its install-relative path.
 */
export function InstalledFilePicker({ onPick, extensions, trigger, disabled }: InstalledFilePickerProps) {
  const t = useT();
  const [open, setOpen] = useState(false);
  return (
    <Popover open={open} onOpenChange={(_, d) => setOpen(d.open)} positioning="below-end" trapFocus>
      <PopoverTrigger disableButtonEnhancement>
        {trigger ?? (
          <Button appearance="subtle" size="small" icon={<Folder16Regular />} disabled={disabled}>
            {t("inputs.file.open")}
          </Button>
        )}
      </PopoverTrigger>
      <PopoverSurface aria-label={t("inputs.file.title")}>
        <InstalledFilePanel
          extensions={extensions}
          onClose={() => setOpen(false)}
          onPick={(p) => {
            setOpen(false);
            onPick(p);
          }}
        />
      </PopoverSurface>
    </Popover>
  );
}
