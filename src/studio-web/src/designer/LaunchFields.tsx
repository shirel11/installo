// The fields of `ui.launchAfterInstall`, which is a path or an object { path, checked, text, when }. Every field works in both forms: a value that is
// not the default turns the short string into the object (and back to the string when everything but the path is the default again).
import { Checkbox, Input, makeStyles } from "@fluentui/react-components";
import { useEffect, useState, type ComponentProps } from "react";
import { FieldShell, TextField } from "../components/fields";
import { useStore, useStudio, useT } from "../state/context";
import { ConditionBuilder } from "./ConditionBuilder";
import { LangField } from "./LangField";
import { LAUNCH_PATH, launchPathOf, readLaunch, setLaunch, type LaunchState } from "./launch";
import { useController } from "./useController";
import { useConditionFields, useCurrentScreen } from "./WhenField";

const useStyles = makeStyles({
  group: { display: "flex", flexDirection: "column", gap: "12px", minWidth: 0 },
  note: { margin: 0, fontSize: "12px", lineHeight: "16px" },
});

/** The program to start. Reads and writes the string, or the `path` key of the object. */
export function LaunchProgramField(props: Omit<ComponentProps<typeof TextField>, "path" | "required">) {
  const { doc } = useStudio();
  const raw = doc.get(LAUNCH_PATH);
  // In the object form the path is required: an emptied box writes an empty path (the build reports it) instead of dropping the other settings.
  return <TextField {...props} path={launchPathOf(raw)} required={readLaunch(raw).object} />;
}

/**
 * A text of the object form, written through `setLaunch`: typing one while the document holds the short string turns the setting into the object,
 * and clearing the last one turns it back into the string.
 */
function LaunchTextField({ prop, label, hint, ltr, disabled }: { prop: "text"; label: string; hint?: string; ltr?: boolean; disabled?: boolean }) {
  const store = useStore();
  const ctl = useController();
  const { doc } = useStudio();
  const launch = readLaunch(doc.get(LAUNCH_PATH));
  const value = launch[prop];
  const [draft, setDraft] = useState(value);
  useEffect(() => setDraft(value), [value]);
  const commit = () => {
    const v = draft.trim();
    if (v === value) return;
    ctl.history.boundary();
    store.edit(setLaunch(launch, { [prop]: v }));
  };
  return (
    <FieldShell path={[...LAUNCH_PATH, prop]} label={label} hint={hint} ltr={ltr}>
      <Input value={draft} disabled={disabled} dir={ltr ? "ltr" : undefined} onChange={(_, d) => setDraft(d.value)} onBlur={commit} onKeyDown={(e) => e.key === "Enter" && commit()} />
    </FieldShell>
  );
}

/** The condition of the launch check box, written through `setLaunch` (an empty condition goes back to the short string when nothing else is set). */
function LaunchWhen({ launch, disabled }: { launch: LaunchState; disabled: boolean }) {
  const t = useT();
  const store = useStore();
  const ctl = useController();
  const fields = useConditionFields();
  const screen = useCurrentScreen();
  return (
    <div data-path={[...LAUNCH_PATH, "when"].join(".")} onFocus={() => store.setActivePath([...LAUNCH_PATH, "when"])}>
      <ConditionBuilder
        value={launch.when === "" ? undefined : launch.when}
        onChange={(next) => {
          ctl.history.boundary();
          store.edit(setLaunch(launch, { when: next ?? "" }));
        }}
        fields={fields}
        currentScreen={screen}
        label={t("designer.launch.when")}
        hint={t("designer.launch.whenHint")}
        disabled={disabled}
      />
    </div>
  );
}

/** Checked by default, caption and condition of the launch check box. */
export function LaunchSettings() {
  const t = useT();
  const store = useStore();
  const ctl = useController();
  const styles = useStyles();
  const { doc } = useStudio();
  const launch: LaunchState = readLaunch(doc.get(LAUNCH_PATH));
  const none = launch.path === "";
  return (
    <div className={styles.group} data-launch-settings="">
      <Checkbox
        label={t("designer.launch.checked")}
        checked={launch.checked}
        disabled={none}
        onChange={(_, d) => {
          ctl.history.boundary();
          store.edit(setLaunch(launch, { checked: d.checked === true }));
        }}
      />
      {launch.object ? (
        <LangField path={[...LAUNCH_PATH, "text"]} label={t("designer.launch.text")} hint={t("designer.launch.textHint")} />
      ) : (
        // A plain caption typed while the canvas shows another language would become the default text; the translation comes after the default.
        <LaunchTextField prop="text" label={t("designer.launch.text")} hint={ctl.translating ? t("designer.launch.textDefaultFirst") : t("designer.launch.textHint")} disabled={none || ctl.translating} />
      )}
      <LaunchWhen launch={launch} disabled={none} />
      <p className={styles.note}>{t("designer.launch.objectNote")}</p>
    </div>
  );
}
