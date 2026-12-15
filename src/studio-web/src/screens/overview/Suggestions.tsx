import { Button, makeStyles, tokens } from "@fluentui/react-components";
import { Add16Regular, Lightbulb20Regular } from "@fluentui/react-icons";
import { Section } from "../../components/layout";
import { localizeSuggestion } from "../../i18n/diagnostics";
import { useStore, useStudio, useT } from "../../state/context";
import { mergeSnippet, publishFolderOf, suggestionKey, useSuggestions, type Suggestion } from "../../state/serverTools";
import { space, typeScale } from "../../theme/tokens";

const useStyles = makeStyles({
  list: { listStyle: "none", margin: 0, padding: 0, display: "flex", flexDirection: "column" },
  row: { display: "grid", gridTemplateColumns: "24px minmax(0, 1fr) auto", columnGap: space.s3, alignItems: "start", paddingBlock: space.s3, borderBottom: `1px solid ${tokens.colorNeutralStroke2}` },
  icon: { display: "flex", paddingBlockStart: "2px", color: tokens.colorNeutralForeground3 },
  text: { display: "flex", flexDirection: "column", gap: space.s1, minWidth: 0 },
  title: { ...typeScale.bodyStrong },
  reason: { margin: 0, ...typeScale.body, color: tokens.colorNeutralForeground2 },
  review: { margin: 0, ...typeScale.caption, color: tokens.colorNeutralForeground2 },
  actions: { display: "flex", gap: space.s1, alignItems: "center" },
});

/** What the server found in the publish folder that the project may want. "Add" merges the snippet into the right section. */
export function SuggestionsBlock() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const { items } = useSuggestions(publishFolderOf(s.project.raw));
  const shown = items.filter((x) => !s.dismissedSuggestions.includes(suggestionKey(x)));
  if (shown.length === 0) return null;

  const add = (sug: Suggestion) => {
    store.edit((d) => mergeSnippet(d, sug.yaml) ?? []);
    store.dismissSuggestion(suggestionKey(sug));
  };
  return (
    <Section title={t("sug.title")} description={t("sug.intro")}>
      <ul className={styles.list} aria-label={t("sug.title")}>
        {shown.map((sug) => {
          const applicable = mergeSnippet(s.doc, sug.yaml) !== undefined;
          const local = localizeSuggestion(s.locale, sug);
          const title = local?.title ?? sug.title;
          return (
            <li key={suggestionKey(sug)} className={styles.row}>
              <span className={styles.icon} aria-hidden="true"><Lightbulb20Regular /></span>
              <span className={styles.text}>
                <span className={styles.title}><bdi>{title}</bdi></span>
                <p className={styles.reason}>{local ? local.reason : sug.reason}</p>
                {local && <p className={styles.review} dir="auto" lang="en">{local.original}</p>}
                {sug.confidence === "low" && <p className={styles.review}>{t("sug.review")}</p>}
                {!applicable && <p className={styles.review}>{t("sug.manual")}</p>}
              </span>
              <span className={styles.actions}>
                {applicable && (
                  <Button size="small" appearance="secondary" icon={<Add16Regular />} disabled={s.readOnly} aria-label={t("sug.addNamed", { title })} onClick={() => add(sug)}>
                    {t("sug.add")}
                  </Button>
                )}
                <Button size="small" appearance="subtle" aria-label={t("sug.dismissNamed", { title })} onClick={() => store.dismissSuggestion(suggestionKey(sug))}>
                  {t("sug.dismiss")}
                </Button>
              </span>
            </li>
          );
        })}
      </ul>
    </Section>
  );
}
