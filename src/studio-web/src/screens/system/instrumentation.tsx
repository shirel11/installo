import { Advanced, Grid } from "../../components/layout";
import { TextField } from "../../components/fields";
import { useT } from "../../state/context";
import { BoolField, ListSection, MapEditor, NumberField, text, useItemsAt, useSystemStyles } from "./parts";

/** The keys that ETW manifests and performance counter manifests share. */
function ManifestFields({ base, kind }: { base: Array<string | number>; kind: "etw" | "perf" }) {
  const t = useT();
  return (
    <>
      <Grid>
        <TextField path={[...base, "manifest"]} label={t("ins.manifest")} helpKey={`help.instrumentation.${kind}.manifest` as const} hint={t("ins.manifestHint")} ltr required placeholder="Acme.Events.man" />
        {kind === "etw" && <TextField path={[...base, "resourceFile"]} label={t("ins.resourceFile")} helpKey="help.instrumentation.etw.resourceFile" hint={t("ins.resourceFileHint")} ltr placeholder="Acme.Events.dll" />}
      </Grid>
      <Advanced>
        <Grid>
          <TextField path={[...base, "feature"]} label={t("ins.feature")} helpKey={`help.instrumentation.${kind}.feature` as const} ltr />
        </Grid>
        <BoolField path={[...base, "duringUpgrade"]} label={t("ins.duringUpgrade")} helpKey={`help.instrumentation.${kind}.duringUpgrade` as const} />
      </Advanced>
    </>
  );
}

/** ETW provider manifests and performance counters, registered with wevtutil.exe and lodctr.exe. */
export function InstrumentationSection() {
  const t = useT();
  const sys = useSystemStyles();
  const etw = useItemsAt(["instrumentation", "etwManifests"]);
  const perf = useItemsAt(["instrumentation", "perfCounters"]);
  return (
    <Advanced title={t("ins.section")} forceOpen={etw.length + perf.length > 0}>
      <p className={sys.note}>{t("ins.note")}</p>
      <ListSection
        inline
        section="etwManifests"
        path={["instrumentation", "etwManifests"]}
        title={t("ins.etw")}
        emptyText={t("ins.etwEmpty")}
        addLabel={t("ins.etwAdd")}
        newItem={() => ({ manifest: "" })}
        cardTitle={(it, i) => text(it.manifest) || t("ins.etwCard", { n: i + 1 })}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(_, i) => <ManifestFields base={["instrumentation", "etwManifests", i]} kind="etw" />}
      </ListSection>
      <ListSection
        inline
        section="perfCounters"
        path={["instrumentation", "perfCounters"]}
        title={t("ins.perf")}
        emptyText={t("ins.perfEmpty")}
        addLabel={t("ins.perfAdd")}
        newItem={() => ({ manifest: "" })}
        cardTitle={(it, i) => text(it.manifest) || t("ins.perfCard", { n: i + 1 })}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(_, i) => <ManifestFields base={["instrumentation", "perfCounters", i]} kind="perf" />}
      </ListSection>
    </Advanced>
  );
}

/** Merge modules (.msm) that are merged into the package. */
export function MergeModulesSection() {
  const t = useT();
  const sys = useSystemStyles();
  const items = useItemsAt(["mergeModules"]);
  return (
    <Advanced title={t("mm.section")} forceOpen={items.length > 0}>
      <ListSection
        section="mergeModules"
        title={t("mm.section")}
        note={t("mm.note")}
        emptyText={t("mm.empty")}
        addLabel={t("mm.add")}
        newItem={() => ({ file: "" })}
        cardTitle={(it, i) => text(it.file) || t("mm.card", { n: i + 1 })}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(it, i) => (
          <>
            <Grid>
              <TextField path={["mergeModules", i, "file"]} label={t("mm.file")} helpKey="help.mergeModules.file" ltr required placeholder="modules/Acme_Runtime_x64.msm" />
              <TextField path={["mergeModules", i, "feature"]} label={t("mm.feature")} helpKey="help.mergeModules.feature" hint={t("mm.featureHint")} ltr />
            </Grid>
            {text(it.file) !== "" && !/\.msm$/i.test(text(it.file)) && <p className={sys.warn} role="status">{t("mm.notMsm")}</p>}
            <Advanced forceOpen={it.configuration !== undefined}>
              <Grid>
                <TextField path={["mergeModules", i, "directory"]} label={t("mm.directory")} helpKey="help.mergeModules.directory" hint={t("mm.directoryHint")} ltr placeholder="INSTALLDIR" />
                <NumberField path={["mergeModules", i, "language"]} label={t("mm.language")} helpKey="help.mergeModules.language" hint={t("mm.languageHint")} min={0} max={65535} invalidText={t("mm.languageInvalid")} />
              </Grid>
              <strong>{t("mm.configuration")}</strong>
              <p className={sys.note}>{t("mm.configurationNote")}</p>
              <MapEditor
                path={["mergeModules", i, "configuration"]}
                listLabel={t("mm.configuration")}
                emptyText={t("mm.configurationEmpty")}
                addLabel={t("mm.configurationAdd")}
                newName="Item"
                nameLabel={t("mm.configurationName")}
                valueLabel={t("mm.configurationValue")}
                nameHelp="help.mergeModules.configuration"
                valueHelp="help.mergeModules.configuration.value"
                rowLabel={(name) => name}
                removeLabel={(name) => t("system.remove", { name })}
              />
            </Advanced>
          </>
        )}
      </ListSection>
    </Advanced>
  );
}
