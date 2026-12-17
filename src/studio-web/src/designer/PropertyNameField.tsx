import { Button, Input, makeStyles, tokens } from "@fluentui/react-components";
import { useEffect, useMemo, useRef, useState } from "react";
import { FieldShell } from "../components/fields";
import { renameTargets } from "../screens/experience/actionEdits";
import { composeEdits } from "../doc/yamlDoc";
import { useReferences } from "../state/references";
import { usedFieldIds } from "../screens/experience/blocks";
import { useStore, useStudio, useT } from "../state/context";
import { checkPropertyName, suggestPropertyName, type PropertyIssue } from "./propertyName";

const useStyles = makeStyles({
  mono: { fontFamily: "var(--installo-font-mono, Consolas, monospace)" },
  suggest: { display: "flex", flexWrap: "wrap", gap: "4px", alignItems: "center", marginBlockStart: "4px", fontSize: "12px", color: tokens.colorNeutralForeground3 },
});

/**
 * The name of a field: the public property it is stored in. Checked as the user types against the rule of Installo.Core (or the
 * `rules.propertyName` the server sends), saved in upper case when the field is left, with a suggestion made from the label.
 */
export function PropertyNameField({ path, label, helpKey, fieldLabel }: { path: readonly (string | number)[]; label: string; helpKey: Parameters<typeof FieldShell>[0]["helpKey"]; fieldLabel: string }) {
  const t = useT();
  const store = useStore();
  const styles = useStyles();
  const { doc, project } = useStudio();
  const catalog = useReferences(true);
  const stored = doc.get(path);
  const external = typeof stored === "string" ? stored : "";
  const [draft, setDraft] = useState(external);
  const dirty = useRef(false);
  useEffect(() => {
    if (!dirty.current) setDraft(external);
    else if (external === draft.toUpperCase()) dirty.current = false;
  }, [external, draft]);

  const rules = catalog?.rules;
  const taken = useMemo(() => {
    const all = usedFieldIds(project.raw);
    all.delete(external);
    return all;
  }, [project.raw, external]);
  const check = checkPropertyName(draft, taken, { pattern: rules?.propertyName, max: rules?.propertyNameMaxLength, reserved: rules?.reservedPropertyNames });
  const messages: Record<PropertyIssue, string> = {
    empty: t("designer.property.empty"),
    start: t("designer.property.start"),
    chars: t("designer.property.chars"),
    long: t("designer.property.long", { max: check.max }),
    reserved: t("designer.property.reserved", { name: check.saved }),
    duplicate: t("designer.property.duplicate"),
    format: t("designer.property.rule"),
  };
  const message = check.issue ? messages[check.issue] : undefined;

  const commit = (value: string) => {
    dirty.current = false;
    const v = value.toUpperCase();
    setDraft(v);
    if (v !== "" && v !== external) {
      // The `target` of the action rules that name the field follows the new name (conditions are not rewritten).
      const old = external;
      if (old === "") store.setField([...path], v);
      else store.edit((d) => composeEdits(d.text, [(x) => x.set([...path], v), renameTargets(project.raw, old, v)]));
    }
  };
  // A suggestion: from the label when the name is still the generated one or wrong, or the cleaned-up text when it is wrong.
  const fromLabel = suggestPropertyName(fieldLabel, check.max);
  const cleaned = suggestPropertyName(draft, check.max);
  const generated = /^FIELD_\d+$/.test(external);
  const suggestion = check.issue && check.issue !== "duplicate" && cleaned !== "" && cleaned !== check.saved ? cleaned : generated && fromLabel !== "" && !taken.has(fromLabel) ? fromLabel : "";
  return (
    <FieldShell path={path} label={label} helpKey={helpKey} required message={message}>
      <Input
        className={styles.mono}
        dir="ltr"
        value={draft}
        onChange={(_, d) => {
          dirty.current = true;
          setDraft(d.value);
        }}
        onBlur={() => dirty.current && commit(draft)}
        onKeyDown={(e) => {
          if (e.key === "Enter") commit(draft);
        }}
        aria-describedby={undefined}
        data-property-name=""
      />
      {!message && check.willUppercase && <div className={styles.suggest}>{t("designer.property.saveAs", { name: check.saved })}</div>}
      {suggestion && (
        <div className={styles.suggest}>
          <Button size="small" appearance="subtle" onClick={() => commit(suggestion)}>
            {check.issue ? t("designer.property.suggest", { name: suggestion }) : t("designer.property.fromLabel", { name: suggestion })}
          </Button>
        </div>
      )}
    </FieldShell>
  );
}
