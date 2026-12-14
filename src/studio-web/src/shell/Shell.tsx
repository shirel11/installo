import { Badge, Button, Switch, Tab, TabList, Tooltip, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import {
  Box20Regular,
  Color20Regular,
  Database20Regular,
  DismissCircle16Regular,
  Document20Regular,
  Home20Regular,
  Info20Regular,
  Rocket20Regular,
  Search20Regular,
  Settings20Regular,
  Shield20Regular,
  Link20Regular,
} from "@fluentui/react-icons";
import { useEffect, useRef, useState, type ReactElement } from "react";
import { TOPICS, type Topic } from "../doc/model";
import { useStore, useStudio, useT } from "../state/context";
import type { StringKey } from "../i18n";
import { CommandPalette } from "./CommandPalette";
import { ContextPanel } from "./ContextPanel";
import { ProblemsPanel } from "./ProblemsPanel";
import { StatusBar } from "./StatusBar";
import { YamlView } from "./YamlView";
import { StartScreen } from "../screens/StartScreen";
import { ProductScreen } from "../screens/ProductScreen";
import { FilesScreen } from "../screens/FilesScreen";
import { ShortcutsScreen } from "../screens/ShortcutsScreen";
import { RegistryScreen } from "../screens/RegistryScreen";
import { ServicesScreen } from "../screens/ServicesScreen";
import { ExperienceScreen } from "../screens/ExperienceScreen";
import { BehaviorScreen } from "../screens/BehaviorScreen";
import { BuildScreen } from "../screens/BuildScreen";
import { SummaryScreen } from "../screens/SummaryScreen";

const useStyles = makeStyles({
  app: {
    display: "grid",
    gridTemplateRows: "auto minmax(0, 1fr) auto auto",
    height: "100vh",
    backgroundColor: tokens.colorNeutralBackground1,
    color: tokens.colorNeutralForeground1,
  },
  header: {
    display: "flex",
    alignItems: "center",
    gap: tokens.spacingHorizontalM,
    padding: `${tokens.spacingVerticalS} ${tokens.spacingHorizontalL}`,
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
    flexWrap: "wrap",
  },
  title: { fontSize: tokens.fontSizeBase400, fontWeight: tokens.fontWeightSemibold, margin: 0 },
  chips: { display: "flex", gap: tokens.spacingHorizontalS, flexWrap: "wrap" },
  spacer: { flexGrow: 1 },
  body: { display: "grid", gridTemplateColumns: "240px minmax(480px, 1fr) 320px", minHeight: 0 },
  bodyNarrow: { gridTemplateColumns: "200px minmax(0, 1fr)" },
  nav: {
    display: "flex",
    flexDirection: "column",
    gap: tokens.spacingVerticalXXS,
    padding: tokens.spacingVerticalS,
    borderRight: `1px solid ${tokens.colorNeutralStroke2}`,
    overflowY: "auto",
    backgroundColor: tokens.colorNeutralBackground2,
  },
  navList: { listStyle: "none", margin: 0, padding: 0, display: "flex", flexDirection: "column", gap: tokens.spacingVerticalXXS },
  navButton: { width: "100%", justifyContent: "flex-start", minHeight: "32px" },
  navCurrent: { backgroundColor: tokens.colorSubtleBackgroundSelected, fontWeight: tokens.fontWeightSemibold },
  navLabel: { flexGrow: 1, textAlign: "start" },
  main: { overflow: "auto", padding: tokens.spacingHorizontalXL, minWidth: 0 },
  split: { display: "grid", gridTemplateColumns: "1fr 1fr", gap: tokens.spacingHorizontalL },
  aside: {
    borderLeft: `1px solid ${tokens.colorNeutralStroke2}`,
    overflowY: "auto",
    padding: tokens.spacingHorizontalM,
    backgroundColor: tokens.colorNeutralBackground2,
  },
  overlay: { position: "fixed", insetBlock: "48px 0", insetInlineEnd: 0, width: "320px", zIndex: 10, boxShadow: tokens.shadow16 },
  toast: {
    position: "fixed",
    insetInlineEnd: tokens.spacingHorizontalL,
    insetBlockEnd: "72px",
    padding: tokens.spacingHorizontalM,
    borderRadius: tokens.borderRadiusMedium,
    backgroundColor: tokens.colorNeutralBackground3,
    border: `1px solid ${tokens.colorNeutralStroke1}`,
    display: "flex",
    gap: tokens.spacingHorizontalS,
    alignItems: "center",
    zIndex: 20,
  },
  skip: { position: "absolute", insetInlineStart: "-9999px", ":focus": { insetInlineStart: "8px", top: "8px", zIndex: 30, backgroundColor: tokens.colorNeutralBackground1, padding: "4px 8px" } },
});

const ICONS: Record<Topic, ReactElement> = {
  start: <Home20Regular />,
  product: <Box20Regular />,
  files: <Document20Regular />,
  shortcuts: <Link20Regular />,
  registry: <Database20Regular />,
  services: <Settings20Regular />,
  experience: <Color20Regular />,
  behavior: <Shield20Regular />,
  build: <Rocket20Regular />,
};

export const TOPIC_LABEL: Record<Topic, StringKey> = {
  start: "nav.start",
  product: "nav.product",
  files: "nav.files",
  shortcuts: "nav.shortcuts",
  registry: "nav.registry",
  services: "nav.services",
  experience: "nav.experience",
  behavior: "nav.behavior",
  build: "nav.build",
};

function useNarrow(): boolean {
  const query = "(max-width: 900px)";
  const [narrow, setNarrow] = useState(() => (typeof window.matchMedia === "function" ? window.matchMedia(query).matches : false));
  useEffect(() => {
    if (typeof window.matchMedia !== "function") return;
    const mq = window.matchMedia(query);
    const fn = () => setNarrow(mq.matches);
    mq.addEventListener?.("change", fn);
    return () => mq.removeEventListener?.("change", fn);
  }, []);
  return narrow;
}

export function NavPane() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  return (
    <nav className={styles.nav} aria-label={t("nav.label")}>
      <ul className={styles.navList}>
        {TOPICS.map((topic) => {
          const count = s.problemCounts[topic] ?? 0;
          const current = s.screen === topic;
          return (
            <li key={topic}>
              <Button
                appearance="subtle"
                className={mergeClasses(styles.navButton, current && styles.navCurrent)}
                icon={ICONS[topic]}
                aria-current={current ? "page" : undefined}
                onClick={() => store.navigate(topic)}
              >
                <span className={styles.navLabel}>{t(TOPIC_LABEL[topic])}</span>
                {count > 0 && (
                  <Badge appearance="filled" color="danger" size="small" aria-label={t("nav.problemsBadge", { count })}>
                    {count}
                  </Badge>
                )}
              </Button>
            </li>
          );
        })}
      </ul>
      <Switch label={t("nav.advanced")} checked={s.showAdvanced} onChange={(_, d) => store.setAdvanced(d.checked)} />
    </nav>
  );
}

function ScreenSwitch() {
  const { screen } = useStudio();
  switch (screen) {
    case "start":
      return <StartScreen />;
    case "product":
      return <ProductScreen />;
    case "files":
      return <FilesScreen />;
    case "shortcuts":
      return <ShortcutsScreen />;
    case "registry":
      return <RegistryScreen />;
    case "services":
      return <ServicesScreen />;
    case "experience":
      return <ExperienceScreen />;
    case "behavior":
      return <BehaviorScreen />;
    case "build":
      return <BuildScreen />;
    default:
      return <SummaryScreen topic={screen} />;
  }
}

/** The whole Studio window: header, navigation, editor, context panel, problems, status bar. */
export function Shell() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const narrow = useNarrow();
  const [contextOpen, setContextOpen] = useState(false);
  const mainRef = useRef<HTMLElement>(null);

  // Ctrl+K and Ctrl+Shift+P open the command palette.
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      const mod = e.ctrlKey || e.metaKey;
      if (mod && (e.key.toLowerCase() === "k" || (e.shiftKey && e.key.toLowerCase() === "p"))) {
        e.preventDefault();
        store.setPalette(true);
      }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [store]);

  useEffect(() => {
    if (!s.notice) return;
    const id = setTimeout(() => store.clearNotice(), 6000);
    return () => clearTimeout(id);
  }, [s.notice, store]);

  const p = s.project.product;
  const title = p.name || t("shell.untitled");
  return (
    <div className={styles.app}>
      <a className={styles.skip} href="#main" onClick={(e) => { e.preventDefault(); mainRef.current?.focus(); }}>
        {t("shell.skip")}
      </a>
      <header className={styles.header}>
        <h1 className={styles.title}>{title}{p.version ? ` ${p.version}` : ""}</h1>
        <div className={styles.chips}>
          {s.project.platform && <Badge appearance="outline">{s.project.platform}</Badge>}
          {s.project.scope && <Badge appearance="outline">{t(`scope.${s.project.scope}` as StringKey)}</Badge>}
        </div>
        <span className={styles.spacer} />
        <TabList selectedValue={s.viewMode} onTabSelect={(_, d) => store.setViewMode(d.value as "visual" | "yaml" | "split")} size="small" aria-label={t("shell.view")}>
          <Tab value="visual">{t("view.visual")}</Tab>
          <Tab value="yaml">{t("view.yaml")}</Tab>
          <Tab value="split">{t("view.split")}</Tab>
        </TabList>
        <Button icon={<Search20Regular />} onClick={() => store.setPalette(true)} aria-keyshortcuts="Control+K">
          {t("shell.search")}
        </Button>
        {narrow && (
          <Tooltip content={t("context.title")} relationship="label">
            <Button icon={<Info20Regular />} aria-expanded={contextOpen} onClick={() => setContextOpen((v) => !v)} />
          </Tooltip>
        )}
      </header>

      <div className={mergeClasses(styles.body, narrow && styles.bodyNarrow)}>
        <NavPane />
        <main id="main" ref={mainRef} tabIndex={-1} className={styles.main} aria-label={t(TOPIC_LABEL[s.screen])}>
          {s.viewMode === "visual" && <ScreenSwitch />}
          {s.viewMode === "yaml" && <YamlView />}
          {s.viewMode === "split" && (
            <div className={styles.split}>
              <div><ScreenSwitch /></div>
              <YamlView />
            </div>
          )}
        </main>
        {(!narrow || contextOpen) && (
          <aside className={mergeClasses(styles.aside, narrow && styles.overlay)} aria-label={t("context.title")}>
            <ContextPanel />
          </aside>
        )}
      </div>

      <ProblemsPanel />
      <StatusBar />
      <CommandPalette />
      {s.notice && (
        <div className={styles.toast} role={s.notice.kind === "error" ? "alert" : "status"}>
          <span>{s.notice.message}</span>
          <Button size="small" appearance="subtle" icon={<DismissCircle16Regular />} aria-label={t("shell.dismiss")} onClick={() => store.clearNotice()} />
        </div>
      )}
    </div>
  );
}
