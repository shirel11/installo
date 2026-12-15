import { Button, ProgressBar, Spinner, Tooltip, makeStyles } from "@fluentui/react-components";
import { CheckmarkCircle16Filled, CheckmarkCircle20Filled, DismissCircle20Filled, DocumentCheckmark20Regular, Open16Regular, ShieldCheckmark20Regular } from "@fluentui/react-icons";
import { useEffect, useMemo, useState } from "react";
import { EmptyState } from "../../components/EmptyState";
import { Screen, Section } from "../../components/layout";
import { DiagnosticText } from "../../components/DiagnosticText";
import { ProblemActions, WhyText } from "../../shell/ProblemExtras";
import { canBuild, runValidate } from "../../state/buildRunner";
import type { ServerDiagnostic } from "../../state/buildTypes";
import { useStore, useStudio, useT } from "../../state/context";
import type { Problem, Severity } from "../../state/problems";
import { diagnosticToProblem, rpcMessage, useQuickFixes, type QuickFix } from "../../state/serverTools";
import { space, typeScale } from "../../theme/tokens";
import { formatDuration, formatTime, useSeverityIcon, useShared } from "./shared";

const useStyles = makeStyles({
  groupTitle: { margin: 0, ...typeScale.bodyStrong },
  group: { display: "flex", flexDirection: "column", gap: space.s2 },
  headline: { display: "flex", alignItems: "center", gap: space.s2, ...typeScale.subtitle, margin: 0 },
  why: { gridColumn: "2 / -1" },
  steps: { listStyle: "none", margin: 0, padding: 0, display: "flex", flexDirection: "column", gap: space.s1 },
  step: { display: "flex", alignItems: "center", gap: space.s2, ...typeScale.body },
  buttons: { display: "flex", gap: space.s2, flexWrap: "wrap", alignItems: "center" },
});

const baseName = (p: string): string => p.replace(/\\/g, "/").split("/").pop() ?? p;

interface SandboxResult {
  started?: boolean;
  success?: boolean;
  logsFolder?: string;
  steps?: Array<{ name: string; exitCode?: number; succeeded?: boolean; log?: string }>;
  leftovers?: string[];
  error?: string;
  diagnostics?: ServerDiagnostic[];
}

type TestState = { status: "idle" } | { status: "running"; message?: string } | { status: "done"; result: SandboxResult } | { status: "error"; message: string };

/** One diagnostic: severity, code, message, and the three things you can do about it. */
function DiagnosticRow({ problem, fixes, goTo }: { problem: Problem; fixes: readonly QuickFix[]; goTo: boolean }) {
  const t = useT();
  const store = useStore();
  const sh = useShared();
  const styles = useStyles();
  const icons = useSeverityIcon();
  const [why, setWhy] = useState(false);
  const canGo = goTo && (problem.path !== undefined || problem.offset !== undefined);
  return (
    <li className={sh.row}>
      <span className={sh.icon} role="img" aria-label={t(`severity.${problem.severity}` as never)}>{icons[problem.severity]}</span>
      <span className={sh.text}>
        <span>
          {problem.code && <span className={sh.code}>{problem.code} </span>}
          <DiagnosticText code={problem.code} message={problem.message} yamlCode={problem.yamlCode} />
        </span>
      </span>
      <span className={sh.actions}>
        {canGo && (
          <Button size="small" appearance="subtle" onClick={() => store.goToProblem(problem)}>
            {problem.path ? t("res.goToField") : t("res.showInYaml")}
          </Button>
        )}
        <ProblemActions problem={problem} fixes={fixes} whyOpen={why} onWhy={() => setWhy(!why)} />
      </span>
      {why && <div className={styles.why}><WhyText problem={problem} /></div>}
    </li>
  );
}

/** Diagnostics grouped by severity, the order a person reads them: errors, warnings, then information. */
function Diagnostics({ list, goTo }: { list: ServerDiagnostic[]; goTo: boolean }) {
  const t = useT();
  const s = useStudio();
  const styles = useStyles();
  const sh = useShared();
  const fixes = useQuickFixes();
  const problems = useMemo(() => list.map((d, i) => diagnosticToProblem(d, `r${i}`, s.doc, s.text)), [list, s.doc, s.text]);
  const groups: Array<{ sev: Severity; title: string }> = [
    { sev: "error", title: "res.errors" },
    { sev: "warning", title: "res.warnings" },
    { sev: "info", title: "res.infos" },
  ].map((g) => ({ sev: g.sev as Severity, title: t(g.title as never, { count: problems.filter((p) => p.severity === g.sev).length }) }));
  return (
    <>
      {groups.map((g) => {
        const rows = problems.filter((p) => p.severity === g.sev);
        if (rows.length === 0) return null;
        return (
          <div key={g.sev} className={styles.group} role="group" aria-label={g.title}>
            <h4 className={styles.groupTitle}>{g.title}</h4>
            <ul className={sh.list}>
              {rows.map((p) => (
                <DiagnosticRow key={p.id} problem={p} fixes={fixes} goTo={goTo} />
              ))}
            </ul>
          </div>
        );
      })}
    </>
  );
}

/** Output files of the last build: the MSI first, with "Open" through the host. */
function OutputFiles({ files }: { files: Array<{ path: string; kind: string }> }) {
  const store = useStore();
  const t = useT();
  const sh = useShared();
  return (
    <ul className={sh.list} aria-label={t("res.outputs")}>
      {files.map((f) => (
        <li key={f.path} className={sh.row}>
          <span className={sh.icon}><DocumentCheckmark20Regular /></span>
          <span className={sh.text}>
            <span className={sh.title}>{f.kind}</span>
            <span className={`${sh.muted} ltr`}><bdi>{f.path}</bdi></span>
          </span>
          <Button size="small" appearance="subtle" icon={<Open16Regular />} aria-label={t("res.open", { name: baseName(f.path) })} onClick={() => store.client.openFile(f.path)}>
            {t("res.openFile")}
          </Button>
        </li>
      ))}
    </ul>
  );
}

/** The sandbox test: what it does, one button, and what it found. */
function SandboxTest() {
  const store = useStore();
  const s = useStudio();
  const t = useT();
  const sh = useShared();
  const styles = useStyles();
  const icons = useSeverityIcon();
  const [state, setState] = useState<TestState>({ status: "idle" });
  const server = canBuild(store);
  const busy = s.build.status === "running" || state.status === "running";

  useEffect(
    () =>
      store.client.onMessage((m) => {
        if (m.type === "notification" && m.method === "installo/progress") {
          const p = m.params as { operation?: string; message?: string };
          if (p.operation === "test") setState((x) => (x.status === "running" ? { status: "running", message: p.message } : x));
        }
      }),
    [store],
  );

  const run = () => {
    setState({ status: "running" });
    store.client.rpc<SandboxResult>("installo/test", s.uri ? { uri: s.uri } : {}).then(
      (result) => setState({ status: "done", result }),
      (e: unknown) => setState({ status: "error", message: rpcMessage(e) }),
    );
  };

  const button = (
    <Button appearance="secondary" disabledFocusable={!server || busy} icon={state.status === "running" ? <Spinner size="tiny" /> : <ShieldCheckmark20Regular />} onClick={run}>
      {state.status === "running" ? t("res.testRunning") : t("res.testButton")}
    </Button>
  );
  const validate = (
    <Button appearance="secondary" disabledFocusable={!server || busy} onClick={() => void runValidate(store)}>
      {t("res.validate")}
    </Button>
  );
  return (
    <Section title={t("res.checkTitle")} description={t("res.checkText")}>
      <div className={styles.buttons}>
        {server ? validate : <Tooltip content={t("res.needServer")} relationship="description">{validate}</Tooltip>}
        {server ? button : <Tooltip content={t("res.needServer")} relationship="description">{button}</Tooltip>}
      </div>
      <p className={sh.muted}>{t("res.testNote")}</p>
      <div role="status" aria-live="polite" className={sh.result}>
        {state.status === "running" && <span>{state.message ?? t("res.testStarting")}</span>}
        {state.status === "error" && <span className={sh.error}>{t("res.testFailedToRun", { message: state.message })}</span>}
        {state.status === "done" && (
          <>
            <p className={styles.headline}>
              {state.result.success ? <CheckmarkCircle20Filled className={sh.ok} /> : <DismissCircle20Filled className={sh.error} />}
              {state.result.success ? t("res.testPassed") : state.result.started === false ? t("res.testNotStarted") : t("res.testFound")}
            </p>
            {state.result.error && <p className={sh.muted}>{state.result.error}</p>}
            {(state.result.steps ?? []).length > 0 && (
              <ul className={styles.steps} aria-label={t("res.testSteps")}>
                {(state.result.steps ?? []).map((st) => (
                  <li key={st.name} className={styles.step}>
                    {st.succeeded ? icons.ok : icons.error}
                    <span>{st.name}</span>
                    {st.exitCode !== undefined && <span className={sh.code}>{t("res.exitCode", { code: st.exitCode })}</span>}
                  </li>
                ))}
              </ul>
            )}
            {(state.result.leftovers ?? []).length > 0 && (
              <>
                <h4 className={styles.groupTitle}>{t("res.leftovers")}</h4>
                <ul className={styles.steps}>
                  {(state.result.leftovers ?? []).map((l) => (
                    <li key={l} className={`${sh.code} ltr`}>{l}</li>
                  ))}
                </ul>
              </>
            )}
            {state.result.logsFolder && <p className={sh.muted}>{t("res.logs")} <bdi className="ltr">{state.result.logsFolder}</bdi></p>}
            {(state.result.diagnostics ?? []).length > 0 && <Diagnostics list={state.result.diagnostics ?? []} goTo={false} />}
          </>
        )}
      </div>
    </Section>
  );
}

/** The build results page: progress while building, then the result, the output files and every diagnostic. */
export function BuildResultsPage() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const sh = useShared();
  const server = canBuild(store);
  const b = s.build;
  const last = s.lastBuild;
  const total = b.total ?? 8;

  const files = last
    ? [
        ...(last.msiPath ? [{ path: last.msiPath, kind: t("res.kindMsi") }] : []),
        ...(last.bundlePath ? [{ path: last.bundlePath, kind: t("res.kindSetup") }] : []),
        ...(last.upgradeReportPath ? [{ path: last.upgradeReportPath, kind: t("res.kindReport") }] : []),
        ...last.outputs.filter((p) => p !== last.msiPath && p !== last.bundlePath && p !== last.upgradeReportPath).map((p) => ({ path: p, kind: baseName(p) })),
      ]
    : [];

  return (
    <Screen title={t("res.title")} intro={t("res.intro")}>
      {b.status === "running" && (
        <Section title={t("res.building")}>
          <div role="status" aria-live="polite" className={sh.result}>
            <ProgressBar value={Math.min(1, (b.step ?? 0) / total)} thickness="large" aria-label={t("res.progress", { step: b.step ?? 0, total })} />
            <span>{t("res.progress", { step: b.step ?? 0, total })}</span>
            <ul className={styles.steps} aria-label={t("res.steps")}>
              {(b.log ?? []).slice().sort((a, c) => a.step - c.step).map((x) => (
                <li key={x.step} className={styles.step}>
                  {x.step < (b.step ?? 0) ? <CheckmarkCircle16Filled className={sh.ok} /> : <Spinner size="extra-tiny" />}
                  <span>{x.message}</span>
                </li>
              ))}
            </ul>
          </div>
        </Section>
      )}
      {b.status !== "running" && !last && (
        <EmptyState text={server ? t("res.empty") : `${t("res.empty")} ${t("res.needServer")}`} />
      )}
      {b.status !== "running" && last && (
        <>
          <Section title={t("res.resultTitle")}>
            <p className={styles.headline} role="status">
              {last.success ? <CheckmarkCircle20Filled className={sh.ok} /> : <DismissCircle20Filled className={sh.error} />}
              {last.success ? t("res.succeeded") : t("res.failed")}
            </p>
            <p className={sh.muted}>{t("res.when", { time: formatTime(last.finishedAt, s.locale), duration: formatDuration(last.durationMs) })}</p>
            {last.error && <p className={sh.error}>{last.error}</p>}
            {files.length > 0 && <OutputFiles files={files} />}
          </Section>
          <Section title={t("res.problemsTitle")}>
            {last.diagnostics.length === 0 ? <p className={sh.muted}>{last.success ? t("res.noProblems") : t("res.noDetails")}</p> : <Diagnostics list={last.diagnostics} goTo />}
          </Section>
        </>
      )}
      <SandboxTest />
    </Screen>
  );
}
