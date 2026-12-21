import { Select } from "@fluentui/react-components";
import { Advanced, Grid } from "../../components/layout";
import { FieldShell, TextField } from "../../components/fields";
import type { PathSegment } from "../../doc/yamlDoc";
import { useStore, useStudio, useT } from "../../state/context";
import { BoolField, ChoiceChecksField, ListSection, SecretNameField, text, useItemsAt, useSystemStyles } from "./parts";

const PROPERTY_NAME = /^[A-Z_][A-Z0-9_.]*$/;

/** One of the connections' ids, for the script's connection select. */
function ConnectionField({ i, ids }: { i: number; ids: string[] }) {
  const store = useStore();
  const t = useT();
  const { doc } = useStudio();
  const path: PathSegment[] = ["sql", "scripts", i, "connection"];
  const current = text(doc.get(path));
  return (
    <FieldShell path={path} label={t("sql.connection")} helpKey="help.sql.scripts.connection" required>
      <Select value={current} onChange={(_, d) => store.setField([...path], d.value)}>
        {current === "" && <option value=""></option>}
        {current !== "" && !ids.includes(current) && <option value={current}>{current}</option>}
        {ids.map((id) => (
          <option key={id} value={id}>
            {id}
          </option>
        ))}
      </Select>
    </FieldShell>
  );
}

/** A script comes from a file next to the YAML or from an installed file: this switches the key that holds it. */
function SourceField({ i, kind }: { i: number; kind: "file" | "installedFile" }) {
  const store = useStore();
  const t = useT();
  const base: PathSegment[] = ["sql", "scripts", i];
  return (
    <FieldShell path={base} label={t("sql.source")} helpKey="help.sql.scripts.source">
      <Select
        value={kind}
        onChange={(_, d) => {
          const next = d.value;
          store.edit((x) => (next === kind ? [] : x.has([...base, kind]) ? x.renameKey([...base, kind], next) : x.insertKey(base, next, "")));
        }}
      >
        <option value="file">{t("sql.sourceFile")}</option>
        <option value="installedFile">{t("sql.sourceInstalled")}</option>
      </Select>
    </FieldShell>
  );
}

/** SQL Server scripts: connections (secrets are property names only) and the scripts that use them. */
export function SqlSection() {
  const t = useT();
  const sys = useSystemStyles();
  const connections = useItemsAt(["sql", "connections"]);
  const scripts = useItemsAt(["sql", "scripts"]);
  const ids = connections.map((c) => text(c.id)).filter((x) => x !== "");
  return (
    <Advanced title={t("sql.section")} forceOpen={connections.length + scripts.length > 0}>
      <p className={sys.note}>{t("sql.note")}</p>
      <ListSection
        inline
        section="connections"
        path={["sql", "connections"]}
        title={t("sql.connections")}
        emptyText={t("sql.connectionsEmpty")}
        addLabel={t("sql.connectionAdd")}
        newItem={() => ({ id: "", server: "", database: "" })}
        cardTitle={(it, i) => text(it.id) || t("sql.connectionCard", { n: i + 1 })}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(it, i) => {
          const base = ["sql", "connections", i];
          const sqlAuth = text(it.auth) === "sql";
          return (
            <>
              <Grid>
                <TextField path={[...base, "id"]} label={t("sql.id")} helpKey="help.sql.connections.id" ltr required placeholder="main" />
                <TextField path={[...base, "server"]} label={t("sql.server")} helpKey="help.sql.connections.server" hint={t("sql.serverHint")} ltr required placeholder="[DB_SERVER]" />
                <TextField path={[...base, "database"]} label={t("sql.database")} helpKey="help.sql.connections.database" ltr required placeholder="AcmeDb" />
                <FieldShell path={[...base, "auth"]} label={t("sql.auth")} helpKey="help.sql.connections.auth">
                  <AuthSelect base={base} sql={sqlAuth} />
                </FieldShell>
              </Grid>
              {sqlAuth && (
                <Grid>
                  <SecretNameField
                    path={[...base, "userProperty"]}
                    label={t("sql.userProperty")}
                    helpKey="help.sql.connections.userProperty"
                    hint={t("sql.propertyHint")}
                    pattern={PROPERTY_NAME}
                    placeholder="DB_USER"
                    invalidText={t("sql.propertyInvalid")}
                    literalText={t("sql.propertyLiteral")}
                    required
                  />
                  <SecretNameField
                    path={[...base, "passwordProperty"]}
                    label={t("sql.passwordProperty")}
                    helpKey="help.sql.connections.passwordProperty"
                    hint={t("sql.propertyHint")}
                    pattern={PROPERTY_NAME}
                    placeholder="DB_PASSWORD"
                    invalidText={t("sql.propertyInvalid")}
                    literalText={t("sql.propertyLiteral")}
                    required
                  />
                </Grid>
              )}
              <Advanced>
                <BoolField path={[...base, "encrypt"]} label={t("sql.encrypt")} helpKey="help.sql.connections.encrypt" defaultValue />
                <BoolField path={[...base, "trustServerCertificate"]} label={t("sql.trust")} helpKey="help.sql.connections.trustServerCertificate" />
                <BoolField path={[...base, "createDatabase"]} label={t("sql.create")} helpKey="help.sql.connections.createDatabase" />
                <Grid>
                  <TextField path={[...base, "versionTable"]} label={t("sql.versionTable")} helpKey="help.sql.connections.versionTable" ltr placeholder="dbo.InstalloScriptVersions" />
                </Grid>
                {it.encrypt === false && <p className={sys.warn} role="status">{t("sql.encryptOff")}</p>}
                {it.trustServerCertificate === true && <p className={sys.warn} role="status">{t("sql.trustOn")}</p>}
              </Advanced>
            </>
          );
        }}
      </ListSection>

      <ListSection
        inline
        section="scripts"
        path={["sql", "scripts"]}
        title={t("sql.scripts")}
        emptyText={t("sql.scriptsEmpty")}
        addLabel={t("sql.scriptAdd")}
        newItem={() => ({ connection: ids[0] ?? "", file: "" })}
        cardTitle={(it, i) => text(it.file) || text(it.installedFile) || t("sql.scriptCard", { n: i + 1 })}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(it, i) => {
          const base = ["sql", "scripts", i];
          const kind = "installedFile" in it ? "installedFile" : "file";
          return (
            <>
              <Grid>
                <ConnectionField i={i} ids={ids} />
                <SourceField i={i} kind={kind} />
                <TextField path={[...base, kind]} label={kind === "file" ? t("sql.file") : t("sql.installedFile")} helpKey={kind === "file" ? "help.sql.scripts.file" : "help.sql.scripts.installedFile"} ltr required placeholder={kind === "file" ? "sql/001-schema.sql" : "sql\\001-schema.sql"} />
              </Grid>
              {ids.length === 0 && <p className={sys.warn} role="status">{t("sql.noConnections")}</p>}
              <ChoiceChecksField
                path={[...base, "when"]}
                label={t("sql.when")}
                helpKey="help.sql.scripts.when"
                defaults={["install"]}
                options={[
                  { value: "install", label: t("scripts.whenInstall") },
                  { value: "uninstall", label: t("scripts.whenUninstall") },
                  { value: "repair", label: t("scripts.whenRepair") },
                ]}
              />
              <Grid>
                <TextField path={[...base, "rollback"]} label={t("sql.rollback")} helpKey="help.sql.scripts.rollback" ltr placeholder="sql/001-schema-undo.sql" />
              </Grid>
              <BoolField path={[...base, "continueOnError"]} label={t("sql.continueOnError")} helpKey="help.sql.scripts.continueOnError" />
              <Advanced forceOpen={it.version !== undefined || it.ifDatabaseExists !== undefined}>
                <Grid>
                  <TextField path={[...base, "version"]} label={t("sql.version")} helpKey="help.sql.scripts.version" hint={t("sql.versionHint")} ltr placeholder="1" />
                  <TextField path={[...base, "feature"]} label={t("sql.feature")} helpKey="help.sql.scripts.feature" ltr />
                </Grid>
                <BoolField path={[...base, "ifDatabaseExists"]} label={t("sql.ifDatabaseExists")} helpKey="help.sql.scripts.ifDatabaseExists" />
              </Advanced>
            </>
          );
        }}
      </ListSection>
    </Advanced>
  );
}

/** windows (the default) or sql. Choosing windows removes the key. */
function AuthSelect({ base, sql }: { base: PathSegment[]; sql: boolean }) {
  const store = useStore();
  const t = useT();
  return (
    <Select
      value={sql ? "sql" : "windows"}
      onChange={(_, d) => (d.value === "windows" ? store.setField([...base, "auth"], "", { removeWhenEmpty: true }) : store.setField([...base, "auth"], "sql"))}
    >
      <option value="windows">{t("sql.authWindows")}</option>
      <option value="sql">{t("sql.authSql")}</option>
    </Select>
  );
}

/** Several instances of the product on one machine: the property name and one card per extra instance. */
export function InstancesSection() {
  const t = useT();
  const sys = useSystemStyles();
  const { doc } = useStudio();
  return (
    <Advanced title={t("inst.section")} forceOpen={doc.has(["instances"])}>
      <p className={sys.note}>{t("inst.note")}</p>
      <Grid>
        <TextField path={["instances", "property"]} label={t("inst.property")} helpKey="help.instances.property" hint={t("inst.propertyHint")} ltr required placeholder="INSTANCEID" />
      </Grid>
      <ListSection
        inline
        section="list"
        path={["instances", "list"]}
        title={t("inst.list")}
        emptyText={t("inst.empty")}
        addLabel={t("inst.add")}
        newItem={() => ({ id: "" })}
        cardTitle={(it, i) => text(it.id) || t("inst.card", { n: i + 1 })}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(it, i) => (
          <>
            <Grid>
              <TextField path={["instances", "list", i, "id"]} label={t("inst.id")} helpKey="help.instances.list.id" ltr required placeholder="Test" />
              <TextField path={["instances", "list", i, "productName"]} label={t("inst.productName")} helpKey="help.instances.list.productName" />
            </Grid>
            {text(it.id) !== "" && <p className={sys.note}>{t("inst.usage", { id: text(it.id) })}</p>}
            <Advanced>
              <TextField path={["instances", "list", i, "installDir"]} label={t("inst.installDir")} helpKey="help.instances.list.installDir" hint={t("inst.installDirHint")} ltr />
            </Advanced>
          </>
        )}
      </ListSection>
    </Advanced>
  );
}
