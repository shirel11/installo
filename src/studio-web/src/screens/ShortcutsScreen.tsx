import { Button, Card, CardHeader, makeStyles, tokens } from "@fluentui/react-components";
import { AppGeneric20Regular, ArrowDown16Regular, ArrowUp16Regular, Delete16Regular, Add16Regular } from "@fluentui/react-icons";
import { Advanced, Grid, Screen } from "../components/layout";
import { SelectField, TextField } from "../components/fields";
import type { ShortcutItem } from "../doc/model";
import { useStore, useStudio, useT } from "../state/context";

const useStyles = makeStyles({
  list: { listStyle: "none", margin: 0, padding: 0, display: "flex", flexDirection: "column", gap: tokens.spacingVerticalL },
  card: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalM },
  preview: { display: "flex", gap: tokens.spacingHorizontalXL, flexWrap: "wrap" },
  tile: { display: "flex", flexDirection: "column", alignItems: "center", gap: tokens.spacingVerticalXS, width: "92px", textAlign: "center", fontSize: tokens.fontSizeBase200 },
  icon: { width: "40px", height: "40px", display: "grid", placeItems: "center", borderRadius: tokens.borderRadiusMedium, backgroundColor: tokens.colorBrandBackground2 },
  frame: { border: `1px solid ${tokens.colorNeutralStroke2}`, borderRadius: tokens.borderRadiusMedium, padding: tokens.spacingHorizontalS, minWidth: "130px" },
  cap: { margin: `0 0 ${tokens.spacingVerticalXS}`, color: tokens.colorNeutralForeground2, fontSize: tokens.fontSizeBase200 },
  actions: { display: "flex", gap: tokens.spacingHorizontalS, flexWrap: "wrap" },
});

/** How the shortcut looks in the Start menu and on the desktop. */
function ShortcutPreview({ s }: { s: ShortcutItem }) {
  const t = useT();
  const styles = useStyles();
  const place = s.location || "startMenu";
  const where = place === "desktop" ? t("shortcuts.onDesktop") : place === "startup" ? t("shortcuts.onStartup") : t("shortcuts.inStart");
  return (
    <div className={styles.frame} role="img" aria-label={t("shortcuts.previewLabel", { name: s.name || "?", where })}>
      <p className={styles.cap}>{where}</p>
      <div className={styles.tile} aria-hidden="true">
        <span className={styles.icon}><AppGeneric20Regular /></span>
        <span>{s.name || "?"}</span>
      </div>
    </div>
  );
}

/** 7.4 Shortcuts: a card per shortcut with a preview of where it shows up. */
export function ShortcutsScreen() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const list = s.project.shortcuts;
  const targets = [...new Set(s.project.files.map((f) => f.source).filter((x) => x && !/[*?]/.test(x) && /\.[A-Za-z0-9]{1,6}$/.test(x)).map((x) => x.split(/[\\/]/).pop()!))];
  const add = (target: string) =>
    store.edit((d) => d.insertItem(["shortcuts"], { name: s.project.product.name || t("shortcuts.newName"), target: target || "App.exe" }));
  return (
    <Screen title={t("shortcuts.title")} intro={t("shortcuts.intro")}>
      <datalist id="shortcut-targets">{targets.map((x) => <option key={x} value={x} />)}</datalist>
      {list.length === 0 ? (
        <div>
          <p>{t("shortcuts.empty")}</p>
          <Button appearance="primary" icon={<Add16Regular />} onClick={() => add(targets[0] ?? "")}>{t("shortcuts.emptyAction")}</Button>
        </div>
      ) : (
        <>
          <ul className={styles.list} aria-label={t("shortcuts.title")}>
            {list.map((sc) => (
              <li key={sc.index}>
                <Card className={styles.card} role="group" aria-label={sc.name || t("shortcuts.cardLabel", { n: sc.index + 1 })}>
                  <CardHeader header={<strong>{sc.name || t("shortcuts.cardLabel", { n: sc.index + 1 })}</strong>} />
                  <Grid>
                    <TextField path={["shortcuts", sc.index, "name"]} label={t("shortcuts.name")} helpKey="help.shortcuts.name" required />
                    <TextField path={["shortcuts", sc.index, "target"]} label={t("shortcuts.target")} helpKey="help.shortcuts.target" ltr required list="shortcut-targets" />
                    <SelectField
                      path={["shortcuts", sc.index, "location"]}
                      label={t("shortcuts.location")}
                      helpKey="help.shortcuts.location"
                      emptyLabel={t("shortcuts.locStartMenu")}
                      options={[{ value: "startMenu", label: t("shortcuts.locStartMenu") }, { value: "desktop", label: t("shortcuts.locDesktop") }, { value: "startup", label: t("shortcuts.locStartup") }]}
                    />
                  </Grid>
                  <ShortcutPreview s={sc} />
                  <Advanced>
                    <Grid>
                      <TextField path={["shortcuts", sc.index, "arguments"]} label={t("shortcuts.arguments")} ltr />
                      <TextField path={["shortcuts", sc.index, "icon"]} label={t("shortcuts.icon")} ltr />
                      <TextField path={["shortcuts", sc.index, "workingDirectory"]} label={t("shortcuts.workingDirectory")} ltr />
                      <TextField path={["shortcuts", sc.index, "description"]} label={t("shortcuts.description")} />
                    </Grid>
                  </Advanced>
                  <div className={styles.actions}>
                    <Button icon={<ArrowUp16Regular />} disabled={sc.index === 0} onClick={() => store.edit((d) => d.moveItem(["shortcuts"], sc.index, sc.index - 1))}>{t("common.moveUp")}</Button>
                    <Button icon={<ArrowDown16Regular />} disabled={sc.index >= list.length - 1} onClick={() => store.edit((d) => d.moveItem(["shortcuts"], sc.index, sc.index + 1))}>{t("common.moveDown")}</Button>
                    <Button icon={<Delete16Regular />} onClick={() => store.edit((d) => d.removeItem(["shortcuts"], sc.index))}>{t("shortcuts.remove")}</Button>
                  </div>
                </Card>
              </li>
            ))}
          </ul>
          <div><Button icon={<Add16Regular />} onClick={() => add(targets[0] ?? "")}>{t("shortcuts.add")}</Button></div>
        </>
      )}
    </Screen>
  );
}
