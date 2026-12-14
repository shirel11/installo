import { Button, Card, CardHeader, Checkbox, Field, Input, MessageBar, MessageBarBody, Radio, RadioGroup, makeStyles, tokens } from "@fluentui/react-components";
import { useState } from "react";
import { Screen } from "../components/layout";
import { useStore, useStudio, useT } from "../state/context";
import type { StringKey } from "../i18n";
import { buildProjectEdits, guessName, toExeName, type TemplateId, type WizardAnswers } from "./wizard";

const useStyles = makeStyles({
  cards: { display: "grid", gridTemplateColumns: "repeat(auto-fit, minmax(220px, 1fr))", gap: tokens.spacingHorizontalL },
  card: { minHeight: "110px" },
  steps: { display: "flex", gap: tokens.spacingHorizontalM, listStyle: "none", margin: 0, padding: 0, flexWrap: "wrap" },
  step: { color: tokens.colorNeutralForeground2 },
  stepNow: { color: tokens.colorNeutralForeground1, fontWeight: tokens.fontWeightSemibold },
  form: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalM, maxWidth: "520px" },
  row: { display: "flex", gap: tokens.spacingHorizontalS, alignItems: "flex-end" },
  nav: { display: "flex", gap: tokens.spacingHorizontalS },
  h3: { margin: 0, fontSize: tokens.fontSizeBase400 },
});

const TEMPLATES: { id: TemplateId; title: StringKey; text: StringKey }[] = [
  { id: "wpf", title: "start.tplWpf", text: "start.tplWpfText" },
  { id: "service", title: "start.tplService", text: "start.tplServiceText" },
  { id: "aspnet", title: "start.tplAspnet", text: "start.tplAspnetText" },
  { id: "console", title: "start.tplConsole", text: "start.tplConsoleText" },
];

function Wizard({ template, onCancel }: { template: TemplateId; onCancel: () => void }) {
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const [step, setStep] = useState(1);
  const [a, setA] = useState<WizardAnswers>({ template, folder: "publish/", name: "", manufacturer: "", scope: "perMachine", shortcut: template === "wpf" || template === "console", exe: "App.exe" });
  const set = (patch: Partial<WizardAnswers>) => setA((x) => ({ ...x, ...patch }));
  const canNext = step === 1 ? a.folder.trim() !== "" : step === 2 ? a.name.trim() !== "" && a.manufacturer.trim() !== "" : true;
  const stepTitles: StringKey[] = ["start.step1", "start.step2", "start.step3", "start.step4"];

  const onFolder = (folder: string) => {
    const guess = guessName(folder);
    // The name follows the folder until the user types their own.
    setA((x) => {
      const auto = x.name === "" || x.name === guessName(x.folder);
      return { ...x, folder, name: auto ? guess : x.name, exe: auto && guess ? toExeName(guess) : x.exe };
    });
  };
  const finish = () => {
    store.edit((d) => buildProjectEdits(d.text, { ...a, name: a.name.trim(), manufacturer: a.manufacturer.trim() }));
    store.navigate("product");
  };

  return (
    <section aria-labelledby="wizard-title" className={styles.form}>
      <h3 id="wizard-title" className={styles.h3}>{t("start.wizardTitle")}</h3>
      <ol className={styles.steps} aria-label={t("start.steps")}>
        {stepTitles.map((k, i) => (
          <li key={k} className={i + 1 === step ? styles.stepNow : styles.step} aria-current={i + 1 === step ? "step" : undefined}>
            {i + 1}. {t(k)}
          </li>
        ))}
      </ol>
      {step === 1 && (
        <div className={styles.form}>
          <div className={styles.row}>
            <Field label={t("start.folder")} hint={t("start.folderHint")} style={{ flexGrow: 1 }}>
              <Input value={a.folder} dir="ltr" onChange={(_, d) => onFolder(d.value)} />
            </Field>
            <Button onClick={() => store.client.pickFiles("folder", false).then((r) => r[0] && onFolder(r[0]))}>{t("start.choose")}</Button>
          </div>
        </div>
      )}
      {step === 2 && (
        <div className={styles.form}>
          <Field label={t("product.name")} required><Input value={a.name} onChange={(_, d) => set({ name: d.value })} /></Field>
          <Field label={t("product.manufacturer")} required><Input value={a.manufacturer} onChange={(_, d) => set({ manufacturer: d.value })} /></Field>
        </div>
      )}
      {step === 3 && (
        <Field label={t("product.scope")}>
          <RadioGroup value={a.scope} onChange={(_, d) => set({ scope: d.value as WizardAnswers["scope"] })}>
            <Radio value="perMachine" label={`${t("scope.perMachine")} - ${t("scope.perMachineNote")}`} />
            <Radio value="perUser" label={`${t("scope.perUser")} - ${t("scope.perUserNote")}`} />
          </RadioGroup>
        </Field>
      )}
      {step === 4 && (
        <div className={styles.form}>
          <Field label={t("start.exe")} hint={t("start.exeHint")}><Input value={a.exe} dir="ltr" onChange={(_, d) => set({ exe: d.value })} /></Field>
          {(template === "wpf" || template === "console") && <Checkbox label={t("start.shortcut")} checked={a.shortcut} onChange={(_, d) => set({ shortcut: !!d.checked })} />}
        </div>
      )}
      <div className={styles.nav}>
        <Button onClick={() => (step === 1 ? onCancel() : setStep(step - 1))}>{step === 1 ? t("common.cancel") : t("common.back")}</Button>
        {step < 4 ? (
          <Button appearance="primary" disabled={!canNext} onClick={() => setStep(step + 1)}>{t("common.next")}</Button>
        ) : (
          <Button appearance="primary" onClick={finish}>{t("start.create")}</Button>
        )}
      </div>
    </section>
  );
}

/** 7.1 Start: three ways in, and a four-step wizard that writes a real installo.yaml through normal edits. */
export function StartScreen() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const [template, setTemplate] = useState<TemplateId | undefined>(undefined);
  if (template) return <Screen title={t("start.title")}><Wizard template={template} onCancel={() => setTemplate(undefined)} /></Screen>;
  return (
    <Screen title={t("start.title")} intro={t("start.intro")}>
      {s.project.hasProject && (
        <MessageBar intent="info">
          <MessageBarBody>
            {t("start.hasProject")} <Button appearance="transparent" onClick={() => store.navigate("product")}>{t("start.continue")}</Button>
          </MessageBarBody>
        </MessageBar>
      )}
      <section aria-label={t("start.templates")}>
        <h3 className={styles.h3}>{t("start.templates")}</h3>
        <div className={styles.cards} role="list">
          {TEMPLATES.map((tp) => (
            <Card key={tp.id} role="listitem" className={styles.card} onClick={() => !s.project.hasProject && setTemplate(tp.id)}>
              <CardHeader header={<strong>{t(tp.title)}</strong>} description={t(tp.text)} />
              <Button appearance="primary" disabled={s.project.hasProject || s.readOnly} onClick={() => setTemplate(tp.id)} aria-label={t("start.useTemplate", { name: t(tp.title) })}>
                {t("start.use")}
              </Button>
            </Card>
          ))}
        </div>
      </section>
      <section aria-label={t("start.other")}>
        <div className={styles.cards}>
          <Card className={styles.card}>
            <CardHeader header={<strong>{t("start.open")}</strong>} description={t("start.openText")} />
            <Button onClick={() => store.client.revealText(0)}>{t("start.openAction")}</Button>
          </Card>
          <Card className={styles.card}>
            <CardHeader header={<strong>{t("start.import")}</strong>} description={t("start.importText")} />
            <Button disabled>{t("start.soon")}</Button>
          </Card>
        </div>
      </section>
    </Screen>
  );
}
