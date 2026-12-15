import { Button, makeStyles, tokens } from "@fluentui/react-components";
import { ChevronDown16Regular, ChevronRight16Regular } from "@fluentui/react-icons";
import { createContext, useContext, useId, useRef, useSyncExternalStore, type ReactNode } from "react";
import { useStudio, useT } from "../state/context";
import { layout, space, typeScale } from "../theme/tokens";
import { useFocusPath } from "./fields";

const useStyles = makeStyles({
  screen: { display: "flex", flexDirection: "column", gap: space.s6, maxWidth: layout.contentWidth, minWidth: 0 },
  screenWide: { maxWidth: "none" },
  head: { display: "flex", alignItems: "flex-start", gap: space.s4 },
  headText: { display: "flex", flexDirection: "column", gap: space.s1, minWidth: 0, flexGrow: 1 },
  h: { margin: 0, ...typeScale.title },
  intro: { margin: 0, ...typeScale.body, color: tokens.colorNeutralForeground2 },
  actions: { display: "flex", gap: space.s2, alignItems: "center", flexShrink: 0 },
  grid: { display: "grid", gridTemplateColumns: "repeat(auto-fit, minmax(260px, 1fr))", gap: space.s4 },
  section: { display: "flex", flexDirection: "column", gap: space.s4 },
  sectionHead: { display: "flex", flexDirection: "column", gap: space.s1 },
  sh: { margin: 0, ...typeScale.subtitle },
  sd: { margin: 0, ...typeScale.body, color: tokens.colorNeutralForeground2 },
  more: { display: "flex", flexDirection: "column", gap: space.s4 },
  moreButton: { alignSelf: "flex-start", marginInlineStart: `calc(${space.s2} * -1)` },
});

/** What a navigation page narrows a screen to: the YAML keys it owns, and its own title and intro. Empty means the whole screen. */
export interface PageScopeValue {
  keys?: readonly string[];
  title?: string;
  intro?: string;
  /** The page itself is an advanced page: its titled sections are always shown. */
  advanced?: boolean;
}
const ScopeContext = createContext<PageScopeValue>({});

export function PageScope({ value, children }: { value: PageScopeValue; children: ReactNode }) {
  return <ScopeContext.Provider value={value}>{children}</ScopeContext.Provider>;
}

/** Renders its children only when the current page owns one of `keys` (always when the page shows the whole screen). */
export function Only({ keys, children }: { keys: readonly string[]; children: ReactNode }) {
  const scope = useContext(ScopeContext);
  if (scope.keys && !keys.some((k) => scope.keys!.includes(k))) return null;
  return <>{children}</>;
}

export interface ScreenProps {
  title: string;
  /** One line under the title. */
  intro?: string;
  /** Buttons on the far end of the title row. Use at most one primary button per view. */
  actions?: ReactNode;
  /** Full width, for the designer. Pages are about 1040px wide by default. */
  wide?: boolean;
  children: ReactNode;
  label?: string;
}

/** Page frame: title (h2), one-line intro, optional actions, then the sections, separated by spacing. Also handles "go to field". */
export function Screen({ title, intro, actions, wide, children, label }: ScreenProps) {
  const styles = useStyles();
  const scope = useContext(ScopeContext);
  const ref = useRef<HTMLDivElement>(null);
  useFocusPath(ref);
  const heading = scope.title ?? title;
  const line = scope.title !== undefined ? scope.intro : intro;
  return (
    <div className={`${styles.screen} ${wide ? styles.screenWide : ""}`} ref={ref} aria-label={label}>
      <div className={styles.head}>
        <div className={styles.headText}>
          <h2 className={styles.h}>{heading}</h2>
          {line && <p className={styles.intro}>{line}</p>}
        </div>
        {actions && <div className={styles.actions}>{actions}</div>}
      </div>
      {children}
    </div>
  );
}

export function Grid({ children }: { children: ReactNode }) {
  return <div className={useStyles().grid}>{children}</div>;
}

const SectionIdContext = createContext<string | undefined>(undefined);

/** A heading (h3), an optional sentence, and the content. Sections are separated by spacing, never by boxes. */
export function Section({ title, description, children }: { title: string; description?: string; children: ReactNode }) {
  const styles = useStyles();
  return (
    <section className={styles.section} aria-label={title}>
      <div className={styles.sectionHead}>
        <h3 className={styles.sh}>{title}</h3>
        {description && <p className={styles.sd}>{description}</p>}
      </div>
      <SectionIdContext.Provider value={title}>{children}</SectionIdContext.Provider>
    </section>
  );
}

const memory = new Map<string, boolean>();
const listeners = new Set<() => void>();
const storageKey = (id: string) => `installo.more.${id}`;

/** Forgets the remembered open state of every "More options" (used by tests). */
export function resetAdvancedMemory(): void {
  memory.clear();
  listeners.forEach((l) => l());
}

function readOpen(id: string): boolean {
  if (memory.has(id)) return memory.get(id)!;
  try {
    return window.localStorage.getItem(storageKey(id)) === "1";
  } catch {
    return false;
  }
}

function writeOpen(id: string, open: boolean): void {
  memory.set(id, open);
  try {
    window.localStorage.setItem(storageKey(id), open ? "1" : "0");
  } catch {
    /* storage can be blocked in a webview */
  }
  listeners.forEach((l) => l());
}

const subscribeMemory = (l: () => void) => {
  listeners.add(l);
  return () => listeners.delete(l);
};

export interface AdvancedProps {
  /** Without a title: "More options" at the end of a section. With a title: a whole advanced section. */
  title?: string;
  children: ReactNode;
  /** Open and visible whatever the setting, for example when a problem or content is inside. */
  forceOpen?: boolean;
  /** Key for the remembered open state. Default: the enclosing section, else the title. */
  id?: string;
}

/**
 * The one pattern for rarely needed settings. The global Advanced switch decides whether these exist at all;
 * when shown, "More options" is collapsed unless the user opened it (remembered per section) or `forceOpen` is set.
 * An advanced section with a title on its own navigation page is just a section.
 */
export function AdvancedSection({ title, children, forceOpen, id }: AdvancedProps) {
  const s = useStudio();
  const t = useT();
  const styles = useStyles();
  const scope = useContext(ScopeContext);
  const sectionId = useContext(SectionIdContext);
  const memoryId = id ?? sectionId ?? title ?? "more";
  // Every "More options" of a section shares one remembered state.
  const open = useSyncExternalStore(subscribeMemory, () => readOpen(memoryId), () => false);
  const panel = useId();
  const visible = s.showAdvanced || !!forceOpen;
  // A whole advanced section: it exists when Advanced is on (or the page is an advanced page, or it has content), and is then simply open.
  if (title !== undefined) return scope.advanced || visible ? <>{children}</> : null;
  if (!visible) return null;
  const expanded = open || !!forceOpen;
  const toggle = () => writeOpen(memoryId, !expanded);
  return (
    <div className={styles.more}>
      <Button className={styles.moreButton} appearance="transparent" size="small" aria-expanded={expanded} aria-controls={panel} icon={expanded ? <ChevronDown16Regular /> : <ChevronRight16Regular className="mirror" />} onClick={toggle}>
        {title ?? t("common.moreOptions")}
      </Button>
      {/* Rendered only when open: display:flex would override the hidden attribute. */}
      {expanded && (
        <div id={panel} className={styles.more}>
          {children}
        </div>
      )}
    </div>
  );
}

/** Same component under the name the screens already use. */
export const Advanced = AdvancedSection;
