// The Install steps page: a vertical timeline of what setup checks before it starts and what it does while it installs.
// Checks sit in the first lane (grouped by the page or field they belong to), the steps in the lanes of the stages, and the product's own files in a built-in lane between.
import { Button, Field, Radio, RadioGroup, makeStyles, tokens } from "@fluentui/react-components";
import { ArchiveArrowBack20Regular, Box20Regular, CheckmarkCircle20Regular, FlagCheckered20Regular, FolderArrowRight20Regular, PlayCircle20Regular, Wand20Regular } from "@fluentui/react-icons";
import { useEffect, useMemo, useState, type ReactNode } from "react";
import { EmptyState } from "../../components/EmptyState";
import { Screen } from "../../components/layout";
import { TryIt } from "../../designer/TryIt";
import { projectLanguages } from "../../designer/seed";
import type { StringKey } from "../../i18n";
import { useStore, useStudio, useT } from "../../state/context";
import { space, typeScale } from "../../theme/tokens";
import { readPages } from "../experience/flow";
import { useStepsData, type StepsData } from "./data";
import { CHECKS_PATH, STEPS_PATH, addItem, newCheck, newStep } from "./edits";
import { KindGallery } from "./Gallery";
import { CheckCard, StepCard, type CardBase } from "./ItemCards";
import {
  CHECK_SCREENS,
  CREATING,
  checkModeNote,
  isUninstallOnly,
  laneOf,
  stepModeNote,
  type CheckItem,
  type CheckKind,
  type Path,
  type PathField,
  type StepItem,
  type StepKind,
  type StepLane,
  type ViewMode,
} from "./model";
import { RecipePanel } from "./RecipePanel";
import { kindTitle, placeLabel, stepSummary } from "./summary";

const k = (key: string): StringKey => key as StringKey;

const useStyles = makeStyles({
  root: { display: "flex", flexDirection: "column", gap: space.s5, minWidth: 0 },
  controls: { display: "flex", flexDirection: "column", gap: space.s2 },
  radios: { display: "flex", flexDirection: "row", flexWrap: "wrap", gap: space.s2 },
  explain: { margin: 0, ...typeScale.body, color: tokens.colorNeutralForeground2, maxWidth: "70ch" },
  recipes: { display: "flex", alignItems: "center", flexWrap: "wrap", gap: space.s3 },
  recipesTitle: { margin: 0, ...typeScale.bodyStrong },
  recipeText: { margin: 0, ...typeScale.caption, color: tokens.colorNeutralForeground2 },
  timeline: { listStyleType: "none", margin: 0, padding: 0, display: "flex", flexDirection: "column" },
  lane: { display: "grid", gridTemplateColumns: "32px minmax(0, 1fr)", columnGap: space.s3 },
  rail: { display: "flex", flexDirection: "column", alignItems: "center" },
  dot: {
    display: "inline-flex",
    alignItems: "center",
    justifyContent: "center",
    width: "32px",
    height: "32px",
    flexShrink: 0,
    borderRadius: "50%",
    backgroundColor: tokens.colorBrandBackground2,
    color: tokens.colorBrandForeground2,
  },
  dotBuiltin: { backgroundColor: tokens.colorNeutralBackground5, color: tokens.colorNeutralForeground2 },
  line: { flexGrow: 1, width: "2px", marginBlock: space.s1, backgroundColor: tokens.colorNeutralStroke2 },
  laneBody: { display: "flex", flexDirection: "column", gap: space.s3, paddingBlockEnd: space.s5, minWidth: 0 },
  laneHead: { display: "flex", alignItems: "center", justifyContent: "space-between", gap: space.s3, flexWrap: "wrap", minHeight: "32px" },
  laneTitle: { display: "flex", alignItems: "baseline", gap: space.s2, minWidth: 0 },
  h3: { margin: 0, ...typeScale.subtitle },
  count: { ...typeScale.caption, color: tokens.colorNeutralForeground3 },
  desc: { margin: 0, ...typeScale.body, color: tokens.colorNeutralForeground2, maxWidth: "70ch" },
  group: { display: "flex", flexDirection: "column", gap: space.s2 },
  groupTitle: { margin: 0, ...typeScale.bodyStrong },
  groupDesc: { margin: 0, ...typeScale.caption, color: tokens.colorNeutralForeground2 },
  list: { listStyleType: "none", margin: 0, padding: 0, display: "flex", flexDirection: "column", gap: space.s2 },
  slot: { display: "flex", flexDirection: "column", gap: space.s1 },
  dim: { opacity: 0.6, transitionProperty: "opacity", transitionDuration: "120ms", ":hover": { opacity: 1 }, ":focus-within": { opacity: 1 } },
  modeNote: { margin: 0, paddingInlineStart: space.s2, ...typeScale.caption, color: tokens.colorNeutralForeground2 },
  plain: { margin: 0, paddingInlineStart: space.s4, display: "flex", flexDirection: "column", gap: space.s1, ...typeScale.body },
  small: { margin: 0, ...typeScale.caption, color: tokens.colorNeutralForeground2 },
  subHead: { margin: 0, ...typeScale.bodyStrong },
  sr: { position: "absolute", width: "1px", height: "1px", overflow: "hidden", clipPath: "inset(50%)", whiteSpace: "nowrap" },
});

interface LaneProps {
  id: string;
  icon: ReactNode;
  title: string;
  description: string;
  count?: number;
  actions?: ReactNode;
  builtin?: boolean;
  last?: boolean;
  children: ReactNode;
}

/** One lane of the timeline: a dot on the rail, the title, one sentence, and the cards. */
function Lane({ id, icon, title, description, count, actions, builtin, last, children }: LaneProps) {
  const styles = useStyles();
  const t = useT();
  return (
    <li className={styles.lane} data-lane={id}>
      <div className={styles.rail} aria-hidden="true">
        <span className={builtin ? `${styles.dot} ${styles.dotBuiltin}` : styles.dot}>{icon}</span>
        {!last && <span className={styles.line} />}
      </div>
      <section className={styles.laneBody} aria-labelledby={`lane-${id}`}>
        <div className={styles.laneHead}>
          <div className={styles.laneTitle}>
            <h3 id={`lane-${id}`} className={styles.h3}>
              {title}
            </h3>
            {count !== undefined && count > 0 && <span className={styles.count}>{t("steps.lane.count", { n: count })}</span>}
          </div>
          {actions}
        </div>
        <p className={styles.desc}>{description}</p>
        {children}
      </section>
    </li>
  );
}

/** A card with the dimming and the one line of the mode switch under it. */
function Slot({ cardKey, dim, note, children }: { cardKey: string; dim: boolean; note?: string; children: ReactNode }) {
  const styles = useStyles();
  return (
    <li className={styles.slot} data-card-key={cardKey} data-dimmed={dim ? "" : undefined}>
      <div className={dim ? styles.dim : undefined}>{children}</div>
      {note && <p className={styles.modeNote}>{note}</p>}
    </li>
  );
}

interface CheckEntry {
  key: string;
  check: CheckItem;
  listPath: Path;
  scope: "top" | "field";
  fieldType?: PathField["type"];
  subject?: { id: string; name: string; page: string; pageId: string };
  pageId?: string;
  up?: number;
  down?: number;
}
interface CheckGroup {
  key: string;
  title: string;
  description?: string;
  entries: CheckEntry[];
}

/** The checks, grouped by the page and field they belong to, in the order a person meets the pages. */
function buildCheckGroups(data: StepsData, pageName: (id: string) => string, t: ReturnType<typeof useT>): CheckGroup[] {
  const pages = readPages(data.raw).map((p) => p.id);
  const order = [...new Set(["welcome", "license", "folder", ...pages, "ready"])];
  for (const c of data.topChecks) {
    const on = c.on === "" ? "ready" : c.on;
    if (!order.includes(on)) order.push(on);
  }
  const link = (list: CheckEntry[]): CheckEntry[] => list.map((e, i) => ({ ...e, up: i > 0 ? list[i - 1]!.check.index : undefined, down: i < list.length - 1 ? list[i + 1]!.check.index : undefined }));
  const groups: CheckGroup[] = [];
  for (const screen of order) {
    for (const fc of data.fieldChecks.filter((x) => x.field.pageId === screen && x.items.length > 0)) {
      const listPath: Path = [...fc.field.path, "checks"];
      const entries = link(fc.items.map((check) => ({ key: `check:${fc.field.path.join(".")}:${check.index}`, check, listPath, scope: "field" as const, fieldType: fc.field.type, pageId: screen, subject: { id: fc.field.id, name: fc.field.label || fc.field.id, page: pageName(screen), pageId: screen } })));
      groups.push({ key: `field:${fc.field.path.join(".")}`, title: t("steps.group.field", { name: fc.field.label || fc.field.id }), description: t("steps.group.fieldPage", { page: pageName(screen) }), entries });
    }
    const top = data.topChecks.filter((c) => (c.on === "" ? "ready" : c.on) === screen);
    if (top.length > 0) {
      const entries = link(top.map((check) => ({ key: `check:${check.index}`, check, listPath: CHECKS_PATH, scope: "top" as const, pageId: screen })));
      groups.push({ key: `screen:${screen}`, title: screen === "ready" ? t("steps.group.ready") : t("steps.group.screen", { screen: pageName(screen) }), entries });
    }
  }
  return groups;
}

/** Install timeline: the lanes, the mode switch, the recipe and Try it. */
export function StepsPage() {
  const t = useT();
  const store = useStore();
  const styles = useStyles();
  const s = useStudio();
  const data = useStepsData();
  const [mode, setMode] = useState<ViewMode>("install");
  const [openKey, setOpenKey] = useState<string | undefined>(undefined);
  const [recipe, setRecipe] = useState(false);
  const [announcement, setAnnouncement] = useState("");
  const [jumpTo, setJumpTo] = useState<string | undefined>(undefined);
  const { project } = s;

  const pageTitles = useMemo(() => new Map(readPages(data.raw).map((p) => [p.id, p.title !== "" && !p.title.includes("${") ? p.title : p.id])), [data.raw]);
  const pageName = (id: string): string => (CHECK_SCREENS.includes(id as (typeof CHECK_SCREENS)[number]) ? t(k(`experience.page.${id}`)) : (pageTitles.get(id) ?? id));
  const screenOptions = [...CHECK_SCREENS.map((id) => ({ value: id, label: pageName(id) })), ...[...pageTitles.keys()].map((id) => ({ value: id, label: pageName(id) }))];

  useEffect(() => {
    if (jumpTo === undefined) return;
    const el = document.querySelector(`[data-card-key="${CSS.escape(jumpTo)}"]`);
    (el as HTMLElement | null)?.scrollIntoView?.({ block: "center" });
    setJumpTo(undefined);
  }, [jumpTo]);

  const announce = (message: string) => setAnnouncement(message);
  const groups = buildCheckGroups(data, pageName, t);
  const checkTotal = data.topChecks.length + data.fieldChecks.reduce((n, f) => n + f.items.length, 0);

  const stepsIn = (lane: StepLane): StepItem[] => data.steps.filter((st) => laneOf(st) === lane);
  const addStep = (lane: StepLane) => (kind: string) => {
    store.edit(addItem(STEPS_PATH, newStep(kind as StepKind, lane, data.ids.keys(), data.seed)));
    setOpenKey(`step:${data.steps.length}`);
    announce(t("steps.add.announce.step", { name: t(k(`steps.step.${kind}`)) }));
  };
  const addCheck = (kind: string) => {
    store.edit(addItem(CHECKS_PATH, newCheck(kind as CheckKind, "top", data.seed)));
    setOpenKey(`check:${data.topChecks.length}`);
    announce(t("steps.add.announce.check", { name: t(k(`steps.check.${kind}`)) }));
  };

  const base = (key: string, up: number | undefined, down: number | undefined, keyOf: (index: number) => string): CardBase => ({
    open: openKey === key,
    onOpenChange: (open) => setOpenKey(open ? key : undefined),
    moveUp: up,
    moveDown: down,
    onMoved: (index) => setOpenKey(openKey === key ? keyOf(index) : openKey),
    onRemoved: () => setOpenKey(undefined),
    onDuplicated: (index) => setOpenKey(keyOf(index)),
    announce,
    seed: data.seed,
    fields: data.fields,
  });

  const stepCards = (lane: StepLane): ReactNode => {
    const list = stepsIn(lane);
    return (
      <ul className={styles.list} aria-label={t(k(`steps.lane.${lane}.title`))}>
        {list.map((st, i) => {
          const key = `step:${st.index}`;
          const { note, dim } = stepModeNote(st, mode);
          return (
            <Slot key={st.index} cardKey={key} dim={dim} note={note ? t(k(`steps.mode.note.${note}`)) : undefined}>
              <StepCard {...base(key, list[i - 1]?.index, list[i + 1]?.index, (index) => `step:${index}`)} step={st} ids={data.ids} onLane={(l) => announce(t("steps.card.announce.lane", { lane: t(k(`steps.lane.option.${l}`)) }))} />
            </Slot>
          );
        })}
      </ul>
    );
  };

  const stepLane = (lane: Exclude<StepLane, "uninstall">, icon: ReactNode, last?: boolean) => {
    const list = stepsIn(lane);
    return (
      <Lane
        key={lane}
        id={lane}
        icon={icon}
        title={t(k(`steps.lane.${lane}.title`))}
        description={t(k(`steps.lane.${lane}.desc`))}
        count={list.length}
        actions={<KindGallery family="step" label={t("steps.add.step")} title={t("steps.add.stepTitle")} onPick={addStep(lane)} dataId={`step-${lane}`} />}
        last={last}
      >
        {list.length === 0 ? <EmptyState text={t(k(`steps.lane.empty.${lane}`))} /> : stepCards(lane)}
      </Lane>
    );
  };

  // ---- the lane of the checks
  const checksLane = (
    <Lane
      id="checks"
      icon={<CheckmarkCircle20Regular />}
      title={t("steps.lane.checks.title")}
      description={t("steps.lane.checks.desc")}
      count={checkTotal}
      actions={<KindGallery family="check" label={t("steps.add.check")} title={t("steps.add.checkTitle")} onPick={addCheck} dataId="check" />}
    >
      {groups.length === 0 ? (
        <EmptyState text={t("steps.lane.empty.checks")} />
      ) : (
        groups.map((g) => (
          <div key={g.key} className={styles.group} role="group" aria-label={g.title}>
            <h4 className={styles.groupTitle}>{g.title}</h4>
            {g.description && <p className={styles.groupDesc}>{g.description}</p>}
            <ul className={styles.list}>
              {g.entries.map((e) => {
                const { note, dim } = checkModeNote(mode, e.pageId, data.raw);
                return (
                  <Slot key={e.key} cardKey={e.key} dim={dim} note={mode === "install" ? undefined : t(k(`steps.mode.check.${note}`))}>
                    <CheckCard
                      {...base(e.key, e.up, e.down, (index) => (e.scope === "top" ? `check:${index}` : `check:${e.listPath.slice(0, -1).join(".")}:${index}`))}
                      check={e.check}
                      listPath={e.listPath}
                      scope={e.scope}
                      fieldType={e.fieldType}
                      subject={e.subject}
                      context={data.checkContext(e.fieldType)}
                      screenOptions={screenOptions}
                      scripts={data.scripts}
                      onOpenScripts={() => store.navigatePage("values")}
                    />
                  </Slot>
                );
              })}
            </ul>
          </div>
        ))
      )}
    </Lane>
  );

  // ---- the built in lane of the product's own files
  const ruleCount = project.files.length;
  const filesLane = (
    <Lane
      id="files"
      icon={<Box20Regular />}
      title={t("steps.lane.files.title")}
      description={t("steps.lane.files.desc")}
      builtin
      actions={
        <Button size="small" appearance="subtle" onClick={() => store.navigatePage("files")}>
          {t("steps.files.open")}
        </Button>
      }
    >
      <p className={styles.small} data-files-summary="">
        {ruleCount === 0 ? t("steps.files.none") : t("steps.files.summary", { n: ruleCount, folder: t("steps.place.installDir") })}
        {mode === "upgrade" ? ` ${t("steps.files.upgrade")}` : mode === "uninstall" ? ` ${t("steps.lane.filesOwn")}` : ""}
      </p>
    </Lane>
  );

  // ---- the lane of the uninstall
  const removalOnly = stepsIn("uninstall");
  const alsoOnRemoval = data.steps.filter((st) => st.on.includes("uninstall") && !isUninstallOnly(st));
  const automatic = data.steps.filter((st) => st.kind !== undefined && CREATING.includes(st.kind) && st.on.includes("install") && st.onUninstall !== "keep");
  const uninstallLane = (
    <Lane
      id="uninstall"
      icon={<ArchiveArrowBack20Regular />}
      title={t("steps.lane.uninstall.title")}
      description={t("steps.lane.uninstall.desc")}
      count={removalOnly.length}
      actions={<KindGallery family="step" label={t("steps.add.step")} title={t("steps.add.stepTitle")} onPick={addStep("uninstall")} dataId="step-uninstall" />}
      last
    >
      {removalOnly.length === 0 ? <EmptyState text={t("steps.lane.empty.uninstall")} /> : stepCards("uninstall")}
      {alsoOnRemoval.length > 0 && (
        <div className={styles.group} role="group" aria-label={t("steps.lane.alsoOnRemoval")}>
          <h4 className={styles.subHead}>{t("steps.lane.alsoOnRemoval")}</h4>
          <p className={styles.small}>{t("steps.lane.alsoOnRemovalNote")}</p>
          <ul className={styles.plain}>
            {alsoOnRemoval.map((st) => (
              <li key={st.index}>
                {kindTitle("step", st.kind, t)}: {stepSummary(st, data.fields, t)}{" "}
                <Button
                  size="small"
                  appearance="transparent"
                  onClick={() => {
                    setOpenKey(`step:${st.index}`);
                    setJumpTo(`step:${st.index}`);
                  }}
                >
                  {t("steps.lane.show")}
                </Button>
              </li>
            ))}
          </ul>
        </div>
      )}
      {automatic.length > 0 && (
        <div className={styles.group} role="group" aria-label={t("steps.lane.autoRemoved")}>
          <h4 className={styles.subHead}>{t("steps.lane.autoRemoved")}</h4>
          <p className={styles.small}>{t("steps.lane.autoRemovedNote")}</p>
          <ul className={styles.plain}>
            {automatic.map((st) => (
              <li key={st.index}>{t("steps.lane.autoItem", { kind: kindTitle("step", st.kind, t), place: placeLabel(st.kind === "copy" ? st.to : st.value, data.fields, t) })}</li>
            ))}
          </ul>
        </div>
      )}
    </Lane>
  );

  const language = projectLanguages((p) => s.doc.get(p as never))[0] ?? "en";
  const recipeButton = (
    <Button size="small" appearance="outline" icon={<Wand20Regular />} aria-expanded={recipe} onClick={() => setRecipe(!recipe)} data-recipe-open="">
      {t("steps.recipe.copyFolder")}
    </Button>
  );

  return (
    <Screen
      title={t("nav.steps")}
      intro={t("page.steps.intro")}
      actions={<TryIt initial={{ mode: mode === "upgrade" ? "upgrade" : "install", language, theme: "light" }} />}
    >
      <div className={styles.root}>
        <div className={styles.controls}>
          <Field label={t("steps.mode.label")}>
            <RadioGroup className={styles.radios} layout="horizontal" value={mode} onChange={(_, d) => setMode(d.value as ViewMode)}>
              <Radio value="install" label={t("steps.mode.install")} />
              <Radio value="upgrade" label={t("steps.mode.upgrade")} />
              <Radio value="uninstall" label={t("steps.mode.uninstall")} />
            </RadioGroup>
          </Field>
          <p className={styles.explain} data-mode-explain={mode}>
            {t(k(`steps.mode.explain.${mode}`))}
          </p>
        </div>
        <div className={styles.recipes} role="group" aria-label={t("steps.recipes")}>
          <h3 className={styles.recipesTitle}>{t("steps.recipes")}</h3>
          {recipeButton}
          <p className={styles.recipeText}>{t("steps.recipe.copyFolderDesc")}</p>
        </div>
        {recipe && (
          <RecipePanel
            data={data}
            onCancel={() => setRecipe(false)}
            onDone={() => {
              setRecipe(false);
              setOpenKey(undefined);
              announce(t("steps.recipe.done"));
            }}
          />
        )}
        <ol className={styles.timeline} aria-label={t("steps.timeline")}>
          {checksLane}
          {stepLane("beforeFiles", <PlayCircle20Regular />)}
          {filesLane}
          {stepLane("afterFiles", <FolderArrowRight20Regular />)}
          {stepLane("end", <FlagCheckered20Regular />)}
          {uninstallLane}
        </ol>
        <div className={styles.sr} role="status" aria-live="polite">
          {announcement}
        </div>
      </div>
    </Screen>
  );
}
