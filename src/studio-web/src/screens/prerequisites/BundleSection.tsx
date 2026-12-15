import { makeStyles } from "@fluentui/react-components";
import { Section, Grid } from "../../components/layout";
import { TextField } from "../../components/fields";
import { useStore, useStudio, useT } from "../../state/context";
import { space } from "../../theme/tokens";
import { BoolField } from "../system/parts";
import { readPrereqs } from "./catalog";

const useStyles = makeStyles({
  accent: { display: "flex", alignItems: "flex-end", gap: space.s2 },
  grow: { flexGrow: 1, minWidth: 0 },
  color: { width: "40px", height: "32px", padding: 0, border: "none", background: "none", cursor: "pointer" },
});

/** setup.exe options (YAML `bundle`). Shown once something is required, since only then a setup.exe is built. */
export function BundleSection() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  if (readPrereqs(s.project.raw).length === 0) return null;
  const accent = (s.doc.get(["bundle", "accent"]) as string | undefined) ?? "";
  return (
    <Section title={t("bundle.title")} description={t("bundle.intro")}>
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
    </Section>
  );
}
