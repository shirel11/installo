import { Button, Checkbox, Input, makeStyles, tokens } from "@fluentui/react-components";
import { Advanced, Grid } from "../../components/layout";
import { FieldShell, HelpButton, SelectField, TextField, pathKey } from "../../components/fields";
import { composeEdits, type PathSegment, type TextEdit, type YamlDoc } from "../../doc/yamlDoc";
import type { StringKey } from "../../i18n";
import { useStore, useStudio, useT } from "../../state/context";
import { ListSection, ListTextField, NumberField, isObj, text, useCommitDraft, useSystemStyles } from "./parts";

const useStyles = makeStyles({
  box: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalM },
  row: { display: "flex", alignItems: "center", gap: tokens.spacingHorizontalXS },
  mono: { fontFamily: "var(--installo-font-mono, Consolas, monospace)" },
});

/** Turns the scalar at `path` into a block mapping. A plain `replace` would write a one line flow mapping, where a comma in a value (a publisher name) would split it. */
const asMapping = (d: YamlDoc, path: PathSegment[], value: Record<string, unknown>): TextEdit[] =>
  composeEdits(d.text, [(x) => x.remove(path, false), (x) => x.set(path, value)]);

const CAPABILITY = /^[A-Za-z][A-Za-z0-9]*$/;

/** A yes/no choice whose "yes" can also be a mapping with details (msix: true, or msix: { publisher: ... }). */
function ToggleRow({ path, label, helpKey, checked, onChange }: { path: readonly PathSegment[]; label: string; helpKey: StringKey; checked: boolean; onChange: (on: boolean) => void }) {
  const store = useStore();
  const styles = useStyles();
  return (
    <div className={styles.row} data-path={pathKey(path)} onFocus={() => store.setActivePath([...path])}>
      <Checkbox label={label} checked={checked} onChange={(_, d) => onChange(d.checked === true)} />
      <HelpButton path={path} helpKey={helpKey} label={label} />
    </div>
  );
}

/** The MSIX output: off, on with the defaults (true), or on with a publisher and the other details. */
export function MsixOutput({ bare }: { bare?: boolean } = {}) {
  const t = useT();
  const store = useStore();
  const { doc } = useStudio();
  const styles = useStyles();
  const sys = useSystemStyles();
  const v = doc.get(["outputs", "msix"]);
  const details = isObj(v);
  const on = v === true || details;
  const manufacturer = text(doc.get(["product", "manufacturer"]));
  return (
    <div className={styles.box}>
      {!bare && (
        <ToggleRow
          path={["outputs", "msix"]}
          label={t("out.msix")}
          helpKey="help.outputs.msix"
          checked={on}
          onChange={(next) => store.edit((d) => (next ? d.set(["outputs", "msix"], true) : d.has(["outputs", "msix"]) ? d.remove(["outputs", "msix"]) : []))}
        />
      )}
      {on && <p className={sys.note}>{t("out.msixNote")}</p>}
      {on && !details && (
        <>
          <p className={sys.warn} role="status">{t("out.msixDefaults", { name: manufacturer || "?" })}</p>
          <div>
            <Button onClick={() => store.edit((d) => asMapping(d, ["outputs", "msix"], { publisher: `CN=${manufacturer}` }))}>{t("out.msixCustomize")}</Button>
          </div>
        </>
      )}
      {details && (
        <>
          <Grid>
            <TextField path={["outputs", "msix", "publisher"]} label={t("out.msixPublisher")} helpKey="help.outputs.msix.publisher" hint={t("out.msixPublisherHint")} ltr required placeholder="CN=Acme Ltd, O=Acme Ltd, C=US" />
          </Grid>
          <Advanced forceOpen={["layout", "bundle", "appInstaller"].some((k) => v[k] !== undefined)}>
            <Grid>
              <TextField path={["outputs", "msix", "identityName"]} label={t("out.msixIdentity")} helpKey="help.outputs.msix.identityName" ltr placeholder="Acme.Agent" />
              <TextField path={["outputs", "msix", "publisherDisplayName"]} label={t("out.msixPublisherName")} helpKey="help.outputs.msix.publisherDisplayName" />
              <TextField path={["outputs", "msix", "minVersion"]} label={t("out.msixMinVersion")} helpKey="help.outputs.msix.minVersion" ltr placeholder="10.0.17763.0" />
              <ListTextField
                path={["outputs", "msix", "capabilities"]}
                label={t("out.msixCapabilities")}
                helpKey="help.outputs.msix.capabilities"
                hint={t("out.msixCapabilitiesHint")}
                ltr
                alwaysList
                placeholder="runFullTrust, internetClient"
                validate={(items) => {
                  const bad = items.find((x) => !CAPABILITY.test(x));
                  return bad ? t("out.msixCapabilityInvalid", { name: bad }) : undefined;
                }}
              />
              <SelectField
                path={["outputs", "msix", "layout"]}
                label={t("out.msixLayout")}
                helpKey="help.outputs.msix.layout"
                emptyLabel={t("out.msixLayoutVfs")}
                options={[{ value: "root", label: t("out.msixLayoutRoot") }]}
              />
              <ListTextField path={["outputs", "msix", "bundle"]} label={t("out.msixBundle")} helpKey="help.outputs.msix.bundle" hint={t("out.msixBundleHint")} ltr alwaysList placeholder="../arm64/Acme-arm64.msix" />
            </Grid>
            <strong>{t("out.msixAppInstaller")}</strong>
            <p className={sys.note}>{t("out.msixAppInstallerNote")}</p>
            <Grid>
              <TextField path={["outputs", "msix", "appInstaller", "uri"]} label={t("out.msixAppInstallerUri")} helpKey="help.outputs.msix.appInstaller.uri" ltr placeholder="https://example.com/acme/Acme.appinstaller" />
              <TextField path={["outputs", "msix", "appInstaller", "packageUri"]} label={t("out.msixPackageUri")} helpKey="help.outputs.msix.appInstaller.packageUri" ltr placeholder="https://example.com/acme/Acme.msix" />
              <NumberField path={["outputs", "msix", "appInstaller", "hoursBetweenUpdateChecks"]} label={t("out.msixUpdateHours")} helpKey="help.outputs.msix.appInstaller.hoursBetweenUpdateChecks" hint={t("out.msixUpdateHoursHint")} min={0} max={255} invalidText={t("out.msixUpdateHoursInvalid")} />
            </Grid>
            <div>
              <Button onClick={() => store.edit((d) => d.replace(["outputs", "msix"], true))}>{t("out.msixDefaultsBtn")}</Button>
            </div>
          </Advanced>
        </>
      )}
    </div>
  );
}

/** "Also write the guide as a PDF": the guide key becomes a mapping with pdf: true. Hidden when the guide is off. */
export function GuidePdfOutput() {
  const t = useT();
  const store = useStore();
  const { doc } = useStudio();
  const sys = useSystemStyles();
  const guide = doc.get(["outputs", "guide"]);
  if (guide === false) return null;
  const on = isObj(guide) && guide.pdf === true;
  return (
    <>
      <ToggleRow
        path={["outputs", "guide", "pdf"]}
        label={t("out.guidePdf")}
        helpKey="help.outputs.guide.pdf"
        checked={on}
        onChange={(next) =>
          store.edit((d) => {
            if (next) return isObj(guide) ? d.set(["outputs", "guide", "pdf"], true) : d.has(["outputs", "guide"]) ? asMapping(d, ["outputs", "guide"], { pdf: true }) : d.set(["outputs", "guide"], { pdf: true });
            return isObj(guide) ? d.remove(["outputs", "guide"]) : [];
          })
        }
      />
      {on && <p className={sys.note}>{t("out.guidePdfNote")}</p>}
    </>
  );
}

/** The value of an enum choice: a whole number is written as a number (a DWORD), anything else as text. */
function EnumValueField({ path, label }: { path: readonly PathSegment[]; label: string }) {
  const t = useT();
  const store = useStore();
  const { doc } = useStudio();
  const styles = useStyles();
  const v = doc.get(path);
  const external = typeof v === "number" || typeof v === "string" ? String(v) : "";
  const d = useCommitDraft(external, (value) => {
    const s = value.trim();
    if (s === "") return store.edit((x) => (x.has(path) ? x.remove(path, false) : []));
    store.setField([...path], /^\d{1,15}$/.test(s) ? Number(s) : s);
  });
  return (
    <FieldShell path={path} label={label} helpKey="help.outputs.admx.policies.items.value" hint={t("admx.itemValueHint")} required>
      <Input className={styles.mono} dir="ltr" value={d.draft} onChange={(_, data) => d.onChange(data.value)} onBlur={d.onBlur} />
    </FieldShell>
  );
}

/** Group Policy templates: the policies of the application, with the choices of an enum policy. */
export function AdmxSection() {
  const t = useT();
  const { doc } = useStudio();
  const sys = useSystemStyles();
  return (
    <Advanced title={t("admx.section")} forceOpen={doc.has(["outputs", "admx"])}>
      <p className={sys.note}>{t("admx.note")}</p>
      <Grid>
        <TextField path={["outputs", "admx", "category"]} label={t("admx.category")} helpKey="help.outputs.admx.category" />
        <TextField path={["outputs", "admx", "key"]} label={t("admx.key")} helpKey="help.outputs.admx.key" hint={t("admx.keyHint")} ltr placeholder="Software\Policies\Acme\Agent" />
      </Grid>
      <ListSection
        inline
        section="policies"
        path={["outputs", "admx", "policies"]}
        title={t("admx.policies")}
        emptyText={t("admx.empty")}
        addLabel={t("admx.add")}
        newItem={() => ({ name: "", registry: "HKLM", value: "" })}
        cardTitle={(it, i) => text(it.displayName) || text(it.name) || t("admx.card", { n: i + 1 })}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(it, i) => {
          const base = ["outputs", "admx", "policies", i];
          const type = text(it.type) || "boolean";
          const min = typeof it.min === "number" ? it.min : undefined;
          const max = typeof it.max === "number" ? it.max : undefined;
          return (
            <>
              <Grid>
                <TextField path={[...base, "name"]} label={t("admx.name")} helpKey="help.outputs.admx.policies.name" ltr required placeholder="MaxItems" />
                <SelectField
                  path={[...base, "registry"]}
                  label={t("admx.registry")}
                  helpKey="help.outputs.admx.policies.registry"
                  required
                  options={[
                    { value: "HKLM", label: t("admx.regHklm") },
                    { value: "HKCU", label: t("admx.regHkcu") },
                    { value: "both", label: t("admx.regBoth") },
                  ]}
                />
                <TextField path={[...base, "value"]} label={t("admx.value")} helpKey="help.outputs.admx.policies.value" ltr required placeholder="MaxItems" />
                <SelectField
                  path={[...base, "type"]}
                  label={t("admx.type")}
                  helpKey="help.outputs.admx.policies.type"
                  emptyLabel={t("admx.typeBoolean")}
                  options={[
                    { value: "text", label: t("admx.typeText") },
                    { value: "number", label: t("admx.typeNumber") },
                    { value: "enum", label: t("admx.typeEnum") },
                  ]}
                />
              </Grid>
              <Grid>
                <TextField path={[...base, "displayName"]} label={t("admx.displayName")} helpKey="help.outputs.admx.policies.displayName" />
              </Grid>
              <TextField path={[...base, "explain"]} label={t("admx.explain")} helpKey="help.outputs.admx.policies.explain" multiline />
              {(type === "text" || type === "number") && (
                <Grid>
                  <TextField path={[...base, "default"]} label={t("admx.default")} helpKey="help.outputs.admx.policies.default" ltr />
                  {type === "number" && <NumberField path={[...base, "min"]} label={t("admx.min")} helpKey="help.outputs.admx.policies.min" min={0} max={4294967295} invalidText={t("admx.numberInvalid")} />}
                  {type === "number" && <NumberField path={[...base, "max"]} label={t("admx.max")} helpKey="help.outputs.admx.policies.max" min={0} max={4294967295} invalidText={t("admx.numberInvalid")} />}
                </Grid>
              )}
              {type === "number" && min !== undefined && max !== undefined && min > max && <p className={sys.warn} role="status">{t("admx.minMax")}</p>}
              {type === "enum" && (
                <ListSection
                  inline
                  section="items"
                  path={[...base, "items"]}
                  title={t("admx.items")}
                  emptyText={t("admx.itemsEmpty")}
                  addLabel={t("admx.itemAdd")}
                  newItem={() => ({ name: "", value: "" })}
                  cardTitle={(c, n) => text(c.name) || t("admx.itemCard", { n: n + 1 })}
                  removeLabel={(name) => t("system.remove", { name })}
                >
                  {(_, n) => (
                    <Grid>
                      <TextField path={[...base, "items", n, "name"]} label={t("admx.itemName")} helpKey="help.outputs.admx.policies.items.name" required />
                      <EnumValueField path={[...base, "items", n, "value"]} label={t("admx.itemValue")} />
                    </Grid>
                  )}
                </ListSection>
              )}
              <Advanced>
                <Grid>
                  <TextField path={[...base, "key"]} label={t("admx.policyKey")} helpKey="help.outputs.admx.policies.key" hint={t("admx.keyHint")} ltr />
                </Grid>
              </Advanced>
            </>
          );
        }}
      </ListSection>
    </Advanced>
  );
}
