// "Add a step" and "Add a check": a small floating list of kinds, each with an icon and one line that says what it does. Picking one adds a card that is already filled in.
import { Button, Popover, PopoverSurface, PopoverTrigger, makeStyles, tokens } from "@fluentui/react-components";
import {
  Add16Regular,
  Code20Regular,
  Copy20Regular,
  Delete20Regular,
  DismissCircle20Regular,
  Document20Regular,
  DocumentEdit20Regular,
  Folder20Regular,
  FolderAdd20Regular,
  FolderOpen20Regular,
  FolderProhibited20Regular,
  FolderSearch20Regular,
  Globe20Regular,
  HardDrive20Regular,
  LockOpen20Regular,
  MathFormula20Regular,
  Play20Regular,
  PlugConnected20Regular,
  Prohibited20Regular,
  TextAsterisk20Regular,
} from "@fluentui/react-icons";
import { useState, type ReactElement } from "react";
import type { StringKey } from "../../i18n";
import { useT } from "../../state/context";
import { space, typeScale } from "../../theme/tokens";
import { CHECK_KINDS, STEP_KINDS, type CheckKind, type StepKind } from "./model";

const k = (key: string): StringKey => key as StringKey;

export const STEP_ICONS: Record<StepKind, ReactElement> = {
  copy: <Copy20Regular />,
  createFolder: <FolderAdd20Regular />,
  delete: <Delete20Regular />,
  writeFile: <DocumentEdit20Regular />,
  run: <Play20Regular />,
  closeApp: <DismissCircle20Regular />,
};

export const CHECK_ICONS: Record<CheckKind, ReactElement> = {
  folderExists: <Folder20Regular />,
  fileExists: <Document20Regular />,
  contains: <FolderSearch20Regular />,
  notContains: <FolderProhibited20Regular />,
  empty: <FolderOpen20Regular />,
  writable: <LockOpen20Regular />,
  freeSpaceMb: <HardDrive20Regular />,
  matches: <TextAsterisk20Regular />,
  equals: <MathFormula20Regular />,
  notEquals: <Prohibited20Regular />,
  portFree: <PlugConnected20Regular />,
  reachable: <Globe20Regular />,
  script: <Code20Regular />,
};

const useStyles = makeStyles({
  surface: { display: "flex", flexDirection: "column", gap: space.s2, width: "480px", maxWidth: "90vw", padding: space.s3 },
  title: { margin: 0, ...typeScale.bodyStrong },
  grid: { display: "grid", gridTemplateColumns: "repeat(auto-fit, minmax(210px, 1fr))", gap: space.s1, margin: 0, padding: 0, listStyleType: "none" },
  tile: {
    display: "grid",
    gridTemplateColumns: "24px minmax(0, 1fr)",
    columnGap: space.s2,
    alignItems: "start",
    width: "100%",
    textAlign: "start",
    cursor: "pointer",
    border: "none",
    background: "transparent",
    color: "inherit",
    font: "inherit",
    padding: `${space.s2} ${space.s2}`,
    borderRadius: tokens.borderRadiusMedium,
    ":hover": { backgroundColor: tokens.colorNeutralBackground1Hover },
    ":focus-visible": { outline: `2px solid ${tokens.colorStrokeFocus2}`, outlineOffset: "-2px" },
  },
  icon: { color: tokens.colorBrandForeground1, display: "flex", paddingBlockStart: "2px" },
  name: { display: "block", ...typeScale.bodyStrong },
  desc: { display: "block", ...typeScale.caption, color: tokens.colorNeutralForeground2 },
});

export interface GalleryProps {
  family: "step" | "check";
  /** Kinds to offer, most useful first. Default: every kind. */
  kinds?: readonly string[];
  /** The text of the trigger button. */
  label: string;
  title: string;
  onPick: (kind: string) => void;
  appearance?: "primary" | "outline" | "subtle";
  /** Used by tests and the designer to name the button. */
  dataId?: string;
}

/** A button that opens the gallery of kinds in a floating panel (no dialog). */
export function KindGallery({ family, kinds, label, title, onPick, appearance = "outline", dataId }: GalleryProps) {
  const t = useT();
  const styles = useStyles();
  const [open, setOpen] = useState(false);
  const list = kinds ?? (family === "step" ? STEP_KINDS : CHECK_KINDS);
  const icons = family === "step" ? (STEP_ICONS as Record<string, ReactElement>) : (CHECK_ICONS as Record<string, ReactElement>);
  return (
    <Popover open={open} onOpenChange={(_, d) => setOpen(d.open)} positioning="below-start" trapFocus>
      <PopoverTrigger disableButtonEnhancement>
        <Button size="small" appearance={appearance} icon={<Add16Regular />} data-gallery={dataId ?? family}>
          {label}
        </Button>
      </PopoverTrigger>
      <PopoverSurface aria-label={title}>
        <div className={styles.surface}>
          <p className={styles.title}>{title}</p>
          <ul className={styles.grid} aria-label={title}>
            {list.map((kind) => (
              <li key={kind}>
                <button
                  type="button"
                  className={styles.tile}
                  data-kind={kind}
                  onClick={() => {
                    setOpen(false);
                    onPick(kind);
                  }}
                >
                  <span className={styles.icon} aria-hidden="true">
                    {icons[kind]}
                  </span>
                  <span>
                    <span className={styles.name}>{t(k(`steps.${family}.${kind}`))}</span>
                    <span className={styles.desc}>{t(k(`steps.${family}Desc.${kind}`))}</span>
                  </span>
                </button>
              </li>
            ))}
          </ul>
        </div>
      </PopoverSurface>
    </Popover>
  );
}
