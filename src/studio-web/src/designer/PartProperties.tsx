// What the properties pane offers for a built-in part: its own texts (written as `ui.strings` overrides of the canvas language), and the
// document value the part shows (the license file, the program to launch).
import { makeStyles, tokens } from "@fluentui/react-components";
import { TextField } from "../components/fields";
import type { StringKey } from "../i18n";
import { useStudio, useT } from "../state/context";
import type { BlockNode, PartName } from "../screens/experience/blocks";
import { ConvertLaunch, DynamicPartNote, MakeOwnTextPart } from "./MakeOwn";
import { BoundText } from "./BoundText";
import { BuiltinBody } from "./BuiltinProperties";
import type { BuiltinId } from "./builtinParts";
import { LaunchProgramField, LaunchSettings } from "./LaunchFields";
import { LAUNCH_PATH, readLaunch } from "./launch";
import { isHeroPart } from "../screens/experience/blocks";
import { useController } from "./useController";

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

/** Fields of the selected built-in part. */
export function PartProperties({ part, node }: { part: PartName | undefined; /** The block of the part, when the layout has it (the conversions need it). */ node?: BlockNode }) {
  const t = useT();
  const styles = useStyles();
  const ctl = useController();
  const { doc } = useStudio();
  if (!part) return null;
  // The four lines of the welcome flow: the same settings as when they were fixed parts (text key, logo file), plus a note that they move now.
  if (isHeroPart(part)) {
    return (
      <>
        <p className={styles.note} data-hero-note="">{t("designer.hero.note")}</p>
        <BuiltinBody id={part as BuiltinId} />
        {node && part !== "logo" && <MakeOwnTextPart node={node} />}
      </>
    );
  }
  const launch = readLaunch(doc.get(LAUNCH_PATH));
  // An own caption replaces the built-in text of the launch check box, so the built-in text has nothing to say then.
  const keys = part === "launchApp" && launch.text !== "" ? [] : (PART_STRINGS[part] ?? []);
  const launchSet = launch.path !== "";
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
      {part === "summary" && (
        <p className={styles.note} data-summary-note="">
          {t("designer.group.summaryNote")}
        </p>
      )}
      <DynamicPartNote part={part} />
      {part === "launchApp" && (
        <div className={styles.group} role="group" aria-label={t("designer.launch.program")}>
          <h4 className={styles.head}>{t("designer.launch.program")}</h4>
          <ConvertLaunch node={node} />
          <LaunchProgramField label={t("designer.launch.program")} helpKey="help.ui.launchAfterInstall" ltr refType="file" placeholder="MyApp.exe" />
          <p className={styles.note} data-launch-note="">{launchSet ? t("designer.launch.note") : t("designer.launch.notSet")}</p>
          <LaunchSettings />
        </div>
      )}
      {keys.length > 0 && (
        <div className={styles.group} role="group" aria-label={t("designer.props.builtinTexts")}>
          <h4 className={styles.head}>{t("designer.props.builtinTexts")}</h4>
          {keys.map((k) => (
            <BoundText key={k} keyName={`Eui.${k}`} label={t(`designer.str.${k}` as StringKey)} compact={keys.length > 1} />
          ))}
          <p className={styles.note}>{t("designer.props.builtinTextsNote", { lang: t(`designer.key.lang.${ctl.lang}`) })}</p>
        </div>
      )}
    </>
  );
}
