import { Button, makeStyles, tokens } from "@fluentui/react-components";
import { Dismiss16Regular } from "@fluentui/react-icons";
import { cancelBuild } from "../state/buildRunner";
import { useStore, useStudio, useT } from "../state/context";
import { space, typeScale } from "../theme/tokens";

const useStyles = makeStyles({
  strip: { display: "flex", alignItems: "center", gap: space.s3, flexWrap: "wrap", paddingBlock: space.s1, paddingInline: space.s4, backgroundColor: tokens.colorNeutralBackground2, borderTop: `1px solid ${tokens.colorNeutralStroke2}`, ...typeScale.body },
  path: { overflowWrap: "anywhere" },
  error: { color: tokens.colorStatusDangerForeground1 },
  spacer: { flexGrow: 1 },
});

/** Progress and result of the last build, in a polite status region under the header. */
export function BuildStatus() {
  const { build } = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  if (build.status === "idle") return null;
  return (
    <div className={styles.strip} role="status" aria-live="polite">
      {build.status === "running" && <span>{t("build.running", { step: build.step ?? 0, total: build.total ?? 8, message: build.message ?? "" })}</span>}
      {build.status === "done" && (build.msiPath ? <span className={styles.path}>{t("build.done", { path: "" })}<bdi className="ltr">{build.msiPath}</bdi></span> : <span>{t("build.doneNoPath")}</span>)}
      {build.status === "failed" && (
        <>
          <span className={styles.error}>{build.message ? t("build.failedMessage", { message: build.message }) : t("build.failed", { count: build.diagnostics ?? 0 })}</span>
          <Button appearance="transparent" size="small" onClick={() => store.focusProblems()}>
            {t("build.showProblems")}
          </Button>
        </>
      )}
      <Button appearance="transparent" size="small" onClick={() => store.navigatePage("results")}>
        {t("build.viewResults")}
      </Button>
      <span className={styles.spacer} />
      {build.status === "running" && (
        <Button size="small" disabledFocusable={build.cancelling} onClick={() => cancelBuild(store)}>
          {build.cancelling ? t("build.cancelling") : t("build.cancel")}
        </Button>
      )}
      {build.status !== "running" && <Button appearance="subtle" size="small" icon={<Dismiss16Regular />} aria-label={t("shell.dismiss")} onClick={() => store.setBuild({ status: "idle" })} />}
    </div>
  );
}
