// A list of short texts as removable tokens ("*.dll", "bin\Tool.exe"): type, press Enter or Add (leaving the field adds too). Bound to a YAML list; an empty list takes the key out.
import { Button, Field, makeStyles, tokens } from "@fluentui/react-components";
import { Add16Regular, Dismiss12Regular } from "@fluentui/react-icons";
import { useState, type FocusEvent, type KeyboardEvent } from "react";
import type { PathSegment } from "../doc/yamlDoc";
import { useStore, useStudio, useT } from "../state/context";
import { FieldShell, type CommonProps } from "./fields";
import { ValueInput } from "./ValueInput";

const useStyles = makeStyles({
  chips: { display: "flex", flexWrap: "wrap", gap: tokens.spacingHorizontalXS, listStyleType: "none", margin: 0, padding: 0 },
  chip: {
    display: "inline-flex",
    alignItems: "center",
    gap: "2px",
    maxWidth: "100%",
    paddingInlineStart: tokens.spacingHorizontalS,
    paddingInlineEnd: "2px",
    borderRadius: tokens.borderRadiusMedium,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    backgroundColor: tokens.colorNeutralBackground3,
    fontSize: tokens.fontSizeBase200,
    lineHeight: tokens.lineHeightBase200,
  },
  text: { fontFamily: "var(--installo-font-mono, Consolas, monospace)", direction: "ltr", unicodeBidi: "isolate", overflowWrap: "anywhere" },
  note: { margin: 0, fontSize: tokens.fontSizeBase200, color: tokens.colorNeutralForeground3 },
});

/** True when focus left the input and its own buttons (not into the insert popover): the typed text is then added, not lost. */
function leftField(e: FocusEvent<HTMLDivElement>): boolean {
  const to = e.relatedTarget as HTMLElement | null;
  return !(to && (e.currentTarget.contains(to) || to.closest('[role="dialog"]')));
}

/** The texts of a list or a single text at a value of the document. */
function itemsOf(v: unknown): string[] {
  const list = Array.isArray(v) ? v : typeof v === "string" && v !== "" ? [v] : [];
  return list.filter((x): x is string => typeof x === "string").map((x) => x.trim()).filter((x) => x !== "");
}

export interface TokenListFieldProps extends Omit<CommonProps, "ltr"> {
  placeholder?: string;
  /** A key that must stay a list (one item is still a list). Default true. */
  alwaysList?: boolean;
  /** Tidies an entry before it is added (for example, drops a prefix that the list never takes). */
  normalize?: (value: string) => string;
}

/** The label, the "?" help, the tokens and an input with an Add button. Every change is one edit. */
export function TokenListField({ path, label, helpKey, hint, placeholder, required, normalize }: TokenListFieldProps) {
  const t = useT();
  const store = useStore();
  const { doc } = useStudio();
  const styles = useStyles();
  const items = itemsOf(doc.get(path));
  const [draft, setDraft] = useState("");

  const commit = (next: string[]) =>
    store.edit((d) => {
      const p: PathSegment[] = [...path];
      if (next.length === 0) return d.has(p) ? d.remove(p) : [];
      return d.set(p, next);
    });
  const add = () => {
    const v = (normalize ? normalize(draft.trim()) : draft).trim();
    setDraft("");
    if (v === "" || items.includes(v)) return;
    commit([...items, v]);
  };
  const onKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    const target = e.target as HTMLElement;
    // Only the field's own input: the list popover of the input has a search box that also handles Enter.
    if (e.key === "Enter" && target.tagName === "INPUT" && target.getAttribute("aria-label") === label) {
      e.preventDefault();
      add();
    }
  };

  return (
    <div onKeyDown={onKeyDown} onBlur={(e) => leftField(e) && draft.trim() !== "" && add()}>
      <FieldShell path={path} label={label} helpKey={helpKey} hint={hint ?? t("steps.tokens.hint")} required={required}>
        <ValueInput
          value={draft}
          onChange={setDraft}
          label={label}
          type="any"
          ltr
          installedFiles={false}
          translatable={false}
          placeholder={placeholder}
          contentAfter={
            <Button size="small" appearance="subtle" icon={<Add16Regular />} aria-label={t("steps.tokens.addLabel", { name: label })} disabled={draft.trim() === ""} onClick={add}>
              {t("steps.tokens.add")}
            </Button>
          }
          below={
            items.length > 0 ? (
              <ul className={styles.chips} aria-label={label}>
                {items.map((x, i) => (
                  <li key={x} className={styles.chip}>
                    <span className={styles.text}>{x}</span>
                    <Button size="small" appearance="transparent" icon={<Dismiss12Regular />} aria-label={t("steps.tokens.remove", { name: x })} onClick={() => commit(items.filter((_, j) => j !== i))} />
                  </li>
                ))}
              </ul>
            ) : undefined
          }
        />
      </FieldShell>
    </div>
  );
}

/** The same input and tokens for a list that lives in the component (a form that is not written yet). */
export function TokenListInput({ label, hint, placeholder, values, onChange }: { label: string; hint?: string; placeholder?: string; values: readonly string[]; onChange: (next: string[]) => void }) {
  const t = useT();
  const styles = useStyles();
  const [draft, setDraft] = useState("");
  const add = () => {
    const v = draft.trim();
    setDraft("");
    if (v !== "" && !values.includes(v)) onChange([...values, v]);
  };
  return (
    <div
      onBlur={(e) => leftField(e) && draft.trim() !== "" && add()}
      onKeyDown={(e) => {
        const target = e.target as HTMLElement;
        if (e.key === "Enter" && target.tagName === "INPUT" && target.getAttribute("aria-label") === label) {
          e.preventDefault();
          add();
        }
      }}
    >
      <Field label={label} hint={hint}>
        <ValueInput
          value={draft}
          onChange={setDraft}
          label={label}
          type="any"
          ltr
          installedFiles={false}
          translatable={false}
          placeholder={placeholder}
          contentAfter={
            <Button size="small" appearance="subtle" icon={<Add16Regular />} aria-label={t("steps.tokens.addLabel", { name: label })} disabled={draft.trim() === ""} onClick={add}>
              {t("steps.tokens.add")}
            </Button>
          }
          below={
            values.length > 0 ? (
              <ul className={styles.chips} aria-label={label}>
                {values.map((x, i) => (
                  <li key={x} className={styles.chip}>
                    <span className={styles.text}>{x}</span>
                    <Button size="small" appearance="transparent" icon={<Dismiss12Regular />} aria-label={t("steps.tokens.remove", { name: x })} onClick={() => onChange(values.filter((_, j) => j !== i))} />
                  </li>
                ))}
              </ul>
            ) : undefined
          }
        />
      </Field>
    </div>
  );
}
