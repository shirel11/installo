import { Button, makeStyles, tokens } from "@fluentui/react-components";
import { ChevronDown16Regular, ChevronUp16Regular, ErrorCircle16Filled, Info16Filled, Warning16Filled } from "@fluentui/react-icons";
import { useEffect, useRef, useState, type ReactElement } from "react";
import { DiagnosticFiles, DiagnosticText, diagnosticLabel } from "../components/DiagnosticText";
import { useStore, useStudio, useT } from "../state/context";
import { buildProblemsStale, problemSummary, tally, type Severity } from "../state/problems";
import { useQuickFixes } from "../state/serverTools";
import { ProblemActions, WhyText } from "./ProblemExtras";

const useStyles = makeStyles({
  panel: { borderTop: `1px solid ${tokens.colorNeutralStroke2}`, maxHeight: "220px", display: "flex", flexDirection: "column", backgroundColor: tokens.colorNeutralBackground1 },
  head: { display: "flex", alignItems: "center", gap: tokens.spacingHorizontalS, padding: `${tokens.spacingVerticalXS} ${tokens.spacingHorizontalL}` },
  title: { margin: 0, fontSize: tokens.fontSizeBase300, fontWeight: tokens.fontWeightSemibold },
  list: { listStyle: "none", margin: 0, padding: 0, overflowY: "auto" },
  item: { display: "flex", alignItems: "center", gap: tokens.spacingHorizontalS, flexWrap: "wrap" },
  row: { display: "flex", alignItems: "center", gap: tokens.spacingHorizontalS, flexGrow: 1, minWidth: 0, justifyContent: "flex-start", textAlign: "start", minHeight: "28px" },
  code: { fontFamily: "var(--installo-font-mono, Consolas, monospace)", color: tokens.colorNeutralForeground2 },
  empty: { padding: `${tokens.spacingVerticalXS} ${tokens.spacingHorizontalL}`, color: tokens.colorNeutralForeground2 },
  spacer: { flexGrow: 1 },
  tag: { flexShrink: 0, color: tokens.colorNeutralForeground3, border: `1px solid ${tokens.colorNeutralStroke2}`, borderRadius: tokens.borderRadiusSmall, paddingInline: tokens.spacingHorizontalXS, fontSize: tokens.fontSizeBase100 },
  note: { margin: 0, padding: `${tokens.spacingVerticalXS} ${tokens.spacingHorizontalL}`, color: tokens.colorNeutralForeground2 },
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
  const count = s.problems.length;
  const fixes = useQuickFixes();
  const [why, setWhy] = useState<string | undefined>(undefined);
  const panel = useRef<HTMLElement>(null);
  const counts = tally(s.problems);
  const stale = buildProblemsStale(s);
  // "Fix them" in the build question: the panel is shown and the first problem takes the focus.
  useEffect(() => {
    if (s.problemsFocusToken === 0) return;
    const first = panel.current?.querySelector<HTMLElement>("ul button");
    (first ?? panel.current)?.focus();
  }, [s.problemsFocusToken]);
  if (!s.project.hasProject && count === 0) return null;
  return (
    <section ref={panel} tabIndex={-1} className={styles.panel} aria-label={t("problems.title")}>
      <div className={styles.head}>
        <h2 className={styles.title}>{t("problems.title")}</h2>
        {/* Announced politely whenever the number changes. */}
        <span role="status" aria-live="polite" aria-atomic="true">
          {count === 0 ? t("problems.none") : problemSummary(t, counts, true)}
        </span>
        <span className={styles.spacer} />
        <Button size="small" appearance="subtle" aria-expanded={s.problemsOpen} icon={s.problemsOpen ? <ChevronDown16Regular /> : <ChevronUp16Regular />} onClick={() => store.setProblemsOpen(!s.problemsOpen)}>
          {s.problemsOpen ? t("problems.hide") : t("problems.show")}
        </Button>
      </div>
      {s.problemsOpen && stale && <p className={styles.note} role="status">{t("problems.buildStale")}</p>}
      {s.problemsOpen && (
        s.problems.length === 0 ? (
          <p className={styles.empty}>{t("problems.empty")}</p>
        ) : (
          <ul className={styles.list} aria-label={t("problems.list")}>
            {s.problems.map((p) => (
              <li key={p.id}>
                <div className={styles.item}>
                  <Button appearance="subtle" className={styles.row} aria-label={`${t(`severity.${p.severity}` as never)}: ${p.code ? p.code + " " : ""}${diagnosticLabel(s.locale, p)}`} onClick={() => store.goToProblem(p)} icon={<span className={styles[p.severity]}>{ICON[p.severity]}</span>}>
                    <span className="sr-only">{t(`severity.${p.severity}` as never)}: </span>
                    {p.code && <span className={styles.code}>{p.code}</span>}
                    <DiagnosticText code={p.code} message={p.message} yamlCode={p.yamlCode} />
                    {p.source === "build" && <span className={styles.tag} title={t("problems.fromBuildTip")}>{t("problems.fromBuild")}</span>}
                  </Button>
                  <ProblemActions problem={p} fixes={fixes} whyOpen={why === p.id} onWhy={() => setWhy(why === p.id ? undefined : p.id)} />
                </div>
                <DiagnosticFiles message={p.message} indent />
                {why === p.id && <WhyText problem={p} />}
              </li>
            ))}
          </ul>
        )
      )}
    </section>
  );
}
