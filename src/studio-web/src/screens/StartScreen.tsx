import { Button, Card, CardHeader, MessageBar, MessageBarBody, makeStyles, tokens } from "@fluentui/react-components";
import { useState } from "react";
import { Screen } from "../components/layout";
import { useStore, useStudio, useT } from "../state/context";
import type { StringKey } from "../i18n";
import { OnboardingWizard } from "./OnboardingWizard";
import type { TemplateId } from "./wizard";

const useStyles = makeStyles({
  cards: { display: "grid", gridTemplateColumns: "repeat(auto-fit, minmax(220px, 1fr))", gap: tokens.spacingHorizontalL },
  card: { minHeight: "110px" },
  h3: { margin: 0, fontSize: tokens.fontSizeBase400 },
});

const TEMPLATES: { id: TemplateId; title: StringKey; text: StringKey }[] = [
  { id: "wpf", title: "start.tplWpf", text: "start.tplWpfText" },
  { id: "service", title: "start.tplService", text: "start.tplServiceText" },
  { id: "aspnet", title: "start.tplAspnet", text: "start.tplAspnetText" },
  { id: "console", title: "start.tplConsole", text: "start.tplConsoleText" },
];

/** 7.1 Start: import a Visual Studio project, use a template or open the text. Both ways lead to the same onboarding wizard. */
export function StartScreen() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const [flow, setFlow] = useState<{ template?: TemplateId; project?: string } | undefined>(undefined);
  const blocked = s.project.hasProject || s.readOnly;
  const pickProject = () => store.client.pickFiles("file", false).then((r) => r[0] && setFlow({ project: r[0] }));
  if (flow) return <Screen title={t("start.title")}><OnboardingWizard {...flow} onCancel={() => setFlow(undefined)} /></Screen>;
  return (
    <Screen title={t("start.title")} intro={t("start.intro")}>
      {s.project.hasProject && (
        <MessageBar intent="info">
          <MessageBarBody>
            {t("start.hasProject")} <Button appearance="transparent" onClick={() => store.navigate("product")}>{t("start.continue")}</Button>
          </MessageBarBody>
        </MessageBar>
      )}
      <section aria-label={t("start.vs")}>
        <Card className={styles.card}>
          <CardHeader header={<strong>{t("start.vs")}</strong>} description={t("start.vsText")} />
          <Button appearance="primary" disabled={blocked} onClick={pickProject}>{t("start.vsAction")}</Button>
        </Card>
      </section>
      <section aria-label={t("start.templates")}>
        <h3 className={styles.h3}>{t("start.templates")}</h3>
        <div className={styles.cards} role="list">
          {TEMPLATES.map((tp) => (
            <Card key={tp.id} role="listitem" className={styles.card} onClick={() => !blocked && setFlow({ template: tp.id })}>
              <CardHeader header={<strong>{t(tp.title)}</strong>} description={t(tp.text)} />
              <Button appearance="primary" disabled={blocked} onClick={() => setFlow({ template: tp.id })} aria-label={t("start.useTemplate", { name: t(tp.title) })}>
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
        </div>
      </section>
    </Screen>
  );
}
