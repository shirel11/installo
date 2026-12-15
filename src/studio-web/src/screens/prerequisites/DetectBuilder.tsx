import { Button, Field, Select, makeStyles, tokens } from "@fluentui/react-components";
import { Add16Regular, Delete16Regular } from "@fluentui/react-icons";
import { Grid } from "../../components/layout";
import { ItemCard } from "../../components/ItemCard";
import { SelectField, TextField } from "../../components/fields";
import type { PathSegment } from "../../doc/yamlDoc";
import type { StringKey } from "../../i18n";
import { useStore, useStudio, useT } from "../../state/context";
import { space, typeScale } from "../../theme/tokens";
import { isObj } from "../system/parts";

const useStyles = makeStyles({
  root: { display: "flex", flexDirection: "column", gap: space.s3 },
  head: { display: "flex", alignItems: "center", gap: space.s3, flexWrap: "wrap" },
  title: { ...typeScale.bodyStrong },
  hint: { margin: 0, color: tokens.colorNeutralForeground2, ...typeScale.body },
  kind: { maxWidth: "280px" },
});

type Kind = "registry" | "file" | "msiProduct" | "service" | "driver";
interface FieldDef {
  key: string;
  label: StringKey;
  placeholder?: string;
}

const KINDS: Array<{ kind: Kind; label: StringKey; fields: FieldDef[]; initial: Record<string, unknown> }> = [
  { kind: "registry", label: "detect.kind.registry", initial: { key: "" }, fields: [{ key: "key", label: "detect.registry.key", placeholder: "HKLM\\SOFTWARE\\Contoso\\Runtime" }, { key: "value", label: "detect.registry.value" }, { key: "equals", label: "detect.registry.equals" }, { key: "minVersion", label: "detect.minVersion", placeholder: "2.1.0" }] },
  { kind: "file", label: "detect.kind.file", initial: { path: "" }, fields: [{ key: "path", label: "detect.file.path", placeholder: "[ProgramFilesFolder]Contoso\\tool.exe" }, { key: "minVersion", label: "detect.minVersion", placeholder: "2.1.0" }] },
  { kind: "msiProduct", label: "detect.kind.product", initial: {}, fields: [{ key: "upgradeCode", label: "detect.product.upgradeCode", placeholder: "{00000000-0000-0000-0000-000000000000}" }, { key: "productCode", label: "detect.product.productCode" }, { key: "minVersion", label: "detect.minVersion", placeholder: "2.1.0" }] },
  { kind: "service", label: "detect.kind.service", initial: { name: "" }, fields: [{ key: "name", label: "detect.service.name" }] },
  { kind: "driver", label: "detect.kind.driver", initial: { inf: "" }, fields: [{ key: "inf", label: "detect.driver.inf" }, { key: "minVersion", label: "detect.minVersion" }] },
];

type Mode = "all" | "any";
interface Shape {
  mode: Mode;
  /** How it is written: a plain list, `{ all }` or `{ any }`. */
  form: "array" | "all" | "any";
  rules: Array<Record<string, unknown>>;
  /** Both `all` and `any` are present: edit it in the YAML. */
  mixed: boolean;
  /** Path of the list of rules. */
  listPath: PathSegment[];
}

function readShape(v: unknown, path: PathSegment[]): Shape {
  const rules = (x: unknown) => (Array.isArray(x) ? x.filter(isObj) : []);
  if (Array.isArray(v)) return { mode: "all", form: "array", rules: rules(v), mixed: false, listPath: path };
  if (isObj(v)) {
    const hasAll = Array.isArray(v.all);
    const hasAny = Array.isArray(v.any);
    if (hasAny && !hasAll) return { mode: "any", form: "any", rules: rules(v.any), mixed: false, listPath: [...path, "any"] };
    return { mode: "all", form: "all", rules: rules(v.all), mixed: hasAll && hasAny, listPath: [...path, "all"] };
  }
  return { mode: "all", form: "array", rules: [], mixed: false, listPath: path };
}

const kindOf = (rule: Record<string, unknown>): Kind | undefined => KINDS.find((k) => k.kind in rule)?.kind;

/** The rule builder of a custom prerequisite: checks on the registry, a file, an installed product, a service or a driver. */
export function DetectBuilder({ path }: { path: PathSegment[] }) {
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const { doc } = useStudio();
  const shape = readShape(doc.get(path), path);

  const write = (mode: Mode, form: Shape["form"], rules: Array<Record<string, unknown>>) =>
    store.edit((d) => {
      const value = rules.length === 0 ? undefined : mode === "any" ? { any: rules } : form === "all" ? { all: rules } : rules;
      if (value === undefined) return d.has(path) ? d.remove(path, false) : [];
      return d.has(path) ? d.replace(path, value) : d.set(path, value);
    });

  const add = () => {
    const rule = { file: { path: "" } };
    if (shape.rules.length === 0) return write(shape.mode, shape.form, [rule]);
    store.edit((d) => d.insertItem(shape.listPath, rule));
  };
  const changeKind = (i: number, kind: Kind) => store.edit((d) => d.replace([...shape.listPath, i], { [kind]: KINDS.find((k) => k.kind === kind)!.initial }));

  return (
    <div className={styles.root} role="group" aria-label={t("detect.title")} data-path={[...path].join(".")}>
      <div className={styles.head}>
        <span className={styles.title}>{t("detect.title")}</span>
        {shape.rules.length > 1 && !shape.mixed && (
          <Field label={t("detect.mode")} orientation="horizontal">
            <Select value={shape.mode} onChange={(_, d) => write(d.value as Mode, shape.form, shape.rules)}>
              <option value="all">{t("detect.modeAll")}</option>
              <option value="any">{t("detect.modeAny")}</option>
            </Select>
          </Field>
        )}
      </div>
      <p className={styles.hint}>{shape.rules.length === 0 ? t("detect.empty") : t("detect.hint")}</p>
      {shape.mixed && <p className={styles.hint}>{t("detect.mixed")}</p>}
      {shape.rules.map((rule, i) => {
        const kind = kindOf(rule);
        const def = KINDS.find((k) => k.kind === kind);
        const base: PathSegment[] = [...shape.listPath, i];
        return (
          <ItemCard
            key={i}
            nested
            collapsible={false}
            title={def ? t(def.label) : t("detect.kind.other")}
            actions={[{ id: "remove", label: t("detect.remove", { n: i + 1 }), icon: <Delete16Regular />, onClick: () => store.edit((d) => d.removeItem(shape.listPath, i)) }]}
          >
            {def ? (
              <>
                <div className={styles.kind}>
                  <Field label={t("detect.kind")}>
                    <Select value={def.kind} onChange={(_, d) => changeKind(i, d.value as Kind)}>
                      {KINDS.map((k) => (
                        <option key={k.kind} value={k.kind}>
                          {t(k.label)}
                        </option>
                      ))}
                    </Select>
                  </Field>
                </div>
                <Grid>
                  {def.fields.map((f) => (
                    <TextField key={f.key} path={[...base, def.kind, f.key]} label={t(f.label)} ltr placeholder={f.placeholder} required={def.kind !== "msiProduct" && f === def.fields[0]} />
                  ))}
                  {def.kind === "service" && (
                    <SelectField
                      path={[...base, "service", "state"]}
                      label={t("detect.service.state")}
                      options={[{ value: "exists", label: t("detect.service.exists") }, { value: "running", label: t("detect.service.running") }]}
                      emptyLabel={t("detect.service.exists")}
                    />
                  )}
                </Grid>
              </>
            ) : (
              <p className={styles.hint}>{t("detect.unknownRule")}</p>
            )}
          </ItemCard>
        );
      })}
      <div>
        <Button icon={<Add16Regular />} onClick={add}>{t("detect.add")}</Button>
      </div>
    </div>
  );
}
