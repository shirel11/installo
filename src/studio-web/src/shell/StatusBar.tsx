import { Button, makeStyles, tokens } from "@fluentui/react-components";
import { useStore, useStudio, useT } from "../state/context";

const useStyles = makeStyles({
  bar: { display: "flex", alignItems: "center", gap: tokens.spacingHorizontalL, padding: `${tokens.spacingVerticalXXS} ${tokens.spacingHorizontalL}`, borderTop: `1px solid ${tokens.colorNeutralStroke2}`, fontSize: tokens.fontSizeBase200, backgroundColor: tokens.colorNeutralBackground2, minHeight: "28px" },
  spacer: { flexGrow: 1 },
});

export function StatusBar() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const file = s.uri.split("/").pop() || "installo.yaml";
  const errors = s.problems.filter((p) => p.severity === "error").length;
  return (
    <footer className={styles.bar} aria-label={t("status.label")}>
      <span>{s.languageServer === true ? t("status.serverOn") : s.languageServer === false ? t("status.serverOff") : t("status.serverUnknown")}</span>
      <span>{errors === 0 ? t("status.valid") : t("status.errors", { count: errors })}</span>
      <span className={`ltr mono`}>{decodeURIComponent(file)}</span>
      {s.readOnly && <span>{t("status.readOnly")}</span>}
      <span className={styles.spacer} />
      <Button size="small" appearance="subtle" onClick={() => store.setLocale(s.locale === "he" ? "en" : "he")} aria-label={t("status.switchLanguage")}>
        עברית / EN
      </Button>
    </footer>
  );
}
