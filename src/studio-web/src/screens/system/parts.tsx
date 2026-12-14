import { Button, Card, CardHeader, Checkbox, Input, Select, makeStyles, tokens } from "@fluentui/react-components";
import { Add16Regular, Delete16Regular } from "@fluentui/react-icons";
import { useEffect, useRef, useState, type ReactNode } from "react";
import { FieldShell, HelpButton, pathKey, useDraft } from "../../components/fields";
import { Section } from "../../components/layout";
import type { PathSegment } from "../../doc/yamlDoc";
import type { StringKey } from "../../i18n";
import { useStore, useStudio, useT } from "../../state/context";

const useStyles = makeStyles({
  list: { listStyle: "none", margin: 0, padding: 0, display: "flex", flexDirection: "column", gap: tokens.spacingVerticalL },
  card: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalM },
  actions: { display: "flex", gap: tokens.spacingHorizontalS, flexWrap: "wrap", alignItems: "center" },
  empty: { margin: 0, padding: tokens.spacingHorizontalM, borderRadius: tokens.borderRadiusMedium, backgroundColor: tokens.colorNeutralBackground3 },
  note: { margin: 0, color: tokens.colorNeutralForeground2, fontSize: tokens.fontSizeBase200 },
  warn: { margin: 0, color: tokens.colorPaletteRedForeground1, fontSize: tokens.fontSizeBase200 },
  mono: { fontFamily: "var(--installo-font-mono, Consolas, monospace)" },
  mapRow: { display: "flex", flexWrap: "wrap", gap: tokens.spacingHorizontalL, alignItems: "flex-start" },
  mapName: { flex: "1 1 200px", minWidth: 0 },
  mapValue: { flex: "2 1 260px", minWidth: 0 },
  mapRemove: { marginTop: tokens.spacingVerticalXXL },
  bool: { display: "flex", alignItems: "center", gap: tokens.spacingHorizontalXS },
});

export const isObj = (v: unknown): v is Record<string, unknown> => v !== null && typeof v === "object" && !Array.isArray(v);

/** The items of a top-level list as plain objects (a wrong shape becomes an empty object). */
export function useItems(section: string): Array<Record<string, unknown>> {
  const { project } = useStudio();
  const v = project.raw[section];
  return (Array.isArray(v) ? v : []).map((x) => (isObj(x) ? x : {}));
}

export const text = (v: unknown): string => (typeof v === "string" ? v : typeof v === "number" || typeof v === "boolean" ? String(v) : "");

export interface ListSectionProps {
  /** Top-level YAML key, for example "registry". */
  section: string;
  title: string;
  emptyText: string;
  addLabel: string;
  /** Builds the value of a new item. */
  newItem: () => Record<string, unknown>;
  /** Heading of the card of item `i`. */
  cardTitle: (item: Record<string, unknown>, i: number) => string;
  removeLabel: (title: string) => string;
  /** One sentence under the heading, for a warning that applies to every item. */
  note?: string;
  children: (item: Record<string, unknown>, i: number) => ReactNode;
}

/** A list section: heading, one sentence when empty, "Add", and one card per item with a Remove button. */
export function ListSection({ section, title, emptyText, addLabel, newItem, cardTitle, removeLabel, note, children }: ListSectionProps) {
  const store = useStore();
  const styles = useStyles();
  const items = useItems(section);
  return (
    <Section title={title}>
      {note && <p className={styles.note}>{note}</p>}
      {items.length === 0 && <p className={styles.empty}>{emptyText}</p>}
      <div className={styles.actions}>
        <Button icon={<Add16Regular />} appearance={items.length === 0 ? "primary" : undefined} onClick={() => store.edit((d) => d.insertItem([section], newItem()))}>
          {addLabel}
        </Button>
      </div>
      {items.length > 0 && (
        <ul className={styles.list} aria-label={title}>
          {items.map((item, i) => {
            const head = cardTitle(item, i);
            return (
              <li key={i}>
                <Card className={styles.card} role="group" aria-label={head}>
                  <CardHeader header={<strong className="ltr">{head}</strong>} />
                  {children(item, i)}
                  <div className={styles.actions}>
                    <Button icon={<Delete16Regular />} aria-label={removeLabel(head)} onClick={() => store.edit((d) => d.removeItem([section], i))}>
                      {removeLabel(head)}
                    </Button>
                  </div>
                </Card>
              </li>
            );
          })}
        </ul>
      )}
    </Section>
  );
}

/** Keeps a draft for a field with its own commit rule; follows the document unless the user is typing. */
export function useCommitDraft(external: string, commit: (v: string) => void) {
  const [draft, setDraft] = useState(external);
  const dirty = useRef(false);
  useEffect(() => {
    if (!dirty.current) setDraft(external);
    else if (external === draft) dirty.current = false;
  }, [external, draft]);
  return {
    draft,
    onChange: (v: string) => {
      dirty.current = true;
      setDraft(v);
    },
    onBlur: () => {
      if (dirty.current && draft !== external) commit(draft);
      dirty.current = false;
    },
  };
}

/** Yes / No / default choice for an optional boolean key. */
export function TriStateField({ path, label, helpKey, options }: { path: readonly PathSegment[]; label: string; helpKey?: StringKey; options: { value: string; label: string }[] }) {
  const store = useStore();
  const { doc } = useStudio();
  const v = doc.get(path);
  const current = typeof v === "boolean" ? String(v) : "";
  return (
    <FieldShell path={path} label={label} helpKey={helpKey}>
      <Select value={current} onChange={(_, d) => (d.value === "" ? store.setField([...path], "", { removeWhenEmpty: true }) : store.setField([...path], d.value === "true"))}>
        {options.map((o) => (
          <option key={o.value} value={o.value}>
            {o.label}
          </option>
        ))}
      </Select>
    </FieldShell>
  );
}

/** A key that holds one text or a list of texts, edited as a comma separated line. */
export function ListTextField({ path, label, helpKey, hint, ltr, validate }: { path: readonly PathSegment[]; label: string; helpKey?: StringKey; hint?: string; ltr?: boolean; validate?: (items: string[]) => string | undefined }) {
  const store = useStore();
  const { doc } = useStudio();
  const styles = useStyles();

  const v = doc.get(path);
  const external = Array.isArray(v) ? v.map(text).join(", ") : text(v);
  const d = useCommitDraft(external, (value) => {
    const parts = value.split(",").map((x) => x.trim()).filter((x) => x !== "");
    store.edit((doc2) => {
      if (parts.length === 0) return doc2.has(path) ? doc2.remove(path) : [];
      return doc2.set(path, parts.length === 1 ? parts[0]! : parts);
    });
  });
  const message = validate?.(d.draft.split(",").map((x) => x.trim()).filter((x) => x !== ""));
  return (
    <FieldShell path={path} label={label} helpKey={helpKey} hint={hint} message={message}>
      <Input className={ltr ? styles.mono : undefined} dir={ltr ? "ltr" : undefined} value={d.draft} onChange={(_, data) => d.onChange(data.value)} onBlur={d.onBlur} />
    </FieldShell>
  );
}

const PROPERTY_REF = /^\[([A-Za-z_][A-Za-z0-9_]*)\]$/;
const PROPERTY_NAME = /^[A-Za-z_][A-Za-z0-9_]*$/;

/**
 * The service password, as the name of a property only. The YAML gets `[NAME]` and the real password is passed on
 * the msiexec command line. A literal password already in the file is never shown or kept: typing a name replaces it.
 */
export function PasswordPropertyField({ path, label, helpKey }: { path: readonly PathSegment[]; label: string; helpKey?: StringKey }) {
  const store = useStore();
  const t = useT();
  const { doc } = useStudio();
  const styles = useStyles();

  const raw = text(doc.get(path));
  const literal = raw !== "" && !PROPERTY_REF.test(raw);
  const external = PROPERTY_REF.exec(raw)?.[1] ?? "";
  const d = useCommitDraft(external, (value) => {
    const name = value.trim().replace(/^\[|\]$/g, "");
    if (name === "") return store.setField([...path], "", { removeWhenEmpty: true });
    if (!PROPERTY_NAME.test(name)) return;
    store.setField([...path], `[${name}]`);
  });
  const name = d.draft.trim().replace(/^\[|\]$/g, "");
  const invalid = name !== "" && !PROPERTY_NAME.test(name) ? t("svc.passwordInvalid") : undefined;
  return (
    <FieldShell path={path} label={label} helpKey={helpKey} hint={t("svc.passwordHint")} message={invalid ?? (literal ? t("svc.passwordLiteral") : undefined)}>
      <Input className={styles.mono} dir="ltr" autoComplete="off" spellCheck={false} placeholder="SERVICE_PASSWORD" value={d.draft} onChange={(_, data) => d.onChange(data.value)} onBlur={d.onBlur} />
    </FieldShell>
  );
}

/** A yes/no key shown as a check box. A value equal to `defaultValue` is written by removing the key. */
export function BoolField({ path, label, helpKey, defaultValue = false }: { path: readonly PathSegment[]; label: string; helpKey?: StringKey; defaultValue?: boolean }) {
  const store = useStore();
  const { doc } = useStudio();
  const styles = useStyles();
  const v = doc.get(path);
  const checked = typeof v === "boolean" ? v : defaultValue;
  return (
    <div className={styles.bool} data-path={pathKey(path)} onFocus={() => store.setActivePath([...path])}>
      <Checkbox
        label={label}
        checked={checked}
        onChange={(_, d) => {
          const next = d.checked === true;
          store.edit((doc2) => (next === defaultValue ? (doc2.has(path) ? doc2.remove(path) : []) : doc2.set(path, next)));
        }}
      />
      <HelpButton path={path} helpKey={helpKey} />
    </div>
  );
}

/** A whole number key. Anything else is shown as an error and is not written. */
export function NumberField({ path, label, helpKey, hint, min, max, invalidText }: { path: readonly PathSegment[]; label: string; helpKey?: StringKey; hint?: string; min: number; max: number; invalidText: string }) {
  const store = useStore();
  const { doc } = useStudio();

  const v = doc.get(path);
  const external = typeof v === "number" || typeof v === "string" ? String(v) : "";
  const bad = (s: string) => s !== "" && (!/^\d+$/.test(s) || Number(s) < min || Number(s) > max);
  const d = useCommitDraft(external, (value) => {
    const s = value.trim();
    if (bad(s)) return;
    if (s === "") store.edit((doc2) => (doc2.has(path) ? doc2.remove(path) : []));
    else store.setField([...path], Number(s));
  });
  return (
    <FieldShell path={path} label={label} helpKey={helpKey} hint={hint} message={bad(d.draft.trim()) ? invalidText : undefined}>
      <Input inputMode="numeric" value={d.draft} onChange={(_, data) => d.onChange(data.value)} onBlur={d.onBlur} />
    </FieldShell>
  );
}

/**
 * A key that holds the NAME of a property or of an environment variable, never a secret. Text that is not a valid
 * name is shown as an error and is not written. A literal value already in the file (possibly a password) is never
 * shown or kept: typing a name replaces it.
 */
export function SecretNameField({ path, label, helpKey, hint, pattern, placeholder, invalidText, literalText, required }: { path: readonly PathSegment[]; label: string; helpKey?: StringKey; hint?: string; pattern: RegExp; placeholder?: string; invalidText: string; literalText: string; required?: boolean }) {
  const store = useStore();
  const { doc } = useStudio();
  const styles = useStyles();

  const raw = text(doc.get(path));
  const literal = raw !== "" && !pattern.test(raw);
  const d = useCommitDraft(literal ? "" : raw, (value) => {
    const name = value.trim();
    if (name === "") return store.setField([...path], "", { removeWhenEmpty: true });
    if (!pattern.test(name)) return;
    store.setField([...path], name);
  });
  const name = d.draft.trim();
  const invalid = name !== "" && !pattern.test(name) ? invalidText : undefined;
  return (
    <FieldShell path={path} label={label} helpKey={helpKey} hint={hint} required={required} message={invalid ?? (literal ? literalText : undefined)}>
      <Input className={styles.mono} dir="ltr" autoComplete="off" spellCheck={false} placeholder={placeholder} value={d.draft} onChange={(_, data) => d.onChange(data.value)} onBlur={d.onBlur} />
    </FieldShell>
  );
}

/** Renames the key `name` of the map at `parent` when the user leaves the field; refuses empty, taken and badly formed names. */
export function KeyNameField({ parent, name, siblings, label, helpKey, pattern, invalidText, list }: { parent: readonly PathSegment[]; name: string; siblings: readonly string[]; label: string; helpKey?: StringKey; pattern?: RegExp; invalidText?: string; list?: string }) {
  const store = useStore();
  const t = useT();
  const styles = useStyles();

  const problem = (raw: string): string | undefined => {
    const next = raw.trim();
    if (next === name) return undefined;
    if (next === "") return t("issue.empty");
    if (siblings.includes(next)) return t("map.nameTaken");
    if (pattern && !pattern.test(next)) return invalidText;
    return undefined;
  };
  const d = useCommitDraft(name, (value) => {
    const next = value.trim();
    if (next === name || problem(value)) return;
    store.edit((doc) => doc.renameKey([...parent, name], next));
  });
  return (
    <FieldShell path={[...parent, name]} label={label} helpKey={helpKey} required message={problem(d.draft)}>
      <Input className={styles.mono} dir="ltr" list={list} value={d.draft} onChange={(_, data) => d.onChange(data.value)} onBlur={d.onBlur} />
    </FieldShell>
  );
}

function MapValueField({ path, label, helpKey }: { path: readonly PathSegment[]; label: string; helpKey?: StringKey }) {
  const styles = useStyles();

  const d = useDraft(path, false);
  return (
    <FieldShell path={path} label={label} helpKey={helpKey} message={d.message}>
      <Input className={styles.mono} dir="ltr" value={d.draft} onChange={(_, data) => d.onChange(data.value)} onBlur={d.onBlur} />
    </FieldShell>
  );
}

export interface MapEditorProps {
  /** Path of the map, for example ["properties"] or ["profiles", "prod"]. */
  path: readonly PathSegment[];
  /** Label of the list, for screen readers. */
  listLabel: string;
  emptyText: string;
  addLabel: string;
  /** Name of a new entry; a number is added when it is taken. */
  newName: string;
  nameLabel: string;
  valueLabel: string;
  nameHelp?: StringKey;
  valueHelp?: StringKey;
  namePattern?: RegExp;
  nameInvalid?: string;
  /** Id of a `datalist` that suggests names. */
  nameList?: string;
  rowLabel: (name: string) => string;
  removeLabel: (name: string) => string;
  /** False keeps an emptied container in the file (for a profile that must stay). */
  prune?: boolean;
  /** Replaces the plain text box of the value. */
  renderValue?: (valuePath: PathSegment[], name: string) => ReactNode;
  /** A warning shown under a row, for example for a name that looks like a secret. */
  warning?: (name: string, value: string) => string | undefined;
}

/** A map of names to values: one row per entry with a name box, a value box and Remove. Renaming keeps position and comments. */
export function MapEditor(p: MapEditorProps) {
  const store = useStore();
  const { doc } = useStudio();
  const styles = useStyles();
  const cur = doc.get(p.path);
  const entries = isObj(cur) ? Object.entries(cur) : [];
  const names = entries.map(([k]) => k);
  const add = () =>
    store.edit((d) => {
      const now = d.get(p.path);
      const taken = isObj(now) ? now : {};
      let name = p.newName;
      for (let n = 2; name in taken; n++) name = `${p.newName}${n}`;
      return isObj(now) && Object.keys(now).length > 0 ? d.insertKey(p.path, name, "") : d.set(p.path, { [name]: "" });
    });
  return (
    <>
      {entries.length === 0 && <p className={styles.empty}>{p.emptyText}</p>}
      <div className={styles.actions}>
        <Button icon={<Add16Regular />} appearance={entries.length === 0 ? "primary" : undefined} onClick={add}>
          {p.addLabel}
        </Button>
      </div>
      {entries.length > 0 && (
        <ul className={styles.list} aria-label={p.listLabel}>
          {entries.map(([name, value], i) => {
            const valuePath: PathSegment[] = [...p.path, name];
            const warn = p.warning?.(name, text(value));
            return (
              <li key={i}>
                <div className={styles.card} role="group" aria-label={p.rowLabel(name)}>
                  <div className={styles.mapRow}>
                    <div className={styles.mapName}>
                      <KeyNameField parent={p.path} name={name} siblings={names.filter((x) => x !== name)} label={p.nameLabel} helpKey={p.nameHelp} pattern={p.namePattern} invalidText={p.nameInvalid} list={p.nameList} />
                    </div>
                    <div className={styles.mapValue}>{p.renderValue ? p.renderValue(valuePath, name) : <MapValueField path={valuePath} label={p.valueLabel} helpKey={p.valueHelp} />}</div>
                    <Button className={styles.mapRemove} icon={<Delete16Regular />} aria-label={p.removeLabel(name)} onClick={() => store.edit((d) => d.remove(valuePath, p.prune ?? true))}>
                      {p.removeLabel(name)}
                    </Button>
                  </div>
                  {warn && <p className={styles.warn} role="status">{warn}</p>}
                </div>
              </li>
            );
          })}
        </ul>
      )}
    </>
  );
}

export { useStyles as useSystemStyles };
