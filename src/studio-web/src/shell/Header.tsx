import { Button, Tab, TabList, ToggleButton, Tooltip, makeStyles, tokens } from "@fluentui/react-components";
import { CheckmarkCircle16Filled, Info20Regular, Search20Regular, Tag16Regular, Warning16Filled } from "@fluentui/react-icons";
import { problemSummary, tally } from "../state/problems";
import { useProductName } from "../state/references";
import { useStore, useStudio, useT } from "../state/context";
import { space, typeScale } from "../theme/tokens";
import { BuildStatus } from "./BuildStatus";
import { CommandBar } from "./CommandBar";
import { versionBadge } from "./versionLabel";

const useStyles = makeStyles({
  header: { display: "flex", flexDirection: "column", borderBottom: `1px solid ${tokens.colorNeutralStroke2}` },
  bar: { display: "flex", alignItems: "center", flexWrap: "wrap", columnGap: space.s3, rowGap: space.s1, paddingBlock: space.s1, paddingInline: space.s3 },
  identity: { display: "flex", alignItems: "center", gap: space.s2, minWidth: 0, flexWrap: "wrap" },
  title: { margin: 0, ...typeScale.subtitle, overflowWrap: "anywhere" },
  chip: { ...typeScale.caption, minWidth: 0, color: tokens.colorNeutralForeground2 },
  status: { minHeight: "28px", ...typeScale.body },
  ok: { color: tokens.colorStatusSuccessForeground1 },
  warn: { color: tokens.colorStatusWarningForeground1 },
  spacer: { flexGrow: 1 },
});

/**
 * The top area, in one place: the command bar (see CommandBar), then the project name, its version badge and its state, then the view switch,
 * search and the help toggle. No command appears twice: the desktop host has no menu or toolbar of its own.
 */
export function Header({ narrow, contextOpen, onToggleContext }: { narrow: boolean; contextOpen: boolean; onToggleContext: () => void }) {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const p = s.project.product;
  // The numbers come from one tally, shared with the Problems panel and the Overview.
  const counts = tally(s.problems);
  const problems = counts.toFix;
  const title = useProductName() || t("shell.untitled");
  const hasProject = s.project.hasProject;
  const version = versionBadge(p.version, t);

  return (
    <header className={styles.header}>
      <div className={styles.bar}>
        <CommandBar narrow={narrow} />
        {hasProject && (
          <div className={styles.identity}>
            <h1 className={styles.title}>{title}</h1>
            {version && (
              <Tooltip content={version.tip} relationship="description">
                <Button className={styles.chip} appearance="outline" shape="circular" size="small" icon={<Tag16Regular />} onClick={() => store.navigate("product", ["product", "version"])}>
                  {version.label}
                </Button>
              </Tooltip>
            )}
            <Tooltip content={t("bar.statusTip")} relationship="description">
              <Button className={styles.status} appearance="transparent" size="small" aria-label={t("shell.statusLabel")} icon={problems === 0 ? <CheckmarkCircle16Filled className={styles.ok} /> : <Warning16Filled className={styles.warn} />} onClick={() => store.setProblemsOpen(true)}>
                {problems === 0 ? t("shell.statusValid") : problemSummary(t, counts, false)}
              </Button>
            </Tooltip>
          </div>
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
      </div>
      <BuildStatus />
    </header>
  );
}
