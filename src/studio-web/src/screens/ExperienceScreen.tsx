import { Button, ToggleButton, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { useEffect, useRef, useState } from "react";
import { useFocusPath } from "../components/fields";
import { Designer, FlowBoard, FlowStrip, useTextHistory, type BoardFlow, type Step } from "../designer";
import type { PageActions } from "../designer/Properties";
import { previewPending } from "../designer/previewBus";
import { seedTexts, seedLanguage } from "../designer/seed";
import { sessionOf } from "../designer/session";
import { useStore, useStudio, useT } from "../state/context";
import { HIDEABLE } from "./experience/blocks";
import { FLOW_SCREENS, buildFlow, flowOf, inFlow, readPages, uniquePageId, type BuiltIn, type FlowItem, type FlowMode } from "./experience/flow";
import { hiddenIn, type FlowView } from "../designer/whenEval";
import { composeEdits } from "../doc/yamlDoc";
import { insertPage, type Builder } from "./experience/boardEdits";

const useStyles = makeStyles({
  // The workspace: the title, the flow strip and the designer one under the other, the designer taking the rest of the height (its panes scroll, the page does not).
  root: { display: "flex", flexDirection: "column", gap: "8px", minWidth: 0, minHeight: 0, flex: "1 1 0", height: "100%" },
  rootSplit: { flex: "none", height: "640px" },
  head: { display: "flex", alignItems: "baseline", columnGap: "16px", flexWrap: "wrap", minWidth: 0, flexShrink: 0 },
  modeGroup: { display: "flex", columnGap: "2px", padding: "2px", borderRadius: "6px", backgroundColor: tokens.colorNeutralBackground3, marginInlineStart: "auto", flexShrink: 0, alignSelf: "center" },
  modeItem: { minWidth: "unset", height: "26px", borderRadius: "4px" },
  h: { margin: 0, fontSize: "20px", lineHeight: "28px", fontWeight: 600 },
  intro: { margin: 0, fontSize: "13px", lineHeight: "20px", color: tokens.colorNeutralForeground2, minWidth: 0, overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap", flex: "1 1 240px" },
  banner: { margin: 0, flexShrink: 0, padding: "6px 12px", borderRadius: tokens.borderRadiusMedium, backgroundColor: tokens.colorNeutralBackground3, border: `1px solid ${tokens.colorNeutralStroke2}` },
  work: { flex: "1 1 0", minHeight: 0, minWidth: 0, overflow: "hidden" },
  external: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalS, alignItems: "flex-start", maxWidth: "520px" },
  note: { margin: 0, color: tokens.colorNeutralForeground2 },
});

/** One-line explanation per built-in screen. */
const NOTE = {
  welcome: "experience.note.welcome",
  license: "experience.note.license",
  folder: "experience.note.folder",
  ready: "experience.note.ready",
  progress: "experience.note.progress",
  finish: "experience.note.finish",
  maint: "experience.note.maint",
  fail: "experience.note.fail",
  cancel: "experience.note.cancel",
} as const;

const isObj = (v: unknown): v is Record<string, unknown> => v !== null && typeof v === "object" && !Array.isArray(v);

/** 7.3 Experience: the installer's screens as a flow, and a designer where the selected screen is edited on a replica of the installer window. */
export function ExperienceScreen() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const history = useTextHistory();
  const session = sessionOf(store);
  const rootRef = useRef<HTMLDivElement>(null);
  useFocusPath(rootRef);
  const pages = readPages(s.project.raw);
  const flow = buildFlow(s.project, pages);
  const features = s.project.raw.features;
  const hasFeatures = Array.isArray(features) ? features.length > 0 : isObj(features) && Object.keys(features).length > 0;
  const [selected, setSelectedState] = useState(session.step);
  const setSelected = (key: string) => {
    session.step = key;
    setSelectedState(key);
  };
  // Which flow the strip and the canvas preview. It is only a preview: nothing is written.
  const [view, setViewState] = useState<FlowView>(session.flowView ?? "install");
  const setView = (v: FlowView) => {
    session.flowView = v;
    setViewState(v);
  };
  // The strip with the designer, or the flow board. Both show the same flow; the choice is remembered with the document.
  const [mode, setModeState] = useState<"strip" | "board">(session.boardMode ?? "strip");
  const setMode = (m: "strip" | "board") => {
    session.boardMode = m;
    setModeState(m);
  };
  const [boardView, setBoardViewState] = useState<BoardFlow>(session.boardView ?? view);
  const setBoardView = (v: BoardFlow) => {
    session.boardView = v;
    setBoardViewState(v);
  };
  const [toast, setToast] = useState<{ message: string; onUndo(): void } | undefined>();
  const style = (s.doc.get(["ui", "style"]) as string | undefined) ?? "modern";
  const timer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  useEffect(() => () => clearTimeout(timer.current), []);

  // The designer needs the room: the Problems panel starts folded here (the header still counts them and the panel opens with one click).
  useEffect(() => {
    store.setProblemsOpen(false);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  // "Test UI" while the strip is on the features step (which has no screen to draw): show the first screen instead.
  useEffect(() => {
    if (previewPending() && selected === "features") setSelected("welcome");
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const current: FlowItem | undefined = flow.find((i) => i.key === selected);
  const nameOf = (i: FlowItem): string => (i.page ? i.page.title || i.page.id || t("experience.newPageTitle") : t(`experience.page.${i.builtIn!}`));

  /** The short badge of a screen that is not part of the flow being previewed. */
  const offOf = (mode: FlowMode, when = "", v: FlowView = view): string | undefined => {
    if (!inFlow(mode, v)) return t(mode === "upgrade" ? "designer.flowview.badge.upgradeOnly" : "designer.flowview.badge.installOnly");
    return hiddenIn(when, v) ? t("designer.flowview.badge.condition") : undefined;
  };
  const stepOf = (i: FlowItem, v: FlowView = view): Step => {
    if (i.page) {
      return { key: i.key, label: nameOf(i), group: "install", page: i.page.index, off: offOf(i.page.flow, i.page.when, v), tip: i.page.when ? `${t("experience.status.customWhen")} ${i.page.when}` : t("experience.status.custom") };
    }
    const name = i.builtIn as BuiltIn;
    const hidden = HIDEABLE.includes(name) && s.doc.get(["ui", "screens", name, "hidden"]) === true;
    const essential = !HIDEABLE.includes(name);
    const inList = i.group === "flow";
    return {
      key: i.key,
      label: nameOf(i),
      group: inList ? "install" : "other",
      hidden,
      off: FLOW_SCREENS.includes(name) ? offOf(flowOf(s.doc.get(["ui", "screens", name])), "", v) : undefined,
      locked: essential && inList,
      tip: hidden ? t("designer.flow.tip.hidden") : essential ? t(name === "license" ? "designer.flow.lockedLicense" : "designer.flow.locked") : t(NOTE[name]),
    };
  };
  const stepsOf = (v: FlowView): Step[] => {
    const list: Step[] = [];
    for (const i of flow) {
      list.push(stepOf(i, v));
      if (i.key === "folder" && hasFeatures) list.push({ key: "features", label: t("designer.flow.features"), group: "install", external: true, tip: t("designer.flow.featuresTip") });
    }
    return list;
  };
  const steps = stepsOf(view);

  // A new page is written in the language of the project, not the language the Studio is shown in.
  const seed = seedTexts(seedLanguage((p) => s.doc.get(p), s.locale));
  const addPage = (index?: number) => {
    history.boundary();
    const at = index === undefined ? pages.length : Math.max(0, Math.min(index, pages.length));
    store.edit(insertPage(s.project.raw, at, { title: seed.page, text: seed.text }));
    setSelected(`custom:${at}`);
  };
  const movePage = (from: number, to: number) => {
    history.boundary();
    store.edit((d) => d.moveItem(["pages"], from, to));
    setSelected(`custom:${to}`);
  };
  const renamePage = (index: number, title: string) => {
    history.boundary();
    store.setField(["pages", index, "title"], title);
  };
  const showToast = (message: string, onUndo: () => void) => {
    clearTimeout(timer.current);
    setToast({
      message,
      onUndo: () => {
        onUndo();
        setToast(undefined);
      },
    });
    timer.current = setTimeout(() => setToast(undefined), 10000);
  };
  const deletePage = (index: number) => {
    const page = pages[index];
    if (!page) return;
    history.boundary();
    store.edit((d) => d.removeItem(["pages"], index));
    setSelected(index > 0 ? `custom:${index - 1}` : "folder");
    showToast(t("designer.flow.deleted", { name: page.title || page.id }), () => {
      history.undo();
      setSelected(`custom:${index}`);
    });
  };
  // "Simplify the upgrade flow": the folder screen and the pages of your own that every setup shows are proposed for new installs only.
  const proposals = [
    ...(HIDEABLE.includes("folder") && flowOf(s.doc.get(["ui", "screens", "folder"])) === "both" && s.doc.get(["ui", "screens", "folder", "hidden"]) !== true ? [{ key: "folder", label: t("experience.page.folder") }] : []),
    ...pages.filter((p) => p.flow === "both").map((p) => ({ key: `custom:${p.index}`, label: p.title || p.id || t("experience.newPageTitle") })),
  ];
  const simplify = (keys: string[]) => {
    history.boundary();
    store.edit((d) => composeEdits(d.text, keys.map((k) => (x) => x.set(k === "folder" ? ["ui", "screens", "folder", "flow"] : ["pages", Number(k.slice("custom:".length)), "flow"], "install"))));
    setView("upgrade");
    store.notify("info", t("designer.flowview.simplified", { n: keys.length }));
  };
  const notify = (message: string, onUndo?: () => void) => (onUndo ? showToast(message, onUndo) : store.notify("info", message));

  // The board's edits are one user action each: the undo boundary first, then the document edit.
  const boardEdit = (b: Builder) => {
    history.boundary();
    store.edit(b);
  };
  const openFromBoard = (key: string, v: FlowView) => {
    setView(v);
    setSelected(key);
    setMode("strip");
  };

  const pageActions: PageActions | undefined = current?.page
    ? { index: current.page.index, count: pages.length, move: (to) => movePage(current.page!.index, to), remove: () => deletePage(current.page!.index) }
    : undefined;

  return (
    <div className={mergeClasses(styles.root, s.viewMode === "split" && styles.rootSplit)} ref={rootRef} data-experience="">
      <div className={styles.head}>
        <h2 className={styles.h}>{t("experience.title")}</h2>
        <p className={styles.intro} title={t("experience.intro")}>
          {t("experience.intro")}
        </p>
        <div className={styles.modeGroup} role="group" aria-label={t("board.mode.label")}>
          <ToggleButton size="small" className={styles.modeItem} appearance="subtle" checked={mode === "strip"} onClick={() => setMode("strip")} data-experience-mode="strip">
            {t("board.mode.strip")}
          </ToggleButton>
          <ToggleButton size="small" className={styles.modeItem} appearance="subtle" checked={mode === "board"} onClick={() => setMode("board")} data-experience-mode="board">
            {t("board.mode.board")}
          </ToggleButton>
        </div>
      </div>
      {style === "none" && <p className={styles.banner} role="note">{t("experience.styleNone")}</p>}
      {style === "classic" && <p className={styles.banner} role="note">{t("experience.styleClassic")}</p>}
      {mode === "board" ? (
        <FlowBoard
          stepsFor={stepsOf}
          selected={current ? current.key : selected}
          view={boardView}
          onView={setBoardView}
          onSelect={setSelected}
          onOpen={openFromBoard}
          onAddPage={addPage}
          onMovePage={movePage}
          onDeletePage={deletePage}
          edit={boardEdit}
          notify={notify}
          undo={history.undo}
          toast={toast}
          onDismissToast={() => setToast(undefined)}
        />
      ) : (
        <>
          <FlowStrip
            steps={steps}
            selected={current ? current.key : selected}
            onSelect={setSelected}
            onAdd={() => addPage()}
            onMove={movePage}
            onRename={renamePage}
            onDelete={deletePage}
            view={view}
            onView={setView}
            proposals={proposals}
            onSimplify={simplify}
            toast={toast}
            onDismissToast={() => setToast(undefined)}
          />
          <div className={styles.work}>
            {selected === "features" && hasFeatures ? (
              <div className={styles.external}>
                <p className={styles.note}>{t("designer.flow.featuresNote")}</p>
                <Button onClick={() => store.navigatePage("files")}>{t("designer.flow.featuresOpen")}</Button>
              </div>
            ) : current?.page ? (
              <Designer key={current.key} target={{ kind: "page", page: current.page }} history={history} pageActions={pageActions} notify={notify} flowView={view} />
            ) : (
              <Designer key={(current ?? flow[0]!).key} target={{ kind: "standard", name: (current ?? flow[0]!).builtIn as BuiltIn }} history={history} notify={notify} flowView={view} />
            )}
          </div>
        </>
      )}
    </div>
  );
}
