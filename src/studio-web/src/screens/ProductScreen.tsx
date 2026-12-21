import { Button, Checkbox, Dialog, DialogActions, DialogBody, DialogContent, DialogSurface, DialogTitle, Field, Input, MessageBar, MessageBarBody, Radio, RadioGroup, Switch, makeStyles, tokens } from "@fluentui/react-components";
import { AppGeneric20Regular, Copy16Regular, FolderOpen16Regular } from "@fluentui/react-icons";
import { useEffect, useRef, useState } from "react";
import { useImage } from "./content/useImage";
import { space, typeScale } from "../theme/tokens";
import { Advanced, Grid, Screen, Section } from "../components/layout";
import { FieldShell, SelectField, TextField, useDraft } from "../components/fields";
import type { Option } from "../components/fields";
import { useStore, useStudio, useT } from "../state/context";
import { newGuid } from "./guid";
import { ProgramVersion } from "./product/ProgramVersion";

const useStyles = makeStyles({
  cards: { display: "flex", flexDirection: "column", gap: space.s3, width: "100%" },
  card: { display: "flex", flexDirection: "column", gap: space.s1 },
  cardOn: { fontWeight: tokens.fontWeightSemibold },
  cardNote: { margin: 0, color: tokens.colorNeutralForeground2, ...typeScale.caption, paddingInlineStart: space.s6 },
  row: { display: "flex", gap: tokens.spacingHorizontalS, alignItems: "flex-end" },
  grow: { flexGrow: 1, minWidth: 0 },
  mono: { fontFamily: "var(--installo-font-mono, Consolas, monospace)" },
  pick: { display: "flex", gap: space.s3, alignItems: "flex-end" },
  preview: { width: "48px", height: "48px", display: "grid", placeItems: "center", flexShrink: 0, borderRadius: tokens.borderRadiusMedium, backgroundColor: tokens.colorNeutralBackground3, color: tokens.colorNeutralForeground3 },
  hint: { margin: 0, color: tokens.colorNeutralForeground2, ...typeScale.caption },
  version: { display: "flex", flexDirection: "column", gap: space.s2 },
});

const LANGUAGES: Option[] = [
  { value: "1033", label: "English (1033)" },
  { value: "1037", label: "עברית / Hebrew (1037)" },
  { value: "1031", label: "Deutsch / German (1031)" },
  { value: "1036", label: "Francais / French (1036)" },
  { value: "1034", label: "Espanol / Spanish (1034)" },
  { value: "1049", label: "Russian (1049)" },
  { value: "1025", label: "Arabic (1025)" },
  { value: "1041", label: "Japanese (1041)" },
  { value: "2052", label: "Chinese Simplified (2052)" },
];

/** A path field with a "Browse" button that asks the host for a file. */
function PickPathField({ path, label, helpKey, image, accept }: { path: ["product", string]; label: string; helpKey?: "help.product.icon" | "help.product.license"; /** Show the picked image as a preview. */ image?: boolean; /** Extensions the picker offers (without the dot). */ accept?: readonly string[] }) {
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const d = useDraft(path, true);
  const url = useImage(image ? d.draft : undefined);
  const field = (
    <FieldShell path={path} label={label} helpKey={helpKey} message={d.message}>
      <Input
        value={d.draft}
        dir="ltr"
        onChange={(_, v) => d.onChange(v.value)}
        onBlur={d.onBlur}
        contentAfter={
          <Button
            size="small"
            appearance="subtle"
            icon={<FolderOpen16Regular />}
            aria-label={t("common.browseFor", { name: label })}
            onClick={() => store.client.pickFiles("file", false, accept).then((r) => r[0] && d.setNow(r[0]))}
          />
        }
      />
    </FieldShell>
  );
  if (!image) return field;
  return (
    <div className={styles.pick}>
      <span className={styles.preview} role="img" aria-label={t("product.iconPreview")}>
        {url ? <img src={url} alt="" width={32} height={32} /> : <AppGeneric20Regular />}
      </span>
      <div className={styles.grow}>{field}</div>
    </div>
  );
}

function UpgradeCodeField() {
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const { project } = useStudio();
  const d = useDraft(["product", "upgradeCode"], false);
  const [confirm, setConfirm] = useState(false);
  const [understood, setUnderstood] = useState(false);
  const has = project.product.upgradeCode !== "";
  const generate = () => d.setNow(newGuid());
  return (
    <Section title={t("product.identity")}>
      <MessageBar intent="warning" role="note">
        <MessageBarBody>{t("product.upgradeCodeWarning")}</MessageBarBody>
      </MessageBar>
      <div className={styles.row}>
        <div className={styles.grow}>
          <FieldShell path={["product", "upgradeCode"]} label={t("product.upgradeCode")} helpKey="help.product.upgradeCode" hint={t("product.upgradeCodeAuto")} message={d.message}>
            <Input value={d.draft} dir="ltr" className={styles.mono} onChange={(_, v) => d.onChange(v.value)} onBlur={d.onBlur} />
          </FieldShell>
        </div>
        <Button icon={<Copy16Regular />} disabled={!has} onClick={() => void navigator.clipboard?.writeText(project.product.upgradeCode)}>
          {t("common.copy")}
        </Button>
        <Button onClick={() => (has ? (setUnderstood(false), setConfirm(true)) : generate())}>{t("product.generate")}</Button>
      </div>
      <Dialog open={confirm} onOpenChange={(_, v) => setConfirm(v.open)}>
        <DialogSurface>
          <DialogBody>
            <DialogTitle>{t("product.generateConfirmTitle")}</DialogTitle>
            <DialogContent>
              <p>{t("product.generateConfirmBody")}</p>
              <Checkbox label={t("product.generateConfirmCheck")} checked={understood} onChange={(_, v) => setUnderstood(!!v.checked)} />
            </DialogContent>
            <DialogActions>
              <Button appearance="secondary" onClick={() => setConfirm(false)}>{t("common.cancel")}</Button>
              <Button appearance="primary" disabled={!understood} onClick={() => { generate(); setConfirm(false); }}>{t("product.generateConfirmAction")}</Button>
            </DialogActions>
          </DialogBody>
        </DialogSurface>
      </Dialog>
    </Section>
  );
}

const FROM_EXE = "from-assembly";

/** The version: typed, or taken from the main program at build time. */
function VersionField() {
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const { project } = useStudio();
  const d = useDraft(["product", "version"], false);
  const fromExe = project.product.version === FROM_EXE;
  return (
    <div className={styles.version} data-path="product.version" onFocus={() => store.setActivePath(["product", "version"])}>
      {fromExe ? (
        <FieldShell path={["product", "version"]} label={t("product.version")} helpKey="help.product.version" required hint={t("product.fromExeNote")}>
          <Input value={t("product.fromExeValue")} readOnly aria-label={t("product.version")} />
        </FieldShell>
      ) : (
        <FieldShell path={["product", "version"]} label={t("product.version")} helpKey="help.product.version" required hint={t("product.versionHint")} message={d.message}>
          <Input value={d.draft} dir="ltr" onChange={(_, v) => d.onChange(v.value)} onBlur={d.onBlur} />
        </FieldShell>
      )}
      {fromExe ? <ProgramVersion /> : null}
      <Switch label={t("product.fromExe")} checked={fromExe} onChange={(_, v) => d.setNow(v.checked ? FROM_EXE : "1.0.0")} />
    </div>
  );
}

function ScopeCards() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const value = s.project.scope || "perMachine";
  const items = [
    { v: "perMachine", title: t("scope.perMachine"), note: t("scope.perMachineNote") },
    { v: "perUser", title: t("scope.perUser"), note: t("scope.perUserNote") },
    { v: "dual", title: t("scope.dual"), note: t("scope.dualNote") },
  ];
  return (
    <div data-path="scope" onFocus={() => store.setActivePath(["scope"])}>
      <Field label={t("product.scope")}>
        <RadioGroup value={value} onChange={(_, d) => store.setField(["scope"], d.value)} aria-label={t("product.scope")}>
          <div className={styles.cards}>
            {items.map((i) => (
              <div key={i.v} className={`${styles.card} ${value === i.v ? styles.cardOn : ""}`}>
                <Radio value={i.v} label={i.title} aria-describedby={`scope-note-${i.v}`} />
                <p id={`scope-note-${i.v}`} className={styles.cardNote}>{i.note}</p>
              </div>
            ))}
          </div>
        </RadioGroup>
      </Field>
    </div>
  );
}

/** Product: identity, who can install it, look, location. The upgrade code is created automatically and lives under More options. */
export function ProductScreen() {
  const t = useT();
  const store = useStore();
  const s = useStudio();
  const { problems, project } = s;
  const identityProblem = problems.some((p) => p.path?.[0] === "product" && p.path[1] === "upgradeCode");
  // Nobody should have to invent an upgrade code: a project without one gets a new one once.
  const made = useRef(false);
  useEffect(() => {
    if (made.current || !s.ready || s.readOnly || !project.hasProject || project.product.upgradeCode !== "") return;
    made.current = true;
    store.edit((d) => (d.has(["product", "upgradeCode"]) ? [] : d.set(["product", "upgradeCode"], newGuid())));
  }, [s.ready, s.readOnly, project.hasProject, project.product.upgradeCode, store]);
  return (
    <Screen title={t("product.title")} intro={t("product.intro")}>
      <Section title={t("product.aboutTitle")}>
        <Grid>
          <TextField path={["product", "name"]} label={t("product.name")} helpKey="help.product.name" required />
          <TextField path={["product", "manufacturer"]} label={t("product.manufacturer")} helpKey="help.product.manufacturer" required />
          <VersionField />
          <SelectField path={["product", "language"]} label={t("product.language")} helpKey="help.product.language" options={LANGUAGES} emptyLabel={t("product.languageDefault")} />
        </Grid>
        <TextField path={["product", "description"]} label={t("product.description")} multiline />
      </Section>
      <Section title={t("product.whoTitle")}>
        <ScopeCards />
      </Section>
      <Section title={t("product.lookTitle")}>
        <Grid>
          <PickPathField path={["product", "icon"]} label={t("product.icon")} helpKey="help.product.icon" image accept={["ico"]} />
          <PickPathField path={["product", "license"]} label={t("product.license")} helpKey="help.product.license" />
        </Grid>
      </Section>
      <Section title={t("product.whereTitle")}>
        <Grid>
          <TextField path={["installDir"]} label={t("product.installDir")} helpKey="help.installDir" ltr placeholder="[ProgramFiles64Folder]\Company\Product" />
          <SelectField path={["platform"]} label={t("product.platform")} helpKey="help.platform" options={[{ value: "x64", label: "x64" }, { value: "x86", label: "x86" }, { value: "arm64", label: "arm64" }]} emptyLabel="x64" />
        </Grid>
      </Section>
      <Advanced forceOpen={identityProblem}>
        <UpgradeCodeField />
        <Grid>
          <TextField path={["product", "helpUrl"]} label={t("product.helpUrl")} ltr type="url" />
          <TextField path={["product", "supportUrl"]} label={t("product.supportUrl")} ltr type="url" />
        </Grid>
      </Advanced>
    </Screen>
  );
}
