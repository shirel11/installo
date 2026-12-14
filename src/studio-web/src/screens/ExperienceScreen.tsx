import { Button, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { Add16Regular } from "@fluentui/react-icons";
import { useRef, useState, type KeyboardEvent, type ReactNode } from "react";
import { Advanced, Grid, Screen, Section } from "../components/layout";
import { SelectField, TextField } from "../components/fields";
import { useStore, useStudio, useT } from "../state/context";
import { CustomMock } from "./experience/CustomMock";
import { PageEditor } from "./experience/PageEditor";
import { PreviewPane } from "./experience/PreviewPane";
import { PREVIEW_PAGE, buildFlow, readPages, uniquePageId, type BuiltIn, type FlowItem } from "./experience/flow";

const useStyles = makeStyles({
  layout: {
    display: "grid",
    gridTemplateColumns: "minmax(220px, 280px) minmax(0, 1fr)",
    gap: tokens.spacingHorizontalXL,
    alignItems: "start",
    "@media (max-width: 1100px)": { gridTemplateColumns: "minmax(0, 1fr)" },
  },
  left: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalM },
  right: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalL, minWidth: 0 },
  list: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalXXS },
  group: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalXXS },
  groupLabel: { margin: `${tokens.spacingVerticalS} 0 0`, color: tokens.colorNeutralForeground2, fontSize: tokens.fontSizeBase200, fontWeight: tokens.fontWeightSemibold },
  groupNote: { margin: 0, color: tokens.colorNeutralForeground3, fontSize: tokens.fontSizeBase200 },
  option: {
    display: "grid",
    gridTemplateColumns: "24px minmax(0, 1fr)",
    columnGap: tokens.spacingHorizontalS,
    alignItems: "center",
    padding: `${tokens.spacingVerticalS} ${tokens.spacingHorizontalS}`,
    borderRadius: tokens.borderRadiusMedium,
    border: `1px solid transparent`,
    cursor: "pointer",
    ":hover": { backgroundColor: tokens.colorSubtleBackgroundHover },
  },
  optionSelected: { backgroundColor: tokens.colorSubtleBackgroundSelected, border: `1px solid ${tokens.colorBrandStroke1}` },
  num: {
    width: "22px",
    height: "22px",
    display: "grid",
    placeItems: "center",
    borderRadius: "50%",
    backgroundColor: tokens.colorNeutralBackground5,
    fontSize: tokens.fontSizeBase200,
  },
  numNone: { backgroundColor: "transparent" },
  numCustom: { backgroundColor: tokens.colorBrandBackground2, color: tokens.colorBrandForeground2 },
  name: { fontWeight: tokens.fontWeightSemibold, overflowWrap: "anywhere" },
  status: { color: tokens.colorNeutralForeground3, fontSize: tokens.fontSizeBase200 },
  banner: { margin: 0, padding: tokens.spacingHorizontalM, borderRadius: tokens.borderRadiusMedium, backgroundColor: tokens.colorNeutralBackground3, border: `1px solid ${tokens.colorNeutralStroke2}` },
  detailHead: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalXXS },
  detailTitle: { margin: 0, fontSize: tokens.fontSizeBase400, fontWeight: tokens.fontWeightSemibold },
  note: { margin: 0, color: tokens.colorNeutralForeground2 },
});

/** Page id pattern of the schema (`page.id`). */
const PAGE_ID = /^[A-Za-z_][A-Za-z0-9_]{0,71}$/;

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

/** 7.3 Experience: the installer flow as the user sees it, a live preview of the selected screen, and the look settings. */
export function ExperienceScreen() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const pages = readPages(s.project.raw);
  const flow = buildFlow(s.project, pages);
  const [selected, setSelected] = useState("welcome");
  const current = flow.find((i) => i.key === selected) ?? flow[0]!;
  const listRef = useRef<HTMLDivElement>(null);
  const style = (s.doc.get(["ui", "style"]) as string | undefined) ?? "modern";

  const nameOf = (i: FlowItem): string => (i.page ? i.page.title || i.page.id || t("experience.newPageTitle") : t(`experience.page.${i.builtIn!}`));
  const statusOf = (i: FlowItem): ReactNode => (i.status === "customWhen" ? <>{t("experience.status.customWhen")} <bdi className="ltr">{i.page!.when}</bdi></> : t(`experience.status.${i.status}`));

  const select = (key: string) => {
    setSelected(key);
    requestAnimationFrame(() => listRef.current?.querySelector<HTMLElement>(`[data-key="${CSS.escape(key)}"]`)?.focus());
  };
  const onKeyDown = (e: KeyboardEvent) => {
    const at = flow.findIndex((i) => i.key === current.key);
    const to = e.key === "ArrowDown" ? at + 1 : e.key === "ArrowUp" ? at - 1 : e.key === "Home" ? 0 : e.key === "End" ? flow.length - 1 : -1;
    if (to < 0 || to >= flow.length) return;
    e.preventDefault();
    select(flow[to]!.key);
  };

  const addPage = () => {
    const key = `custom:${pages.length}`;
    store.edit((d) => d.insertItem(["pages"], { id: uniquePageId(pages), title: t("experience.newPageTitle"), fields: [{ id: "FIELD_1", label: t("experience.newField"), type: "text" }] }));
    setSelected(key);
  };
  const movePage = (from: number, to: number) => {
    store.edit((d) => d.moveItem(["pages"], from, to));
    setSelected(`custom:${to}`);
  };
  const deletePage = (index: number) => {
    store.edit((d) => d.removeItem(["pages"], index));
    setSelected(index > 0 ? `custom:${index - 1}` : "folder");
  };

  const renderGroup = (group: FlowItem["group"], label: string, note?: string) => {
    const items = flow.filter((i) => i.group === group);
    return (
      <div className={styles.group} role="group" aria-label={label}>
        <p className={styles.groupLabel} aria-hidden="true">{label}</p>
        {note && <p className={styles.groupNote} aria-hidden="true">{note}</p>}
        {items.map((i) => {
          const isCurrent = i.key === current.key;
          const number = group === "flow" ? flow.indexOf(i) + 1 : undefined;
          return (
            <div
              key={i.key}
              role="option"
              aria-selected={isCurrent}
              tabIndex={isCurrent ? 0 : -1}
              data-key={i.key}
              className={mergeClasses(styles.option, isCurrent && styles.optionSelected)}
              onClick={() => select(i.key)}
              onKeyDown={(e) => {
                if (e.key === "Enter" || e.key === " ") {
                  e.preventDefault();
                  select(i.key);
                }
              }}
            >
              <span className={mergeClasses(styles.num, i.page && styles.numCustom, number === undefined && styles.numNone)} aria-hidden="true">{number ?? ""}</span>
              <span>
                <span className={styles.name}>{nameOf(i)}</span>
                <br />
                <span className={styles.status}>{statusOf(i)}</span>
              </span>
            </div>
          );
        })}
      </div>
    );
  };

  return (
    <Screen title={t("experience.title")} intro={t("experience.intro")}>
      {style === "none" && <p className={styles.banner} role="note">{t("experience.styleNone")}</p>}
      {style === "classic" && <p className={styles.banner} role="note">{t("experience.styleClassic")}</p>}
      <div className={styles.layout}>
        <div className={styles.left}>
          <div ref={listRef} role="listbox" aria-label={t("experience.flow")} onKeyDown={onKeyDown} className={styles.list}>
            {renderGroup("flow", t("experience.flow"))}
            {renderGroup("other", t("experience.group.other"), t("experience.group.otherNote"))}
          </div>
          <div>
            <Button icon={<Add16Regular />} onClick={addPage}>{t("experience.addPage")}</Button>
          </div>
        </div>
        <div className={styles.right}>
          <div className={styles.detailHead}>
            <h3 className={styles.detailTitle}>{nameOf(current)}</h3>
            <p className={styles.note}>{current.builtIn ? t(NOTE[current.builtIn]) : t("experience.note.custom")}</p>
          </div>
          {current.page ? (
            // The server only draws pages with a valid id; while the id is being typed the sketch stands in.
            PAGE_ID.test(current.page.id) ? (
              <PreviewPane page={`custom:${current.page.id}`} pageName={nameOf(current)} fallback={<CustomMock page={current.page} />} />
            ) : (
              <CustomMock page={current.page} />
            )
          ) : (
            <PreviewPane page={PREVIEW_PAGE[current.builtIn as BuiltIn]} pageName={nameOf(current)} />
          )}
          {current.page ? (
            <PageEditor page={current.page} pages={pages} count={pages.length} onMove={(to) => movePage(current.page!.index, to)} onDelete={() => deletePage(current.page!.index)} />
          ) : (
            <BuiltInSettings item={current} />
          )}
        </div>
      </div>
      <Section title={t("experience.look")}>
        <p className={styles.note}>{t("experience.look.note")}</p>
        <Grid>
          <SelectField
            path={["ui", "style"]}
            label={t("experience.look.style")}
            emptyLabel={t("experience.style.modern")}
            options={[
              { value: "modern", label: t("experience.style.modern") },
              { value: "classic", label: t("experience.style.classic") },
              { value: "none", label: t("experience.style.none") },
            ]}
          />
          <TextField path={["ui", "logo"]} label={t("experience.look.logo")} ltr placeholder="assets/logo.png" />
        </Grid>
        <Advanced>
          <Grid>
            <TextField path={["bundle", "accent"]} label={t("experience.look.accent")} ltr placeholder="#0F6CBD" />
          </Grid>
        </Advanced>
      </Section>
    </Screen>
  );
}

/** Settings that belong to a built-in screen: only what the schema has. Most screens are fixed. */
function BuiltInSettings({ item }: { item: FlowItem }) {
  const t = useT();
  if (item.builtIn === "license") {
    return (
      <Section title={t("experience.settings")}>
        <Grid>
          <TextField path={["product", "license"]} label={t("experience.license.file")} ltr placeholder="LICENSE.md" />
        </Grid>
      </Section>
    );
  }
  if (item.builtIn === "finish") {
    return (
      <Section title={t("experience.settings")}>
        <Grid>
          <TextField path={["ui", "launchAfterInstall"]} label={t("experience.finish.launch")} ltr />
        </Grid>
      </Section>
    );
  }
  return <p style={{ margin: 0 }}>{t("experience.noSettings")}</p>;
}
