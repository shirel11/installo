import { makeStyles } from "@fluentui/react-components";
import { Grid, Section } from "../../components/layout";
import { SelectField, TextField } from "../../components/fields";
import { useStore, useStudio, useT } from "../../state/context";
import { AdmxSection, GuidePdfOutput, MsixOutput } from "../system/outputsExtra";
import { isObj, text, useSystemStyles } from "../system/parts";
import { SwitchRow } from "./SwitchRow";

const useStyles = makeStyles({ list: { display: "flex", flexDirection: "column" } });

/** What else a build produces next to the MSI: one row per output, with its options while it is on. */
export function OutputsSection() {
  const t = useT();
  const store = useStore();
  const { doc } = useStudio();
  const sys = useSystemStyles();
  const styles = useStyles();
  const flag = (key: string) => doc.get(["outputs", key]) === true;
  /** Writes a yes/no output; a value equal to the default removes the key so the file stays short. */
  const setFlag = (key: string, on: boolean, defaultValue = false) =>
    store.edit((d) => {
      const path = ["outputs", key];
      if (on === defaultValue) return d.has(path) ? d.remove(path) : [];
      return isObj(d.get(path)) ? d.replace(path, on) : d.set(path, on);
    });
  const guide = doc.get(["outputs", "guide"]);
  const msix = doc.get(["outputs", "msix"]);
  const winget = flag("winget");
  const sbom = flag("sbom");
  return (
    <Section title={t("out.section")} description={t("out.sectionText")}>
      <div className={styles.list}>
        <SwitchRow path={["outputs", "guide"]} title={t("out.guide")} description={t("out.guideWho")} helpKey="help.outputs.guide" checked={guide !== false} onChange={(on) => setFlag("guide", on, true)}>
          <GuidePdfOutput />
        </SwitchRow>
        <SwitchRow path={["outputs", "intune"]} title={t("out.intune")} description={t("out.intuneWho")} helpKey="help.outputs.intune" checked={flag("intune")} onChange={(on) => setFlag("intune", on)} />
        <SwitchRow path={["outputs", "winget"]} title={t("out.winget")} description={t("out.wingetWho")} helpKey="help.outputs.winget" checked={winget} onChange={(on) => setFlag("winget", on)}>
          <Grid>
            <TextField path={["outputs", "wingetPackageId"]} label={t("out.wingetId")} helpKey="help.outputs.wingetPackageId" ltr placeholder="Acme.Agent" />
            <TextField path={["outputs", "wingetInstallerUrl"]} label={t("out.wingetUrl")} helpKey="help.outputs.wingetInstallerUrl" ltr type="url" placeholder="https://example.com/Acme.msi" />
          </Grid>
          {text(doc.get(["outputs", "wingetInstallerUrl"])) === "" && <p className={sys.warn} role="status">{t("out.wingetUrlNote")}</p>}
        </SwitchRow>
        <SwitchRow
          path={["outputs", "msix"]}
          title={t("out.msix")}
          description={t("out.msixWho")}
          helpKey="help.outputs.msix"
          checked={msix === true || isObj(msix)}
          onChange={(on) => store.edit((d) => (on ? d.set(["outputs", "msix"], true) : d.has(["outputs", "msix"]) ? d.remove(["outputs", "msix"]) : []))}
        >
          <MsixOutput bare />
        </SwitchRow>
        <SwitchRow path={["outputs", "sbom"]} title={t("out.sbom")} description={t("out.sbomWho")} helpKey="help.outputs.sbom" checked={sbom} onChange={(on) => setFlag("sbom", on)}>
          <Grid>
            <SelectField
              path={["outputs", "sbomFormat"]}
              label={t("out.sbomFormat")}
              helpKey="help.outputs.sbomFormat"
              emptyLabel={t("out.sbomCycloneDx")}
              options={[
                { value: "spdx", label: t("out.sbomSpdx") },
                { value: "both", label: t("out.sbomBoth") },
              ]}
            />
          </Grid>
        </SwitchRow>
        <SwitchRow path={["outputs", "psadt"]} title={t("out.psadt")} description={t("out.psadtWho")} helpKey="help.outputs.psadt" checked={flag("psadt")} onChange={(on) => setFlag("psadt", on)} />
        <SwitchRow path={["outputs", "answers"]} title={t("out.answers")} description={t("out.answersWho")} helpKey="help.outputs.answers" checked={flag("answers")} onChange={(on) => setFlag("answers", on)} />
      </div>
      <AdmxSection />
    </Section>
  );
}
