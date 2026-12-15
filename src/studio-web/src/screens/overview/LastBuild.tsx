import { Button, Link, makeStyles, tokens } from "@fluentui/react-components";
import { CheckmarkCircle20Filled, DismissCircle20Filled, Open16Regular } from "@fluentui/react-icons";
import { Section } from "../../components/layout";
import { useStore, useStudio, useT } from "../../state/context";
import { space, typeScale } from "../../theme/tokens";
import { formatDuration, formatTime } from "../publish/shared";

const useStyles = makeStyles({
  head: { display: "flex", alignItems: "center", gap: space.s2, margin: 0, ...typeScale.bodyStrong },
  ok: { color: tokens.colorStatusSuccessForeground1, display: "flex" },
  bad: { color: tokens.colorStatusDangerForeground1, display: "flex" },
  muted: { margin: 0, ...typeScale.body, color: tokens.colorNeutralForeground2 },
  files: { listStyle: "none", margin: 0, padding: 0, display: "flex", flexDirection: "column", gap: space.s1 },
  file: { display: "flex", alignItems: "center", gap: space.s2, flexWrap: "wrap", ...typeScale.body },
  path: { overflowWrap: "anywhere", fontFamily: "var(--installo-font-mono, Consolas, monospace)" },
});

const baseName = (p: string): string => p.replace(/\\/g, "/").split("/").pop() ?? p;

/** The last build in a few lines: when, how it went, what it wrote. Details are one click away. */
export function LastBuildBlock() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const last = s.lastBuild;
  const files = last ? [last.msiPath, last.bundlePath, ...last.outputs].filter((p, i, all): p is string => !!p && all.indexOf(p) === i) : [];
  return (
    <Section title={t("ovb.title")}>
      {!last ? (
        <p className={styles.muted}>{t("ovb.none")}</p>
      ) : (
        <>
          <p className={styles.head} role="status">
            <span className={last.success ? styles.ok : styles.bad}>{last.success ? <CheckmarkCircle20Filled /> : <DismissCircle20Filled />}</span>
            {last.success ? t("res.succeeded") : t("res.failed")}
          </p>
          <p className={styles.muted}>{t("res.when", { time: formatTime(last.finishedAt, s.locale), duration: formatDuration(last.durationMs) })}</p>
          {files.length > 0 && (
            <ul className={styles.files} aria-label={t("res.outputs")}>
              {files.map((f) => (
                <li key={f} className={styles.file}>
                  <bdi className={`${styles.path} ltr`}>{f}</bdi>
                  <Button size="small" appearance="subtle" icon={<Open16Regular />} aria-label={t("res.open", { name: baseName(f) })} onClick={() => store.client.openFile(f)}>
                    {t("res.openFile")}
                  </Button>
                </li>
              ))}
            </ul>
          )}
          <div>
            <Link as="button" onClick={() => store.navigatePage("results")}>{t("ovb.details")}</Link>
          </div>
        </>
      )}
    </Section>
  );
}
