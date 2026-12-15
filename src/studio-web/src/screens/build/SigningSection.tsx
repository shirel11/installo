import { Radio, RadioGroup, makeStyles, tokens } from "@fluentui/react-components";
import { ShieldKeyhole20Regular } from "@fluentui/react-icons";
import { useId } from "react";
import { EmptyState } from "../../components/EmptyState";
import { Advanced, Grid, Section } from "../../components/layout";
import { TextField } from "../../components/fields";
import { useStore, useStudio, useT } from "../../state/context";
import { space, typeScale } from "../../theme/tokens";
import { BoolField, SecretNameField, text, useSystemStyles } from "../system/parts";

const useStyles = makeStyles({
  group: { display: "flex", flexDirection: "column" },
  option: { display: "flex", flexDirection: "column", paddingBlock: space.s2, borderBottom: `1px solid ${tokens.colorNeutralStroke2}` },
  desc: { margin: 0, paddingInlineStart: "28px", ...typeScale.body, color: tokens.colorNeutralForeground2, maxWidth: "70ch" },
  settings: { display: "flex", flexDirection: "column", gap: space.s4 },
  h: { margin: 0, ...typeScale.bodyStrong },
});

const ENV_NAME = /^[A-Za-z_][A-Za-z0-9_]*$/;

/** Code signing: one method at a time, each with a line that says when to use it. Only the fields of the chosen method show. Secrets are only ever a NAME of an environment variable. */
export function SigningSection() {
  const t = useT();
  const store = useStore();
  const { doc } = useStudio();
  const sys = useSystemStyles();
  const styles = useStyles();
  const base = useId();
  const provider = text(doc.get(["signing", "provider"]));
  const methods = [
    { value: "certificateStore", label: t("sign.pStore"), why: t("sign.wStore") },
    { value: "pfxFile", label: t("sign.pPfx"), why: t("sign.wPfx") },
    { value: "azureArtifactSigning", label: t("sign.pAzure"), why: t("sign.wAzure") },
    { value: "command", label: t("sign.pCommand"), why: t("sign.wCommand") },
  ];
  const known = methods.some((m) => m.value === provider);
  const choose = (value: string) => {
    if (value === "none") store.edit((d) => (d.has(["signing"]) ? d.remove(["signing"]) : []));
    else store.setField(["signing", "provider"], value);
  };
  const options = [{ value: "none", label: t("sign.pNone"), why: t("sign.wNone") }, ...(provider !== "" && !known ? [{ value: provider, label: provider, why: "" }] : []), ...methods];
  return (
    <Section title={t("sign.section")} description={t("sign.sectionText")}>
      {provider === "" && !doc.has(["signing"]) && <EmptyState icon={<ShieldKeyhole20Regular />} text={t("sign.empty")} />}
      <RadioGroup className={styles.group} value={provider === "" ? "none" : provider} onChange={(_, d) => choose(d.value)} aria-label={t("sign.provider")} data-path="signing.provider">
        {options.map((o) => (
          <div key={o.value} className={styles.option}>
            <Radio value={o.value} label={o.label} input={{ "aria-describedby": o.why ? `${base}-${o.value}` : undefined }} />
            {o.why && <p id={`${base}-${o.value}`} className={styles.desc}>{o.why}</p>}
          </div>
        ))}
      </RadioGroup>
      {provider !== "" && (
        <div className={styles.settings} role="group" aria-label={t("sign.settings")}>
          <h4 className={styles.h}>{t("sign.settings")}</h4>
          {provider === "certificateStore" && (
            <>
              <Grid>
                <TextField path={["signing", "thumbprint"]} label={t("sign.thumbprint")} helpKey="help.signing.thumbprint" ltr required />
              </Grid>
              <BoolField path={["signing", "machineStore"]} label={t("sign.machineStore")} helpKey="help.signing.machineStore" />
            </>
          )}
          {provider === "pfxFile" && (
            <Grid>
              <TextField path={["signing", "pfxFile"]} label={t("sign.pfxFile")} helpKey="help.signing.pfxFile" ltr required placeholder="certs/code-signing.pfx" />
              <SecretNameField
                path={["signing", "pfxPasswordEnv"]}
                label={t("sign.pfxEnv")}
                helpKey="help.signing.pfxPasswordEnv"
                hint={t("sign.pfxEnvHint")}
                pattern={ENV_NAME}
                placeholder="PFX_PASSWORD"
                invalidText={t("sign.envInvalid")}
                literalText={t("sign.envLiteral")}
                required
              />
            </Grid>
          )}
          {provider === "azureArtifactSigning" && (
            <Grid>
              <TextField path={["signing", "endpoint"]} label={t("sign.endpoint")} helpKey="help.signing.endpoint" ltr required placeholder="https://eus.codesigning.azure.net" />
              <TextField path={["signing", "account"]} label={t("sign.account")} helpKey="help.signing.account" ltr required />
              <TextField path={["signing", "certificateProfile"]} label={t("sign.certProfile")} helpKey="help.signing.certificateProfile" ltr required />
            </Grid>
          )}
          {provider === "command" && (
            <>
              <Grid>
                <TextField path={["signing", "command"]} label={t("sign.command")} helpKey="help.signing.command" ltr required placeholder="signtool sign /fd SHA256 {file}" />
              </Grid>
              {text(doc.get(["signing", "command"])) !== "" && !text(doc.get(["signing", "command"])).includes("{file}") && <p className={sys.warn} role="status">{t("sign.commandNeedsFile")}</p>}
            </>
          )}
          <Advanced>
            <Grid>
              <TextField path={["signing", "timestampUrl"]} label={t("sign.timestamp")} helpKey="help.signing.timestampUrl" ltr type="url" placeholder="http://timestamp.digicert.com" />
            </Grid>
            <BoolField path={["signing", "signFiles"]} label={t("sign.signFiles")} helpKey="help.signing.signFiles" defaultValue />
          </Advanced>
        </div>
      )}
    </Section>
  );
}
