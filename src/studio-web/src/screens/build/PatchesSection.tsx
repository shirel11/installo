import { Button } from "@fluentui/react-components";
import { Advanced, Grid, Only, Section } from "../../components/layout";
import { SelectField, TextField } from "../../components/fields";
import type { PathSegment } from "../../doc/yamlDoc";
import { useStore, useStudio, useT } from "../../state/context";
import { newGuid } from "../guid";
import { BoolField, GuidField, ListSection, ListTextField, MapEditor, NumberField, isObj, text, useSystemStyles } from "../system/parts";

const ROOTS = ["HKLM", "HKCU", "HKCR", "HKU", "HKMU"].map((x) => ({ value: x, label: x }));
const CLASSIFICATIONS = ["Hotfix", "Security Update", "Critical Update", "Service Pack", "Update Rollup"].map((x) => ({ value: x, label: x }));
const PROPERTY_NAME = /^[A-Za-z_][A-Za-z0-9_.]*$/;

/** A note shown on the patch and transforms sections of a YAML that builds a merge module (they are not allowed there). */
function ModuleConflict() {
  const t = useT();
  const sys = useSystemStyles();
  const { doc } = useStudio();
  return doc.has(["module"]) ? <p className={sys.warn} role="status">{t("pt.moduleConflict")}</p> : null;
}

/** `patch`: one .msp from the earlier MSIs (baselines) to the MSI this YAML builds. */
function PatchSection() {
  const t = useT();
  const store = useStore();
  const { doc } = useStudio();
  const sys = useSystemStyles();
  const on = isObj(doc.get(["patch"]));
  return (
    <Section title={t("pt.section")} description={t("pt.sectionText")}>
      <ModuleConflict />
      {!on ? (
        <>
          <p className={sys.note}>{t("pt.empty")}</p>
          <div>
            <Button onClick={() => store.edit((d) => d.set(["patch"], { baselines: [] }))}>{t("pt.add")}</Button>
          </div>
        </>
      ) : (
        <>
          <ListTextField path={["patch", "baselines"]} label={t("pt.baselines")} helpKey="help.patch.baselines" hint={t("pt.baselinesHint")} ltr alwaysList required placeholder="releases/Acme-1.4.0-x64.msi" />
          <Grid>
            <TextField path={["patch", "output"]} label={t("pt.output")} helpKey="help.patch.output" ltr placeholder="out/Acme-1.4.2.msp" />
            <SelectField path={["patch", "classification"]} label={t("pt.classification")} helpKey="help.patch.classification" emptyLabel={t("pt.classUpdate")} options={CLASSIFICATIONS} />
            <TextField path={["patch", "displayName"]} label={t("pt.displayName")} helpKey="help.patch.displayName" />
          </Grid>
          <BoolField path={["patch", "supersede"]} label={t("pt.supersede")} helpKey="help.patch.supersede" defaultValue />
          <Advanced>
            <Grid>
              <TextField path={["patch", "family"]} label={t("pt.family")} helpKey="help.patch.family" ltr placeholder="InstalloPatch" />
              <TextField path={["patch", "sequence"]} label={t("pt.sequence")} helpKey="help.patch.sequence" ltr placeholder="1.4.2" />
              <TextField path={["patch", "moreInfoUrl"]} label={t("pt.moreInfoUrl")} helpKey="help.patch.moreInfoUrl" ltr type="url" />
            </Grid>
            <TextField path={["patch", "description"]} label={t("pt.description")} helpKey="help.patch.description" multiline />
            <BoolField path={["patch", "allowRemoval"]} label={t("pt.allowRemoval")} helpKey="help.patch.allowRemoval" defaultValue />
            <BoolField path={["patch", "alignProductCode"]} label={t("pt.alignProductCode")} helpKey="help.patch.alignProductCode" />
          </Advanced>
          <div>
            <Button onClick={() => store.edit((d) => d.remove(["patch"]))}>{t("pt.remove")}</Button>
          </div>
        </>
      )}
    </Section>
  );
}

/** Registry values a transform sets or removes. */
function RegistryChanges({ base, kind }: { base: PathSegment[]; kind: "set" | "remove" }) {
  const t = useT();
  const path = [...base, "registry", kind];
  return (
    <ListSection
      inline
      section={kind}
      path={path}
      title={t(kind === "set" ? "tr.regSet" : "tr.regRemove")}
      emptyText={t(kind === "set" ? "tr.regSetEmpty" : "tr.regRemoveEmpty")}
      addLabel={t(kind === "set" ? "tr.regSetAdd" : "tr.regRemoveAdd")}
      newItem={() => ({ root: "HKLM", key: "" })}
      cardTitle={(it, n) => (text(it.key) ? `${text(it.root)}\\${text(it.key)}${text(it.name) ? ` (${text(it.name)})` : ""}` : t("tr.regCard", { n: n + 1 }))}
      removeLabel={(name) => t("system.remove", { name })}
    >
      {(_, n) => (
        <Grid>
          <SelectField path={[...path, n, "root"]} label={t("tr.regRoot")} helpKey="help.transforms.registry.root" required options={ROOTS} />
          <TextField path={[...path, n, "key"]} label={t("tr.regKey")} helpKey="help.transforms.registry.key" ltr required placeholder="Software\Acme\App" />
          <TextField path={[...path, n, "name"]} label={t("tr.regName")} helpKey="help.transforms.registry.name" hint={kind === "remove" ? t("tr.regNameRemoveHint") : undefined} ltr />
          {kind === "set" && <TextField path={[...path, n, "value"]} label={t("tr.regValue")} helpKey="help.transforms.registry.value" ltr />}
        </Grid>
      )}
    </ListSection>
  );
}

/** `transforms`: one .mst per entry, written next to the MSI, for administrators who customize the package. */
function TransformsSection() {
  const t = useT();
  return (
    <ListSection
      section="transforms"
      title={t("tr.section")}
      note={t("tr.note")}
      emptyText={t("tr.empty")}
      addLabel={t("tr.add")}
      newItem={() => ({ name: "" })}
      cardTitle={(it, i) => (text(it.name) ? `${text(it.name)}.mst` : t("tr.card", { n: i + 1 }))}
      summary={(it) => (it.appliesTo ? t("tr.sumAppliesTo", { value: text(it.appliesTo) }) : undefined)}
      removeLabel={(name) => t("system.remove", { name })}
    >
      {(_, i) => {
        const base: PathSegment[] = ["transforms", i];
        return (
          <>
            <ModuleConflict />
            <Grid>
              <TextField path={[...base, "name"]} label={t("tr.name")} helpKey="help.transforms.name" hint={t("tr.nameHint")} ltr required placeholder="corp" />
              <SelectField
                path={[...base, "appliesTo"]}
                label={t("tr.appliesTo")}
                helpKey="help.transforms.appliesTo"
                emptyLabel={t("tr.appliesExact")}
                options={[
                  { value: "family", label: t("tr.appliesFamily") },
                  { value: "any", label: t("tr.appliesAny") },
                ]}
              />
            </Grid>
            <strong>{t("tr.properties")}</strong>
            <MapEditor
              path={[...base, "properties"]}
              listLabel={t("tr.properties")}
              emptyText={t("tr.propertiesEmpty")}
              addLabel={t("tr.propertyAdd")}
              newName="PROPERTY"
              nameLabel={t("tr.propertyName")}
              valueLabel={t("tr.propertyValue")}
              nameHelp="help.transforms.properties"
              valueHelp="help.transforms.properties.value"
              namePattern={PROPERTY_NAME}
              nameInvalid={t("tr.propertyInvalid")}
              rowLabel={(name) => name}
              removeLabel={(name) => t("system.remove", { name })}
            />
            <strong>{t("tr.features")}</strong>
            <MapEditor
              path={[...base, "features"]}
              listLabel={t("tr.features")}
              emptyText={t("tr.featuresEmpty")}
              addLabel={t("tr.featureAdd")}
              newName="Feature"
              nameLabel={t("tr.featureId")}
              valueLabel={t("tr.featureState")}
              nameHelp="help.transforms.features"
              valueHelp="help.transforms.features.value"
              rowLabel={(name) => name}
              removeLabel={(name) => t("system.remove", { name })}
            />
            <RegistryChanges base={base} kind="set" />
            <RegistryChanges base={base} kind="remove" />
            <Grid>
              <ListTextField path={[...base, "shortcuts", "remove"]} label={t("tr.shortcutsRemove")} helpKey="help.transforms.shortcuts.remove" hint={t("tr.listHint")} alwaysList />
              <ListTextField path={[...base, "files", "disable"]} label={t("tr.filesDisable")} helpKey="help.transforms.files.disable" hint={t("tr.listHint")} ltr alwaysList placeholder="bin\helper.exe" />
            </Grid>
          </>
        );
      }}
    </ListSection>
  );
}

/** A module this one depends on or excludes: an id with its GUID suffix, an optional language, and the lowest version (a dependency) or a version range (an exclusion). */
function ModuleRefs({ kind }: { kind: "dependencies" | "exclusions" }) {
  const t = useT();
  const path: PathSegment[] = ["module", kind];
  return (
    <ListSection
      inline
      section={kind}
      path={path}
      title={t(kind === "dependencies" ? "mod.dependencies" : "mod.exclusions")}
      emptyText={t(kind === "dependencies" ? "mod.dependenciesEmpty" : "mod.exclusionsEmpty")}
      addLabel={t(kind === "dependencies" ? "mod.dependencyAdd" : "mod.exclusionAdd")}
      newItem={() => ({ id: "" })}
      cardTitle={(it, n) => text(it.id) || t("mod.refCard", { n: n + 1 })}
      removeLabel={(name) => t("system.remove", { name })}
    >
      {(_, n) => (
        <Grid>
          <TextField path={[...path, n, "id"]} label={t("mod.refId")} helpKey="help.module.refs.id" ltr required placeholder="Runtime.6F1E3D2A_1B2C_4D5E_8F90_A1B2C3D4E5F6" />
          <NumberField path={[...path, n, "language"]} label={t("mod.language")} helpKey="help.module.refs.language" min={0} max={65535} invalidText={t("mod.languageInvalid")} />
          <TextField path={[...path, n, kind === "dependencies" ? "version" : "minVersion"]} label={t("mod.minVersion")} helpKey="help.module.refs.minVersion" ltr placeholder="1.0.0" />
          {kind === "exclusions" && <TextField path={[...path, n, "maxVersion"]} label={t("mod.maxVersion")} helpKey="help.module.refs.maxVersion" ltr />}
        </Grid>
      )}
    </ListSection>
  );
}

/** `module`: this YAML builds a merge module (.msm) instead of a product MSI. */
function ModuleSection() {
  const t = useT();
  const store = useStore();
  const { doc } = useStudio();
  const sys = useSystemStyles();
  const on = isObj(doc.get(["module"]));
  const start = () =>
    store.edit((d) => {
      const product = d.get(["product"]);
      const manufacturer = isObj(product) ? text(product.manufacturer) : "";
      return d.set(["module"], { id: "", guid: newGuid(), version: "1.0.0", manufacturer });
    });
  return (
    <Section title={t("mod.section")} description={t("mod.sectionText")}>
      {!on ? (
        <div>
          <Button onClick={start}>{t("mod.add")}</Button>
        </div>
      ) : (
        <>
          <p className={sys.warn} role="status">{t("mod.notice")}</p>
          <Grid>
            <TextField path={["module", "id"]} label={t("mod.id")} helpKey="help.module.id" ltr required placeholder="AcmeRuntime" refType={null} />
            <GuidField path={["module", "guid"]} label={t("mod.guid")} helpKey="help.module.guid" required />
            <TextField path={["module", "version"]} label={t("mod.version")} helpKey="help.module.version" ltr required placeholder="1.0.0" />
            <TextField path={["module", "manufacturer"]} label={t("mod.manufacturer")} helpKey="help.module.manufacturer" required />
          </Grid>
          <TextField path={["module", "description"]} label={t("mod.description")} helpKey="help.module.description" />
          <Advanced>
            <Grid>
              <NumberField path={["module", "language"]} label={t("mod.language")} helpKey="help.module.language" hint={t("mod.languageHint")} min={0} max={65535} invalidText={t("mod.languageInvalid")} />
            </Grid>
            <ModuleRefs kind="dependencies" />
            <ModuleRefs kind="exclusions" />
          </Advanced>
          <div>
            <Button onClick={() => store.edit((d) => d.remove(["module"]))}>{t("mod.remove")}</Button>
          </div>
        </>
      )}
    </Section>
  );
}

/** The patch, the transforms and the merge module sections of the "Patches, transforms and modules" page. */
export function PatchesSections() {
  const t = useT();
  const { doc } = useStudio();
  // An advanced page: on a screen that shows every section they appear with Advanced on, or when the file has them.
  return (
    <Advanced title={t("nav.patches")} forceOpen={["patch", "transforms", "module"].some((k) => doc.has([k]))}>
      <Only keys={["patch"]}><PatchSection /></Only>
      <Only keys={["transforms"]}><TransformsSection /></Only>
      <Only keys={["module"]}><ModuleSection /></Only>
    </Advanced>
  );
}
