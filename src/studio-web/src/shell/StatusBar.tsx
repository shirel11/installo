import { Button, Menu, MenuDivider, MenuGroup, MenuGroupHeader, MenuItemRadio, MenuList, MenuPopover, MenuTrigger, Tooltip, makeStyles, tokens } from "@fluentui/react-components";
import { ZoomIn16Regular } from "@fluentui/react-icons";
import { SCALES } from "../theme/view";
import { useStore, useStudio, useT } from "../state/context";
import { problemSummary, tally } from "../state/problems";
import type { TFunction } from "../i18n";
import type { StudioState } from "../state/store";

const useStyles = makeStyles({
  bar: { display: "flex", alignItems: "center", gap: tokens.spacingHorizontalL, padding: `${tokens.spacingVerticalXXS} ${tokens.spacingHorizontalL}`, borderTop: `1px solid ${tokens.colorNeutralStroke2}`, fontSize: tokens.fontSizeBase200, backgroundColor: tokens.colorNeutralBackground2, minHeight: "28px" },
  spacer: { flexGrow: 1 },
});

/** One line about the build: progress while it runs, then what the last one did. Empty before the first build. */
export function buildStatusText(s: Pick<StudioState, "build" | "lastBuild">, t: TFunction): string {
  if (s.build.status === "running") return t("status.building", { step: s.build.step ?? 0, total: s.build.total ?? 8 });
  const last = s.lastBuild;
  if (!last) return "";
  if (last.success) return t("status.built", { file: (last.msiPath ?? "").replace(/\\/g, "/").split("/").pop() || "MSI" });
  const counts = tally(last.diagnostics.map((d) => ({ severity: d.severity === "warning" ? "warning" : d.severity === "info" ? "info" : "error" })));
  return t("status.buildFailed", { summary: last.error ?? (last.diagnostics.length > 0 ? problemSummary(t, counts, true) : "") });
}

export function StatusBar() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const file = s.uri.split("/").pop() || "installo.yaml";
  // The YAML state is about the document: the problems of a build are reported by the build text next to it.
  const errors = s.problems.filter((p) => p.severity === "error" && p.source !== "build").length;
  const build = buildStatusText(s, t);
  return (
    <footer className={styles.bar} aria-label={t("status.label")}>
      <span>{s.languageServer === true ? t("status.serverOn") : s.languageServer === false ? t("status.serverOff") : t("status.serverUnknown")}</span>
      <span>{errors === 0 ? t("status.valid") : t("status.errors", { count: errors })}</span>
      {build && <span role="status" aria-live="polite">{build}</span>}
      <span className={`ltr mono`}>{decodeURIComponent(file)}</span>
      {s.readOnly && <span>{t("status.readOnly")}</span>}
      <span className={styles.spacer} />
      <Menu checkedValues={{ density: [s.view.density], scale: [String(s.view.scale)] }} onCheckedValueChange={(_, d) => (d.name === "density" ? store.setView({ density: d.checkedItems[0] === "comfortable" ? "comfortable" : "compact" }) : store.setView({ scale: Number(d.checkedItems[0]) as 90 | 100 | 110 }))}>
        <MenuTrigger disableButtonEnhancement>
          <Tooltip content={t("view.menuHint")} relationship="description">
            <Button size="small" appearance="subtle" icon={<ZoomIn16Regular />}>{t("view.menu")}</Button>
          </Tooltip>
        </MenuTrigger>
        <MenuPopover>
          <MenuList>
            <MenuGroup>
              <MenuGroupHeader>{t("view.density")}</MenuGroupHeader>
              <MenuItemRadio name="density" value="compact">{t("view.density.compact")}</MenuItemRadio>
              <MenuItemRadio name="density" value="comfortable">{t("view.density.comfortable")}</MenuItemRadio>
            </MenuGroup>
            <MenuDivider />
            <MenuGroup>
              <MenuGroupHeader>{t("view.scale")}</MenuGroupHeader>
              {SCALES.map((n) => (
                <MenuItemRadio key={n} name="scale" value={String(n)}>{t(`view.scale.${n}` as const)}</MenuItemRadio>
              ))}
            </MenuGroup>
          </MenuList>
        </MenuPopover>
      </Menu>
      <Button size="small" appearance="subtle" onClick={() => store.setLocale(s.locale === "he" ? "en" : "he")} aria-label={t("status.switchLanguage")}>
        עברית / EN
      </Button>
    </footer>
  );
}
