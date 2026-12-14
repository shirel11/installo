import { Button, Card, CardHeader, Input, Select, makeStyles, tokens } from "@fluentui/react-components";
import { Add16Regular, Delete16Regular } from "@fluentui/react-icons";
import { useEffect, useId, useRef, useState, type ReactNode } from "react";
import { FieldShell } from "../../components/fields";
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
});

const isObj = (v: unknown): v is Record<string, unknown> => v !== null && typeof v === "object" && !Array.isArray(v);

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
  children: (item: Record<string, unknown>, i: number) => ReactNode;
}

/** A list section: heading, one sentence when empty, "Add", and one card per item with a Remove button. */
export function ListSection({ section, title, emptyText, addLabel, newItem, cardTitle, removeLabel, children }: ListSectionProps) {
  const store = useStore();
  const styles = useStyles();
  const items = useItems(section);
  return (
    <Section title={title}>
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
function useCommitDraft(external: string, commit: (v: string) => void) {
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
export function ListTextField({ path, label, helpKey, hint, ltr }: { path: readonly PathSegment[]; label: string; helpKey?: StringKey; hint?: string; ltr?: boolean }) {
  const store = useStore();
  const { doc } = useStudio();
  const styles = useStyles();
  const id = useId();
  const v = doc.get(path);
  const external = Array.isArray(v) ? v.map(text).join(", ") : text(v);
  const d = useCommitDraft(external, (value) => {
    const parts = value.split(",").map((x) => x.trim()).filter((x) => x !== "");
    store.edit((doc2) => {
      if (parts.length === 0) return doc2.has(path) ? doc2.remove(path) : [];
      return doc2.set(path, parts.length === 1 ? parts[0]! : parts);
    });
  });
  return (
    <FieldShell path={path} label={label} helpKey={helpKey} hint={hint}>
      <Input id={id} className={ltr ? styles.mono : undefined} dir={ltr ? "ltr" : undefined} value={d.draft} onChange={(_, data) => d.onChange(data.value)} onBlur={d.onBlur} />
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
  const id = useId();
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
      <Input id={id} className={styles.mono} dir="ltr" autoComplete="off" spellCheck={false} placeholder="SERVICE_PASSWORD" value={d.draft} onChange={(_, data) => d.onChange(data.value)} onBlur={d.onBlur} />
    </FieldShell>
  );
}

export { useStyles as useSystemStyles };
