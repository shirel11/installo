import { Button, Tab, TabList, ToggleButton, Tooltip, makeStyles, tokens } from "@fluentui/react-components";
import { CheckmarkCircle16Filled, Info20Regular, Play20Regular, Search20Regular, Warning16Filled } from "@fluentui/react-icons";
import { useState } from "react";
import { canBuild, runBuild } from "../state/buildRunner";
import { problemSummary, tally } from "../state/problems";
import { useProductName } from "../state/references";
import { BuildConfirm } from "./BuildConfirm";
import { useStore, useStudio, useT } from "../state/context";
import { space, typeScale } from "../theme/tokens";
import { requestPreview } from "../designer/previewBus";
import { BuildStatus } from "./BuildStatus";

const useStyles = makeStyles({
  header: { display: "flex", flexDirection: "column", borderBottom: `1px solid ${tokens.colorNeutralStroke2}` },
  bar: { display: "flex", alignItems: "center", flexWrap: "wrap", gap: space.s3, paddingBlock: space.s2, paddingInline: space.s4 },
  title: { margin: 0, ...typeScale.subtitle },
  version: { color: tokens.colorNeutralForeground2, fontWeight: 400, marginInlineStart: space.s2 },
  status: { minHeight: "28px", ...typeScale.body },
  ok: { color: tokens.colorStatusSuccessForeground1 },
  warn: { color: tokens.colorStatusWarningForeground1 },
  spacer: { flexGrow: 1 },
  actions: { display: "flex", alignItems: "center", gap: space.s2 },
});

/** Project name and status, view switch, search, help toggle, and the two actions: Test UI (secondary) and Build MSI (the one primary button). */
export function Header({ narrow, contextOpen, onToggleContext }: { narrow: boolean; contextOpen: boolean; onToggleContext: () => void }) {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const p = s.project.product;
  // The numbers come from one tally, shared with the Problems panel and the Overview.
  const counts = tally(s.problems);
  const problems = counts.toFix;
  const [confirm, setConfirm] = useState(false);
  const title = useProductName() || t("shell.untitled");
  const running = s.build.status === "running";
  const server = canBuild(store);
  const hasProject = s.project.hasProject;

  const build = (
    <Button
      appearance="primary"
      disabled={!server || running || s.readOnly ? undefined : false}
      disabledFocusable={!server || running}
      icon={<Play20Regular />}
      onClick={() => {
        store.noteAttempt();
        // Errors in the document: ask before building a package that will probably be wrong.
        if (counts.errors > 0) setConfirm(true);
        else void runBuild(store);
      }}
    >
      {running ? t("build.runningShort") : t("shell.buildMsi")}
    </Button>
  );

  return (
    <header className={styles.header}>
      <div className={styles.bar}>
        <h1 className={styles.title}>
          {title}
          {p.version && (
            <>
              {" "}
              <span className={styles.version}>{p.version}</span>
            </>
          )}
        </h1>
        {hasProject && (
          <Tooltip content={t("problems.title")} relationship="description">
            <Button className={styles.status} appearance="transparent" size="small" aria-label={t("shell.statusLabel")} icon={problems === 0 ? <CheckmarkCircle16Filled className={styles.ok} /> : <Warning16Filled className={styles.warn} />} onClick={() => store.setProblemsOpen(true)}>
              {problems === 0 ? t("shell.statusValid") : problemSummary(t, counts, false)}
            </Button>
          </Tooltip>
        )}
        <span className={styles.spacer} />
        <TabList selectedValue={s.viewMode} onTabSelect={(_, d) => store.setViewMode(d.value as "visual" | "yaml" | "split")} size="small" aria-label={t("shell.view")}>
          <Tab value="visual" aria-label={t("view.visual")}>{t("view.visual")}</Tab>
          <Tab value="yaml" aria-label={t("view.yaml")}>{t("view.yaml")}</Tab>
          <Tab value="split" aria-label={t("view.split")}>{t("view.split")}</Tab>
        </TabList>
        {narrow ? (
          <Tooltip content={t("shell.search")} relationship="label">
            <Button icon={<Search20Regular />} onClick={() => store.setPalette(true)} aria-keyshortcuts="Control+K" />
          </Tooltip>
        ) : (
          <Button icon={<Search20Regular />} onClick={() => store.setPalette(true)} aria-keyshortcuts="Control+K">
            {t("shell.search")}
          </Button>
        )}
        {hasProject && s.viewMode !== "split" && (
          <Tooltip content={t("shell.help")} relationship="label">
            <ToggleButton appearance="subtle" checked={contextOpen} icon={<Info20Regular />} aria-label={t("shell.help")} onClick={onToggleContext} />
          </Tooltip>
        )}
        {hasProject && (
          <div className={styles.actions} role="group" aria-label={t("shell.toolbar")}>
            <Tooltip content={t("designer.testUi.tip")} relationship="description">
              <Button
                appearance="secondary"
                onClick={() => {
                  // The preview needs the visual view (the designer is not there in the YAML view).
                  if (s.viewMode === "yaml") store.setViewMode("visual");
                  store.navigatePage("experience");
                  requestPreview();
                }}
              >
                {t("shell.testUi")}
              </Button>
            </Tooltip>
            {server ? build : (
              <Tooltip content={t("shell.buildNoServer")} relationship="description">
                {build}
              </Tooltip>
            )}
          </div>
        )}
      </div>
      <BuildStatus />
      <BuildConfirm open={confirm} errors={counts.errors} onClose={() => setConfirm(false)} />
    </header>
  );
}
