// "Try it": starts the real installer window on the open project (nothing is installed) to see the pages, the rules and the flow behave, before an MSI is built.
// A small floating panel (not a dialog) asks for the setup mode, the language and the theme, then sends `installo/tryUi`.
import { Button, Field, Popover, PopoverSurface, PopoverTrigger, Radio, RadioGroup, Select, Spinner, makeStyles, tokens } from "@fluentui/react-components";
import { Play16Regular, Warning16Regular } from "@fluentui/react-icons";
import { useState, type ReactElement } from "react";
import { RpcFailure } from "../host/client";
import type { TryUiParams } from "../host/rpcTypes";
import { useStore, useStudio, useT } from "../state/context";
import { projectLanguages } from "./seed";

const useStyles = makeStyles({
  panel: { display: "flex", flexDirection: "column", gap: "10px", width: "280px", maxWidth: "88vw" },
  head: { margin: 0, fontSize: "13px", lineHeight: "20px", fontWeight: 600 },
  note: { margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground2 },
  warn: { display: "flex", gap: "6px", alignItems: "flex-start", margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorPaletteDarkOrangeForeground1 },
  error: { margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorPaletteRedForeground1, overflowWrap: "anywhere" },
  radios: { display: "flex", flexDirection: "row", gap: "8px" },
  actions: { display: "flex", gap: "8px", alignItems: "center", flexWrap: "wrap" },
});

type Status = { kind: "idle" } | { kind: "starting" } | { kind: "started" } | { kind: "noHost" } | { kind: "failed"; message: string };

/** Sends the request. `unavailable` (a host without the server, or one that does not know the request) is not an error of the project: it needs the desktop app. */
export async function startTrial(client: { rpc<T>(method: string, params?: unknown): Promise<T> }, params: TryUiParams): Promise<Status> {
  try {
    // A trial that could not open is a normal result, not an rpc error: `{ started: false, error }`.
    const result = await client.rpc<{ started?: boolean; error?: string | null } | undefined>("installo/tryUi", params);
    if (result?.started === false) return { kind: "failed", message: result.error ?? "" };
    return { kind: "started" };
  } catch (e) {
    if (e instanceof RpcFailure && e.unavailable) return { kind: "noHost" };
    return { kind: "failed", message: e instanceof Error ? e.message : String(e) };
  }
}

export interface TryItProps {
  /** What the panel starts with: the flow, the language and the theme the designer shows now. */
  initial: { mode: TryUiParams["mode"]; language: string; theme: TryUiParams["theme"] };
  /** The button that opens the panel. Default: a small subtle "Try it" button. */
  trigger?: ReactElement;
}

export function TryIt({ initial, trigger }: TryItProps) {
  const t = useT();
  const styles = useStyles();
  const store = useStore();
  const s = useStudio();
  const [open, setOpen] = useState(false);
  const [mode, setMode] = useState(initial.mode);
  const [language, setLanguage] = useState(initial.language);
  const [theme, setTheme] = useState(initial.theme);
  const [status, setStatus] = useState<Status>({ kind: "idle" });
  const languages = projectLanguages((p) => s.doc.get(p));
  // A host with no server at all cannot start a window: say so before asking for anything.
  const noHost = s.languageServer === false || status.kind === "noHost";
  const starting = status.kind === "starting";

  const toggle = (next: boolean) => {
    if (next) {
      // The panel starts from what the designer shows now, and forgets the last answer.
      setMode(initial.mode);
      setLanguage(languages.includes(initial.language) ? initial.language : (languages[0] ?? initial.language));
      setTheme(initial.theme);
      setStatus({ kind: "idle" });
    }
    setOpen(next);
  };
  const start = async () => {
    if (starting) return;
    setStatus({ kind: "starting" });
    const result = await startTrial(store.client, { mode, language, theme });
    setStatus(result);
    if (result.kind === "started") {
      setOpen(false);
      store.notify("info", t("designer.try.started"));
    }
  };

  return (
    <Popover open={open} onOpenChange={(_, d) => toggle(d.open)} positioning="below-end" trapFocus>
      <PopoverTrigger disableButtonEnhancement>
        {trigger ?? (
          <Button size="small" appearance="subtle" icon={<Play16Regular />} data-try-it="">
            {t("designer.try")}
          </Button>
        )}
      </PopoverTrigger>
      <PopoverSurface aria-label={t("designer.try.title")}>
        <div className={styles.panel} data-try-panel="">
          <h4 className={styles.head}>{t("designer.try.title")}</h4>
          <p className={styles.note}>{t("designer.try.intro")}</p>
          <Field label={t("designer.try.mode")}>
            <RadioGroup className={styles.radios} layout="horizontal" value={mode} onChange={(_, d) => setMode(d.value as TryUiParams["mode"])}>
              <Radio value="install" label={t("designer.flowview.install")} data-try-mode="install" />
              <Radio value="upgrade" label={t("designer.flowview.upgrade")} data-try-mode="upgrade" />
            </RadioGroup>
          </Field>
          <Field label={t("designer.try.language")}>
            <Select value={language} onChange={(_, d) => setLanguage(d.value)} data-try-language="">
              {languages.map((l) => (
                <option key={l} value={l}>
                  {l}
                </option>
              ))}
            </Select>
          </Field>
          <Field label={t("designer.try.theme")}>
            <RadioGroup className={styles.radios} layout="horizontal" value={theme} onChange={(_, d) => setTheme(d.value as TryUiParams["theme"])}>
              <Radio value="light" label={t("designer.theme.light")} />
              <Radio value="dark" label={t("designer.theme.dark")} />
            </RadioGroup>
          </Field>
          {noHost && (
            <p className={styles.warn} role="status" data-try-nohost="">
              <Warning16Regular />
              {t("designer.try.needsDesktop")}
            </p>
          )}
          {status.kind === "failed" && (
            <p className={styles.error} role="alert" data-try-error="">
              {t("designer.try.failed", { message: status.message })}
            </p>
          )}
          <p className={styles.note}>{t("designer.try.safe")}</p>
          <div className={styles.actions}>
            <Button size="small" appearance="primary" icon={starting ? <Spinner size="tiny" /> : <Play16Regular />} disabled={starting || noHost} onClick={() => void start()} data-try-start="">
              {starting ? t("designer.try.starting") : t("designer.try.start")}
            </Button>
          </div>
        </div>
      </PopoverSurface>
    </Popover>
  );
}
