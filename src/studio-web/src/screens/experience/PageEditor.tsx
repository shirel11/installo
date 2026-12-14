import { Button, Card, Checkbox, Input, makeStyles, tokens } from "@fluentui/react-components";
import { Add16Regular, ArrowDown16Regular, ArrowUp16Regular, Delete16Regular } from "@fluentui/react-icons";
import { useEffect, useState } from "react";
import { Advanced, Grid, Section } from "../../components/layout";
import { FieldShell, SelectField, TextField } from "../../components/fields";
import { useStore, useT } from "../../state/context";
import { FIELD_TYPES, uniqueFieldId, type CustomPage, type PageFieldModel } from "./flow";

const useStyles = makeStyles({
  actions: { display: "flex", gap: tokens.spacingHorizontalS, flexWrap: "wrap" },
  fields: { listStyle: "none", margin: 0, padding: 0, display: "flex", flexDirection: "column", gap: tokens.spacingVerticalM },
  card: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalS },
  head: { display: "flex", justifyContent: "space-between", alignItems: "center", gap: tokens.spacingHorizontalS, flexWrap: "wrap" },
});

/** Choices of a `choice` field, typed as a comma separated list and stored as a YAML list. */
function OptionsField({ path, value, label }: { path: (string | number)[]; value: string[]; label: string }) {
  const store = useStore();
  const external = value.join(", ");
  const [draft, setDraft] = useState(external);
  useEffect(() => setDraft(external), [external]);
  const commit = () => {
    const list = draft.split(",").map((x) => x.trim()).filter((x) => x !== "");
    if (list.join(", ") === external) return;
    store.edit((d) => (list.length === 0 ? (d.has(path) ? d.remove(path) : []) : d.set(path, list)));
  };
  return (
    <FieldShell path={path} label={label}>
      <Input value={draft} onChange={(_, d) => setDraft(d.value)} onBlur={commit} onKeyDown={(e) => e.key === "Enter" && commit()} />
    </FieldShell>
  );
}

function FieldCard({ page, f, last }: { page: CustomPage; f: PageFieldModel; last: boolean }) {
  const t = useT();
  const store = useStore();
  const styles = useStyles();
  const base: (string | number)[] = ["pages", page.index, "fields", f.index];
  const fieldsPath: (string | number)[] = ["pages", page.index, "fields"];
  const numeric = f.type === "number" || f.type === "port";
  return (
    <Card className={styles.card} role="group" aria-label={t("experience.field.card", { n: f.index + 1 })}>
      <div className={styles.head}>
        <strong>{f.label || f.id || t("experience.field.card", { n: f.index + 1 })}</strong>
        <div className={styles.actions}>
          <Button size="small" icon={<ArrowUp16Regular />} disabled={f.index === 0} aria-label={t("common.moveUp")} title={t("common.moveUp")} onClick={() => store.edit((d) => d.moveItem(fieldsPath, f.index, f.index - 1))} />
          <Button size="small" icon={<ArrowDown16Regular />} disabled={last} aria-label={t("common.moveDown")} title={t("common.moveDown")} onClick={() => store.edit((d) => d.moveItem(fieldsPath, f.index, f.index + 1))} />
          <Button size="small" icon={<Delete16Regular />} aria-label={t("experience.field.delete")} title={t("experience.field.delete")} disabled={page.fields.length <= 1} onClick={() => store.edit((d) => d.removeItem(fieldsPath, f.index))} />
        </div>
      </div>
      <Grid>
        <TextField path={[...base, "label"]} label={t("experience.field.label")} />
        <TextField path={[...base, "id"]} label={t("experience.field.id")} ltr required />
        <SelectField path={[...base, "type"]} label={t("experience.field.type")} emptyLabel={t("experience.type.text")} options={FIELD_TYPES.map((x) => ({ value: x, label: t(`experience.type.${x}`) }))} />
      </Grid>
      <Checkbox label={t("experience.field.required")} checked={f.required} onChange={(_, d) => store.setField([...base, "required"], d.checked ? true : "", { removeWhenEmpty: true })} />
      {f.type === "choice" && <OptionsField path={[...base, "options"]} value={f.options} label={t("experience.field.options")} />}
      {f.type === "checkbox" ? (
        <Checkbox label={t("experience.field.checked")} checked={f.defaultValue === true} onChange={(_, d) => store.setField([...base, "default"], d.checked ? true : "", { removeWhenEmpty: true })} />
      ) : (
        f.type !== "password" && <TextField path={[...base, "default"]} label={t("experience.field.default")} />
      )}
      {numeric && (
        <Grid>
          <TextField path={[...base, "min"]} label={t("experience.field.min")} />
          <TextField path={[...base, "max"]} label={t("experience.field.max")} />
        </Grid>
      )}
    </Card>
  );
}

/** Edits one custom page from `pages:`: title, text, condition, and its fields. */
export function PageEditor({ page, pages, count, onMove, onDelete }: { page: CustomPage; pages: CustomPage[]; count: number; onMove: (to: number) => void; onDelete: () => void }) {
  const t = useT();
  const store = useStore();
  const styles = useStyles();
  const base: (string | number)[] = ["pages", page.index];
  return (
    <Section title={t("experience.settings")}>
      <div className={styles.actions}>
        <Button icon={<ArrowUp16Regular />} disabled={page.index === 0} onClick={() => onMove(page.index - 1)}>{t("experience.movePageUp")}</Button>
        <Button icon={<ArrowDown16Regular />} disabled={page.index >= count - 1} onClick={() => onMove(page.index + 1)}>{t("experience.movePageDown")}</Button>
        <Button icon={<Delete16Regular />} onClick={onDelete}>{t("experience.deletePage")}</Button>
      </div>
      <Grid>
        <TextField path={[...base, "title"]} label={t("experience.page.title")} required />
        <TextField path={[...base, "description"]} label={t("experience.page.description")} />
      </Grid>
      <h4 style={{ margin: 0 }}>{t("experience.fields")}</h4>
      <ul className={styles.fields} aria-label={t("experience.fields")}>
        {page.fields.map((f) => (
          <li key={f.index}>
            <FieldCard page={page} f={f} last={f.index >= page.fields.length - 1} />
          </li>
        ))}
      </ul>
      <div>
        <Button icon={<Add16Regular />} onClick={() => store.edit((d) => d.insertItem([...base, "fields"], { id: uniqueFieldId(pages), label: t("experience.newField"), type: "text" }))}>
          {t("experience.addField")}
        </Button>
      </div>
      <Advanced>
        <Grid>
          <TextField path={[...base, "id"]} label={t("experience.page.id")} ltr required />
          <TextField path={[...base, "when"]} label={t("experience.page.when")} ltr />
        </Grid>
        {page.fields.map((f) => (
          <Grid key={f.index}>
            <TextField path={[...base, "fields", f.index, "hint"]} label={t("experience.field.hintFor", { field: f.id || String(f.index + 1) })} />
            <TextField path={[...base, "fields", f.index, "when"]} label={t("experience.field.whenFor", { field: f.id || String(f.index + 1) })} ltr />
            {f.type !== "password" && f.type !== "checkbox" && f.type !== "choice" && <TextField path={[...base, "fields", f.index, "pattern"]} label={t("experience.field.patternFor", { field: f.id || String(f.index + 1) })} ltr />}
          </Grid>
        ))}
      </Advanced>
    </Section>
  );
}
