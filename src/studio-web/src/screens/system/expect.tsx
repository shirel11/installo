import { Select } from "@fluentui/react-components";
import { Advanced, Grid } from "../../components/layout";
import { FieldShell, SelectField, TextField } from "../../components/fields";
import { useStore, useT } from "../../state/context";
import { ChoiceChecksField, ListSection, NumberField, text, useItems, useSystemStyles } from "./parts";

const KINDS = ["file", "registry", "service", "run", "http", "port", "shortcut", "environment"] as const;
type Kind = (typeof KINDS)[number];

const kindOf = (it: Record<string, unknown>): Kind => KINDS.find((k) => k in it) ?? "file";

/** What a new check of a kind starts with. */
const START: Record<Kind, unknown> = { file: "", registry: "", service: "", run: "", http: "http://localhost:8080/", port: 8080, shortcut: "", environment: "" };

/** The kinds that wait for the answer, so they have a time limit. */
const WAITS: readonly Kind[] = ["service", "run", "http", "port"];

/** Picks what the check looks at. Changing it starts the check again, keeping only when it runs. */
function KindField({ i, kind }: { i: number; kind: Kind }) {
  const t = useT();
  const store = useStore();
  const labels: Record<Kind, string> = {
    file: t("exp.kindFile"),
    registry: t("exp.kindRegistry"),
    service: t("exp.kindService"),
    run: t("exp.kindRun"),
    http: t("exp.kindHttp"),
    port: t("exp.kindPort"),
    shortcut: t("exp.kindShortcut"),
    environment: t("exp.kindEnvironment"),
  };
  return (
    <FieldShell path={["expect", i]} label={t("exp.kind")} helpKey="help.expect.kind">
      <Select
        value={kind}
        onChange={(_, d) => {
          const next = d.value as Kind;
          if (next === kind) return;
          store.edit((doc) => {
            const cur = doc.get(["expect", i]);
            const old = cur !== null && typeof cur === "object" ? (cur as Record<string, unknown>) : {};
            const item: Record<string, unknown> = { [next]: START[next] };
            if ("after" in old) item.after = old.after;
            if ("afterUninstall" in old && next !== "run" && next !== "http") item.afterUninstall = old.afterUninstall;
            return doc.replace(["expect", i], item);
          });
        }}
      >
        {KINDS.map((k) => (
          <option key={k} value={k}>
            {labels[k]}
          </option>
        ))}
      </Select>
    </FieldShell>
  );
}

/** Checks that `installo test` runs after the install: pick a kind, then fill in that kind's fields. */
export function ExpectSection() {
  const t = useT();
  const sys = useSystemStyles();
  const open = useItems("expect").length > 0;
  return (
    <Advanced title={t("exp.section")} forceOpen={open}>
      <ListSection
        section="expect"
        title={t("exp.section")}
        note={t("exp.note")}
        emptyText={t("exp.empty")}
        addLabel={t("exp.add")}
        newItem={() => ({ file: "" })}
        cardTitle={(it, i) => {
          const k = kindOf(it);
          return text(it[k]) ? `${k}: ${text(it[k])}` : t("exp.card", { n: i + 1 });
        }}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(it, i) => {
          const kind = kindOf(it);
          const base = ["expect", i];
          const timeout = WAITS.includes(kind);
          const uninstall = kind !== "run" && kind !== "http";
          return (
            <>
              <Grid>
                <KindField i={i} kind={kind} />
                {kind === "file" && (
                  <>
                    <TextField path={[...base, "file"]} label={t("exp.file")} helpKey="help.expect.file" ltr required placeholder="Acme.Agent.exe" />
                    <TextField path={[...base, "minVersion"]} label={t("exp.minVersion")} helpKey="help.expect.minVersion" ltr placeholder="1.4.0" />
                  </>
                )}
                {kind === "registry" && (
                  <>
                    <TextField path={[...base, "registry"]} label={t("exp.registry")} helpKey="help.expect.registry" ltr required placeholder="HKLM\Software\Acme" />
                    <TextField path={[...base, "name"]} label={t("exp.name")} helpKey="help.expect.name" ltr />
                    <TextField path={[...base, "equals"]} label={t("exp.equals")} helpKey="help.expect.equals" ltr />
                  </>
                )}
                {kind === "service" && (
                  <>
                    <TextField path={[...base, "service"]} label={t("exp.service")} helpKey="help.expect.service" ltr required placeholder="AcmeAgent" />
                    <SelectField
                      path={[...base, "status"]}
                      label={t("exp.status")}
                      helpKey="help.expect.serviceStatus"
                      options={[
                        { value: "running", label: t("exp.statusRunning") },
                        { value: "stopped", label: t("exp.statusStopped") },
                      ]}
                    />
                    <SelectField
                      path={[...base, "start"]}
                      label={t("exp.start")}
                      helpKey="help.expect.start"
                      options={[
                        { value: "auto", label: t("svc.startAuto") },
                        { value: "delayedAuto", label: t("svc.startDelayed") },
                        { value: "manual", label: t("svc.startManual") },
                        { value: "disabled", label: t("svc.startDisabled") },
                      ]}
                    />
                  </>
                )}
                {kind === "run" && (
                  <>
                    <TextField path={[...base, "run"]} label={t("exp.run")} helpKey="help.expect.run" ltr required placeholder="Acme.Agent.exe" />
                    <TextField path={[...base, "arguments"]} label={t("exp.arguments")} helpKey="help.expect.arguments" ltr placeholder="--version" />
                    <TextField path={[...base, "outputContains"]} label={t("exp.outputContains")} helpKey="help.expect.outputContains" />
                  </>
                )}
                {kind === "http" && (
                  <>
                    <TextField path={[...base, "http"]} label={t("exp.http")} helpKey="help.expect.http" hint={t("exp.httpHint")} ltr required placeholder="http://localhost:8080/health" />
                    <NumberField path={[...base, "status"]} label={t("exp.httpStatus")} helpKey="help.expect.httpStatus" hint={t("exp.httpStatusHint")} min={100} max={599} invalidText={t("exp.httpStatusInvalid")} />
                  </>
                )}
                {kind === "port" && (
                  <NumberField path={[...base, "port"]} label={t("exp.port")} helpKey="help.expect.port" min={1} max={65535} invalidText={t("exp.portInvalid")} />
                )}
                {kind === "shortcut" && (
                  <>
                    <TextField path={[...base, "shortcut"]} label={t("exp.shortcut")} helpKey="help.expect.shortcut" required placeholder="Acme Agent Console" />
                    <SelectField
                      path={[...base, "location"]}
                      label={t("exp.location")}
                      helpKey="help.expect.location"
                      emptyLabel={t("exp.locationAny")}
                      options={[
                        { value: "startMenu", label: t("exp.locationStart") },
                        { value: "desktop", label: t("exp.locationDesktop") },
                        { value: "startup", label: t("exp.locationStartup") },
                      ]}
                    />
                    <TextField path={[...base, "target"]} label={t("exp.target")} helpKey="help.expect.target" ltr />
                  </>
                )}
                {kind === "environment" && (
                  <>
                    <TextField path={[...base, "environment"]} label={t("exp.environment")} helpKey="help.expect.environment" ltr required placeholder="ACME_AGENT_HOME" />
                    <TextField path={[...base, "contains"]} label={t("exp.contains")} helpKey="help.expect.contains" ltr placeholder="[INSTALLDIR]" />
                  </>
                )}
              </Grid>
              {kind === "http" && text(it.http) !== "" && !/^https?:\/\/(localhost|127\.0\.0\.1|\[::1\])/.test(text(it.http)) && <p className={sys.warn} role="status">{t("exp.httpLocal")}</p>}
              <Advanced>
                <Grid>
                  {kind === "run" && <NumberField path={[...base, "exitCode"]} label={t("exp.exitCode")} helpKey="help.expect.exitCode" min={0} max={2147483647} invalidText={t("exp.exitCodeInvalid")} />}
                  {timeout && <NumberField path={[...base, "timeoutSeconds"]} label={t("exp.timeout")} helpKey="help.expect.timeoutSeconds" hint={t("exp.timeoutHint")} min={1} max={600} invalidText={t("exp.timeoutInvalid")} />}
                  {uninstall && (
                    <SelectField
                      path={[...base, "afterUninstall"]}
                      label={t("exp.afterUninstall")}
                      helpKey="help.expect.afterUninstall"
                      emptyLabel={t("exp.afterUninstallAbsent")}
                      options={[{ value: "ignore", label: t("exp.afterUninstallIgnore") }]}
                    />
                  )}
                </Grid>
                <ChoiceChecksField
                  path={[...base, "after"]}
                  label={t("exp.after")}
                  helpKey="help.expect.after"
                  defaults={["install"]}
                  options={[
                    { value: "install", label: t("exp.afterInstall") },
                    { value: "upgrade", label: t("exp.afterUpgrade") },
                    { value: "repair", label: t("exp.afterRepair") },
                  ]}
                />
              </Advanced>
            </>
          );
        }}
      </ListSection>
    </Advanced>
  );
}
