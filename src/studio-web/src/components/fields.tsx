import { Button, Field, Input, Popover, PopoverSurface, PopoverTrigger, Select, Textarea, Tooltip, makeStyles, tokens } from "@fluentui/react-components";
import { Info16Regular } from "@fluentui/react-icons";
import { useCallback, useEffect, useRef, useState, type ReactNode } from "react";
import type { PathSegment } from "../doc/yamlDoc";
import type { StringKey } from "../i18n";
import { fieldInfo } from "../schema";
import { validateField, type SchemaIssue } from "../schema/validate";
import { issueMessage, problemsAt } from "../state/problems";
import { useStore, useStudio, useT } from "../state/context";
import type { ReferenceGroup, RefType } from "../state/references";
import { InstallDirNote } from "./InstallDirNote";
import { ValueInput } from "./ValueInput";

const useStyles = makeStyles({
  help: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalS, maxWidth: "320px" },
  field: { minWidth: 0, position: "relative" },
  helpSlot: { position: "absolute", insetInlineEnd: 0, top: "-4px" },
  mono: { fontFamily: "var(--installo-font-mono, Consolas, monospace)" },
});

export const pathKey = (p: readonly PathSegment[]): string => p.join(".");

/** The "?" button next to a field: what it is, from the plain-language help text and the schema. */
export function HelpButton({ path, helpKey, label }: { path: readonly PathSegment[]; helpKey?: StringKey; /** The visible label of the field: the accessible name of the button ("What is Port?"). */ label?: string }) {
  const t = useT();
  const styles = useStyles();
  const info = fieldInfo(path);
  const generic = path.filter((s) => typeof s === "string").join(".");
  const plain = helpKey ? t(helpKey) : undefined;
  return (
    <Popover withArrow>
      <PopoverTrigger disableButtonEnhancement>
        <Tooltip content={plain ?? info?.description ?? generic} relationship="description">
          <Button appearance="subtle" size="small" shape="circular" icon={<Info16Regular />} aria-label={t("help.about", { name: label ?? generic })} />
        </Tooltip>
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
        <HelpButton path={path} helpKey={helpKey} label={label} />
      </span>
    </div>
  );
}

/** Label, optional "?" help, inline validation: the row every field uses. */
export const FieldRow = FieldShell;

/** Reads a scalar from the document as the text a field shows. */
function useDocText(path: readonly PathSegment[]): string {
  const { doc } = useStudio();
  const v = doc.get(path);
  return typeof v === "string" ? v : typeof v === "number" || typeof v === "boolean" ? String(v) : "";
}

/** Rules of a field that are broken by a value that must not be written (a number out of range, an unknown choice). */
const BLOCKING: ReadonlyArray<SchemaIssue["key"]> = ["minimum", "type", "enum"];

/**
 * True when an error about a missing or empty value may be shown: after the user left the field, or after a build or save
 * was tried. Until then a new, untouched field is not red.
 */
export function useShowRequired(touched = false): boolean {
  const { attempts } = useStudio();
  return touched || attempts > 0;
}

/** The first schema problem of the document at `path` that may be shown now (see useShowRequired). */
export function useSchemaMessage(path: readonly PathSegment[], touched = false): string | undefined {
  const { problems } = useStudio();
  const show = useShowRequired(touched);
  return problemsAt(problems, path).find((p) => p.source === "schema" && (show || (p.issue !== "empty" && p.issue !== "required")))?.message;
}

export interface DraftOptions {
  /** Extra rule: returns the message of an invalid text. An invalid text stays in the field and is not written. */
  validate?: (value: string) => string | undefined;
}

/**
 * Keeps a draft for text being typed. The draft follows the document unless the user is editing, commits after a
 * short pause and on blur, and is validated against the schema while typing. A value that breaks a rule of the
 * field (`validate`, or a number or choice the schema does not allow) is shown with its error and is not written.
 */
export function useDraft(path: readonly PathSegment[], optional: boolean, options: DraftOptions = {}) {
  const store = useStore();
  const t = useT();
  const { problems, doc } = useStudio();
  const external = useDocText(path);
  const [draft, setDraft] = useState(external);
  const [touched, setTouched] = useState(false);
  const dirty = useRef(false);
  const timer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  const key = pathKey(path);
  const showRequired = useShowRequired(touched);
  const validate = options.validate;

  useEffect(() => {
    if (!dirty.current) setDraft(external);
    else if (external === draft) dirty.current = false;
  }, [external, draft]);

  /** The message of a text that must not be written, or undefined. */
  const blocking = (value: string): string | undefined => {
    if (value === "") return undefined;
    const custom = validate?.(value);
    if (custom) return custom;
    const issue = validateField(path, value).find((i) => i.path.length === path.length && BLOCKING.includes(i.key));
    return issue ? issueMessage(t, issue) : undefined;
  };

  const commit = useCallback(
    (value: string): boolean => {
      if (timer.current) clearTimeout(timer.current);
      timer.current = undefined;
      if (blocking(value)) return false;
      store.setField(key === "" ? [] : path.slice(), value, { removeWhenEmpty: optional });
      return true;
    },
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [store, key, optional, validate],
  );

  // A field that goes away (another page, a collapsed card) writes what was typed in the last moment instead of dropping it.
  const flush = useRef<() => void>(() => {});
  flush.current = () => {
    if (!timer.current) return;
    clearTimeout(timer.current);
    timer.current = undefined;
    // Not when the field's list item was removed or its value was replaced meanwhile: writing would bring back stale content.
    const now = store.getState().doc;
    const itemGone = path.some((s, i) => typeof s === "number" && now.get(path.slice(0, i + 1)) === undefined);
    if (dirty.current && !itemGone && now.get(path) === doc.get(path)) commit(draft);
  };
  useEffect(() => () => flush.current(), []);

  const onChange = (value: string) => {
    dirty.current = true;
    setDraft(value);
    if (timer.current) clearTimeout(timer.current);
    timer.current = setTimeout(() => commit(value), 400);
  };
  const onBlur = () => {
    setTouched(true);
    // A refused value stays in the field (still dirty) so the user can correct it.
    if (dirty.current && draft !== external) {
      if (commit(draft)) dirty.current = false;
    } else dirty.current = false;
  };
  /** Replaces the text at once (for buttons such as "generate"). */
  const setNow = (value: string) => {
    dirty.current = false;
    setDraft(value);
    commit(value);
  };

  const emptyRequired = !optional && draft.trim() === "" && showRequired;
  const live = emptyRequired
    ? t("issue.empty")
    : (blocking(draft) ??
      validateField(path, draft === "" && optional ? undefined : draft)
        .filter((i) => i.path.length === path.length && !(optional && draft === "") && (i.key !== "empty" || showRequired))
        .map((i) => issueMessage(t, i))[0]);
  const docIssue = problemsAt(problems, path).find((p) => p.source === "schema" && (showRequired || (p.issue !== "empty" && p.issue !== "required")))?.message;
  return { draft, onChange, onBlur, setNow, message: dirty.current ? live : (live ?? docIssue), touched };
}

const FILE_KEYS = new Set(["file", "program", "executable", "inf", "pfxFile", "manifest", "resourceFile", "messageFile", "categoryMessageFile", "source", "proxyStub", "typeLib", "definition", "baseline", "run", "rollback"]);
const PATH_KEYS = new Set(["installDir", "directory", "physicalPath", "helpDirectory", "workingDirectory", "target"]);
const TEXT_KEYS = new Set(["description", "title", "displayName", "message", "explain", "hint", "label", "text", "value", "arguments", "rollbackArguments", "publisherDisplayName"]);

/**
 * The reference type a text field gets when the screen does not say: from the key it edits (file keys offer assets and paths, icon keys
 * offer picture assets, account keys offer accounts, feature keys offer features, texts offer variables and text keys...).
 * A key that is not listed stays a plain input. A screen overrides it with `refType` (or `refType={null}` for none).
 */
export function inferRefType(path: readonly PathSegment[]): RefType | undefined {
  const last = [...path].reverse().find((s) => typeof s === "string") as string | undefined;
  if (!last) return undefined;
  const first = path[0];
  // Keys that look alike but hold something else.
  if ((first === "configEdits" && last === "path") || (first === "scheduledTasks" && last === "path")) return undefined;
  if (first === "signing" && last === "account") return undefined;
  if (first === "files" && last === "source") return undefined;
  if (first === "outputs") return undefined;
  if (last === "icon" || last === "logo" || last === "image") return "icon";
  if (last === "feature") return "feature";
  if (last === "account" || last === "identity") return "account";
  if (last === "condition" || last === "when") return "condition";
  if (last === "path" && first !== "iis" && first !== "files") return undefined;
  if (last === "installDir") return "installDir";
  if (FILE_KEYS.has(last)) return "file";
  if (PATH_KEYS.has(last)) return "path";
  if (last === "name" && first === "product") return "text";
  if (last === "manufacturer") return "text";
  if (TEXT_KEYS.has(last)) return "text";
  return undefined;
}

/** `refType` turns the input into a ValueInput: an insert list of the project's variables, assets, texts, accounts... filtered by that type. */
export function TextField(props: CommonProps & { placeholder?: string; multiline?: boolean; contentAfter?: ReactNode; type?: "text" | "url"; list?: string; refType?: RefType | null; /** Extra choices of this field (see ValueInput). */ choices?: ReferenceGroup[]; choicesOnly?: boolean; /** Extra rule: the message of a text that must not be written. */ validate?: (value: string) => string | undefined }) {
  const { path, ltr, placeholder, multiline, contentAfter, required } = props;
  const refType = props.refType === null ? undefined : (props.refType ?? (props.list ? undefined : props.choices ? "text" : inferRefType(path)));
  const styles = useStyles();
  const d = useDraft(path, !required, { validate: props.validate });
  if (refType) {
    return (
      <FieldShell {...props} message={d.message}>
        <ValueInput value={d.draft} onChange={d.onChange} onBlur={d.onBlur} label={props.label} type={refType} placeholder={placeholder} ltr={ltr} multiline={multiline} contentAfter={contentAfter} choices={props.choices} choicesOnly={props.choicesOnly} below={refType === "installDir" ? <InstallDirNote value={d.draft} /> : undefined} />
      </FieldShell>
    );
  }
  const shared = { value: d.draft, onBlur: d.onBlur, placeholder, "aria-label": props.label, dir: ltr ? ("ltr" as const) : undefined };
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
  const { doc } = useStudio();
  const current = doc.get(path);
  const text = typeof current === "string" ? current : typeof current === "number" ? String(current) : "";
  const message = useSchemaMessage(path);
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
