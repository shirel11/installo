import { Checkbox, makeStyles, tokens } from "@fluentui/react-components";
import { Advanced, Grid, Screen } from "../../components/layout";
import { HelpButton, SelectField, TextField, pathKey } from "../../components/fields";
import type { PathSegment } from "../../doc/yamlDoc";
import type { StringKey } from "../../i18n";
import { useStore, useStudio, useT } from "../../state/context";
import { space, typeScale } from "../../theme/tokens";
import { joinSummary, str, Suggestions, useInstalledFiles } from "./kit";
import { BoolField, ListSection, MapEditor } from "./parts";

const useStyles = makeStyles({
  fieldset: { border: "none", margin: 0, padding: 0, minWidth: 0 },
  legend: { padding: 0, fontWeight: 600, marginBlockEnd: space.s1 },
  checks: { display: "flex", flexWrap: "wrap", alignItems: "center", gap: space.s4 },
  note: { margin: 0, ...typeScale.caption, color: tokens.colorNeutralForeground2 },
});

export const SCRIPT_PHASES = ["install", "upgrade", "uninstall", "repair"] as const;
type Phase = (typeof SCRIPT_PHASES)[number];

const PHASE_LABEL: Record<Phase, StringKey> = { install: "scripts.whenInstall", upgrade: "scripts.whenUpgrade", uninstall: "scripts.whenUninstall", repair: "scripts.whenRepair" };

/** The phases a script's `when` stands for (install when it is missing). */
export function phasesOf(v: unknown): Phase[] {
  const listed = Array.isArray(v) ? v.map(str) : typeof v === "string" && v !== "" ? [v] : [];
  const known = listed.filter((p): p is Phase => (SCRIPT_PHASES as readonly string[]).includes(p));
  return known.length === 0 ? ["install"] : known;
}

/** When a script runs, as check boxes. One phase is written as text, several as a list; "install" alone is the default and removes the key. */
function WhenField({ i }: { i: number }) {
  const store = useStore();
  const t = useT();
  const { doc } = useStudio();
  const styles = useStyles();
  const path: PathSegment[] = ["scripts", i, "when"];
  const current = phasesOf(doc.get(path));
  const toggle = (phase: Phase, on: boolean) => {
    const set = new Set(current);
    if (on) set.add(phase);
    else set.delete(phase);
    const next = SCRIPT_PHASES.filter((p) => set.has(p));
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
        {SCRIPT_PHASES.map((p) => (
          <Checkbox key={p} label={t(PHASE_LABEL[p])} checked={current.includes(p)} onChange={(_, d) => toggle(p, d.checked === true)} />
        ))}
        <HelpButton path={path} helpKey="help.scripts.when" label={t("scripts.when")} />
      </div>
      {current.includes("install") && current.includes("upgrade") && <p className={styles.note} role="note">{t("scripts.installAndUpgrade")}</p>}
    </fieldset>
  );
}

/** Edits to installed config files, and scripts that run while installing, upgrading, repairing or uninstalling. */
export function ScriptsPage() {
  const t = useT();
  const files = useInstalledFiles(/\.(ps1|exe|cmd|bat)$/i);
  const configs = useInstalledFiles(/\.(json|xml|config)$/i);
  return (
    <Screen title={t("nav.scripts")} intro={t("page.scripts.intro")}>
      <Suggestions id="script-files" values={files} />
      <Suggestions id="config-files" values={configs} />
      <ListSection
        section="configEdits"
        title={t("cfg.section")}
        emptyText={t("cfg.empty")}
        addLabel={t("cfg.add")}
        newItem={() => ({ file: configs[0] ?? "", path: "" })}
        cardTitle={(it, i) => str(it.file) || t("cfg.card", { n: i + 1 })}
        summary={(it) => (str(it.path) ? joinSummary(str(it.path), str(it.value) ? `= ${str(it.value)}` : undefined) : undefined)}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(it, i) => {
          const format = str(it.format) || (/\.json$/i.test(str(it.file)) ? "json" : "xml");
          const remove = str(it.action) === "remove";
          return (
            <>
              <Grid>
                <TextField path={["configEdits", i, "file"]} label={t("cfg.file")} helpKey="help.configEdits.file" ltr required placeholder="appsettings.json" list="config-files" />
                <TextField path={["configEdits", i, "path"]} label={t("cfg.path")} helpKey="help.configEdits.path" ltr required placeholder="/Logging/Level" />
                <SelectField
                  path={["configEdits", i, "action"]}
                  label={t("cfg.action")}
                  helpKey="help.configEdits.action"
                  emptyLabel={t("cfg.actSet")}
                  options={[
                    { value: "ensure", label: t("cfg.actEnsure") },
                    { value: "add", label: t("cfg.actAdd") },
                    { value: "remove", label: t("cfg.actRemove") },
                  ]}
                />
                {(!remove || it.value !== undefined) && <TextField path={["configEdits", i, "value"]} label={t("cfg.value")} helpKey="help.configEdits.value" ltr />}
              </Grid>
              <Advanced forceOpen={it.namespaces !== undefined}>
                <Grid>
                  <SelectField path={["configEdits", i, "format"]} label={t("cfg.format")} helpKey="help.configEdits.format" emptyLabel={t("cfg.formatAuto")} options={["json", "xml"].map((x) => ({ value: x, label: x }))} />
                  <SelectField path={["configEdits", i, "type"]} label={t("cfg.type")} helpKey="help.configEdits.type" options={["string", "number", "boolean", "null", "raw"].map((x) => ({ value: x, label: x }))} />
                </Grid>
                {(format === "xml" || it.namespaces !== undefined) && (
                  <div role="group" aria-label={t("cfg.namespaces")}>
                    <strong>{t("cfg.namespaces")}</strong>
                    <MapEditor
                      path={["configEdits", i, "namespaces"]}
                      listLabel={t("cfg.namespaces")}
                      emptyText={t("cfg.nsEmpty")}
                      addLabel={t("cfg.nsAdd")}
                      newName="p"
                      nameLabel={t("cfg.nsPrefix")}
                      valueLabel={t("cfg.nsUri")}
                      nameHelp="help.configEdits.namespaces"
                      valueHelp="help.configEdits.namespaceUri"
                      namePattern={/^[A-Za-z_][A-Za-z0-9_.-]*$/}
                      nameInvalid={t("cfg.nsPrefixInvalid")}
                      rowLabel={(name) => t("cfg.nsRow", { name })}
                      removeLabel={(name) => t("system.remove", { name })}
                    />
                  </div>
                )}
              </Advanced>
            </>
          );
        }}
      </ListSection>

      <ListSection
        section="scripts"
        title={t("scripts.section")}
        note={t("scripts.note")}
        emptyText={t("scripts.empty")}
        addLabel={t("scripts.add")}
        newItem={() => ({ run: files.find((f) => /\.ps1$/i.test(f)) ?? "" })}
        cardTitle={(it, i) => str(it.run) || t("scripts.card", { n: i + 1 })}
        summary={(it) => joinSummary(phasesOf(it.when).map((p) => t(PHASE_LABEL[p])).join(", "), str(it.rollback) ? t("scripts.sumRollback") : t("scripts.sumNoRollback"))}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(_, i) => (
          <>
            <Grid>
              <TextField path={["scripts", i, "run"]} label={t("scripts.run")} helpKey="help.scripts.run" ltr required placeholder="scripts\setup.ps1" list="script-files" />
              <TextField path={["scripts", i, "arguments"]} label={t("scripts.arguments")} helpKey="help.scripts.arguments" ltr />
            </Grid>
            <WhenField i={i} />
            <Grid>
              <TextField path={["scripts", i, "rollback"]} label={t("scripts.rollback")} helpKey="help.scripts.rollback" hint={t("scripts.rollbackHint")} ltr placeholder="scripts\undo.ps1" list="script-files" />
            </Grid>
            <BoolField path={["scripts", i, "ignoreExitCode"]} label={t("scripts.ignoreExit")} helpKey="help.scripts.ignoreExitCode" />
            <Advanced>
              <Grid>
                  <TextField path={["scripts", i, "rollbackArguments"]} label={t("scripts.rollbackArguments")} helpKey="help.scripts.rollbackArguments" ltr />
              </Grid>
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
    </Screen>
  );
}
