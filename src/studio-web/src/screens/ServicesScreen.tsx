import { Advanced, Grid, Screen } from "../components/layout";
import { SelectField, TextField } from "../components/fields";
import { useT } from "../state/context";
import { ComSection, IisSection } from "./system/iisCom";
import { InstrumentationSection } from "./system/instrumentation";
import { ListSection, ListTextField, PasswordPropertyField, text, useSystemStyles } from "./system/parts";

const ACCOUNTS = ["LocalService", "NetworkService", "LocalSystem"];

/** Windows services, scheduled tasks and firewall rules: simple lists with the rare keys under Advanced. */
export function ServicesScreen() {
  const t = useT();
  const styles = useSystemStyles();
  return (
    <Screen title={t("services.title")} intro={t("services.intro")}>
      <datalist id="service-accounts">{ACCOUNTS.map((a) => <option key={a} value={a} />)}</datalist>
      <ListSection
        section="services"
        title={t("svc.section")}
        emptyText={t("svc.empty")}
        addLabel={t("svc.add")}
        newItem={() => ({ name: "", executable: "", start: "auto" })}
        cardTitle={(it, i) => text(it.name) || t("svc.card", { n: i + 1 })}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(_, i) => (
          <>
            <Grid>
              <TextField path={["services", i, "name"]} label={t("svc.name")} helpKey="help.services.name" ltr required />
              <TextField path={["services", i, "executable"]} label={t("svc.executable")} helpKey="help.services.executable" ltr required />
              <TextField path={["services", i, "account"]} label={t("svc.account")} helpKey="help.services.account" ltr list="service-accounts" placeholder="LocalService" />
              <SelectField
                path={["services", i, "start"]}
                label={t("svc.start")}
                helpKey="help.services.start"
                options={[
                  { value: "auto", label: t("svc.startAuto") },
                  { value: "delayedAuto", label: t("svc.startDelayed") },
                  { value: "manual", label: t("svc.startManual") },
                  { value: "disabled", label: t("svc.startDisabled") },
                ]}
              />
            </Grid>
            <Advanced>
              <Grid>
                <TextField path={["services", i, "displayName"]} label={t("svc.displayName")} helpKey="help.services.displayName" />
                <TextField path={["services", i, "description"]} label={t("svc.description")} helpKey="help.services.description" />
                <TextField path={["services", i, "arguments"]} label={t("svc.arguments")} helpKey="help.services.arguments" ltr />
                <ListTextField path={["services", i, "dependencies"]} label={t("svc.dependencies")} helpKey="help.services.dependencies" hint={t("svc.dependenciesHint")} ltr />
                <PasswordPropertyField path={["services", i, "password"]} label={t("svc.password")} helpKey="help.services.password" />
              </Grid>
            </Advanced>
          </>
        )}
      </ListSection>
      <ListSection
        section="scheduledTasks"
        title={t("task.section")}
        emptyText={t("task.empty")}
        addLabel={t("task.add")}
        newItem={() => ({ path: "", definition: "" })}
        cardTitle={(it, i) => text(it.path) || t("task.card", { n: i + 1 })}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(_, i) => (
          <Grid>
            <TextField path={["scheduledTasks", i, "path"]} label={t("task.path")} helpKey="help.scheduledTasks.path" ltr required placeholder="\Acme\Updater" />
            <TextField path={["scheduledTasks", i, "definition"]} label={t("task.definition")} helpKey="help.scheduledTasks.definition" ltr required placeholder="tasks/updater.xml" />
          </Grid>
        )}
      </ListSection>
      <ListSection
        section="firewall"
        title={t("fw.section")}
        emptyText={t("fw.empty")}
        addLabel={t("fw.add")}
        newItem={() => ({ name: "", protocol: "tcp", direction: "in" })}
        cardTitle={(it, i) => text(it.name) || t("fw.card", { n: i + 1 })}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(it, i) => (
          <>
            <Grid>
              <TextField path={["firewall", i, "name"]} label={t("fw.name")} helpKey="help.firewall.name" required />
              <TextField path={["firewall", i, "program"]} label={t("fw.program")} helpKey="help.firewall.program" ltr />
              <TextField path={["firewall", i, "port"]} label={t("fw.port")} helpKey="help.firewall.port" ltr placeholder="8080" />
              <SelectField path={["firewall", i, "protocol"]} label={t("fw.protocol")} helpKey="help.firewall.protocol" options={["tcp", "udp", "any"].map((x) => ({ value: x, label: x }))} />
              <SelectField
                path={["firewall", i, "direction"]}
                label={t("fw.direction")}
                helpKey="help.firewall.direction"
                options={[
                  { value: "in", label: t("fw.dirIn") },
                  { value: "out", label: t("fw.dirOut") },
                ]}
              />
            </Grid>
            {text(it.program) === "" && text(it.port) === "" && <p className={styles.warn} role="status">{t("fw.needsTarget")}</p>}
            <Advanced>
              <Grid>
                <TextField path={["firewall", i, "profiles"]} label={t("fw.profiles")} helpKey="help.firewall.profiles" ltr placeholder="all" />
                <TextField path={["firewall", i, "remoteAddresses"]} label={t("fw.remoteAddresses")} helpKey="help.firewall.remoteAddresses" ltr placeholder="LocalSubnet" />
                <TextField path={["firewall", i, "feature"]} label={t("fw.feature")} helpKey="help.firewall.feature" ltr />
              </Grid>
            </Advanced>
          </>
        )}
      </ListSection>
      <IisSection />
      <ComSection />
      <InstrumentationSection />
    </Screen>
  );
}
