import { Advanced, Grid, Screen } from "../components/layout";
import { SelectField, TextField } from "../components/fields";
import { useT } from "../state/context";
import { ListSection, TriStateField, text } from "./system/parts";

const ROOTS = ["HKLM", "HKCU", "HKCR", "HKU", "HKMU"];
const TYPES = ["string", "expandString", "dword", "qword", "multiString", "binary"];

/** Registry values and environment variables: two lists, simple forms, the rare keys under Advanced. */
export function RegistryScreen() {
  const t = useT();
  return (
    <Screen title={t("registry.title")} intro={t("registry.intro")}>
      <ListSection
        section="registry"
        title={t("reg.section")}
        emptyText={t("reg.empty")}
        addLabel={t("reg.add")}
        newItem={() => ({ root: "HKLM", key: "", value: "" })}
        cardTitle={(it, i) => (text(it.key) ? `${text(it.root)}\\${text(it.key)}${text(it.name) ? ` : ${text(it.name)}` : ""}` : t("reg.card", { n: i + 1 }))}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(_, i) => (
          <>
            <Grid>
              <SelectField path={["registry", i, "root"]} label={t("reg.root")} helpKey="help.registry.root" required options={ROOTS.map((r) => ({ value: r, label: r }))} />
              <TextField path={["registry", i, "key"]} label={t("reg.key")} helpKey="help.registry.key" ltr required />
              <TextField path={["registry", i, "name"]} label={t("reg.name")} helpKey="help.registry.name" ltr />
              <TextField path={["registry", i, "value"]} label={t("reg.value")} helpKey="help.registry.value" ltr required />
            </Grid>
            <Advanced>
              <Grid>
                <SelectField path={["registry", i, "type"]} label={t("reg.type")} helpKey="help.registry.type" options={TYPES.map((x) => ({ value: x, label: x }))} />
                <TextField path={["registry", i, "feature"]} label={t("reg.feature")} helpKey="help.registry.feature" ltr />
              </Grid>
            </Advanced>
          </>
        )}
      </ListSection>
      <ListSection
        section="environment"
        title={t("env.section")}
        emptyText={t("env.empty")}
        addLabel={t("env.add")}
        newItem={() => ({ name: "", value: "" })}
        cardTitle={(it, i) => text(it.name) || t("env.card", { n: i + 1 })}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(_, i) => (
          <>
            <Grid>
              <TextField path={["environment", i, "name"]} label={t("env.name")} helpKey="help.environment.name" ltr required />
              <TextField path={["environment", i, "value"]} label={t("env.value")} helpKey="help.environment.value" ltr required />
              <SelectField
                path={["environment", i, "action"]}
                label={t("env.action")}
                helpKey="help.environment.action"
                options={[
                  { value: "set", label: t("env.actionSet") },
                  { value: "append", label: t("env.actionAppend") },
                  { value: "prepend", label: t("env.actionPrepend") },
                ]}
              />
            </Grid>
            <Advanced>
              <TriStateField
                path={["environment", i, "system"]}
                label={t("env.system")}
                helpKey="help.environment.system"
                options={[
                  { value: "", label: t("env.systemDefault") },
                  { value: "true", label: t("env.systemMachine") },
                  { value: "false", label: t("env.systemUser") },
                ]}
              />
            </Advanced>
          </>
        )}
      </ListSection>
    </Screen>
  );
}
