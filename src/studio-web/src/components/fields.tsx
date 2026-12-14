import { Button, Field, Input, Popover, PopoverSurface, PopoverTrigger, Select, Textarea, makeStyles, tokens } from "@fluentui/react-components";
import { Info16Regular } from "@fluentui/react-icons";
import { useCallback, useEffect, useId, useRef, useState, type ReactNode } from "react";
import type { PathSegment } from "../doc/yamlDoc";
import type { StringKey } from "../i18n";
import { fieldInfo } from "../schema";
import { validateField } from "../schema/validate";
import { issueMessage, problemsAt } from "../state/problems";
import { useStore, useStudio, useT } from "../state/context";

const useStyles = makeStyles({
  help: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalS, maxWidth: "320px" },
  field: { minWidth: 0, position: "relative" },
  helpSlot: { position: "absolute", insetInlineEnd: 0, top: "-4px" },
  mono: { fontFamily: "var(--installo-font-mono, Consolas, monospace)" },
});

export const pathKey = (p: readonly PathSegment[]): string => p.join(".");

/** The "?" button next to a field: what it is, from the plain-language help text and the schema. */
export function HelpButton({ path, helpKey }: { path: readonly PathSegment[]; helpKey?: StringKey }) {
  const t = useT();
  const styles = useStyles();
  const info = fieldInfo(path);
  const generic = path.filter((s) => typeof s === "string").join(".");
  const plain = helpKey ? t(helpKey) : undefined;
  return (
    <Popover withArrow>
      <PopoverTrigger disableButtonEnhancement>
        <Button appearance="subtle" size="small" shape="circular" icon={<Info16Regular />} aria-label={t("help.about", { name: generic })} />
      </PopoverTrigger>
      <PopoverSurface>
        <div className={styles.help}>
          <strong className="ltr">{generic}</strong>
          {plain && <span>{plain}</span>}
          {info?.description && !plain && <span>{info.description}</span>}
          {info?.enumValues && <span>{t("help.allowed", { values: info.enumValues.join(", ") })}</span>}
        </div>
      </PopoverSurface>
    </Popover>
  );
}

export interface CommonProps {
  path: readonly PathSegment[];
  label: string;
  helpKey?: StringKey;
  hint?: string;
  required?: boolean;
  /** Left-to-right content such as paths and GUIDs. */
  ltr?: boolean;
}

/** Field wrapper: label, "?" help, live validation message, focus tracking and a `data-path` anchor for navigation. */
export function FieldShell({ path, label, helpKey, hint, required, message, children }: CommonProps & { message?: string; children: ReactNode }) {
  const store = useStore();
  const styles = useStyles();
  return (
    <div className={styles.field} data-path={pathKey(path)} onFocus={() => store.setActivePath([...path])}>
      <Field label={label} required={required} hint={hint} validationState={message ? "error" : "none"} validationMessage={message}>
        {children}
      </Field>
      <span className={styles.helpSlot}>
        <HelpButton path={path} helpKey={helpKey} />
      </span>
    </div>
  );
}

/** Reads a scalar from the document as the text a field shows. */
function useDocText(path: readonly PathSegment[]): string {
  const { doc } = useStudio();
  const v = doc.get(path);
  return typeof v === "string" ? v : typeof v === "number" || typeof v === "boolean" ? String(v) : "";
}

/**
 * Keeps a draft for text being typed. The draft follows the document unless the user is editing, commits after a
 * short pause and on blur, and is validated against the schema while typing.
 */
export function useDraft(path: readonly PathSegment[], optional: boolean) {
  const store = useStore();
  const t = useT();
  const { problems } = useStudio();
  const external = useDocText(path);
  const [draft, setDraft] = useState(external);
  const dirty = useRef(false);
  const timer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  const key = pathKey(path);

  useEffect(() => {
    if (!dirty.current) setDraft(external);
    else if (external === draft) dirty.current = false;
  }, [external, draft]);

  const commit = useCallback(
    (value: string) => {
      if (timer.current) clearTimeout(timer.current);
      timer.current = undefined;
      store.setField(key === "" ? [] : path.slice(), value, { removeWhenEmpty: optional });
    },
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [store, key, optional],
  );

  useEffect(() => () => {
    if (timer.current) clearTimeout(timer.current);
  }, []);

  const onChange = (value: string) => {
    dirty.current = true;
    setDraft(value);
    if (timer.current) clearTimeout(timer.current);
    timer.current = setTimeout(() => commit(value), 400);
  };
  const onBlur = () => {
    if (dirty.current && draft !== external) commit(draft);
    dirty.current = false;
  };
  /** Replaces the text at once (for buttons such as "generate"). */
  const setNow = (value: string) => {
    dirty.current = false;
    setDraft(value);
    commit(value);
  };

  const live = validateField(path, draft === "" && optional ? undefined : draft)
    .filter((i) => i.path.length === path.length && !(optional && draft === ""))
    .map((i) => issueMessage(t, i))[0];
  const docIssue = problemsAt(problems, path).find((p) => p.source === "schema")?.message;
  return { draft, onChange, onBlur, setNow, message: dirty.current ? live : (live ?? docIssue) };
}

export function TextField(props: CommonProps & { placeholder?: string; multiline?: boolean; contentAfter?: ReactNode; type?: "text" | "url"; list?: string }) {
  const { path, ltr, placeholder, multiline, contentAfter, required } = props;
  const styles = useStyles();
  const d = useDraft(path, !required);
  const id = useId();
  const shared = { id, value: d.draft, onBlur: d.onBlur, placeholder, dir: ltr ? ("ltr" as const) : undefined };
  return (
    <FieldShell {...props} message={d.message}>
      {multiline ? (
        <Textarea {...shared} className={ltr ? styles.mono : undefined} onChange={(_, data) => d.onChange(data.value)} resize="vertical" />
      ) : (
        <Input {...shared} className={ltr ? styles.mono : undefined} type={props.type ?? "text"} list={props.list} onChange={(_, data) => d.onChange(data.value)} contentAfter={contentAfter as never} />
      )}
    </FieldShell>
  );
}

export interface Option {
  value: string;
  label: string;
}

/** Native select (best keyboard and screen reader support) bound to a scalar key. */
export function SelectField(props: CommonProps & { options: Option[]; emptyLabel?: string }) {
  const { path, options, emptyLabel, required } = props;
  const store = useStore();
  const t = useT();
  const { doc, problems } = useStudio();
  const current = doc.get(path);
  const text = typeof current === "string" ? current : typeof current === "number" ? String(current) : "";
  const message = problemsAt(problems, path)[0]?.message;
  const numeric = options.every((o) => /^\d+$/.test(o.value));
  return (
    <FieldShell {...props} message={message}>
      <Select
        value={text}
        onChange={(_, data) => {
          const v = data.value;
          if (v === "") store.setField([...path], "", { removeWhenEmpty: true });
          else store.setField([...path], numeric ? Number(v) : v);
        }}
      >
        {(!required || text === "") && <option value="">{emptyLabel ?? t("field.notSet")}</option>}
        {text !== "" && !options.some((o) => o.value === text) && <option value={text}>{text}</option>}
        {options.map((o) => (
          <option key={o.value} value={o.value}>
            {o.label}
          </option>
        ))}
      </Select>
    </FieldShell>
  );
}

/** Scrolls to and focuses the field marked with `data-path` after a navigation. */
export function useFocusPath(root: React.RefObject<HTMLElement | null>): void {
  const { focusPath, focusToken, screen } = useStudio();
  useEffect(() => {
    if (!focusPath || !root.current) return;
    const key = pathKey(focusPath);
    // The field itself, or the closest ancestor that has an anchor.
    const parts = [...focusPath];
    let el: HTMLElement | null = null;
    while (parts.length > 0 && !el) {
      el = root.current.querySelector<HTMLElement>(`[data-path="${CSS.escape(pathKey(parts))}"]`);
      parts.pop();
    }
    void key;
    if (!el) return;
    const target = el.matches("input,select,textarea,button,[tabindex]") ? el : el.querySelector<HTMLElement>("input,select,textarea,button,[tabindex]");
    (target ?? el).focus();
    el.scrollIntoView?.({ block: "center" });
  }, [focusToken, screen, focusPath, root]);
}
