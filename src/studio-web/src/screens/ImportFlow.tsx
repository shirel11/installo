import { Button, Spinner, makeStyles, tokens } from "@fluentui/react-components";
import { useEffect, useState } from "react";
import { DiagnosticText } from "../components/DiagnosticText";
import { Section } from "../components/layout";
import type { ServerDiagnostic } from "../state/buildTypes";
import { useStore, useT } from "../state/context";
import { pathOfUri, replaceDocument, rpcMessage } from "../state/serverTools";
import { space, typeScale } from "../theme/tokens";
import { useSeverityIcon, useShared } from "./publish/shared";

export type ImportKind = "wix" | "msi" | "inno" | "vdproj";

interface ImportResult {
  success?: boolean;
  yaml?: string;
  report?: string;
  diagnostics?: ServerDiagnostic[];
}

type State = { status: "running" } | { status: "ok"; result: ImportResult } | { status: "error"; message: string };

const useStyles = makeStyles({
  buttons: { display: "flex", gap: space.s2, flexWrap: "wrap", alignItems: "center" },
  report: { margin: 0, padding: space.s3, maxHeight: "320px", overflow: "auto", whiteSpace: "pre-wrap", overflowWrap: "anywhere", backgroundColor: tokens.colorNeutralBackground3, borderRadius: tokens.borderRadiusMedium, ...typeScale.caption, fontFamily: "var(--installo-font-mono, Consolas, monospace)" },
  summary: { margin: 0, ...typeScale.subtitle },
});

/** The folder of the open document plus installo.yaml: where the imported file will live, so paths inside it come out right. */
function targetOf(uri: string): string | undefined {
  const p = pathOfUri(uri);
  if (!p) return undefined;
  const i = Math.max(p.lastIndexOf("/"), p.lastIndexOf("\\"));
  return i < 0 ? undefined : `${p.slice(0, i + 1)}installo.yaml`;
}

/** Runs `installo/import` for the chosen file, shows what the importer found, and opens the generated YAML as the project when asked. */
export function ImportReview({ kind, path, onCancel }: { kind: ImportKind; path: string; onCancel: () => void }) {
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const sh = useShared();
  const icons = useSeverityIcon();
  const [state, setState] = useState<State>({ status: "running" });
  const [showReport, setShowReport] = useState(false);

  useEffect(() => {
    let live = true;
    const output = targetOf(store.getState().uri);
    store.client.rpc<ImportResult>("installo/import", { kind, path, ...(output ? { output } : {}) }).then(
      (result) => live && setState({ status: "ok", result }),
      (e: unknown) => live && setState({ status: "error", message: rpcMessage(e) }),
    );
    return () => {
      live = false;
    };
  }, [store, kind, path]);

  const open = (yaml: string) => {
    replaceDocument(store, yaml);
    store.navigatePage("overview");
  };

  if (state.status === "running") return <div role="status"><Spinner size="small" label={t("imp.running")} /></div>;
  if (state.status === "error") {
    return (
      <Section title={t("imp.resultTitle")}>
        <p role="alert" className={sh.error}>{t("imp.failed", { message: state.message })}</p>
        <div><Button onClick={onCancel}>{t("imp.back")}</Button></div>
      </Section>
    );
  }
  const r = state.result;
  const list = r.diagnostics ?? [];
  const count = (sev: string) => list.filter((d) => (d.severity ?? "error") === sev).length;
  const ok = r.success !== false && !!r.yaml;
  return (
    <Section title={t("imp.resultTitle")}>
      <p className={styles.summary} role="status">{ok ? t("imp.done") : t("imp.notDone")}</p>
      <p className={sh.muted}>{t("imp.counts", { errors: count("error"), warnings: count("warning"), notes: count("info") })}</p>
      {list.length > 0 && (
        <ul className={sh.list} aria-label={t("imp.findings")}>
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
      )}
      {r.report && (
        <>
          <div>
            <Button appearance="transparent" size="small" aria-expanded={showReport} onClick={() => setShowReport(!showReport)}>{showReport ? t("imp.hideReport") : t("imp.showReport")}</Button>
          </div>
          {showReport && <pre className={`${styles.report} ltr`} tabIndex={0} aria-label={t("imp.report")}>{r.report}</pre>}
        </>
      )}
      <div className={styles.buttons}>
        <Button appearance="primary" disabled={!ok} onClick={() => r.yaml && open(r.yaml)}>{t("imp.open")}</Button>
        <Button onClick={onCancel}>{t("imp.back")}</Button>
      </div>
    </Section>
  );
}
