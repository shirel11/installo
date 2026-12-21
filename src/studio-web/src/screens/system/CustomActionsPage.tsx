import { Select } from "@fluentui/react-components";
import { Advanced, Grid, Screen } from "../../components/layout";
import { FieldShell, SelectField, TextField } from "../../components/fields";
import { composeEdits, type PathSegment, type YamlDoc } from "../../doc/yamlDoc";
import type { StringKey } from "../../i18n";
import { useStore, useT } from "../../state/context";
import { joinSummary, str, Suggestions, useKitStyles } from "./kit";
import { BoolField, ChoiceChecksField, ListSection, NumberField, useItems } from "./parts";

/** The keys that name what an action runs; exactly one is set. */
export const CA_KINDS = ["dll", "exe", "dotnet", "setProperty", "setDirectory"] as const;
export type CaKind = (typeof CA_KINDS)[number];

const KIND_LABEL: Record<CaKind, StringKey> = { dll: "ca.kindDll", exe: "ca.kindExe", dotnet: "ca.kindDotnet", setProperty: "ca.kindSetProperty", setDirectory: "ca.kindSetDirectory" };
const TARGET_LABEL: Record<CaKind, StringKey> = { dll: "ca.dll", exe: "ca.exe", dotnet: "ca.dotnet", setProperty: "ca.setProperty", setDirectory: "ca.setDirectory" };
const TARGET_PLACEHOLDER: Record<CaKind, string> = { dll: "native\\Contoso.Native.dll", exe: "tools\\prepare.exe", dotnet: "setup-actions\\bin\\Release\\net8.0\\Contoso.Setup.Actions.dll", setProperty: "SERVICE_URL", setDirectory: "LOGDIR" };
const EXECUTE_LABEL: Record<string, StringKey> = { immediate: "ca.exeImmediate", deferred: "ca.exeDeferred", rollback: "ca.exeRollback", commit: "ca.exeCommit" };
const PHASES = ["install", "upgrade", "uninstall", "repair"] as const;
const PHASE_LABEL: Record<(typeof PHASES)[number], StringKey> = { install: "scripts.whenInstall", upgrade: "scripts.whenUpgrade", uninstall: "scripts.whenUninstall", repair: "scripts.whenRepair" };
/** Standard actions that are common neighbours, for the before and after pickers. */
const STANDARD_ACTIONS = ["AppSearch", "LaunchConditions", "CostFinalize", "InstallValidate", "InstallInitialize", "RemoveFiles", "InstallFiles", "WriteRegistryValues", "InstallServices", "StartServices", "PublishProduct", "InstallFinalize"];

const isSetter = (k: CaKind): boolean => k === "setProperty" || k === "setDirectory";
/** What the kind key holds: a .dll file (dll, dotnet), an .exe file, or a name (the setters). */
const valueFamily = (k: CaKind): string => (k === "dll" || k === "dotnet" ? "dll" : k === "exe" ? "exe" : "name");

/** The kind of an action: the first kind key it has (dotnet when none is set yet). */
export function kindOf(it: Record<string, unknown>): CaKind {
  return CA_KINDS.find((k) => k in it) ?? "dotnet";
}

/** Where an action runs: setters are always immediate, the others are deferred unless `execute` says otherwise. */
export function executeOf(it: Record<string, unknown>): string {
  const k = kindOf(it);
  if (isSetter(k)) return "immediate";
  return str(it.execute) || "deferred";
}

/** The phases an action's `when` lists (none means every time). */
const phasesOf = (v: unknown): string[] => (Array.isArray(v) ? v.map(str) : typeof v === "string" && v !== "" ? [v] : []);

/** Keys that only fit some kinds: what a switch to `next` removes. */
function keysToDrop(next: CaKind): string[] {
  const drop: string[] = [];
  if (next !== "dll" && next !== "dotnet") drop.push("entry");
  if (next !== "exe") drop.push("arguments");
  if (!isSetter(next)) drop.push("value");
  if (next !== "dotnet") drop.push("dotnetVersion");
  // A setter is always immediate: its own key and the deferred only keys go.
  if (isSetter(next)) drop.push("execute", "data", "impersonate");
  return drop;
}

/**
 * The edits that switch action `i` to another kind: the kind key is renamed (its text is kept when both kinds take the
 * same kind of value: a DLL file for dll and dotnet, a name for the two setters), and the keys that do not fit go.
 */
export function switchKind(d: YamlDoc, i: number, next: CaKind): ReturnType<YamlDoc["set"]> {
  const base: PathSegment[] = ["customActions", i];
  const item = d.get(base);
  const it = item !== null && typeof item === "object" && !Array.isArray(item) ? (item as Record<string, unknown>) : {};
  const current = CA_KINDS.find((k) => k in it);
  if (current === next) return [];
  const sameValue = current !== undefined && valueFamily(current) === valueFamily(next);
  const steps: Array<(x: YamlDoc) => ReturnType<YamlDoc["set"]>> = [];
  if (current === undefined) steps.push((x) => x.set([...base, next], ""));
  else {
    steps.push((x) => x.renameKey([...base, current], next));
    if (!sameValue) steps.push((x) => x.set([...base, next], ""));
  }
  // Another stray kind key (a file with two kinds) goes too, so exactly one is left.
  for (const k of CA_KINDS) if (k !== next && k !== current && k in it) steps.push((x) => x.remove([...base, k]));
  for (const k of keysToDrop(next)) if (k in it) steps.push((x) => x.remove([...base, k]));
  return composeEdits(d.text, steps);
}

/** The edits that set where action `i` runs, removing what the new choice does not allow. */
export function setExecute(d: YamlDoc, i: number, value: string): ReturnType<YamlDoc["set"]> {
  const base: PathSegment[] = ["customActions", i];
  const steps: Array<(x: YamlDoc) => ReturnType<YamlDoc["set"]>> = [];
  steps.push((x) => (value === "" ? (x.has([...base, "execute"]) ? x.remove([...base, "execute"]) : []) : x.set([...base, "execute"], value)));
  if (value === "immediate") {
    for (const k of ["data", "impersonate"]) if (d.has([...base, k])) steps.push((x) => x.remove([...base, k]));
  } else {
    const seq = str(d.get([...base, "sequence"]));
    if (seq === "ui" || seq === "both") steps.push((x) => x.remove([...base, "sequence"]));
  }
  return composeEdits(d.text, steps);
}

/** The kind of action `i` as a choice. */
function KindField({ i, kind }: { i: number; kind: CaKind }) {
  const store = useStore();
  const t = useT();
  const path: PathSegment[] = ["customActions", i];
  return (
    <FieldShell path={path} label={t("ca.kind")} helpKey="help.customActions.kind">
      <Select value={kind} onChange={(_, d) => store.edit((x) => switchKind(x, i, d.value as CaKind))}>
        {CA_KINDS.map((k) => (
          <option key={k} value={k}>
            {t(KIND_LABEL[k])}
          </option>
        ))}
      </Select>
    </FieldShell>
  );
}

/** Where action `i` runs (deferred when the key is missing). */
function ExecuteField({ i, value }: { i: number; value: string }) {
  const store = useStore();
  const t = useT();
  const path: PathSegment[] = ["customActions", i, "execute"];
  return (
    <FieldShell path={path} label={t("ca.execute")} helpKey="help.customActions.execute">
      <Select value={value} onChange={(_, d) => store.edit((x) => setExecute(x, i, d.value))}>
        <option value="">{t("ca.exeDeferred")}</option>
        {value !== "" && !(value in EXECUTE_LABEL) && <option value={value}>{value}</option>}
        {["immediate", "deferred", "rollback", "commit"]
          .filter((v) => v !== "deferred" || value === "deferred")
          .map((v) => (
            <option key={v} value={v}>
              {t(EXECUTE_LABEL[v]!)}
            </option>
          ))}
      </Select>
    </FieldShell>
  );
}

/** Custom actions: native DLL functions, stored programs, C# methods and setters. */
export function CustomActionsPage() {
  const t = useT();
  const kit = useKitStyles();
  const items = useItems("customActions");
  const neighbours = [...STANDARD_ACTIONS, ...items.map((it) => str(it.id)).filter((x) => x !== "")];
  return (
    <Screen title={t("nav.customActions")} intro={t("page.customActions.intro")}>
      <Suggestions id="ca-neighbours" values={[...new Set(neighbours)]} />
      <ListSection
        section="customActions"
        title={t("ca.section")}
        note={t("ca.note")}
        emptyText={t("ca.empty")}
        addLabel={t("ca.add")}
        newItem={() => ({ id: "", dotnet: "", entry: "" })}
        cardTitle={(it, i) => str(it.id) || t("ca.card", { n: i + 1 })}
        summary={(it) => joinSummary(t(KIND_LABEL[kindOf(it)]), t(EXECUTE_LABEL[executeOf(it)] ?? "ca.exeDeferred"), phasesOf(it.when).map((p) => (p in PHASE_LABEL ? t(PHASE_LABEL[p as keyof typeof PHASE_LABEL]) : p)).join(", "))}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(it, i) => {
          const base: PathSegment[] = ["customActions", i];
          const kind = kindOf(it);
          const setter = isSetter(kind);
          const execute = executeOf(it);
          const immediate = execute === "immediate";
          const phases = phasesOf(it.when);
          return (
            <>
              <Grid>
                <TextField path={[...base, "id"]} label={t("ca.id")} helpKey="help.customActions.id" ltr required placeholder="MigrateDatabase" />
                <KindField i={i} kind={kind} />
                <TextField path={[...base, kind]} label={t(TARGET_LABEL[kind])} helpKey={`help.customActions.${kind}`} hint={setter ? undefined : t("ca.fileHint")} ltr required placeholder={TARGET_PLACEHOLDER[kind]} />
                {(kind === "dll" || kind === "dotnet") && (
                  <TextField path={[...base, "entry"]} label={kind === "dll" ? t("ca.entryDll") : t("ca.entryDotnet")} helpKey="help.customActions.entry" ltr required placeholder={kind === "dll" ? "ReadHardwareId" : "Contoso.Setup.Actions.Database.Migrate"} />
                )}
                {kind === "exe" && <TextField path={[...base, "arguments"]} label={t("ca.arguments")} helpKey="help.customActions.arguments" ltr placeholder={'--quiet --target "[INSTALLDIR]"'} />}
                {setter && <TextField path={[...base, "value"]} label={t("ca.value")} helpKey="help.customActions.value" ltr required placeholder="[CommonAppDataFolder]Contoso\" />}
                {!setter && <ExecuteField i={i} value={str(it.execute)} />}
              </Grid>
              {setter && <p className={kit.note}>{t("ca.setterImmediate")}</p>}
              <ChoiceChecksField path={[...base, "when"]} label={t("ca.when")} helpKey="help.customActions.when" options={PHASES.map((p) => ({ value: p, label: t(PHASE_LABEL[p]) }))} />
              {phases.length === 0 && <p className={kit.note}>{t("ca.whenAll")}</p>}
              {phases.includes("install") && phases.includes("upgrade") && <p className={kit.warn} role="status">{t("ca.installAndUpgrade")}</p>}
              {!immediate && (
                <Grid>
                  <TextField path={[...base, "data"]} label={t("ca.data")} helpKey="help.customActions.data" hint={t("ca.dataHint")} ltr placeholder="DIR=[INSTALLDIR];SERVER=[DB_SERVER]" />
                </Grid>
              )}
              <Advanced>
                <Grid>
                  {immediate && (
                    <SelectField
                      path={[...base, "sequence"]}
                      label={t("ca.sequence")}
                      helpKey="help.customActions.sequence"
                      emptyLabel={t("ca.seqExecute")}
                      options={[
                        { value: "ui", label: t("ca.seqUi") },
                        { value: "both", label: t("ca.seqBoth") },
                      ]}
                    />
                  )}
                  <TextField path={[...base, "before"]} label={t("ca.before")} helpKey="help.customActions.before" ltr list="ca-neighbours" />
                  <TextField path={[...base, "after"]} label={t("ca.after")} helpKey="help.customActions.after" ltr list="ca-neighbours" />
                  <TextField path={[...base, "condition"]} label={t("ca.condition")} helpKey="help.customActions.condition" ltr />
                  <TextField path={[...base, "feature"]} label={t("ca.feature")} helpKey="help.customActions.feature" ltr />
                  {kind === "dotnet" && (
                    <NumberField path={[...base, "dotnetVersion"]} label={t("ca.dotnetVersion")} helpKey="help.customActions.dotnetVersion" hint={t("ca.dotnetVersionHint")} min={8} max={99} invalidText={t("ca.dotnetVersionInvalid")} />
                  )}
                </Grid>
                {str(it.before) !== "" && str(it.after) !== "" && <p className={kit.warn} role="status">{t("ca.beforeAndAfter")}</p>}
                {!immediate && <BoolField path={[...base, "impersonate"]} label={t("ca.impersonate")} helpKey="help.customActions.impersonate" />}
                <BoolField path={[...base, "continueOnError"]} label={t("ca.continueOnError")} helpKey="help.customActions.continueOnError" />
                {(phases.includes("uninstall") || it.duringUpgrade !== undefined) && <BoolField path={[...base, "duringUpgrade"]} label={t("ca.duringUpgrade")} helpKey="help.customActions.duringUpgrade" />}
              </Advanced>
            </>
          );
        }}
      </ListSection>
    </Screen>
  );
}
