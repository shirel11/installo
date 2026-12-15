import { Advanced, Grid, PageScope, Screen } from "../../components/layout";
import { SelectField, TextField } from "../../components/fields";
import { useT } from "../../state/context";
import { InstrumentationSection } from "./instrumentation";
import { BoolField, ListSection, NumberField, SecretNameField, text, useItems, useSystemStyles } from "./parts";

const PASSWORD_PROPERTY = /^[A-Z_][A-Z0-9_.]*$/;

/** Fonts, certificates, INI files, event logs and performance counters: rarely needed system changes. */
export function MiscPage() {
  const t = useT();
  const sys = useSystemStyles();
  const rare = {
    fonts: useItems("fonts").length > 0,
    certificates: useItems("certificates").length > 0,
    iniFiles: useItems("iniFiles").length > 0,
    eventLogs: useItems("eventLogs").length > 0,
  };
  return (
    <PageScope value={{ advanced: true }}>
      <Screen title={t("nav.misc")} intro={t("page.misc.intro")}>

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

        <InstrumentationSection />
      </Screen>
    </PageScope>
  );
}
