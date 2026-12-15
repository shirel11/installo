import { Button, Link, Tooltip, makeStyles, tokens } from "@fluentui/react-components";
import { Wrench16Regular, QuestionCircle16Regular } from "@fluentui/react-icons";
import { useEffect, useState } from "react";
import { hasHebrewDiagnostic, localizeDiagnostic } from "../i18n/diagnostics";
import { canBuild } from "../state/buildRunner";
import { useStore, useStudio, useT } from "../state/context";
import type { Problem } from "../state/problems";
import { applyQuickFix, explainCode, fixesFor, type CodeExplanation, type QuickFix } from "../state/serverTools";
import { space, typeScale } from "../theme/tokens";

const useStyles = makeStyles({
  actions: { display: "flex", alignItems: "center", gap: space.s1, flexShrink: 0 },
  why: { margin: 0, paddingBlock: space.s1, paddingInline: space.s4, ...typeScale.body, color: tokens.colorNeutralForeground2, maxWidth: "80ch" },
});

/** "Why" (what the code means, inline) and "Fix" (one click quick fix) for a problem. Each shows only when the server can do it. */
export function ProblemActions({ problem, fixes, onWhy, whyOpen }: { problem: Problem; fixes: readonly QuickFix[]; onWhy: () => void; whyOpen: boolean }) {
  const t = useT();
  const store = useStore();
  const s = useStudio();
  const styles = useStyles();
  const available = fixesFor(fixes, problem, s.text);
  const canWhy = canBuild(store) && !!problem.code && /^INS\d+$/i.test(problem.code);
  if (!canWhy && available.length === 0) return null;
  const fix = available[0];
  return (
    <span className={styles.actions}>
      {canWhy && (
        <Tooltip content={t("why.tooltip")} relationship="description">
          <Button size="small" appearance="subtle" icon={<QuestionCircle16Regular />} aria-expanded={whyOpen} aria-label={t("why.button", { code: problem.code ?? "" })} onClick={onWhy}>
            {t("why.label")}
          </Button>
        </Tooltip>
      )}
      {fix && (
        <Tooltip content={t("fix.tooltip", { title: fix.title })} relationship="description">
          <Button size="small" appearance="subtle" icon={<Wrench16Regular />} aria-label={t("fix.button", { title: fix.title })} disabled={s.readOnly} onClick={() => applyQuickFix(store, fix)}>
            {t("fix.label")}
          </Button>
        </Tooltip>
      )}
    </span>
  );
}

/** The inline answer of "Why": what the code means and where the documentation is. */
export function WhyText({ problem }: { problem: Problem }) {
  const store = useStore();
  const s = useStudio();
  const t = useT();
  const styles = useStyles();
  const [answer, setAnswer] = useState<CodeExplanation | undefined | "loading">("loading");
  useEffect(() => {
    let live = true;
    setAnswer("loading");
    if (problem.code) void explainCode(store, problem.code).then((a) => live && setAnswer(a));
    return () => {
      live = false;
    };
  }, [store, problem.code]);
  if (answer === "loading") return <p className={styles.why} role="status">{t("why.loading")}</p>;
  if (!answer || !answer.meaning) return <p className={styles.why} role="status">{t("why.unknown")}</p>;
  const href = answer.href ?? problem.href;
  const local = hasHebrewDiagnostic(problem.code) ? localizeDiagnostic(s.locale, { code: problem.code, message: problem.message }) : undefined;
  return (
    <p className={styles.why} role="status">
      {local ? <>{local.text} <bdi dir="auto" lang="en">{answer.meaning}</bdi></> : <bdi>{answer.meaning}</bdi>}
      {href && (
        <>
          {" "}
          <Link href={href} target="_blank" rel="noreferrer">{t("why.docs")}</Link>
        </>
      )}
    </p>
  );
}
