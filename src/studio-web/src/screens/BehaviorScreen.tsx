import { Checkbox, Select, makeStyles, tokens } from "@fluentui/react-components";
import { Advanced, Grid, Screen, Section } from "../components/layout";
import { FieldShell, HelpButton, SelectField, TextField, pathKey } from "../components/fields";
import type { PathSegment } from "../doc/yamlDoc";
import { rootSchema } from "../schema";
import type { TFunction } from "../i18n";
import { useStore, useStudio, useT } from "../state/context";
import { InstancesSection, SqlSection } from "./system/sql";
import { BoolField, ListSection, ListTextField, MapEditor, NumberField, SecretNameField, text, useItems, useSystemStyles } from "./system/parts";

const useStyles = makeStyles({
  fieldset: { border: "none", margin: 0, padding: 0, minWidth: 0 },
  legend: { padding: 0, fontWeight: tokens.fontWeightSemibold, marginBottom: tokens.spacingVerticalXS },
  checks: { display: "flex", flexWrap: "wrap", alignItems: "center", gap: tokens.spacingHorizontalL },
  grant: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalM },
  rare: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalXL },
});

const PHASES = ["install", "uninstall", "repair"] as const;
const PROPERTY_NAME = /^[A-Za-z_][A-Za-z0-9_.]*$/;
const PASSWORD_PROPERTY = /^[A-Z_][A-Z0-9_.]*$/;
const SECRET_LOOKING = /(PASSWORD|PASSWD|SECRET|TOKEN|PRIVATE|API_?KEY)/i;

/** Every right the schema knows, lower case, for a gentle check of the comma list. */
const KNOWN_RIGHTS: ReadonlySet<string> = new Set(((rootSchema.$defs.permissionRight?.enum ?? []) as string[]).map((r) => r.toLowerCase()));

/** When a script runs: one or more of install, uninstall and repair. One value is written as text, several as a list. */
function WhenField({ i }: { i: number }) {
  const store = useStore();
  const t = useT();
  const { doc } = useStudio();
  const styles = useStyles();
  const path: PathSegment[] = ["scripts", i, "when"];
  const v = doc.get(path);
  const listed = Array.isArray(v) ? v.map(text) : typeof v === "string" && v !== "" ? [v] : [];
  const current = listed.length === 0 ? ["install"] : listed;
  const labels = { install: t("scripts.whenInstall"), uninstall: t("scripts.whenUninstall"), repair: t("scripts.whenRepair") };
  const toggle = (phase: string, on: boolean) => {
    const set = new Set(current);
    if (on) set.add(phase);
    else set.delete(phase);
    const next = PHASES.filter((p) => set.has(p));
    store.edit((d) => {
      if (next.length === 0 || (next.length === 1 && next[0] === "install")) return d.has(path) ? d.remove(path) : [];
      // A list stays a list (a one item list is valid); a single text stays a single text.
      return d.set(path, next.length === 1 && !Array.isArray(d.get(path)) ? next[0]! : next);
    });
  };
  return (
    <fieldset className={styles.fieldset} data-path={pathKey(path)} onFocus={() => store.setActivePath(path)}>
      <legend className={styles.legend}>{t("scripts.when")}</legend>
      <div className={styles.checks}>
        {PHASES.map((p) => (
          <Checkbox key={p} label={labels[p]} checked={current.includes(p)} onChange={(_, d) => toggle(p, d.checked === true)} />
        ))}
        <HelpButton path={path} helpKey="help.scripts.when" />
      </div>
    </fieldset>
  );
}

/** A permission applies to exactly one of path, registry or service: this switches which key holds the target. */
function PermissionTarget({ i }: { i: number }) {
  const store = useStore();
  const t = useT();
  const { doc } = useStudio();
  const base: PathSegment[] = ["permissions", i];
  const kind = (["path", "registry", "service"] as const).find((k) => doc.has([...base, k])) ?? "path";
  const options = [
    { value: "path", label: t("perm.targetPath") },
    { value: "registry", label: t("perm.targetRegistry") },
    { value: "service", label: t("perm.targetService") },
  ];
  return (
    <FieldShell path={base} label={t("perm.target")} helpKey="help.permissions.target">
      <Select value={kind} onChange={(_, data) => {
        const next = data.value;
        store.edit((d) => (next === kind ? [] : d.has([...base, kind]) ? d.renameKey([...base, kind], next) : d.insertKey(base, next, "")));
      }}>
        {options.map((o) => (
          <option key={o.value} value={o.value}>
            {o.label}
          </option>
        ))}
      </Select>
    </FieldShell>
  );
}

const unknownRights = (t: TFunction) => (items: string[]) => {
  const bad = items.find((r) => !KNOWN_RIGHTS.has(r.toLowerCase()));
  return bad ? t("perm.rightsUnknown", { name: bad }) : undefined;
};

/** Upgrades, properties, scripts, config edits, permissions, and the rarely needed system changes. */
export function BehaviorScreen() {
  const t = useT();
  const styles = useStyles();
  const sys = useSystemStyles();
  const rare = {
    urlReservations: useItems("urlReservations").length > 0,
    fonts: useItems("fonts").length > 0,
    certificates: useItems("certificates").length > 0,
    iniFiles: useItems("iniFiles").length > 0,
    eventLogs: useItems("eventLogs").length > 0,
  };
  return (
    <Screen title={t("behavior.title")} intro={t("behavior.intro")}>
      <Section title={t("upgrade.section")}>
        <Grid>
          <BoolField path={["upgrade", "allowDowngrade"]} label={t("upgrade.allowDowngrade")} helpKey="help.upgrade.allowDowngrade" />
          <BoolField path={["upgrade", "allowSameVersionUpgrade"]} label={t("upgrade.allowSameVersion")} helpKey="help.upgrade.allowSameVersionUpgrade" />
        </Grid>
        <Grid>
          <TextField path={["upgrade", "baseline"]} label={t("upgrade.baseline")} helpKey="help.upgrade.baseline" hint={t("upgrade.baselineHint")} ltr placeholder="releases/Acme-1.0.0.msi" />
        </Grid>
      </Section>

      <Section title={t("props.section")}>
        <MapEditor
          path={["properties"]}
          listLabel={t("props.section")}
          emptyText={t("props.empty")}
          addLabel={t("props.add")}
          newName="NEW_PROPERTY"
          nameLabel={t("props.name")}
          valueLabel={t("props.value")}
          nameHelp="help.properties.name"
          valueHelp="help.properties.value"
          namePattern={PROPERTY_NAME}
          nameInvalid={t("props.nameInvalid")}
          rowLabel={(name) => name}
          removeLabel={(name) => t("system.remove", { name })}
          warning={(name, value) => (value !== "" && SECRET_LOOKING.test(name) ? t("props.secret") : undefined)}
        />
      </Section>

      <ListSection
        section="scripts"
        title={t("scripts.section")}
        note={t("scripts.note")}
        emptyText={t("scripts.empty")}
        addLabel={t("scripts.add")}
        newItem={() => ({ run: "" })}
        cardTitle={(it, i) => text(it.run) || t("scripts.card", { n: i + 1 })}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(_, i) => (
          <>
            <Grid>
              <TextField path={["scripts", i, "run"]} label={t("scripts.run")} helpKey="help.scripts.run" ltr required placeholder="scripts\setup.ps1" />
              <TextField path={["scripts", i, "arguments"]} label={t("scripts.arguments")} helpKey="help.scripts.arguments" ltr />
            </Grid>
            <WhenField i={i} />
            <BoolField path={["scripts", i, "ignoreExitCode"]} label={t("scripts.ignoreExit")} helpKey="help.scripts.ignoreExitCode" />
            <Advanced>
              <BoolField path={["scripts", i, "impersonate"]} label={t("scripts.impersonate")} helpKey="help.scripts.impersonate" />
              <BoolField path={["scripts", i, "duringUpgrade"]} label={t("scripts.duringUpgrade")} helpKey="help.scripts.duringUpgrade" />
              <Grid>
                <TextField path={["scripts", i, "condition"]} label={t("scripts.condition")} helpKey="help.scripts.condition" ltr />
                <TextField path={["scripts", i, "feature"]} label={t("scripts.feature")} helpKey="help.scripts.feature" ltr />
              </Grid>
            </Advanced>
          </>
        )}
      </ListSection>

      <ListSection
        section="configEdits"
        title={t("cfg.section")}
        emptyText={t("cfg.empty")}
        addLabel={t("cfg.add")}
        newItem={() => ({ file: "", path: "" })}
        cardTitle={(it, i) => (text(it.file) ? `${text(it.file)} ${text(it.path)}`.trim() : t("cfg.card", { n: i + 1 }))}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(_, i) => (
          <>
            <Grid>
              <TextField path={["configEdits", i, "file"]} label={t("cfg.file")} helpKey="help.configEdits.file" ltr required placeholder="appsettings.json" />
              <TextField path={["configEdits", i, "path"]} label={t("cfg.path")} helpKey="help.configEdits.path" ltr required placeholder="/Logging/Level" />
              <TextField path={["configEdits", i, "value"]} label={t("cfg.value")} helpKey="help.configEdits.value" ltr />
            </Grid>
            <Advanced>
              <Grid>
                <SelectField path={["configEdits", i, "format"]} label={t("cfg.format")} helpKey="help.configEdits.format" emptyLabel={t("cfg.formatAuto")} options={["json", "xml"].map((x) => ({ value: x, label: x }))} />
                <SelectField path={["configEdits", i, "type"]} label={t("cfg.type")} helpKey="help.configEdits.type" options={["string", "number", "boolean", "null", "raw"].map((x) => ({ value: x, label: x }))} />
              </Grid>
            </Advanced>
          </>
        )}
      </ListSection>

      <ListSection
        section="permissions"
        title={t("perm.section")}
        emptyText={t("perm.empty")}
        addLabel={t("perm.add")}
        newItem={() => ({ path: "", grant: { Users: "read" } })}
        cardTitle={(it, i) => text(it.path) || text(it.registry) || text(it.service) || t("perm.card", { n: i + 1 })}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(it, i) => {
          const kind = (["path", "registry", "service"] as const).find((k) => k in it) ?? "path";
          return (
            <>
              <Grid>
                <PermissionTarget i={i} />
                <TextField path={["permissions", i, kind]} label={t(`perm.${kind}` as const)} helpKey={`help.permissions.${kind}` as const} ltr required />
              </Grid>
              <div className={styles.grant}>
                <strong>{t("perm.grant")}</strong>
                <MapEditor
                  path={["permissions", i, "grant"]}
                  listLabel={t("perm.grant")}
                  emptyText={t("perm.grantEmpty")}
                  addLabel={t("perm.grantAdd")}
                  newName="Users"
                  nameLabel={t("perm.account")}
                  valueLabel={t("perm.rights")}
                  nameHelp="help.permissions.grant"
                  rowLabel={(name) => `${t("perm.rights")}: ${name}`}
                  removeLabel={(name) => t("system.remove", { name })}
                  prune={false}
                  renderValue={(vp) => <ListTextField path={vp} label={t("perm.rights")} helpKey="help.permissions.grant" hint={t("perm.rightsHint")} ltr validate={unknownRights(t)} />}
                />
              </div>
              <Advanced>
                <TextField path={["permissions", i, "sddl"]} label={t("perm.sddl")} helpKey="help.permissions.sddl" hint={t("perm.sddlNote")} ltr multiline />
              </Advanced>
            </>
          );
        }}
      </ListSection>

      <div className={styles.rare}>
        <Advanced title={t("urlres.section")} forceOpen={rare.urlReservations}>
          <ListSection
            section="urlReservations"
            title={t("urlres.section")}
            emptyText={t("urlres.empty")}
            addLabel={t("urlres.add")}
            newItem={() => ({ url: "http://+:8080/" })}
            cardTitle={(it, i) => text(it.url) || t("urlres.card", { n: i + 1 })}
            removeLabel={(name) => t("system.remove", { name })}
          >
            {(_, i) => (
              <Grid>
                <TextField path={["urlReservations", i, "url"]} label={t("urlres.url")} helpKey="help.urlReservations.url" ltr required placeholder="http://+:8080/" />
                <TextField path={["urlReservations", i, "account"]} label={t("urlres.account")} helpKey="help.urlReservations.account" ltr />
              </Grid>
            )}
          </ListSection>
        </Advanced>

        <Advanced title={t("font.section")} forceOpen={rare.fonts}>
          <ListSection
            section="fonts"
            title={t("font.section")}
            emptyText={t("font.empty")}
            addLabel={t("font.add")}
            newItem={() => ({ file: "" })}
            cardTitle={(it, i) => text(it.file) || t("font.card", { n: i + 1 })}
            removeLabel={(name) => t("system.remove", { name })}
          >
            {(_, i) => (
              <>
                <Grid>
                  <TextField path={["fonts", i, "file"]} label={t("font.file")} helpKey="help.fonts.file" ltr required placeholder="fonts/Acme-Regular.ttf" />
                  <TextField path={["fonts", i, "title"]} label={t("font.title")} helpKey="help.fonts.title" />
                </Grid>
                <Advanced>
                  <TextField path={["fonts", i, "feature"]} label={t("font.feature")} helpKey="help.fonts.feature" ltr />
                </Advanced>
              </>
            )}
          </ListSection>
        </Advanced>

        <Advanced title={t("cert.section")} forceOpen={rare.certificates}>
          <ListSection
            section="certificates"
            title={t("cert.section")}
            emptyText={t("cert.empty")}
            addLabel={t("cert.add")}
            newItem={() => ({ file: "", store: "my" })}
            cardTitle={(it, i) => text(it.file) || t("cert.card", { n: i + 1 })}
            removeLabel={(name) => t("system.remove", { name })}
          >
            {(it, i) => {
              const pfx = /\.(pfx|p12)$/i.test(text(it.file)) || "passwordProperty" in it;
              return (
                <>
                  <Grid>
                    <TextField path={["certificates", i, "file"]} label={t("cert.file")} helpKey="help.certificates.file" ltr required placeholder="certs/root.cer" />
                    <SelectField
                      path={["certificates", i, "store"]}
                      label={t("cert.store")}
                      helpKey="help.certificates.store"
                      required
                      options={[
                        { value: "root", label: t("cert.storeRoot") },
                        { value: "ca", label: t("cert.storeCa") },
                        { value: "my", label: t("cert.storeMy") },
                        { value: "trustedPeople", label: t("cert.storeTrustedPeople") },
                        { value: "trustedPublisher", label: t("cert.storeTrustedPublisher") },
                      ]}
                    />
                    <SelectField path={["certificates", i, "location"]} label={t("cert.location")} helpKey="help.certificates.location" emptyLabel={t("cert.locationMachine")} options={[{ value: "currentUser", label: t("cert.locationUser") }]} />
                  </Grid>
                  {pfx && (
                    <>
                      <p className={sys.warn} role="status">{t("cert.pfxWarn")}</p>
                      <Grid>
                        <SecretNameField
                          path={["certificates", i, "passwordProperty"]}
                          label={t("cert.password")}
                          helpKey="help.certificates.passwordProperty"
                          hint={t("cert.passwordHint")}
                          pattern={PASSWORD_PROPERTY}
                          placeholder="CERT_PASSWORD"
                          invalidText={t("cert.passwordInvalid")}
                          literalText={t("cert.passwordLiteral")}
                        />
                      </Grid>
                    </>
                  )}
                  <Advanced>
                    <TextField path={["certificates", i, "feature"]} label={t("cert.feature")} helpKey="help.certificates.feature" ltr />
                  </Advanced>
                </>
              );
            }}
          </ListSection>
        </Advanced>

        <Advanced title={t("ini.section")} forceOpen={rare.iniFiles}>
          <ListSection
            section="iniFiles"
            title={t("ini.section")}
            emptyText={t("ini.empty")}
            addLabel={t("ini.add")}
            newItem={() => ({ file: "", section: "", key: "", value: "" })}
            cardTitle={(it, i) => (text(it.file) ? `${text(it.file)} ${text(it.key)}`.trim() : t("ini.card", { n: i + 1 }))}
            removeLabel={(name) => t("system.remove", { name })}
          >
            {(it, i) => {
              const action = text(it.action) || "set";
              return (
                <>
                  <Grid>
                    <TextField path={["iniFiles", i, "file"]} label={t("ini.file")} helpKey="help.iniFiles.file" ltr required placeholder="config\app.ini" />
                    <SelectField
                      path={["iniFiles", i, "folder"]}
                      label={t("ini.folder")}
                      helpKey="help.iniFiles.folder"
                      emptyLabel={t("ini.folderInstall")}
                      options={[
                        { value: "commonAppData", label: t("ini.folderCommon") },
                        { value: "appData", label: t("ini.folderApp") },
                        { value: "localAppData", label: t("ini.folderLocal") },
                        { value: "windows", label: t("ini.folderWindows") },
                      ]}
                    />
                    <TextField path={["iniFiles", i, "section"]} label={t("ini.section2")} helpKey="help.iniFiles.section" ltr required />
                    <TextField path={["iniFiles", i, "key"]} label={t("ini.key")} helpKey="help.iniFiles.key" ltr required />
                    <TextField path={["iniFiles", i, "value"]} label={t("ini.value")} helpKey="help.iniFiles.value" ltr required={action !== "remove"} />
                    <SelectField
                      path={["iniFiles", i, "action"]}
                      label={t("ini.action")}
                      helpKey="help.iniFiles.action"
                      emptyLabel={t("ini.actionSet")}
                      options={[
                        { value: "addLine", label: t("ini.actionAddLine") },
                        { value: "addTag", label: t("ini.actionAddTag") },
                        { value: "remove", label: t("ini.actionRemove") },
                        { value: "removeTag", label: t("ini.actionRemoveTag") },
                      ]}
                    />
                  </Grid>
                  <Advanced>
                    <BoolField path={["iniFiles", i, "removeOnUninstall"]} label={t("ini.removeOnUninstall")} helpKey="help.iniFiles.removeOnUninstall" defaultValue={action !== "addLine"} />
                    <TextField path={["iniFiles", i, "feature"]} label={t("ini.feature")} helpKey="help.iniFiles.feature" ltr />
                  </Advanced>
                </>
              );
            }}
          </ListSection>
        </Advanced>

        <Advanced title={t("evt.section")} forceOpen={rare.eventLogs}>
          <ListSection
            section="eventLogs"
            title={t("evt.section")}
            emptyText={t("evt.empty")}
            addLabel={t("evt.add")}
            newItem={() => ({ source: "", messageFile: "" })}
            cardTitle={(it, i) => text(it.source) || t("evt.card", { n: i + 1 })}
            removeLabel={(name) => t("system.remove", { name })}
          >
            {(_, i) => (
              <>
                <Grid>
                  <TextField path={["eventLogs", i, "source"]} label={t("evt.source")} helpKey="help.eventLogs.source" ltr required />
                  <TextField path={["eventLogs", i, "log"]} label={t("evt.log")} helpKey="help.eventLogs.log" ltr placeholder="Application" />
                  <TextField path={["eventLogs", i, "messageFile"]} label={t("evt.messageFile")} helpKey="help.eventLogs.messageFile" ltr required placeholder="dotnet" />
                </Grid>
                <Advanced>
                  <Grid>
                    <NumberField path={["eventLogs", i, "categoryCount"]} label={t("evt.categoryCount")} helpKey="help.eventLogs.categoryCount" min={1} max={65535} invalidText={t("evt.categoryCountInvalid")} />
                    <TextField path={["eventLogs", i, "categoryMessageFile"]} label={t("evt.categoryMessageFile")} helpKey="help.eventLogs.categoryMessageFile" ltr />
                    <TextField path={["eventLogs", i, "feature"]} label={t("evt.feature")} helpKey="help.eventLogs.feature" ltr />
                  </Grid>
                </Advanced>
              </>
            )}
          </ListSection>
        </Advanced>

        <SqlSection />
        <InstancesSection />
      </div>
    </Screen>
  );
}

