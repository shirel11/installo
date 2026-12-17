// The recipe "Copy a folder the user chose": a small form that adds the folder question, its checks and the copy step as one edit.
import { Button, Field, Input, Select, makeStyles, tokens } from "@fluentui/react-components";
import { useMemo, useState } from "react";
import { ValueInput } from "../../components/ValueInput";
import { TokenListInput } from "../../components/TokenList";
import { useStore, useStudio, useT } from "../../state/context";
import { space, typeScale } from "../../theme/tokens";
import { readPages } from "../experience/flow";
import { folderChoices, useSeedT, type StepsData } from "./data";
import { copyRecipe, propertyFree, usedProperties, type RecipeResult } from "./edits";
import { suggestPropertyName } from "./model";

const useStyles = makeStyles({
  panel: { display: "flex", flexDirection: "column", gap: space.s4, padding: space.s4, borderRadius: tokens.borderRadiusMedium, border: `1px solid ${tokens.colorNeutralStroke2}`, backgroundColor: tokens.colorNeutralBackground1, minWidth: 0 },
  title: { margin: 0, ...typeScale.subtitle },
  intro: { margin: 0, ...typeScale.body, color: tokens.colorNeutralForeground2, maxWidth: "70ch" },
  grid: { display: "grid", gridTemplateColumns: "repeat(auto-fit, minmax(260px, 1fr))", gap: space.s4 },
  actions: { display: "flex", gap: space.s2, flexWrap: "wrap" },
  note: { margin: 0, ...typeScale.caption, color: tokens.colorNeutralForeground2 },
});

const NEW = "~new";
const PROPERTY = /^[A-Z_][A-Z0-9_]*$/;

export interface RecipePanelProps {
  data: StepsData;
  onDone: (result: RecipeResult) => void;
  onCancel: () => void;
}

export function RecipePanel({ data, onDone, onCancel }: RecipePanelProps) {
  const t = useT();
  const seedT = useSeedT();
  const store = useStore();
  const styles = useStyles();
  const { project } = useStudio();
  const raw = project.raw;
  const pathFields = data.fields.filter((f) => f.type === "path");
  const pages = useMemo(() => readPages(raw), [raw]);

  const [fieldKey, setFieldKey] = useState(pathFields[0]?.id ?? NEW);
  const [label, setLabel] = useState(() => seedT("steps.seed.label"));
  const [property, setProperty] = useState(() => suggestPropertyName(seedT("steps.seed.label"), usedProperties(raw)));
  const [propertyEdited, setPropertyEdited] = useState(false);
  const [pageId, setPageId] = useState(pages[0]?.id ?? NEW);
  const [pageTitle, setPageTitle] = useState(() => seedT("steps.seed.pageTitle"));
  const [contains, setContains] = useState<string[]>([]);
  const [to, setTo] = useState("[INSTALLDIR]");
  const creating = fieldKey === NEW;

  const onLabel = (value: string) => {
    setLabel(value);
    // The name follows the question until the author types one of their own.
    if (!propertyEdited) setProperty(suggestPropertyName(value, usedProperties(raw)));
  };
  const propertyProblem = !creating ? undefined : !PROPERTY.test(property) ? t("steps.recipe.propertyBad") : !propertyFree(raw, property) ? t("steps.recipe.propertyTaken") : undefined;
  const valid = (!creating || (propertyProblem === undefined && label.trim() !== "")) && to.trim() !== "";

  const add = () => {
    if (!valid) return;
    const field = creating ? undefined : pathFields.find((f) => f.id === fieldKey);
    const { builder, result } = copyRecipe(
      {
        field,
        label: label.trim(),
        property,
        pageId: pageId === NEW ? undefined : pageId,
        pageTitle: pageTitle.trim() || seedT("steps.seed.pageTitle"),
        contains,
        to: to.trim(),
        messages: { missing: seedT("steps.seed.recipeMissing"), notRight: seedT("steps.seed.recipeNotRight"), status: seedT("steps.seed.status") },
      },
      raw,
    );
    store.edit(builder);
    store.notify("info", t("steps.recipe.done"));
    onDone(result);
  };

  const choices = folderChoices(data.fields, t);
  return (
    <div className={styles.panel} role="group" aria-label={t("steps.recipe.title")} data-recipe="">
      <h3 className={styles.title}>{t("steps.recipe.title")}</h3>
      <p className={styles.intro}>{t("steps.recipe.intro")}</p>
      <div className={styles.grid}>
        <Field label={t("steps.recipe.field")}>
          <Select value={fieldKey} onChange={(_, d) => setFieldKey(d.value)}>
            {pathFields.map((f) => (
              <option key={f.id} value={f.id}>
                {t("steps.recipe.field.option", { name: f.label || f.id, page: f.pageTitle })}
              </option>
            ))}
            <option value={NEW}>{t("steps.recipe.field.new")}</option>
          </Select>
        </Field>
        {creating && (
          <Field label={t("steps.recipe.label")} hint={t("steps.recipe.labelHint")} required>
            <Input value={label} onChange={(_, d) => onLabel(d.value)} />
          </Field>
        )}
        {creating && (
          <Field label={t("steps.recipe.property")} hint={t("steps.recipe.propertyHint")} validationState={propertyProblem ? "error" : "none"} validationMessage={propertyProblem} required>
            <Input
              dir="ltr"
              value={property}
              onChange={(_, d) => {
                setPropertyEdited(true);
                setProperty(d.value.toUpperCase());
              }}
            />
          </Field>
        )}
        {creating && (
          <Field label={t("steps.recipe.page")}>
            <Select value={pageId} onChange={(_, d) => setPageId(d.value)}>
              {pages.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.title && !p.title.includes("${") ? p.title : p.id}
                </option>
              ))}
              <option value={NEW}>{t("steps.recipe.page.new")}</option>
            </Select>
          </Field>
        )}
        {creating && pageId === NEW && (
          <Field label={t("steps.recipe.pageTitle")} hint={t("steps.recipe.newInstallOnly")}>
            <Input value={pageTitle} onChange={(_, d) => setPageTitle(d.value)} />
          </Field>
        )}
      </div>
      <div className={styles.grid}>
        <TokenListInput label={t("steps.recipe.contains")} hint={t("steps.recipe.containsHint")} placeholder={"bin\\Tool.exe"} values={contains} onChange={setContains} />
        <Field label={t("steps.recipe.to")} required>
          <ValueInput value={to} onChange={setTo} label={t("steps.recipe.to")} type="path" ltr choices={choices} installedFiles={false} />
        </Field>
      </div>
      <div className={styles.actions}>
        <Button appearance="primary" size="small" disabled={!valid} onClick={add} data-recipe-add="">
          {t("steps.recipe.add")}
        </Button>
        <Button appearance="outline" size="small" onClick={onCancel}>
          {t("steps.recipe.cancel")}
        </Button>
      </div>
    </div>
  );
}
