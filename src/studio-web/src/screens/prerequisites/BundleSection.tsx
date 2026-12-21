import { makeStyles, tokens } from "@fluentui/react-components";
import { Advanced, Section, Grid } from "../../components/layout";
import { TextField } from "../../components/fields";
import { useStore, useStudio, useT } from "../../state/context";
import { space } from "../../theme/tokens";
import { BoolField, GuidField } from "../system/parts";
import { readPrereqs } from "./catalog";
import { ChainSection } from "./ChainSection";

const useStyles = makeStyles({
  note: { margin: 0, color: tokens.colorNeutralForeground2 },
  accent: { display: "flex", alignItems: "flex-end", gap: space.s2 },
  grow: { flexGrow: 1, minWidth: 0 },
  color: { width: "40px", height: "32px", padding: 0, border: "none", background: "none", cursor: "pointer" },
});

/** setup.exe options (YAML `bundle`) and its chain of other packages. A setup.exe is built only when it is on and something is required or chained. */
export function BundleSection() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const chain = s.doc.get(["bundle", "chain"]);
  const hasChain = Array.isArray(chain) && chain.length > 0;
  const accent = (s.doc.get(["bundle", "accent"]) as string | undefined) ?? "";
  // A setup.exe is built when `enabled` is true, or (as before) when the section already sets offline, fileName, accent or chain.
  const explicit = s.doc.get(["bundle", "enabled"]);
  const implied = ["offline", "fileName", "accent", "chain"].some((k) => {
    const v = s.doc.get(["bundle", k]);
    return v !== undefined && v !== null && v !== "" && v !== false;
  });
  const on = typeof explicit === "boolean" ? explicit : implied;
  return (
    <Section title={t("bundle.title")} description={t("bundle.intro")}>
      <BoolField path={["bundle", "enabled"]} label={t("bundle.enabled")} helpKey="help.bundle.enabled" defaultValue={implied} />
      <p className={styles.note}>{t("bundle.enabledNote")}</p>
      {!on && <p className={styles.note}>{t(hasChain ? "chain.offNote" : "chain.needsSetup")}</p>}
      {on ? (
        <>
      <BoolField path={["bundle", "offline"]} label={t("bundle.offline")} helpKey="help.bundle.offline" />
      <Grid>
        <TextField path={["bundle", "fileName"]} label={t("bundle.fileName")} helpKey="help.bundle.fileName" ltr placeholder="Acme-1.0.0-x64-setup.exe" />
        <div className={styles.accent}>
          <div className={styles.grow}>
            <TextField path={["bundle", "accent"]} label={t("bundle.accent")} helpKey="help.bundle.accent" ltr placeholder="#0F6CBD" />
          </div>
          <input type="color" className={styles.color} aria-label={t("bundle.pickColor")} value={/^#[0-9A-Fa-f]{6}$/.test(accent) ? accent : "#0f6cbd"} onChange={(e) => store.setField(["bundle", "accent"], e.target.value.toUpperCase())} />
        </div>
      </Grid>
      <ChainSection />
      {hasChain && (
        <Advanced>
          <GuidField path={["bundle", "upgradeCode"]} label={t("bundle.upgradeCode")} helpKey="help.bundle.upgradeCode" />
        </Advanced>
      )}
        </>
      ) : null}
    </Section>
  );
}
