import { Button, Card, CardHeader, Select, makeStyles, tokens } from "@fluentui/react-components";
import { Add16Regular, Delete16Regular } from "@fluentui/react-icons";
import { Advanced, Grid, Screen, Section } from "../components/layout";
import { FieldShell, SelectField, TextField } from "../components/fields";
import { useStore, useStudio, useT } from "../state/context";
import { AdmxSection, GuidePdfOutput, MsixOutput } from "./system/outputsExtra";
import { ExpectSection } from "./system/expect";
import { BoolField, KeyNameField, MapEditor, SecretNameField, isObj, text, useSystemStyles } from "./system/parts";

const useStyles = makeStyles({
  list: { listStyle: "none", margin: 0, padding: 0, display: "flex", flexDirection: "column", gap: tokens.spacingVerticalL },
  card: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalM },
  actions: { display: "flex", gap: tokens.spacingHorizontalS, flexWrap: "wrap", alignItems: "center" },
  code: { fontFamily: "var(--installo-font-mono, Consolas, monospace)", backgroundColor: tokens.colorNeutralBackground3, padding: `0 ${tokens.spacingHorizontalS}`, borderRadius: tokens.borderRadiusSmall },
  use: { margin: 0 },
});

const VARIABLE_NAME = /^[A-Za-z_][A-Za-z0-9_.-]*$/;
const ENV_NAME = /^[A-Za-z_][A-Za-z0-9_]*$/;
const SECRET_LOOKING = /(PASSWORD|PASSWD|SECRET|TOKEN|PRIVATE|API_?KEY)/i;

/** Code signing: one provider at a time. Only environment variable NAMES are accepted for secrets. */
function SigningSection() {
  const t = useT();
  const store = useStore();
  const { doc } = useStudio();
  const sys = useSystemStyles();
  const provider = text(doc.get(["signing", "provider"]));
  const providers = [
    { value: "certificateStore", label: t("sign.pStore") },
    { value: "pfxFile", label: t("sign.pPfx") },
    { value: "azureArtifactSigning", label: t("sign.pAzure") },
    { value: "command", label: t("sign.pCommand") },
  ];
  return (
    <Section title={t("sign.section")}>
      {provider === "" && !doc.has(["signing"]) && <p className={sys.empty}>{t("sign.empty")}</p>}
      <Grid>
        <FieldShell path={["signing", "provider"]} label={t("sign.provider")} helpKey="help.signing.provider">
          <Select
            value={provider}
            onChange={(_, d) => {
              if (d.value === "") store.edit((doc2) => (doc2.has(["signing"]) ? doc2.remove(["signing"]) : []));
              else store.setField(["signing", "provider"], d.value);
            }}
          >
            <option value="">{t("sign.pNone")}</option>
            {provider !== "" && !providers.some((p) => p.value === provider) && <option value={provider}>{provider}</option>}
            {providers.map((p) => (
              <option key={p.value} value={p.value}>
                {p.label}
              </option>
            ))}
          </Select>
        </FieldShell>
      </Grid>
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
          {!text(doc.get(["signing", "command"])).includes("{file}") && text(doc.get(["signing", "command"])) !== "" && <p className={sys.warn} role="status">{t("sign.commandNeedsFile")}</p>}
        </>
      )}
      {provider !== "" && (
        <Advanced>
          <Grid>
            <TextField path={["signing", "timestampUrl"]} label={t("sign.timestamp")} helpKey="help.signing.timestampUrl" ltr type="url" placeholder="http://timestamp.digicert.com" />
          </Grid>
          <BoolField path={["signing", "signFiles"]} label={t("sign.signFiles")} helpKey="help.signing.signFiles" defaultValue />
        </Advanced>
      )}
    </Section>
  );
}

/** Extra deployment outputs: yes/no choices, and the few settings that belong to winget and the SBOM. */
function OutputsSection() {
  const t = useT();
  const { doc } = useStudio();
  const sys = useSystemStyles();
  const winget = doc.get(["outputs", "winget"]) === true;
  const sbom = doc.get(["outputs", "sbom"]) === true;
  return (
    <Section title={t("out.section")}>
      <Grid>
        <BoolField path={["outputs", "guide"]} label={t("out.guide")} helpKey="help.outputs.guide" defaultValue />
        <BoolField path={["outputs", "intune"]} label={t("out.intune")} helpKey="help.outputs.intune" />
        <BoolField path={["outputs", "winget"]} label={t("out.winget")} helpKey="help.outputs.winget" />
        <BoolField path={["outputs", "sbom"]} label={t("out.sbom")} helpKey="help.outputs.sbom" />
        <BoolField path={["outputs", "psadt"]} label={t("out.psadt")} helpKey="help.outputs.psadt" />
        <BoolField path={["outputs", "answers"]} label={t("out.answers")} helpKey="help.outputs.answers" />
      </Grid>
      <GuidePdfOutput />
      <MsixOutput />
      {winget && (
        <>
          <Grid>
            <TextField path={["outputs", "wingetPackageId"]} label={t("out.wingetId")} helpKey="help.outputs.wingetPackageId" ltr placeholder="Acme.Agent" />
            <TextField path={["outputs", "wingetInstallerUrl"]} label={t("out.wingetUrl")} helpKey="help.outputs.wingetInstallerUrl" ltr type="url" placeholder="https://example.com/Acme.msi" />
          </Grid>
          {text(doc.get(["outputs", "wingetInstallerUrl"])) === "" && <p className={sys.warn} role="status">{t("out.wingetUrlNote")}</p>}
        </>
      )}
      {sbom && (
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
      )}
      <AdmxSection />
    </Section>
  );
}

/** Profiles: a profile name maps to the variables it replaces. */
function ProfilesSection() {
  const t = useT();
  const store = useStore();
  const { doc } = useStudio();
  const styles = useStyles();
  const sys = useSystemStyles();
  const raw = doc.get(["profiles"]);
  const profiles = isObj(raw) ? Object.keys(raw) : [];
  const variables = isObj(doc.get(["variables"])) ? Object.keys(doc.get(["variables"]) as object) : [];
  const add = () =>
    store.edit((d) => {
      const now = d.get(["profiles"]);
      const taken = isObj(now) ? now : {};
      let name = "profile";
      for (let n = 2; name in taken; n++) name = `profile${n}`;
      const first = isObj(d.get(["variables"])) ? Object.keys(d.get(["variables"]) as object)[0] : undefined;
      const body = { [first ?? "NAME"]: "" };
      return isObj(now) && Object.keys(now).length > 0 ? d.insertKey(["profiles"], name, body) : d.set(["profiles"], { [name]: body });
    });
  return (
    <Section title={t("prof.section")}>
      <p className={sys.note}>{t("prof.intro")}</p>
      <datalist id="profile-variables">{variables.map((v) => <option key={v} value={v} />)}</datalist>
      {profiles.length === 0 && <p className={sys.empty}>{t("prof.empty")}</p>}
      <div className={styles.actions}>
        <Button icon={<Add16Regular />} appearance={profiles.length === 0 ? "primary" : undefined} onClick={add}>
          {t("prof.add")}
        </Button>
      </div>
      {profiles.length > 0 && (
        <ul className={styles.list} aria-label={t("prof.section")}>
          {profiles.map((name, i) => (
            <li key={i}>
              <Card className={styles.card} role="group" aria-label={name}>
                <CardHeader header={<strong className="ltr">{name}</strong>} />
                <Grid>
                  <KeyNameField parent={["profiles"]} name={name} siblings={profiles.filter((x) => x !== name)} label={t("prof.name")} helpKey="help.profiles.name" pattern={VARIABLE_NAME} invalidText={t("prof.nameInvalid")} />
                </Grid>
                <p className={styles.use}>
                  {t("prof.use")} <code className={styles.code} dir="ltr">{`installo build --profile ${name}`}</code>
                </p>
                <MapEditor
                  path={["profiles", name]}
                  listLabel={`${name}: ${t("prof.overrideName")}`}
                  emptyText={t("prof.overrideEmpty")}
                  addLabel={t("prof.overrideAdd")}
                  newName="NAME"
                  nameLabel={t("prof.overrideName")}
                  valueLabel={t("prof.overrideValue")}
                  nameHelp="help.profiles.override"
                  valueHelp="help.profiles.value"
                  namePattern={VARIABLE_NAME}
                  nameInvalid={t("var.nameInvalid")}
                  nameList="profile-variables"
                  prune={false}
                  rowLabel={(v) => `${name}: ${v}`}
                  removeLabel={(v) => t("system.remove", { name: `${name}: ${v}` })}
                  warning={(v, value) => (value !== "" && SECRET_LOOKING.test(v) && !value.includes("${env:") ? t("var.secret") : undefined)}
                />
                <div className={styles.actions}>
                  <Button icon={<Delete16Regular />} aria-label={t("system.remove", { name })} onClick={() => store.edit((d) => d.remove(["profiles", name]))}>
                    {t("system.remove", { name })}
                  </Button>
                </div>
              </Card>
            </li>
          ))}
        </ul>
      )}
    </Section>
  );
}

/** Signing, deployment outputs, and the build variables and profiles. */
export function BuildScreen() {
  const t = useT();
  const sys = useSystemStyles();
  return (
    <Screen title={t("build.title")} intro={t("build.intro")}>
      <SigningSection />
      <OutputsSection />
      <Section title={t("var.section")}>
        <p className={sys.note}>{t("var.intro")}</p>
        <MapEditor
          path={["variables"]}
          listLabel={t("var.section")}
          emptyText={t("var.empty")}
          addLabel={t("var.add")}
          newName="NAME"
          nameLabel={t("var.name")}
          valueLabel={t("var.value")}
          nameHelp="help.variables.name"
          valueHelp="help.variables.value"
          namePattern={VARIABLE_NAME}
          nameInvalid={t("var.nameInvalid")}
          rowLabel={(name) => name}
          removeLabel={(name) => t("system.remove", { name })}
          warning={(name, value) => (value !== "" && SECRET_LOOKING.test(name) && !value.includes("${env:") ? t("var.secret") : undefined)}
        />
      </Section>
      <ProfilesSection />
      <ExpectSection />
    </Screen>
  );
}
