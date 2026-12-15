import { Select } from "@fluentui/react-components";
import { useState } from "react";
import { Advanced, Grid, Screen } from "../../components/layout";
import { FieldShell, SelectField, TextField } from "../../components/fields";
import { useStore, useStudio, useT } from "../../state/context";
import type { StringKey } from "../../i18n";
import { joinSummary, str, Suggestions, useInstalledFiles } from "./kit";
import { ListSection, ListTextField, NumberField, PasswordPropertyField } from "./parts";


const FAILURE_LABEL: Record<string, StringKey> = { none: "svc.rec.none", restart: "svc.rec.restart", reboot: "svc.rec.reboot", run: "svc.rec.run" };

export type AccountChoice = "LocalSystem" | "LocalService" | "NetworkService" | "virtual" | "custom";

const VIRTUAL = /^NT SERVICE\\/i;

/** Which friendly choice an `account` value is. A missing account is LocalService, the schema default. */
export function accountChoice(account: string): AccountChoice {
  if (account === "" || account.toLowerCase() === "localservice") return "LocalService";
  if (account.toLowerCase() === "networkservice") return "NetworkService";
  if (account.toLowerCase() === "localsystem") return "LocalSystem";
  if (VIRTUAL.test(account)) return "virtual";
  return "custom";
}

export const ACCOUNT_LABEL: Record<AccountChoice, StringKey> = {
  LocalSystem: "svc.acct.system",
  LocalService: "svc.acct.local",
  NetworkService: "svc.acct.network",
  virtual: "svc.acct.virtual",
  custom: "svc.acct.custom",
};

const START_LABEL: Record<string, StringKey> = { auto: "svc.startAuto", delayedAuto: "svc.startDelayed", manual: "svc.startManual", disabled: "svc.startDisabled" };

/** "Runs as": four friendly choices and a custom account. A custom account needs a password, which is a property name and never typed in. */
function AccountField({ i, name }: { i: number; name: string }) {
  const store = useStore();
  const t = useT();
  const { doc } = useStudio();
  const path = ["services", i, "account"];
  const account = str(doc.get(path));
  const stored = accountChoice(account);
  // "Custom" with no account typed yet cannot be told from the default in the file, so it is remembered here.
  const [wantsCustom, setWantsCustom] = useState(false);
  const choice = wantsCustom && stored === "LocalService" && account === "" ? "custom" : stored;
  const choose = (next: AccountChoice) => {
    setWantsCustom(next === "custom");
    if (next === "LocalService") store.setField(path, "", { removeWhenEmpty: true });
    else if (next === "virtual") store.setField(path, `NT SERVICE\\${name || "ServiceName"}`);
    else if (next === "custom") {
      if (stored !== "custom") store.setField(path, "", { removeWhenEmpty: true });
    } else store.setField(path, next);
  };
  return (
    <>
      <FieldShell path={path} label={t("svc.account")} helpKey="help.services.account">
        <Select value={choice} onChange={(_, d) => choose(d.value as AccountChoice)}>
          {(["LocalService", "NetworkService", "LocalSystem", "virtual", "custom"] as const).map((c) => (
            <option key={c} value={c}>
              {t(ACCOUNT_LABEL[c])}
            </option>
          ))}
        </Select>
      </FieldShell>
      {choice === "custom" && (
        <>
          <TextField path={path} label={t("svc.acct.user")} helpKey="help.services.account" ltr placeholder="DOMAIN\user" />
          <PasswordPropertyField path={["services", i, "password"]} label={t("svc.password")} helpKey="help.services.password" />
        </>
      )}
    </>
  );
}

/** Windows services: the program, when it starts, and who it runs as. */
export function ServicesPage() {
  const t = useT();
  const { project } = useStudio();
  const exes = useInstalledFiles(/\.exe$/i);
  const suggestedName = project.product.name.replace(/[^A-Za-z0-9_.-]/g, "");
  return (
    <Screen title={t("nav.services")} intro={t("page.services.intro")}>
      <Suggestions id="service-programs" values={exes} />
        <ListSection
          section="services"
          title={t("svc.section")}
          emptyText={t("svc.empty")}
          addLabel={t("svc.add")}
          newItem={() => ({ name: suggestedName, executable: exes[0] ?? "", start: "auto" })}
          cardTitle={(it, i) => str(it.displayName) || str(it.name) || t("svc.card", { n: i + 1 })}
          summary={(it) => joinSummary(str(it.executable), t(START_LABEL[str(it.start) || "auto"] ?? "svc.startAuto"), t(ACCOUNT_LABEL[accountChoice(str(it.account))]))}
          removeLabel={(name) => t("system.remove", { name })}
        >
          {(it, i) => (
            <>
              <Grid>
                <TextField path={["services", i, "name"]} label={t("svc.name")} helpKey="help.services.name" ltr required />
                <TextField path={["services", i, "executable"]} label={t("svc.executable")} helpKey="help.services.executable" ltr required list="service-programs" placeholder="MyApp.exe" />
                <SelectField
                  path={["services", i, "start"]}
                  label={t("svc.start")}
                  helpKey="help.services.start"
                  required
                  options={(["auto", "delayedAuto", "manual", "disabled"] as const).map((v) => ({ value: v, label: t(START_LABEL[v]!) }))}
                />
                <AccountField i={i} name={str(it.name)} />
              </Grid>
              <Advanced>
                <Grid>
                  <TextField path={["services", i, "displayName"]} label={t("svc.displayName")} helpKey="help.services.displayName" />
                  <TextField path={["services", i, "description"]} label={t("svc.description")} helpKey="help.services.description" />
                  <TextField path={["services", i, "arguments"]} label={t("svc.arguments")} helpKey="help.services.arguments" ltr />
                  <ListTextField path={["services", i, "dependencies"]} label={t("svc.dependencies")} helpKey="help.services.dependencies" hint={t("svc.dependenciesHint")} ltr />
                </Grid>
                <Grid>
                  {(["first", "second", "later"] as const).map((when) => (
                    <SelectField
                      key={when}
                      path={["services", i, "recovery", when]}
                      label={t(`svc.rec.${when}` as StringKey)}
                      helpKey={`help.services.recovery.${when}` as StringKey}
                      options={(["none", "restart", "reboot", "run"] as const).map((v) => ({ value: v, label: t(FAILURE_LABEL[v]!) }))}
                      emptyLabel={t("svc.rec.none")}
                    />
                  ))}
                  <NumberField path={["services", i, "recovery", "restartDelaySeconds"]} label={t("svc.rec.delay")} helpKey="help.services.recovery.restartDelaySeconds" hint={t("svc.rec.delayHint")} min={0} max={2000000} invalidText={t("svc.rec.numberInvalid")} />
                  <NumberField path={["services", i, "recovery", "resetAfterDays"]} label={t("svc.rec.reset")} helpKey="help.services.recovery.resetAfterDays" hint={t("svc.rec.resetHint")} min={0} max={24000} invalidText={t("svc.rec.numberInvalid")} />
                  <TextField path={["services", i, "recovery", "command"]} label={t("svc.rec.command")} helpKey="help.services.recovery.command" hint={t("svc.rec.commandHint")} ltr placeholder="[INSTALLDIR]notify.exe" />
                </Grid>
              </Advanced>
            </>
          )}
        </ListSection>
    </Screen>
  );
}
