// What the properties pane offers for a built-in part: its own texts (written as `ui.strings` overrides of the canvas language), and the
// document value the part shows (the license file, the program to launch).
import { Input, makeStyles, tokens } from "@fluentui/react-components";
import { useEffect, useState } from "react";
import { FieldShell, TextField } from "../components/fields";
import type { StringKey } from "../i18n";
import { useStudio, useT } from "../state/context";
import type { PartName } from "../screens/experience/blocks";
import { isolateRuns } from "./replica";
import { useController } from "./useController";
import { str } from "../doc/model";

/** The texts of the installer window each part draws, by `ui.strings` key. */
export const PART_STRINGS: Partial<Record<PartName, readonly string[]>> = {
  upgradeNotice: ["UpgradeText"],
  licenseAccept: ["LicenseAccept"],
  folderPicker: ["FolderLabel"],
  summary: ["ReadyProduct", "ReadyFolder", "ReadyAdmin"],
  progressStatus: ["ProgressPrepare"],
  resultMessage: ["DoneReboot"],
  launchApp: ["Launch"],
  maintenanceOptions: ["MaintRepair", "MaintRepairDesc", "MaintRemove", "MaintRemoveDesc"],
  errorDetails: ["FailCode", "FailNoDetail"],
  logLink: ["CopyDetails"],
};

const useStyles = makeStyles({
  group: { display: "flex", flexDirection: "column", gap: "12px", minWidth: 0 },
  head: { margin: 0, fontSize: "12px", lineHeight: "16px", fontWeight: 600, color: tokens.colorNeutralForeground2 },
  note: { margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground2 },
});

/** One built-in text: empty keeps the installer's own text; a text replaces it for the canvas language. */
function OverrideField({ name }: { name: string }) {
  const ctl = useController();
  const t = useT();
  const key = `Eui.${name}`;
  const value = ctl.overrides[key] ?? "";
  const [draft, setDraft] = useState(value);
  useEffect(() => setDraft(value), [value]);
  const commit = () => {
    if (draft !== value) ctl.setOverride(key, draft.trim());
  };
  return (
    <FieldShell path={["ui", "strings", ctl.culture, key]} label={t(`designer.str.${name}` as StringKey)} helpKey="help.ui.strings">
      <Input
        value={draft}
        placeholder={isolateRuns(ctl.builtInString(key))}
        dir={ctl.lang === "he" ? "rtl" : "ltr"}
        onChange={(_, d) => setDraft(d.value)}
        onBlur={commit}
        onKeyDown={(e) => e.key === "Enter" && commit()}
      />
    </FieldShell>
  );
}

/** Fields of the selected built-in part. */
export function PartProperties({ part }: { part: PartName | undefined }) {
  const t = useT();
  const styles = useStyles();
  const ctl = useController();
  const { doc } = useStudio();
  if (!part) return null;
  const keys = PART_STRINGS[part] ?? [];
  const launchSet = str(doc.get(["ui", "launchAfterInstall"])) !== "";
  return (
    <>
      {part === "licenseText" && (
        <div className={styles.group} role="group" aria-label={t("designer.props.content")}>
          <h4 className={styles.head}>{t("designer.props.content")}</h4>
          <TextField path={["product", "license"]} label={t("designer.props.licenseFile")} helpKey="designer.help.licenseFile" ltr refType="file" placeholder="LICENSE.md" />
          <p className={styles.note}>{t("designer.props.licenseTextNote")}</p>
        </div>
      )}
      {part === "progressBar" && <p className={styles.note}>{t("designer.props.barNote")}</p>}
      {part === "launchApp" && (
        <div className={styles.group} role="group" aria-label={t("designer.launch.program")}>
          <h4 className={styles.head}>{t("designer.launch.program")}</h4>
          <TextField path={["ui", "launchAfterInstall"]} label={t("designer.launch.program")} helpKey="help.ui.launchAfterInstall" ltr refType="file" placeholder="MyApp.exe" />
          <p className={styles.note} data-launch-note="">{launchSet ? t("designer.launch.note") : t("designer.launch.notSet")}</p>
        </div>
      )}
      {keys.length > 0 && (
        <div className={styles.group} role="group" aria-label={t("designer.props.builtinTexts")}>
          <h4 className={styles.head}>{t("designer.props.builtinTexts")}</h4>
          {keys.map((k) => (
            <OverrideField key={k} name={k} />
          ))}
          <p className={styles.note}>{t("designer.props.builtinTextsNote", { lang: t(`designer.key.lang.${ctl.lang}`) })}</p>
        </div>
      )}
    </>
  );
}
