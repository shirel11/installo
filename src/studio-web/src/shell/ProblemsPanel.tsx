import { Button, makeStyles, tokens } from "@fluentui/react-components";
import { ChevronDown16Regular, ChevronUp16Regular, ErrorCircle16Filled, Info16Filled, Warning16Filled } from "@fluentui/react-icons";
import type { ReactElement } from "react";
import { useStore, useStudio, useT } from "../state/context";
import type { Severity } from "../state/problems";

const useStyles = makeStyles({
  panel: { borderTop: `1px solid ${tokens.colorNeutralStroke2}`, maxHeight: "180px", display: "flex", flexDirection: "column", backgroundColor: tokens.colorNeutralBackground1 },
  head: { display: "flex", alignItems: "center", gap: tokens.spacingHorizontalS, padding: `${tokens.spacingVerticalXS} ${tokens.spacingHorizontalL}` },
  title: { margin: 0, fontSize: tokens.fontSizeBase300, fontWeight: tokens.fontWeightSemibold },
  list: { listStyle: "none", margin: 0, padding: 0, overflowY: "auto" },
  row: { display: "flex", alignItems: "center", gap: tokens.spacingHorizontalS, width: "100%", justifyContent: "flex-start", textAlign: "start", minHeight: "28px" },
  code: { fontFamily: "var(--installo-font-mono, Consolas, monospace)", color: tokens.colorNeutralForeground2 },
  empty: { padding: `${tokens.spacingVerticalXS} ${tokens.spacingHorizontalL}`, color: tokens.colorNeutralForeground2 },
  error: { color: tokens.colorPaletteRedForeground1 },
  warning: { color: tokens.colorPaletteDarkOrangeForeground1 },
  info: { color: tokens.colorBrandForeground1 },
});

const ICON: Record<Severity, ReactElement> = { error: <ErrorCircle16Filled />, warning: <Warning16Filled />, info: <Info16Filled /> };

/** Bottom panel: every problem with its code; a click jumps to the screen and field (or the YAML text). */
export function ProblemsPanel() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const count = s.problems.filter((p) => p.severity !== "info").length;
  return (
    <section className={styles.panel} aria-label={t("problems.title")}>
      <div className={styles.head}>
        <h2 className={styles.title}>{t("problems.title")}</h2>
        {/* Announced politely whenever the number changes. */}
        <span role="status" aria-live="polite" aria-atomic="true">
          {count === 0 ? t("problems.none") : t("problems.count", { count })}
        </span>
        <span style={{ flexGrow: 1 }} />
        <Button size="small" appearance="subtle" aria-expanded={s.problemsOpen} icon={s.problemsOpen ? <ChevronDown16Regular /> : <ChevronUp16Regular />} onClick={() => store.setProblemsOpen(!s.problemsOpen)}>
          {s.problemsOpen ? t("problems.hide") : t("problems.show")}
        </Button>
      </div>
      {s.problemsOpen && (
        s.problems.length === 0 ? (
          <p className={styles.empty}>{t("problems.empty")}</p>
        ) : (
          <ul className={styles.list} aria-label={t("problems.list")}>
            {s.problems.map((p) => (
              <li key={p.id}>
                <Button appearance="subtle" className={styles.row} onClick={() => store.goToProblem(p)} icon={<span className={styles[p.severity]}>{ICON[p.severity]}</span>}>
                  <span className="sr-only">{t(`severity.${p.severity}` as never)}: </span>
                  {p.code && <span className={styles.code}>{p.code}</span>}
                  <span>{p.message}</span>
                </Button>
              </li>
            ))}
          </ul>
        )
      )}
    </section>
  );
}
