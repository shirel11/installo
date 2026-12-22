import { Button, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { DismissCircle16Regular } from "@fluentui/react-icons";
import { useEffect, useRef, useState } from "react";
import { ErrorBoundary } from "../components/ErrorBoundary";
import { PageScope } from "../components/layout";
import { pageById } from "../doc/nav";
import { useStore, useStudio, useT } from "../state/context";
import { layout, space } from "../theme/tokens";
import { CommandPalette } from "./CommandPalette";
import { ContextPanel } from "./ContextPanel";
import { Header } from "./Header";
import { NavPane } from "./NavPane";
import { ProblemsPanel } from "./ProblemsPanel";
import { SplitView } from "./SplitView";
import { StatusBar } from "./StatusBar";
import { YamlView } from "./YamlView";
import { StartScreen } from "../screens/StartScreen";
import { OverviewScreen } from "../screens/OverviewScreen";
import { ProductScreen } from "../screens/ProductScreen";
import { FilesScreen } from "../screens/FilesScreen";
import { ShortcutsScreen } from "../screens/ShortcutsScreen";
import { PrerequisitesScreen } from "../screens/PrerequisitesScreen";
import { SystemPage } from "../screens/system";
import { LookScreen } from "../screens/look/LookScreen";
import { ValuesScreen } from "../screens/values/ValuesScreen";
import { TextsScreen } from "../screens/texts/TextsScreen";
import { ExperienceScreen } from "../screens/ExperienceScreen";
import { BuildScreen } from "../screens/BuildScreen";
import { PublishScreen } from "../screens/PublishScreen";

export { NavPane } from "./NavPane";

const useStyles = makeStyles({
  app: {
    display: "grid",
    gridTemplateRows: "auto minmax(0, 1fr) auto auto",
    // 100% of the root, not 100vh: the View > size zoom scales the root, and a 100vh box would then be taller than the window.
    height: "100%",
    backgroundColor: tokens.colorNeutralBackground1,
    color: tokens.colorNeutralForeground1,
  },
  body: { display: "grid", gridTemplateColumns: `${layout.navWidth} minmax(0, 1fr)`, minHeight: 0 },
  bodyContext: { gridTemplateColumns: `${layout.navWidth} minmax(480px, 1fr) 320px` },
  bodyNarrow: { gridTemplateColumns: "200px minmax(0, 1fr)" },
  main: { overflow: "auto", padding: space.s5, minWidth: 0 },
  // The Installer screens page is a workspace of its own: it fills the area, and its panes scroll inside.
  mainFill: { overflow: "hidden", display: "flex", flexDirection: "column", paddingBlock: space.s2, paddingInline: space.s3 },
  // Split view: the two panes scroll on their own (see SplitView).
  mainSplit: { overflow: "hidden", padding: 0 },
  aside: {
    borderLeft: `1px solid ${tokens.colorNeutralStroke2}`,
    overflowY: "auto",
    padding: space.s3,
    backgroundColor: tokens.colorNeutralBackground2,
  },
  overlay: { position: "fixed", insetBlock: "48px 0", insetInlineEnd: 0, width: "320px", zIndex: 10, boxShadow: tokens.shadow16 },
  toast: {
    position: "fixed",
    insetInlineEnd: space.s4,
    insetBlockEnd: "72px",
    padding: space.s3,
    borderRadius: tokens.borderRadiusMedium,
    backgroundColor: tokens.colorNeutralBackground3,
    border: `1px solid ${tokens.colorNeutralStroke1}`,
    display: "flex",
    gap: space.s2,
    alignItems: "center",
    zIndex: 20,
  },
  skip: { position: "absolute", insetInlineStart: "-9999px", ":focus": { insetInlineStart: "8px", top: "8px", zIndex: 30, backgroundColor: tokens.colorNeutralBackground1, padding: "4px 8px" } },
});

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

/** Renders the screen of the current page. A sub-page narrows a shared screen to the keys it owns. */
export function ScreenSwitch() {
  const { screen, page: pageId, whole } = useStudio();
  const t = useT();
  const page = pageById(pageId);
  // Pages with their own intro take over the title of the shared screen; the others keep the screen's own heading.
  const scope = whole ? {} : { keys: page.keys, advanced: page.advanced, title: page.intro ? t(page.title) : undefined, intro: page.intro ? t(page.intro) : undefined };
  const body = (() => {
    switch (screen) {
      case "start":
        return <StartScreen />;
      case "overview":
        return <OverviewScreen />;
      case "product":
        return <ProductScreen />;
      case "files":
        return <FilesScreen />;
      case "shortcuts":
        return <ShortcutsScreen />;
      case "prerequisites":
        return <PrerequisitesScreen />;
      case "registry":
        return <SystemPage id={pageId} />;
      case "services":
        return <SystemPage id={pageId} />;
      case "experience":
        return pageId === "look" ? <LookScreen /> : pageId === "texts" ? <TextsScreen /> : <ExperienceScreen />;
      case "behavior":
        return <SystemPage id={pageId} />;
      case "build":
        return <BuildScreen />;
      case "publish":
        return <PublishScreen />;
      case "values":
        return <ValuesScreen />;
    }
  })();
  return (
    <ErrorBoundary resetKey={`${screen}:${pageId}`}>
      <PageScope value={scope}>{body}</PageScope>
    </ErrorBoundary>
  );
}

/** The whole Studio window: header, navigation, editor, context panel, problems, status bar. */
export function Shell() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const narrow = useNarrow();
  // The field help panel is closed by default: every field already has its own "?" button.
  const [contextOpen, setContextOpen] = useState(false);
  const showContext = contextOpen && s.viewMode !== "split";
  const mainRef = useRef<HTMLElement>(null);

  // A new page starts at the top, not where the previous one was scrolled to (a jump to a field scrolls to that field instead).
  useEffect(() => {
    if (s.focusPath === undefined) mainRef.current?.scrollTo?.(0, 0);
  }, [s.page, s.screen, s.focusToken, s.focusPath]);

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

  return (
    <div className={styles.app}>
      <a className={styles.skip} href="#main" onClick={(e) => { e.preventDefault(); mainRef.current?.focus(); }}>
        {t("shell.skip")}
      </a>
      <Header narrow={narrow} contextOpen={contextOpen} onToggleContext={() => setContextOpen((v) => !v)} />

      <div className={mergeClasses(styles.body, showContext && !narrow && styles.bodyContext, narrow && styles.bodyNarrow)}>
        <NavPane />
        <main id="main" ref={mainRef} tabIndex={-1} className={mergeClasses(styles.main, s.viewMode === "visual" && s.screen === "experience" && s.page === "experience" && styles.mainFill, s.viewMode === "split" && styles.mainSplit)} aria-label={t(pageById(s.page).title)}>
          {s.viewMode === "visual" && <ScreenSwitch />}
          {s.viewMode === "yaml" && <YamlView />}
          {s.viewMode === "split" && <SplitView start={<ScreenSwitch />} end={<YamlView fill />} />}
        </main>
        {showContext && (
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
