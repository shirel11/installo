import { Button, makeStyles, tokens } from "@fluentui/react-components";
import { summarize, type Topic } from "../doc/model";
import { Screen } from "../components/layout";
import { useStore, useStudio, useT } from "../state/context";
import type { StringKey } from "../i18n";

const useStyles = makeStyles({
  list: { listStyle: "none", margin: 0, padding: 0, display: "flex", flexDirection: "column", gap: tokens.spacingVerticalXS },
  row: { display: "flex", gap: tokens.spacingHorizontalM, alignItems: "center", flexWrap: "wrap", padding: `${tokens.spacingVerticalXS} 0`, borderBottom: `1px solid ${tokens.colorNeutralStroke2}` },
  label: { fontWeight: tokens.fontWeightSemibold },
  detail: { color: tokens.colorNeutralForeground2, overflowWrap: "anywhere" },
});

const TITLES: Partial<Record<Topic, StringKey>> = { registry: "nav.registry", services: "nav.services", experience: "nav.experience", behavior: "nav.behavior", build: "nav.build" };

/** Read-only summary for the screens that come in a later milestone: what the YAML holds, and a way to edit it as text. */
export function SummaryScreen({ topic }: { topic: Topic }) {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const rows = summarize(s.project.raw, topic);
  return (
    <Screen title={t(TITLES[topic] ?? "nav.product")} intro={t("summary.intro")}>
      {rows.length === 0 ? (
        <p>{t("summary.empty")}</p>
      ) : (
        <ul className={styles.list} aria-label={t("summary.list")}>
          {rows.map((r, i) => (
            <li key={i} className={styles.row}>
              <span className={`${styles.label} ltr`}>{r.label}</span>
              <span className={`${styles.detail} ltr`}>{r.detail}</span>
              <span style={{ flexGrow: 1 }} />
              <Button size="small" onClick={() => store.revealPath(r.path)}>{t("summary.edit")}</Button>
            </li>
          ))}
        </ul>
      )}
    </Screen>
  );
}
