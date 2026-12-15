import { Button, Field, Input, makeStyles, tokens } from "@fluentui/react-components";
import { CheckmarkCircle16Filled, ErrorCircle16Filled, Folder16Regular, Info16Filled, Warning16Filled } from "@fluentui/react-icons";
import type { ReactElement } from "react";
import { useStore, useStudio, useT } from "../../state/context";
import type { Severity } from "../../state/problems";
import { space, typeScale } from "../../theme/tokens";

export const useShared = makeStyles({
  row: { display: "grid", gridTemplateColumns: "20px minmax(0, 1fr) auto", columnGap: space.s3, alignItems: "start", paddingBlock: space.s2, borderBottom: `1px solid ${tokens.colorNeutralStroke2}` },
  list: { listStyle: "none", margin: 0, padding: 0, display: "flex", flexDirection: "column" },
  icon: { display: "flex", paddingBlockStart: "2px" },
  text: { display: "flex", flexDirection: "column", gap: space.s1, minWidth: 0 },
  title: { ...typeScale.bodyStrong, overflowWrap: "anywhere" },
  muted: { margin: 0, ...typeScale.body, color: tokens.colorNeutralForeground2, overflowWrap: "anywhere" },
  code: { fontFamily: "var(--installo-font-mono, Consolas, monospace)", color: tokens.colorNeutralForeground2 },
  actions: { display: "flex", alignItems: "center", gap: space.s1, flexWrap: "wrap" },
  error: { color: tokens.colorStatusDangerForeground1 },
  warning: { color: tokens.colorStatusWarningForeground1 },
  info: { color: tokens.colorBrandForeground1 },
  ok: { color: tokens.colorStatusSuccessForeground1 },
  form: { display: "flex", flexDirection: "column", gap: space.s3, maxWidth: "640px" },
  pathRow: { display: "flex", gap: space.s2, alignItems: "flex-start" },
  grow: { flexGrow: 1, minWidth: 0 },
  mono: { fontFamily: "var(--installo-font-mono, Consolas, monospace)" },
  result: { display: "flex", flexDirection: "column", gap: space.s2 },
});

export function useSeverityIcon(): Record<Severity | "ok", ReactElement> {
  const s = useShared();
  return {
    error: <ErrorCircle16Filled className={s.error} />,
    warning: <Warning16Filled className={s.warning} />,
    info: <Info16Filled className={s.info} />,
    ok: <CheckmarkCircle16Filled className={s.ok} />,
  };
}

/** True while a server is there to answer. */
export function useServer(): boolean {
  return useStudio().languageServer === true;
}

/** A path field: a text box (left to right) and a "Browse" button that uses the host's file picker. */
export function PathField({ label, value, onChange, kind = "file", hint, placeholder, required, pick }: { label: string; value: string; onChange: (v: string) => void; kind?: "file" | "folder"; hint?: string; placeholder?: string; required?: boolean; pick?: boolean }) {
  const store = useStore();
  const t = useT();
  return (
    <Field label={label} hint={hint} required={required}>
      <Input
        dir="ltr"
        value={value}
        placeholder={placeholder}
        onChange={(_, d) => onChange(d.value)}
        contentAfter={
          pick === false ? undefined : (
            <Button appearance="transparent" size="small" icon={<Folder16Regular />} aria-label={t("tool.browseFor", { name: label })} onClick={() => void store.client.pickFiles(kind, false).then((r) => r[0] && onChange(r[0]))}>
              {t("tool.browse")}
            </Button>
          )
        }
      />
    </Field>
  );
}

/** The time of a build for a person: "14:32". */
export function formatTime(ms: number, locale: string): string {
  return new Date(ms).toLocaleTimeString(locale === "he" ? "he-IL" : "en-US", { hour: "2-digit", minute: "2-digit" });
}

export function formatDuration(ms: number): string {
  const sec = Math.max(1, Math.round(ms / 1000));
  return sec < 60 ? `${sec} s` : `${Math.floor(sec / 60)} min ${sec % 60} s`;
}
