// "Make it an ordinary element": the one-click conversions of the built-in elements (launch the program, the built-in lines of the welcome screen and the
// titles of the other screens) into what a person would have written: a check box with a rule, or a text bound to a `texts` key. One conversion, one undo.
import { Button, makeStyles, tokens } from "@fluentui/react-components";
import { ArrowSync16Regular } from "@fluentui/react-icons";
import { useStore, useStudio, useT } from "../state/context";
import type { BlockNode } from "../screens/experience/blocks";
import { LAUNCH_PATH, readLaunch } from "./launch";
import { builtinTextPlan, canConvertLaunch, convertLaunch, convertScreenText, convertTextPart, DYNAMIC_PARTS } from "./ordinary";
import { useController } from "./useController";

const useStyles = makeStyles({
  box: { display: "flex", flexDirection: "column", gap: "8px", minWidth: 0, padding: "8px", borderRadius: tokens.borderRadiusMedium, border: `1px solid ${tokens.colorNeutralStroke2}`, backgroundColor: tokens.colorNeutralBackground2 },
  note: { margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground2 },
  row: { display: "flex", gap: "8px", flexWrap: "wrap", alignItems: "center" },
});

/** Converts `ui.launchAfterInstall` and the `launchApp` part into a check box with a caption, translations and a finish rule. */
export function ConvertLaunch({ node }: { node?: BlockNode }) {
  const t = useT();
  const store = useStore();
  const ctl = useController();
  const styles = useStyles();
  const { doc } = useStudio();
  const launch = readLaunch(doc.get(LAUNCH_PATH));
  if (!canConvertLaunch(ctl.model, launch)) return null;
  const run = () => {
    ctl.history.boundary();
    store.edit(convertLaunch(ctl.model, node, ctl.languages, launch));
    ctl.announce(t("designer.ordinary.launch.done"));
  };
  return (
    <div className={styles.box} data-convert="launch">
      <p className={styles.note}>{t("designer.ordinary.launch.note")}</p>
      <div className={styles.row}>
        <Button size="small" appearance="outline" icon={<ArrowSync16Regular />} onClick={run} data-convert-button="launch">
          {t("designer.ordinary.launch.button")}
        </Button>
      </div>
    </div>
  );
}

/** "Make it my own text" for a line of the welcome flow (title, subtitle, hint) that is a block of the layout. */
export function MakeOwnTextPart({ node }: { node: BlockNode }) {
  const t = useT();
  const store = useStore();
  const ctl = useController();
  const styles = useStyles();
  const plan = builtinTextPlan(ctl.model, node, ctl.languages);
  const build = plan ? convertTextPart(ctl.model, node, ctl.languages) : undefined;
  if (!plan || !build) return null;
  const run = () => {
    ctl.history.boundary();
    store.edit(build);
    ctl.announce(t("designer.ordinary.text.done"));
  };
  return (
    <div className={styles.box} data-convert="text">
      <p className={styles.note}>{t("designer.ordinary.text.note")}</p>
      <div className={styles.row}>
        <Button size="small" appearance="outline" icon={<ArrowSync16Regular />} onClick={run} data-convert-button="text">
          {t("designer.ordinary.text.button")}
        </Button>
      </div>
    </div>
  );
}

/** "Make it my own text" for the title or the subtitle of a standard screen (the lines under the window caption). */
export function MakeOwnScreenText({ which, euiKey, own }: { which: "title" | "description"; euiKey: string; own: boolean }) {
  const t = useT();
  const store = useStore();
  const ctl = useController();
  const styles = useStyles();
  if (own) return null;
  const build = convertScreenText(ctl.model, which, euiKey, ctl.languages);
  if (!build) return null;
  const run = () => {
    ctl.history.boundary();
    store.edit(build);
    ctl.announce(t("designer.ordinary.text.done"));
  };
  return (
    <div className={styles.box} data-convert="screenText">
      <p className={styles.note}>{t("designer.ordinary.text.note")}</p>
      <div className={styles.row}>
        <Button size="small" appearance="outline" icon={<ArrowSync16Regular />} onClick={run} data-convert-button="screenText">
          {t("designer.ordinary.text.button")}
        </Button>
      </div>
    </div>
  );
}

/** One line for a part that stays built-in because it shows something only the installer knows. */
export function DynamicPartNote({ part }: { part: BlockNode["part"] }) {
  const t = useT();
  const styles = useStyles();
  if (part === undefined || !DYNAMIC_PARTS.includes(part)) return null;
  return (
    <p className={styles.note} data-dynamic-part="">
      {t("designer.ordinary.dynamic")}
    </p>
  );
}
