import { Button, Field, Input, Select, Spinner, Textarea, Tooltip, makeStyles, tokens } from "@fluentui/react-components";
import { DocumentText16Regular, Open16Regular } from "@fluentui/react-icons";
import { useState, type ReactNode } from "react";
import { DiagnosticText } from "../../components/DiagnosticText";
import { CopyCommand, Guide } from "../../components/Guide";
import { Advanced, Screen, Section } from "../../components/layout";
import { useStore, useStudio, useT } from "../../state/context";
import type { ServerDiagnostic } from "../../state/buildTypes";
import { lastTestLog } from "../../state/sandboxRunner";
import { rpcMessage } from "../../state/serverTools";
import { space, typeScale } from "../../theme/tokens";
import { PathField, useSeverityIcon, useServer, useShared } from "./shared";

const useStyles = makeStyles({
  tool: { display: "flex", flexDirection: "column", gap: space.s3 },
  sub: { margin: 0, ...typeScale.bodyStrong },
  facts: { display: "grid", gridTemplateColumns: "max-content minmax(0, 1fr)", columnGap: space.s4, rowGap: space.s1, margin: 0 },
  fact: { display: "contents" },
  dt: { margin: 0, color: tokens.colorNeutralForeground2 },
  dd: { margin: 0, overflowWrap: "anywhere" },
  group: { display: "flex", flexDirection: "column", gap: space.s5 },
  groupHead: { display: "flex", flexDirection: "column", gap: space.s1, paddingBlockEnd: space.s2, borderBottom: `1px solid ${tokens.colorNeutralStroke2}` },
  groupTitle: { margin: 0, ...typeScale.subtitle },
  groupText: { margin: 0, ...typeScale.body, color: tokens.colorNeutralForeground2 },
  lastLog: { display: "flex", alignItems: "center", gap: space.s2, flexWrap: "wrap" },
});

/** The command that makes a verbose install log (the same in every language). */
const LOG_COMMAND = 'msiexec /i "Acme.msi" /l*v "install.log"';

type Run<T> = { status: "idle" } | { status: "running" } | { status: "ok"; result: T } | { status: "error"; message: string };

/** Calls one rpc and keeps its state; the result area announces itself politely. */
function useRun<T>(method: string): [Run<T>, (params: Record<string, unknown>) => void] {
  const store = useStore();
  const [state, setState] = useState<Run<T>>({ status: "idle" });
  const run = (params: Record<string, unknown>) => {
    setState({ status: "running" });
    store.client.rpc<T>(method, params).then(
      (result) => setState({ status: "ok", result }),
      (e: unknown) => setState({ status: "error", message: rpcMessage(e) }),
    );
  };
  return [state, run];
}

/** A tool: what it is for, its fields, one run button, and the result area. */
function Tool({ title, text, guide, run, disabled, running, children, result }: { title: string; text: string; guide?: ReactNode; run: () => void; disabled: boolean; running: boolean; children: ReactNode; result: ReactNode }) {
  const t = useT();
  const styles = useStyles();
  const sh = useShared();
  const server = useServer();
  const button = (
    <Button appearance="secondary" disabledFocusable={!server || disabled || running} icon={running ? <Spinner size="tiny" /> : undefined} onClick={run}>
      {running ? t("tool.running") : t("tool.run")}
    </Button>
  );
  return (
    <Section title={title} description={text}>
      <div className={styles.tool}>
        {guide}
        <div className={sh.form}>{children}</div>
        <div>{server ? button : <Tooltip content={t("res.needServer")} relationship="description">{button}</Tooltip>}</div>
        <div role="status" aria-live="polite" className={sh.result}>{result}</div>
      </div>
    </Section>
  );
}

function Failed({ message }: { message: string }) {
  const t = useT();
  const sh = useShared();
  return <span className={sh.error}>{t("tool.failed", { message })}</span>;
}

function DiagnosticList({ list }: { list: ServerDiagnostic[] | undefined }) {
  const sh = useShared();
  const icons = useSeverityIcon();
  if (!list || list.length === 0) return null;
  return (
    <ul className={sh.list}>
      {list.map((d, i) => (
        <li key={i} className={sh.row}>
          <span className={sh.icon}>{icons[d.severity === "warning" ? "warning" : d.severity === "info" ? "info" : "error"]}</span>
          <span className={sh.text}>
            <span>
              {d.code && <span className={sh.code}>{d.code} </span>}
              <DiagnosticText code={d.code} message={d.message ?? ""} />
            </span>
          </span>
          <span />
        </li>
      ))}
    </ul>
  );
}

/** Saved file: path with "Open". */
function Saved({ label, path }: { label: string; path: string }) {
  const store = useStore();
  const t = useT();
  const sh = useShared();
  return (
    <div className={sh.actions}>
      <span>{label}</span>
      <bdi className={`${sh.mono} ltr`}>{path}</bdi>
      <Button size="small" appearance="subtle" icon={<Open16Regular />} onClick={() => store.client.openFile(path)} aria-label={t("res.open", { name: path })}>
        {t("res.openFile")}
      </Button>
    </div>
  );
}

interface ToolResult {
  success?: boolean;
  outputPath?: string;
  diagnostics?: ServerDiagnostic[];
}

function Outcome({ r, ok }: { r: ToolResult; ok: string }) {
  const t = useT();
  const sh = useShared();
  return (
    <>
      <span className={r.success === false ? sh.error : sh.ok}>{r.success === false ? t("tool.notDone") : ok}</span>
      {r.outputPath && r.success !== false && <Saved label={t("tool.savedTo")} path={r.outputPath} />}
      <DiagnosticList list={r.diagnostics} />
    </>
  );
}

function PatchTool() {
  const t = useT();
  const [baseline, setBaseline] = useState("");
  const [target, setTarget] = useState("");
  const [output, setOutput] = useState("");
  const [name, setName] = useState("");
  const [state, run] = useRun<ToolResult>("installo/patch");
  return (
    <Tool
      title={t("tool.patch")}
      text={t("tool.patchText")}
      guide={<Guide id="tool.patch" purpose={t("guide.patch.purpose")} when={t("guide.patch.when")} steps={[t("guide.patch.step1"), t("guide.patch.step2"), t("guide.patch.step3")]} skip={t("guide.patch.skip")} learnMore="it-admins.md#patches-installo-patch"><CopyCommand command={"msiexec /p Acme-1.0.1.msp /qn"} /></Guide>}
      disabled={!baseline.trim() || !target.trim() || !output.trim()}
      running={state.status === "running"}
      run={() => run({ baseline: baseline.trim(), target: target.trim(), output: output.trim(), ...(name.trim() ? { displayName: name.trim() } : {}) })}
      result={state.status === "ok" ? <Outcome r={state.result} ok={t("tool.patchDone")} /> : state.status === "error" ? <Failed message={state.message} /> : null}
    >
      <PathField label={t("tool.oldMsi")} value={baseline} onChange={setBaseline} required />
      <PathField label={t("tool.newMsi")} value={target} onChange={setTarget} required />
      <PathField label={t("tool.patchOutput")} value={output} onChange={setOutput} pick={false} placeholder="out/Acme-1.0.1.msp" required />
      <Advanced>
        <Field label={t("tool.patchName")}><Input value={name} onChange={(_, d) => setName(d.value)} /></Field>
      </Advanced>
    </Tool>
  );
}

/** "NAME=value" lines to the object the server wants. */
export function parseProperties(text: string): Record<string, string> {
  const out: Record<string, string> = {};
  for (const line of text.split(/\r?\n/)) {
    const i = line.indexOf("=");
    if (i > 0) out[line.slice(0, i).trim()] = line.slice(i + 1).trim();
  }
  return out;
}

function TransformTool() {
  const t = useT();
  const [msi, setMsi] = useState("");
  const [output, setOutput] = useState("");
  const [props, setProps] = useState("");
  const [state, run] = useRun<ToolResult>("installo/transform");
  const set = parseProperties(props);
  return (
    <Tool
      title={t("tool.transform")}
      text={t("tool.transformText")}
      guide={<Guide id="tool.transform" purpose={t("guide.transform.purpose")} when={t("guide.transform.when")} steps={[t("guide.transform.step1"), t("guide.transform.step2"), t("guide.transform.step3"), t("guide.transform.step4")]} skip={t("guide.transform.skip")} learnMore="it-admins.md#transforms-installo-transform"><CopyCommand command={"msiexec /i Acme.msi TRANSFORMS=Acme-silent.mst"} /></Guide>}
      disabled={!msi.trim() || !output.trim()}
      running={state.status === "running"}
      run={() => run({ msi: msi.trim(), output: output.trim(), ...(Object.keys(set).length > 0 ? { set } : {}) })}
      result={state.status === "ok" ? <Outcome r={state.result} ok={t("tool.transformDone")} /> : state.status === "error" ? <Failed message={state.message} /> : null}
    >
      <PathField label={t("tool.msi")} value={msi} onChange={setMsi} required />
      <PathField label={t("tool.transformOutput")} value={output} onChange={setOutput} pick={false} placeholder="out/Acme-silent.mst" required />
      <Field label={t("tool.transformSet")} hint={t("tool.transformSetHint")}>
        <Textarea dir="ltr" resize="vertical" value={props} onChange={(_, d) => setProps(d.value)} placeholder={"SERVER=db1\nLICENSE_KEY=..."} />
      </Field>
    </Tool>
  );
}

interface FeedResult {
  success?: boolean;
  feedPath?: string;
  signaturePath?: string;
  product?: string;
  channel?: string;
  version?: string;
  sha256?: string;
  size?: number;
}

function FeedTool() {
  const t = useT();
  const s = useStudio();
  const raw = s.project.raw;
  const updates = raw.updates !== null && typeof raw.updates === "object" ? (raw.updates as Record<string, unknown>) : {};
  const [msi, setMsi] = useState(s.lastBuild?.msiPath ?? "");
  const [url, setUrl] = useState("");
  const [keySource, setKeySource] = useState<"keyEnv" | "keyFile">("keyEnv");
  const [key, setKey] = useState("");
  const [channel, setChannel] = useState(typeof updates.channel === "string" ? updates.channel : "");
  const [notes, setNotes] = useState("");
  const [state, run] = useRun<FeedResult>("installo/feed");
  const r = state.status === "ok" ? state.result : undefined;
  return (
    <Tool
      title={t("tool.feed")}
      text={t("tool.feedText")}
      guide={<Guide id="tool.feed" purpose={t("guide.feed.purpose")} when={t("guide.feed.when")} steps={[t("guide.feed.step1"), t("guide.feed.step2"), t("guide.feed.step3"), t("guide.feed.step4")]} skip={t("guide.feed.skip")} learnMore="updates.md#writing-and-signing-the-feed" />}
      disabled={!msi.trim() || !url.trim() || !key.trim()}
      running={state.status === "running"}
      run={() => run({ msi: msi.trim(), url: url.trim(), [keySource]: key.trim(), ...(channel.trim() ? { channel: channel.trim() } : {}), ...(notes.trim() ? { notes: notes.trim() } : {}) })}
      result={
        state.status === "error" ? (
          <Failed message={state.message} />
        ) : r ? (
          <>
            <span>{r.success === false ? t("tool.notDone") : t("tool.feedDone")}</span>
            {r.feedPath && <Saved label={t("tool.feedFile")} path={r.feedPath} />}
            {r.signaturePath && <Saved label={t("tool.feedSig")} path={r.signaturePath} />}
            <FeedFacts r={r} />
          </>
        ) : null
      }
    >
      <PathField label={t("tool.msi")} value={msi} onChange={setMsi} required />
      <Field label={t("tool.feedUrl")} hint={t("tool.feedUrlHint")} required>
        <Input dir="ltr" type="url" value={url} placeholder="https://example.com/acme/msi" onChange={(_, d) => setUrl(d.value)} />
      </Field>
      <Field label={t("tool.feedKeyFrom")}>
        <Select value={keySource} onChange={(_, d) => setKeySource(d.value as "keyEnv" | "keyFile")}>
          <option value="keyEnv">{t("tool.feedKeyEnv")}</option>
          <option value="keyFile">{t("tool.feedKeyFile")}</option>
        </Select>
      </Field>
      {keySource === "keyFile" ? (
        <PathField label={t("tool.feedKeyFileLabel")} value={key} onChange={setKey} hint={t("tool.feedKeyHint")} required />
      ) : (
        <Field label={t("tool.feedKeyEnvLabel")} hint={t("tool.feedKeyHint")} required>
          <Input dir="ltr" value={key} placeholder="FEED_PRIVATE_KEY" onChange={(_, d) => setKey(d.value)} />
        </Field>
      )}
      <Advanced>
        <Field label={t("tool.feedChannel")}><Input dir="ltr" value={channel} placeholder="stable" onChange={(_, d) => setChannel(d.value)} /></Field>
        <Field label={t("tool.feedNotes")}><Textarea resize="vertical" value={notes} onChange={(_, d) => setNotes(d.value)} /></Field>
      </Advanced>
    </Tool>
  );
}

function FeedFacts({ r }: { r: FeedResult }) {
  const t = useT();
  const styles = useStyles();
  const sh = useShared();
  const rows: Array<[string, string | undefined]> = [
    [t("tool.factProduct"), r.product],
    [t("tool.factVersion"), r.version],
    [t("tool.factChannel"), r.channel],
    [t("tool.factSize"), r.size !== undefined ? t("tool.bytes", { count: r.size.toLocaleString() }) : undefined],
    ["SHA-256", r.sha256],
  ];
  return (
    <dl className={styles.facts}>
      {rows.filter((x) => x[1]).map(([k, v]) => (
        <div key={k} className={styles.fact}>
          <dt className={styles.dt}>{k}</dt>
          <dd className={`${styles.dd} ${k === "SHA-256" ? sh.mono : ""}`}>{v}</dd>
        </div>
      ))}
    </dl>
  );
}

interface LogAnalysis {
  product?: string;
  productVersion?: string;
  outcome?: string;
  exitCode?: number;
  failingAction?: string;
  failingCustomAction?: string;
  primaryError?: { code: number; message: string; line: number };
  explanation?: { code: number; title: string; explanation: string; fix: string };
  exitCodeExplanation?: { code: number; title: string; explanation: string; fix: string };
  filesInUse?: Array<{ file: string; process?: string | null }>;
  rebootRequired?: boolean;
  slowestActions?: Array<{ name: string; elapsed: string }>;
  diagnostics?: ServerDiagnostic[];
}

function LogTool() {
  const t = useT();
  const styles = useStyles();
  const sh = useShared();
  const store = useStore();
  const [path, setPath] = useState("");
  const [state, run] = useRun<LogAnalysis>("installo/analyzeLog");
  useStudio();
  const last = lastTestLog(store);
  const r = state.status === "ok" ? state.result : undefined;
  const outcomes: Record<string, string> = { succeeded: t("tool.logOk"), succeededRebootRequired: t("tool.logOkReboot"), failed: t("tool.logFailed"), unknown: t("tool.logUnknown") };
  const why = r?.explanation ?? r?.exitCodeExplanation;
  return (
    <Tool
      title={t("tool.log")}
      text={t("tool.logText")}
      guide={<Guide id="tool.log" purpose={t("guide.log.purpose")} when={t("guide.log.when")} steps={[<>{t("guide.log.step1")}<CopyCommand command={LOG_COMMAND} /></>, t("guide.log.step2"), t("guide.log.step3")]} learnMore="cli.md#installo-log" />}
      disabled={!path.trim()}
      running={state.status === "running"}
      run={() => run({ path: path.trim() })}
      result={
        state.status === "error" ? (
          <Failed message={state.message} />
        ) : r ? (
          <>
            <span className={r.outcome === "failed" ? sh.error : sh.ok}>{outcomes[r.outcome ?? "unknown"] ?? r.outcome}</span>
            {(r.product || r.productVersion) && <span className={sh.muted}><bdi>{[r.product, r.productVersion].filter(Boolean).join(" ")}</bdi></span>}
            {r.primaryError && <p className={sh.muted}>{t("tool.logError", { code: r.primaryError.code, message: r.primaryError.message, line: r.primaryError.line })}</p>}
            {why && (
              <>
                <h4 className={styles.sub}>{why.title}</h4>
                <p className={sh.muted}>{why.explanation}</p>
                {why.fix && <p className={sh.muted}>{t("tool.logTry", { fix: why.fix })}</p>}
              </>
            )}
            {(r.failingAction || r.failingCustomAction) && <p className={sh.muted}>{t("tool.logAction", { name: r.failingCustomAction ?? r.failingAction ?? "" })}</p>}
            {(r.filesInUse ?? []).length > 0 && (
              <>
                <h4 className={styles.sub}>{t("tool.logInUse")}</h4>
                <ul className={styles.facts}>
                  {(r.filesInUse ?? []).map((f) => (
                    <li key={f.file} className="ltr">{f.file}{f.process ? ` (${f.process})` : ""}</li>
                  ))}
                </ul>
              </>
            )}
            {r.rebootRequired && <p className={sh.muted}>{t("tool.logReboot")}</p>}
            {(r.slowestActions ?? []).length > 0 && (
              <>
                <h4 className={styles.sub}>{t("tool.logSlow")}</h4>
                <ul className={styles.facts}>
                  {(r.slowestActions ?? []).slice(0, 5).map((a) => (
                    <li key={a.name} className="ltr">{a.name} {a.elapsed}</li>
                  ))}
                </ul>
              </>
            )}
            <DiagnosticList list={r.diagnostics} />
          </>
        ) : null
      }
    >
      <PathField label={t("tool.logFile")} value={path} onChange={setPath} placeholder={"C:\\Temp\\install.log"} required />
      <div className={styles.lastLog}>
        <Button size="small" appearance="subtle" icon={<DocumentText16Regular />} disabledFocusable={!last} onClick={() => last && setPath(last)}>
          {t("guide.log.useLast")}
        </Button>
        {!last && <span className={sh.muted}>{t("guide.log.noLast")}</span>}
      </div>
    </Tool>
  );
}

interface Doctor {
  kind?: string;
  healthy?: boolean;
  checks?: Array<{ id: string; title: string; status: string; detail: string; needed?: string; fix?: string }>;
}

function DoctorTool() {
  const t = useT();
  const sh = useShared();
  const icons = useSeverityIcon();
  const [state, run] = useRun<Doctor>("installo/doctor");
  const r = state.status === "ok" ? state.result : undefined;
  return (
    <Tool
      title={t("tool.doctor")}
      text={t("tool.doctorText")}
      guide={<Guide id="tool.doctor" purpose={t("guide.doctor.purpose")} when={t("guide.doctor.when")} steps={[t("guide.doctor.step1"), t("guide.doctor.step2"), t("guide.doctor.step3")]} skip={t("guide.doctor.skip")} learnMore="cli.md#installo-doctor" />}
      disabled={false}
      running={state.status === "running"}
      run={() => run({})}
      result={
        state.status === "error" ? (
          <Failed message={state.message} />
        ) : r ? (
          <>
            <span className={r.healthy ? sh.ok : sh.warning}>{r.healthy ? t("tool.doctorOk") : t("tool.doctorWarn")}</span>
            <ul className={sh.list} aria-label={t("tool.doctorChecks")}>
              {(r.checks ?? []).map((c) => (
                <li key={c.id} className={sh.row}>
                  <span className={sh.icon}>{c.status === "ok" ? icons.ok : c.status === "warning" ? icons.warning : icons.info}</span>
                  <span className={sh.text}>
                    <span className={sh.title}>{c.title}</span>
                    <span className={sh.muted}>{c.detail}</span>
                    {c.status === "warning" && c.fix && <span className={sh.muted}>{t("tool.logTry", { fix: c.fix })}</span>}
                  </span>
                  <span />
                </li>
              ))}
            </ul>
          </>
        ) : null
      }
    >
      <span />
    </Tool>
  );
}

function ToolGroup({ title, text, children }: { title: string; text: string; children: ReactNode }) {
  const styles = useStyles();
  return (
    <section className={styles.group} aria-label={title}>
      <div className={styles.groupHead}>
        <h3 className={styles.groupTitle}>{title}</h3>
        <p className={styles.groupText}>{text}</p>
      </div>
      {children}
    </section>
  );
}

/** Optional helpers that are not part of the project file, in three groups: when something goes wrong, for IT admins, and updates. */
export function ToolsPage() {
  const t = useT();
  return (
    <Screen title={t("tools.title")} intro={t("tools.intro")}>
      <ToolGroup title={t("tools.group.trouble")} text={t("tools.group.troubleText")}>
        <LogTool />
        <DoctorTool />
      </ToolGroup>
      <ToolGroup title={t("tools.group.admins")} text={t("tools.group.adminsText")}>
        <Advanced title={t("tool.patch")}>
          <PatchTool />
        </Advanced>
        <Advanced title={t("tool.transform")}>
          <TransformTool />
        </Advanced>
      </ToolGroup>
      <ToolGroup title={t("tools.group.updates")} text={t("tools.group.updatesText")}>
        <Advanced title={t("tool.feed")}>
          <FeedTool />
        </Advanced>
      </ToolGroup>
    </Screen>
  );
}
