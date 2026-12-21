import { makeStyles, tokens } from "@fluentui/react-components";
import { Delete16Regular } from "@fluentui/react-icons";
import { Guide, CopyCommand } from "../components/Guide";
import { ItemCard, ItemList } from "../components/ItemCard";
import { Grid, Only, Screen, Section } from "../components/layout";
import { useStore, useStudio, useT } from "../state/context";
import { OutputsSection } from "./build/OutputsSection";
import { PatchesSections } from "./build/PatchesSection";
import { SigningSection } from "./build/SigningSection";
import { UpdatesSection } from "./build/UpdatesSection";
import { ExpectSection } from "./system/expect";
import { KeyNameField, MapEditor, isObj, useSystemStyles } from "./system/parts";

const useStyles = makeStyles({
  list: { listStyle: "none", margin: 0, padding: 0, display: "flex", flexDirection: "column", gap: tokens.spacingVerticalL },
  card: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalM },
  actions: { display: "flex", gap: tokens.spacingHorizontalS, flexWrap: "wrap", alignItems: "center" },
  code: { fontFamily: "var(--installo-font-mono, Consolas, monospace)", backgroundColor: tokens.colorNeutralBackground3, padding: `0 ${tokens.spacingHorizontalS}`, borderRadius: tokens.borderRadiusSmall },
  use: { margin: 0 },
});

const VARIABLE_NAME = /^[A-Za-z_][A-Za-z0-9_.-]*$/;
const SECRET_LOOKING = /(PASSWORD|PASSWD|SECRET|TOKEN|PRIVATE|API_?KEY)/i;

/** Profiles: a profile name maps to the variables it replaces. */
function ProfilesSection() {
  const t = useT();
  const store = useStore();
  const { doc } = useStudio();
  const styles = useStyles();
  const raw = doc.get(["profiles"]);
  const profiles = isObj(raw) ? Object.keys(raw) : [];
  const variables = isObj(doc.get(["variables"])) ? Object.keys(doc.get(["variables"]) as object) : [];
  const add = () =>
    store.edit((d) => {
      const now = d.get(["profiles"]);
      const taken = isObj(now) ? now : {};
      let name = "profile";
      for (let n = 2; name in taken; n++) name = `profile${n}`;
      const first = isObj(d.get(["variables"])) ? Object.keys(d.get(["variables"]) as object)[0] : undefined;
      const body = { [first ?? "NAME"]: "" };
      return isObj(now) && Object.keys(now).length > 0 ? d.insertKey(["profiles"], name, body) : d.set(["profiles"], { [name]: body });
    });
  return (
    <Section title={t("prof.section")}>
      <Guide id="profiles" open={profiles.length === 0} purpose={t("guide.profiles.purpose")} when={t("guide.profiles.when")} steps={[t("guide.profiles.step1"), t("guide.profiles.step2"), t("guide.profiles.step3"), t("guide.profiles.step4")]} skip={t("guide.profiles.skip")} learnMore="profiles.md">
        <CopyCommand command={"installo build --profile prod"} />
      </Guide>
      <datalist id="profile-variables">{variables.map((v) => <option key={v} value={v} />)}</datalist>
      <ItemList label={t("prof.section")} addLabel={t("prof.add")} empty={t("prof.empty")} onAdd={add}>
        {profiles.map((name, i) => (
          <ItemCard
            key={i}
            title={name}
            ltrTitle
            collapsible={false}
            actions={[{ id: "remove", label: t("system.remove", { name }), icon: <Delete16Regular />, onClick: () => store.edit((d) => d.remove(["profiles", name])) }]}
          >
            <Grid>
              <KeyNameField parent={["profiles"]} name={name} siblings={profiles.filter((x) => x !== name)} label={t("prof.name")} helpKey="help.profiles.name" pattern={VARIABLE_NAME} invalidText={t("prof.nameInvalid")} />
            </Grid>
            <p className={styles.use}>
              {t("prof.use")} <code className={styles.code} dir="ltr">{`installo build --profile ${name}`}</code>
            </p>
              <MapEditor
                path={["profiles", name]}
                listLabel={`${name}: ${t("prof.overrideName")}`}
                emptyText={t("prof.overrideEmpty")}
                addLabel={t("prof.overrideAdd")}
                newName="NAME"
                nameLabel={t("prof.overrideName")}
                valueLabel={t("prof.overrideValue")}
                nameHelp="help.profiles.override"
                valueHelp="help.profiles.value"
                namePattern={VARIABLE_NAME}
                nameInvalid={t("var.nameInvalid")}
                nameList="profile-variables"
                prune={false}
                rowLabel={(v) => `${name}: ${v}`}
                removeLabel={(v) => t("system.remove", { name: `${name}: ${v}` })}
                warning={(v, value) => (value !== "" && SECRET_LOOKING.test(v) && !value.includes("${env:") ? t("var.secret") : undefined)}
              />
          </ItemCard>
        ))}
      </ItemList>
    </Section>
  );
}

/** Signing, deployment outputs, and the build variables and profiles. */
export function BuildScreen() {
  const t = useT();
  const sys = useSystemStyles();
  return (
    <Screen title={t("build.title")} intro={t("build.intro")}>
      <Only keys={["signing"]}><SigningSection /></Only>
      <Only keys={["outputs"]}><OutputsSection /></Only>
      <Only keys={["updates"]}><UpdatesSection /></Only>
      <Only keys={["variables"]}>
      <Section title={t("var.section")}>
        <p className={sys.note}>{t("var.intro")}</p>
        <MapEditor
          path={["variables"]}
          listLabel={t("var.section")}
          emptyText={t("var.empty")}
          addLabel={t("var.add")}
          newName="NAME"
          nameLabel={t("var.name")}
          valueLabel={t("var.value")}
          nameHelp="help.variables.name"
          valueHelp="help.variables.value"
          namePattern={VARIABLE_NAME}
          nameInvalid={t("var.nameInvalid")}
          rowLabel={(name) => name}
          removeLabel={(name) => t("system.remove", { name })}
          warning={(name, value) => (value !== "" && SECRET_LOOKING.test(name) && !value.includes("${env:") ? t("var.secret") : undefined)}
        />
      </Section>
      </Only>
      <Only keys={["profiles"]}><ProfilesSection /></Only>
      <Only keys={["expect"]}><ExpectSection /></Only>
      <PatchesSections />
    </Screen>
  );
}
