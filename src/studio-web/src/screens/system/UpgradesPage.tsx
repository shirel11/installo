import { Advanced, Grid, Screen, Section } from "../../components/layout";
import { TextField } from "../../components/fields";
import { useT } from "../../state/context";
import { useKitStyles } from "./kit";
import { BoolField, MapEditor } from "./parts";

const PROPERTY_NAME = /^[A-Za-z_][A-Za-z0-9_.]*$/;
const SECRET_LOOKING = /(PASSWORD|PASSWD|SECRET|TOKEN|PRIVATE|API_?KEY)/i;

/** What happens when a newer or an older version meets the installed one, and the installer's own properties. */
export function UpgradesPage() {
  const t = useT();
  const kit = useKitStyles();
  return (
    <Screen title={t("nav.upgrades")} intro={t("page.upgrades.intro")}>
      <Section title={t("upgrade.section")} description={t("upgrade.explain")}>
        <div>
          <BoolField path={["upgrade", "allowDowngrade"]} label={t("upgrade.allowDowngrade")} helpKey="help.upgrade.allowDowngrade" />
          <p className={kit.note}>{t("upgrade.allowDowngradeWhy")}</p>
        </div>
        <div>
          <BoolField path={["upgrade", "allowSameVersionUpgrade"]} label={t("upgrade.allowSameVersion")} helpKey="help.upgrade.allowSameVersionUpgrade" />
          <p className={kit.note}>{t("upgrade.allowSameVersionWhy")}</p>
        </div>
        <Advanced>
          <Grid>
            <TextField path={["upgrade", "baseline"]} label={t("upgrade.baseline")} helpKey="help.upgrade.baseline" hint={t("upgrade.baselineHint")} ltr placeholder="releases/Acme-1.0.0.msi" />
          </Grid>
        </Advanced>
      </Section>
      <Section title={t("props.section")} description={t("props.explain")}>
        <MapEditor
          path={["properties"]}
          listLabel={t("props.section")}
          emptyText={t("props.empty")}
          addLabel={t("props.add")}
          newName="NEW_PROPERTY"
          nameLabel={t("props.name")}
          valueLabel={t("props.value")}
          nameHelp="help.properties.name"
          valueHelp="help.properties.value"
          namePattern={PROPERTY_NAME}
          nameInvalid={t("props.nameInvalid")}
          rowLabel={(name) => name}
          removeLabel={(name) => t("system.remove", { name })}
          warning={(name, value) => (value !== "" && SECRET_LOOKING.test(name) ? t("props.secret") : undefined)}
        />
      </Section>
    </Screen>
  );
}
