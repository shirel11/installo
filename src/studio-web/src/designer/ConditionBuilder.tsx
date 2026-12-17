// A friendly editor for a `when` condition: a list of "field / is / value" rows joined by "all of these" or "any of these".
// It reads and writes the MSI text (see ./condition.ts). A text it cannot show as rows opens as the raw text box, unchanged.
import { Button, Input, Select, makeStyles, tokens } from "@fluentui/react-components";
import { Add16Regular, Delete16Regular, Warning16Regular } from "@fluentui/react-icons";
import { useEffect, useId, useMemo, useRef, useState, type ReactNode } from "react";
import { ValueInput } from "../components/ValueInput";
import type { StringKey } from "../i18n";
import { useT } from "../state/context";
import { formatCondition, isComplete, isPropertyName, opNeedsValue, parseCondition, rowError, type ConditionOp, type ConditionRow } from "./condition";
import type { ConditionField } from "./conditionFields";

/** Properties of the installer itself the builder lists with a friendly name: true when set. */
const BUILTINS: readonly { id: string; label: StringKey }[] = [
  { id: "Installed", label: "designer.cond.builtin.installed" },
  { id: "INSTALLO_OLDER_FOUND", label: "designer.cond.builtin.mode" },
];
const BUILTIN_IDS = new Set(BUILTINS.map((b) => b.id));
/** The value of the "Other property..." entry of the field list. It cannot be a property name. */
const OTHER = "~other";

export interface ConditionBuilderProps {
  /** The condition text (MSI syntax), or undefined when there is none. */
  value: string | undefined;
  /** Called with the new text, or undefined when the condition is cleared. Not called while a row is unfinished or its value cannot be written. */
  onChange(next: string | undefined): void;
  /** The fields of the project to pick from (see `conditionFields`). */
  fields: readonly ConditionField[];
  /** The screen that is being edited (a page id or a standard screen name): its fields are listed first. */
  currentScreen?: string;
  /** The visible label, for example "Show only when". */
  label?: string;
  /** Extra text under the label. */
  hint?: string;
  /** Shown after the label (for example a help button). */
  help?: ReactNode;
  disabled?: boolean;
  /** Keep the label for assistive technology only (the caller shows its own, for example "If"). */
  hideLabel?: boolean;
}

type RowType = "checkbox" | "choice" | "flag" | "number" | "other";
interface Row extends ConditionRow {
  key: number;
  /** The property is typed by name ("Other property..."). */
  other: boolean;
}
interface Draft {
  join: "and" | "or";
  rows: Row[];
}

const useStyles = makeStyles({
  root: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalS, minWidth: 0 },
  head: { display: "flex", alignItems: "center", justifyContent: "space-between", gap: tokens.spacingHorizontalS },
  label: { fontSize: tokens.fontSizeBase300, lineHeight: tokens.lineHeightBase300, fontWeight: tokens.fontWeightSemibold, color: tokens.colorNeutralForeground1 },
  note: { margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground2 },
  error: { margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorPaletteRedForeground1 },
  always: { display: "flex", alignItems: "center", gap: tokens.spacingHorizontalS, flexWrap: "wrap" },
  rows: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalM, listStyleType: "none", margin: 0, padding: 0 },
  row: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalXS, minWidth: 0 },
  line: { display: "flex", gap: tokens.spacingHorizontalXS, alignItems: "center", flexWrap: "wrap", minWidth: 0 },
  grow: { flex: "1 1 120px", minWidth: 0 },
  fixed: { flex: "0 1 auto", minWidth: 0 },
  join: { alignSelf: "flex-start" },
  warn: { color: tokens.colorPaletteDarkOrangeForeground1, display: "inline-flex" },
  actions: { display: "flex", gap: tokens.spacingHorizontalS, alignItems: "center", flexWrap: "wrap" },
  ltr: { fontFamily: "var(--installo-font-mono, Consolas, monospace)" },
});

const FLAG: ConditionOp[] = ["notEmpty", "empty"];
const typeOfField = (f: ConditionField | undefined): RowType => (f ? (f.type === "checkbox" ? "checkbox" : f.type === "choice" ? "choice" : f.type === "number" || f.type === "port" ? "number" : "other") : "other");

/** The operators a type of property offers, by key (`ticked` and `notTicked` are `= "1"` and `<> "1"`). */
function opKeys(type: RowType): string[] {
  switch (type) {
    case "checkbox":
      return ["ticked", "notTicked"];
    case "choice":
      return ["eq", "ne"];
    case "flag":
      return FLAG;
    case "number":
      return ["eq", "ne", "empty", "notEmpty", "gt", "lt", "gte", "lte"];
    default:
      return ["eq", "ne", "empty", "notEmpty"];
  }
}

/** The key of the operator a row shows. */
function keyOfRow(type: RowType, r: ConditionRow): string {
  if (type === "checkbox" && r.value === "1") {
    if (r.op === "eq") return "ticked";
    if (r.op === "ne") return "notTicked";
  }
  return r.op;
}

function applyKey(r: Row, key: string): Row {
  if (key === "ticked") return { ...r, op: "eq", value: "1" };
  if (key === "notTicked") return { ...r, op: "ne", value: "1" };
  const op = key as ConditionOp;
  return { ...r, op, value: opNeedsValue(op) ? r.value : "" };
}

/**
 * Edits one `when` condition. Rows are joined by one connective ("all of these" = AND, "any of these" = OR) and never parenthesised.
 * The text is written only when every row is complete; removing the last row clears the condition. A text that is not a flat list of simple
 * comparisons shows in the raw text box with a note, and "Use the simple editor" stays disabled until the text can be read as rows.
 * The condition text is always left to right, also in a right-to-left window.
 */
export function ConditionBuilder({ value, onChange, fields, currentScreen, label, hint, help, disabled, hideLabel }: ConditionBuilderProps) {
  const t = useT();
  const styles = useStyles();
  const uid = useId();
  const text = value ?? "";
  const parsed = useMemo(() => parseCondition(text), [text]);
  const byId = useMemo(() => new Map(fields.map((f) => [f.id, f])), [fields]);
  const keyCounter = useRef(0);
  const toDraft = (c: { join: "and" | "or"; rows: ConditionRow[] }): Draft => ({ join: c.join, rows: c.rows.map((r) => ({ ...r, key: ++keyCounter.current, other: !byId.has(r.prop) && !BUILTIN_IDS.has(r.prop) })) });
  const [draft, setDraft] = useState<Draft>(() => toDraft(parsed ?? { join: "and", rows: [] }));
  // The last text this editor wrote: a document text that differs came from elsewhere (undo, the text box, another edit) and replaces the rows.
  const written = useRef(text);
  const [asText, setAsText] = useState(false);
  useEffect(() => {
    if (text === written.current) return;
    written.current = text;
    setDraft(toDraft(parsed ?? { join: "and", rows: [] }));
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [text]);

  // ---- the raw text box
  const [raw, setRaw] = useState(text);
  const rawDirty = useRef(false);
  const timer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  useEffect(() => {
    if (!rawDirty.current) setRaw(text);
    else if (text === raw.trim()) rawDirty.current = false;
  }, [text, raw]);
  useEffect(
    () => () => {
      if (timer.current) clearTimeout(timer.current);
    },
    [],
  );
  const commitRaw = (v: string) => {
    if (timer.current) clearTimeout(timer.current);
    timer.current = undefined;
    const next = v.trim();
    if (next !== text) onChange(next === "" ? undefined : next);
  };

  const typeOf = (r: ConditionRow): RowType => (BUILTIN_IDS.has(r.prop) ? "flag" : typeOfField(byId.get(r.prop)));

  const update = (next: Draft) => {
    setDraft(next);
    if (!next.rows.every((r) => isComplete(r) && !rowError(r))) return;
    const out = formatCondition(next);
    written.current = out ?? "";
    if ((out ?? "") !== text) onChange(out);
  };
  const setRow = (key: number, patch: (r: Row) => Row) => update({ ...draft, rows: draft.rows.map((r) => (r.key === key ? patch(r) : r)) });

  const pickProperty = (r: Row, v: string): Row => {
    if (v === OTHER) return { ...r, prop: BUILTIN_IDS.has(r.prop) || byId.has(r.prop) ? "" : r.prop, other: true };
    const type: RowType = BUILTIN_IDS.has(v) ? "flag" : typeOfField(byId.get(v));
    const keys = opKeys(type);
    const next = { ...r, prop: v, other: false };
    if (v === "") return { ...next, value: "" };
    const key = keyOfRow(type, r);
    if (!keys.includes(key)) return applyKey({ ...next, value: "" }, keys[0]!);
    // A kept operator keeps its value only when the new field can hold it (a choice has a fixed list).
    const f = byId.get(v);
    return type === "choice" && !f?.options.includes(r.value) ? { ...next, value: "" } : next;
  };

  const addRow = () => update({ ...draft, rows: [...draft.rows, { key: ++keyCounter.current, prop: "", op: "eq", value: "", other: false }] });

  // ---- the raw text box (advanced)
  const tooComplex = parsed === undefined;
  if (asText || tooComplex) {
    return (
      <div className={styles.root} role="group" aria-label={label}>
        <div className={styles.head}>
          {label && !hideLabel && <span className={styles.label}>{label}</span>}
          {help}
        </div>
        {hint && <p className={styles.note}>{hint}</p>}
        <ValueInput
          value={raw}
          type="condition"
          label={label}
          ltr
          disabled={disabled}
          onChange={(v) => {
            rawDirty.current = true;
            // Typing stays in the text box even when the text becomes simple: only "Use the simple editor" leaves it.
            setAsText(true);
            setRaw(v);
            if (timer.current) clearTimeout(timer.current);
            timer.current = setTimeout(() => commitRaw(v), 400);
          }}
          onBlur={() => {
            if (rawDirty.current && raw.trim() !== text) commitRaw(raw);
            else rawDirty.current = false;
          }}
        />
        {tooComplex && <p className={styles.note}>{t("designer.cond.tooComplex")}</p>}
        <div className={styles.actions}>
          <Button size="small" appearance="subtle" disabledFocusable={tooComplex || disabled} aria-describedby={tooComplex ? `${uid}-why` : undefined} onClick={() => setAsText(false)}>
            {t("designer.cond.useSimple")}
          </Button>
        </div>
        {tooComplex && (
          <p id={`${uid}-why`} className={styles.note}>
            {t("designer.cond.useSimpleWhy")}
          </p>
        )}
      </div>
    );
  }

  // ---- the rows
  const current = currentScreen ?? "";
  const screens: { screen: string; title: string; fields: ConditionField[] }[] = [];
  for (const f of fields) {
    let g = screens.find((s) => s.screen === f.screen);
    if (!g) screens.push((g = { screen: f.screen, title: f.screenTitle, fields: [] }));
    g.fields.push(f);
  }
  screens.sort((a, b) => Number(b.screen === current) - Number(a.screen === current));
  const fieldName = (f: ConditionField) => (f.label ? `${f.label} ⁦(${f.id})⁩` : f.id);
  const opLabel = (key: string, type: RowType, prop = ""): string => {
    // The setup mode reads as a sentence: "Setup mode: is an upgrade / is a new install" (`INSTALLO_OLDER_FOUND` is set / empty).
    if (type === "flag" && prop === "INSTALLO_OLDER_FOUND") return t(key === "empty" ? "designer.cond.op.newInstall" : "designer.cond.op.upgrade");
    if (type === "flag") return t(key === "empty" ? "designer.cond.op.no" : "designer.cond.op.yes");
    return t(`designer.cond.op.${key}` as StringKey);
  };
  const messageOf = (r: Row): string | undefined => {
    const e = rowError(r);
    return e === "quote" ? t("designer.cond.quote") : e === "property" ? t("designer.cond.badName") : undefined;
  };
  const unfinished = draft.rows.some((r) => !isComplete(r) && !rowError(r));

  return (
    <div className={styles.root} role="group" aria-label={label}>
      <div className={styles.head}>
        {label && !hideLabel && <span className={styles.label}>{label}</span>}
        {help}
      </div>
      {hint && <p className={styles.note}>{hint}</p>}
      {draft.rows.length === 0 ? (
        <div className={styles.always}>
          <span>{t("designer.cond.always")}</span>
          <Button size="small" appearance="outline" icon={<Add16Regular />} disabled={disabled} onClick={addRow}>
            {t("designer.cond.add")}
          </Button>
        </div>
      ) : (
        <>
          {draft.rows.length > 1 && (
            <Select size="small" className={styles.join} aria-label={t("designer.cond.match")} disabled={disabled} value={draft.join} onChange={(_, d) => update({ ...draft, join: d.value === "or" ? "or" : "and" })}>
              <option value="and">{t("designer.cond.all")}</option>
              <option value="or">{t("designer.cond.any")}</option>
            </Select>
          )}
          <div className={styles.rows}>
            {draft.rows.map((r, i) => {
              const type = typeOf(r);
              const field = byId.get(r.prop);
              const keys = opKeys(type);
              const key = keyOfRow(type, r);
              const known = byId.has(r.prop) || BUILTIN_IDS.has(r.prop);
              const message = messageOf(r);
              return (
                <div key={r.key} role="group" aria-label={t("designer.cond.row", { n: i + 1 })} className={styles.row}>
                  <div className={styles.line}>
                    <Select className={styles.grow} aria-label={t("designer.cond.what")} disabled={disabled} value={known ? r.prop : r.other ? OTHER : ""} onChange={(_, d) => setRow(r.key, (x) => pickProperty(x, d.value))}>
                      <option value="">
                        {t("designer.cond.choose")}
                      </option>
                      {screens.map((g) => (
                        <optgroup key={g.screen} label={g.title}>
                          {g.fields.map((f) => (
                            <option key={f.id} value={f.id}>
                              {fieldName(f)}
                            </option>
                          ))}
                        </optgroup>
                      ))}
                      <optgroup label={t("designer.cond.builtin")}>
                        {BUILTINS.map((b) => (
                          <option key={b.id} value={b.id}>
                            {t(b.label)}
                          </option>
                        ))}
                      </optgroup>
                      <option value={OTHER}>{t("designer.cond.other")}</option>
                    </Select>
                    <Button size="small" appearance="subtle" icon={<Delete16Regular />} aria-label={t("designer.cond.remove", { n: i + 1 })} disabled={disabled} onClick={() => update({ ...draft, rows: draft.rows.filter((x) => x.key !== r.key) })} />
                  </div>
                  {r.other && !known && (
                    <div className={styles.line}>
                      <Input
                        className={`${styles.grow} ${styles.ltr}`}
                        dir="ltr"
                        aria-label={t("designer.cond.propertyName")}
                        placeholder={t("designer.cond.propertyPlaceholder")}
                        disabled={disabled}
                        value={r.prop}
                        onChange={(_, d) => setRow(r.key, (x) => ({ ...x, prop: d.value.trim() }))}
                      />
                      {r.prop !== "" && isPropertyName(r.prop) && (
                        <span className={styles.warn} title={t("designer.cond.unknown")} role="img" aria-label={t("designer.cond.unknown")}>
                          <Warning16Regular />
                        </span>
                      )}
                    </div>
                  )}
                  <div className={styles.line}>
                    <Select className={styles.fixed} aria-label={t("designer.cond.is")} disabled={disabled} value={key} onChange={(_, d) => setRow(r.key, (x) => applyKey(x, d.value))}>
                      {(keys.includes(key) ? keys : [...keys, key]).map((k) => (
                        <option key={k} value={k}>
                          {opLabel(k, keys.includes(k) ? type : "other", r.prop)}
                        </option>
                      ))}
                    </Select>
                    {opNeedsValue(r.op) && !(type === "checkbox" && (key === "ticked" || key === "notTicked")) &&
                      (type === "choice" ? (
                        <Select className={styles.grow} aria-label={t("designer.cond.value")} disabled={disabled} value={r.value} onChange={(_, d) => setRow(r.key, (x) => ({ ...x, value: d.value }))}>
                          <option value="">
                            {t("designer.cond.choose")}
                          </option>
                          {(field && field.options.includes(r.value) ? field.options : r.value === "" ? (field?.options ?? []) : [...(field?.options ?? []), r.value]).map((o) => (
                            <option key={o} value={o}>
                              {o}
                            </option>
                          ))}
                        </Select>
                      ) : (
                        <Input
                          className={`${styles.grow} ${styles.ltr}`}
                          dir="ltr"
                          aria-label={t("designer.cond.value")}
                          aria-invalid={message ? true : undefined}
                          disabled={disabled}
                          value={r.value}
                          onChange={(_, d) => setRow(r.key, (x) => ({ ...x, value: d.value }))}
                        />
                      ))}
                  </div>
                  {message && (
                    <p role="alert" className={styles.error}>
                      {message}
                    </p>
                  )}
                </div>
              );
            })}
          </div>
          {unfinished && <p className={styles.note}>{t("designer.cond.unfinished")}</p>}
          <div className={styles.actions}>
            <Button size="small" appearance="outline" icon={<Add16Regular />} disabled={disabled} onClick={addRow}>
              {t("designer.cond.addAnother")}
            </Button>
          </div>
        </>
      )}
      <div className={styles.actions}>
        <Button size="small" appearance="subtle" disabled={disabled} onClick={() => setAsText(true)}>
          {t("designer.cond.editAsText")}
        </Button>
      </div>
    </div>
  );
}
