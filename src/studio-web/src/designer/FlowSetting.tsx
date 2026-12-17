// "Shown in" of a screen or page: both flows (the default), a new install only, or an upgrade only. Written as `flow:` on the screen or page.
import { makeStyles, tokens } from "@fluentui/react-components";
import { SelectField } from "../components/fields";
import { FLOW_SCREENS, flowOf } from "../screens/experience/flow";
import { useStudio, useT } from "../state/context";
import { useController } from "./useController";

const useStyles = makeStyles({
  note: { margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground2 },
});

/** True for a screen that takes `flow:` (the standard screens that come before the install, and every custom page). */
export const takesFlow = (screen: string): boolean => screen === "custom" || FLOW_SCREENS.includes(screen);

export function FlowSetting() {
  const t = useT();
  const styles = useStyles();
  const ctl = useController();
  const { doc } = useStudio();
  const { model } = ctl;
  if (!takesFlow(model.screen)) return null;
  const mode = flowOf(doc.get(model.base));
  return (
    <>
      <SelectField
        path={[...model.base, "flow"]}
        label={t("designer.flowview.shownIn")}
        helpKey="designer.flowview.shownInHelp"
        emptyLabel={t("designer.flowview.mode.both")}
        options={[
          { value: "install", label: t("designer.flowview.mode.install") },
          { value: "upgrade", label: t("designer.flowview.mode.upgrade") },
        ]}
      />
      <p className={styles.note} data-flow-hint={mode}>
        {t("designer.flowview.keepsValue")}
      </p>
    </>
  );
}
