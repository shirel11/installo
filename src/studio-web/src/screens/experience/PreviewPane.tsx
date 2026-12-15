import { Button, Select, Spinner, Switch, makeStyles, tokens } from "@fluentui/react-components";
import { ArrowClockwise16Regular } from "@fluentui/react-icons";
import { useCallback, useEffect, useId, useState, type ReactNode } from "react";
import { RpcFailure } from "../../host/client";
import type { Locale } from "../../host/protocol";
import { useStore, useStudio, useT } from "../../state/context";

/** Command that builds the preview DLL (from `src/Installo.Server/PROTOCOL.md`). */
export const BUILD_PREVIEW_COMMAND = "src\\Native\\EmbeddedUi\\build-native.ps1 -Preview";

const SCALES = [1, 1.25, 1.5, 2] as const;
const DEBOUNCE_MS = 300;

interface PreviewResult {
  mimeType: string;
  png: string;
  width: number;
  height: number;
  cached?: boolean;
  /** True when the server could not read the project and drew sample text. */
  usedSample?: boolean;
  /** Why sample text was used (a short English message, or `noDocument`). */
  reason?: string | null;
}

type State =
  | { kind: "idle" }
  | { kind: "loading"; previous?: PreviewResult }
  | { kind: "ok"; result: PreviewResult }
  | { kind: "noServer" }
  | { kind: "dllMissing"; message: string }
  | { kind: "failed"; message: string };

const useStyles = makeStyles({
  root: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalS },
  bar: { display: "flex", gap: tokens.spacingHorizontalM, alignItems: "center", flexWrap: "wrap" },
  stage: {
    position: "relative",
    display: "grid",
    placeItems: "center",
    minHeight: "240px",
    padding: tokens.spacingHorizontalM,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusLarge,
    backgroundColor: tokens.colorNeutralBackground3,
    overflow: "auto",
  },
  img: { display: "block", maxWidth: "100%", height: "auto", boxShadow: tokens.shadow8, borderRadius: tokens.borderRadiusMedium },
  busy: { position: "absolute", insetBlockStart: tokens.spacingVerticalS, insetInlineEnd: tokens.spacingHorizontalS },
  dim: { opacity: 0.5 },
  msg: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalS, maxWidth: "420px" },
  msgTitle: { margin: 0, fontWeight: tokens.fontWeightSemibold },
  code: { display: "block", padding: tokens.spacingHorizontalS, borderRadius: tokens.borderRadiusMedium, backgroundColor: tokens.colorNeutralBackground1, overflowWrap: "anywhere", userSelect: "all" },
  note: { margin: 0, color: tokens.colorNeutralForeground2, fontSize: tokens.fontSizeBase200 },
});

/**
 * Live preview of one screen, drawn by the real embedded UI through `installo/preview` with the open project.
 * `page` is the name the server accepts: a built-in name such as `welcome`, or `custom:<id>` for a custom page.
 * `fallback` (the sketch of a custom page) is shown below whenever the real image is not available.
 */
export function PreviewPane({ page, pageName, fallback }: { page: string; pageName: string; fallback?: ReactNode }) {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const id = useId();
  const [lang, setLang] = useState<Locale>(s.locale);
  const [dark, setDark] = useState(s.theme.kind === "dark");
  const [scale, setScale] = useState<number>(1);
  const [state, setState] = useState<State>({ kind: "idle" });
  const [attempt, setAttempt] = useState(0);

  const platform = s.project.platform || "x64";
  const shield = s.project.scope !== "perUser";
  const serverKnownMissing = s.languageServer === false;

  useEffect(() => {
    if (serverKnownMissing) {
      setState({ kind: "noServer" });
      return;
    }
    let current = true;
    setState((old) => ({ kind: "loading", previous: old.kind === "ok" ? old.result : old.kind === "loading" ? old.previous : undefined }));
    const params: Record<string, unknown> = { page, lang, dark, scale, platform };
    if (page === "progress") params.percent = 42;
    if (page === "ready") params.shield = shield;
    const timer = setTimeout(() => {
      store.client.rpc<PreviewResult>("installo/preview", params).then(
        (result) => current && setState({ kind: "ok", result }),
        (e: unknown) => {
          if (!current) return;
          if (e instanceof RpcFailure) {
            // -32800: a newer request replaced this one, the newer answer follows.
            if (e.code === -32800) return;
            if (e.unavailable) return setState({ kind: "noServer" });
            const reason = (e.data as { reason?: string } | undefined)?.reason;
            if (reason === "previewDllMissing" || reason === "previewExportMissing") return setState({ kind: "dllMissing", message: e.message });
            return setState({ kind: "failed", message: e.message });
          }
          setState({ kind: "failed", message: e instanceof Error ? e.message : String(e) });
        },
      );
    }, DEBOUNCE_MS);
    return () => {
      current = false;
      clearTimeout(timer);
    };
    // The server reads the open document, so a change of its text draws the page again.
  }, [store, page, lang, dark, scale, platform, shield, serverKnownMissing, attempt, s.text]);

  const retry = useCallback(() => setAttempt((n) => n + 1), []);
  const shown = state.kind === "ok" ? state.result : state.kind === "loading" ? state.previous : undefined;
  const alt = t("experience.preview.alt", { page: pageName });

  // No language server: the sketch says so itself, so it stands alone instead of an empty frame plus the sketch.
  if (state.kind === "noServer" && fallback) return <>{fallback}</>;

  return (
    <div className={styles.root}>
      <div className={styles.bar} role="group" aria-label={t("experience.preview.options")}>
        <label htmlFor={`${id}-lang`}>{t("experience.preview.lang")}</label>
        <Select id={`${id}-lang`} size="small" value={lang} onChange={(_, d) => setLang(d.value as Locale)}>
          <option value="en">English</option>
          <option value="he">עברית</option>
        </Select>
        <Switch label={t("experience.preview.dark")} checked={dark} onChange={(_, d) => setDark(d.checked)} />
        <label htmlFor={`${id}-scale`}>{t("experience.preview.scale")}</label>
        <Select id={`${id}-scale`} size="small" value={String(scale)} onChange={(_, d) => setScale(Number(d.value))}>
          {SCALES.map((x) => (
            <option key={x} value={String(x)}>{`${Math.round(x * 100)}%`}</option>
          ))}
        </Select>
      </div>
      <div className={styles.stage} aria-busy={state.kind === "loading"}>
        {shown && (
          <img
            className={state.kind === "loading" ? `${styles.img} ${styles.dim}` : styles.img}
            src={`data:${shown.mimeType};base64,${shown.png}`}
            alt={alt}
            style={{ width: `${Math.round(shown.width / scale)}px` }}
          />
        )}
        {state.kind === "loading" && (
          <span className={styles.busy} role="status">
            <Spinner size="tiny" label={t("experience.preview.loading")} labelPosition="after" />
          </span>
        )}
        {(state.kind === "idle" || (state.kind === "loading" && !shown)) && <Spinner label={t("experience.preview.loading")} />}
        {state.kind === "noServer" && (
          <div className={styles.msg} role="status">
            <p className={styles.msgTitle}>{t("experience.preview.unavailable")}</p>
            <p>{t("experience.preview.noServer")}</p>
          </div>
        )}
        {state.kind === "dllMissing" && (
          <div className={styles.msg} role="status">
            <p className={styles.msgTitle}>{t("experience.preview.unavailable")}</p>
            <p>{t("experience.preview.reason", { message: state.message })}</p>
            <p>{t("experience.preview.build")}</p>
            <code className={`${styles.code} ltr`}>{BUILD_PREVIEW_COMMAND}</code>
            <div>
              <Button icon={<ArrowClockwise16Regular />} onClick={retry}>{t("experience.preview.retry")}</Button>
            </div>
          </div>
        )}
        {state.kind === "failed" && (
          <div className={styles.msg} role="alert">
            <p className={styles.msgTitle}>{t("experience.preview.failed")}</p>
            <p>{state.message}</p>
            <div>
              <Button icon={<ArrowClockwise16Regular />} onClick={retry}>{t("experience.preview.retry")}</Button>
            </div>
          </div>
        )}
      </div>
      {shown?.usedSample && (
        <p className={styles.note} role="note">
          {t("experience.preview.sample")}
          {shown.reason && shown.reason !== "noDocument" && <> <bdi className="ltr">{shown.reason}</bdi></>}
        </p>
      )}
      {fallback && state.kind !== "ok" && !(state.kind === "loading" && shown) && fallback}
    </div>
  );
}
