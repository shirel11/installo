import { Advanced, Grid, Screen } from "../../components/layout";
import { TextField } from "../../components/fields";
import { useStudio, useT } from "../../state/context";
import { str, Suggestions, useInstalledFiles, useKitStyles } from "./kit";
import { BoolField, ListSection } from "./parts";

/** Device drivers installed with the product. The driver files must be part of the installed files. */
export function DriversPage() {
  const t = useT();
  const kit = useKitStyles();
  const { project } = useStudio();
  const infs = useInstalledFiles(/\.inf$/i);
  const perUser = project.scope === "perUser";
  return (
    <Screen title={t("nav.drivers")} intro={t("page.drivers.intro")}>
      <Suggestions id="driver-files" values={infs} />
      <p className={perUser ? kit.warn : kit.note} role={perUser ? "status" : "note"}>{perUser ? t("drv.perUserWarn") : t("drv.needsAllUsers")}</p>
      <ListSection
        section="drivers"
        title={t("drv.section")}
        emptyText={t("drv.empty")}
        addLabel={t("drv.add")}
        newItem={() => ({ inf: infs[0] ?? "" })}
        cardTitle={(it, i) => str(it.inf) || t("drv.card", { n: i + 1 })}
        summary={(it) => (str(it.feature) ? t("drv.sumFeature", { feature: str(it.feature) }) : t("drv.sum"))}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(it, i) => (
          <>
            <Grid>
              <TextField path={["drivers", i, "inf"]} label={t("drv.inf")} helpKey="help.drivers.inf" ltr required placeholder="drv\device.inf" list="driver-files" />
            </Grid>
            <p className={kit.note}>{t("drv.filesNote")}</p>
            <Advanced forceOpen={it.force !== undefined || it.stageOnly !== undefined}>
              <Grid>
                <TextField path={["drivers", i, "feature"]} label={t("drv.feature")} helpKey="help.drivers.feature" ltr />
              </Grid>
              <BoolField path={["drivers", i, "force"]} label={t("drv.force")} helpKey="help.drivers.force" />
              <BoolField path={["drivers", i, "stageOnly"]} label={t("drv.stageOnly")} helpKey="help.drivers.stageOnly" />
              {it.force === true && it.stageOnly === true && <p className={kit.warn} role="status">{t("drv.forceAndStage")}</p>}
            </Advanced>
          </>
        )}
      </ListSection>
    </Screen>
  );
}
