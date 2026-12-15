import { Badge, Button, Input, makeStyles, tokens } from "@fluentui/react-components";
import { Add16Regular, Checkmark16Regular, Search16Regular } from "@fluentui/react-icons";
import { useState } from "react";
import { Section } from "../../components/layout";
import { composeEdits } from "../../doc/yamlDoc";
import { useStore, useStudio, useT } from "../../state/context";
import { space, typeScale } from "../../theme/tokens";
import { CATALOG, readPrereqs } from "./catalog";
import { suggestedEntries, useSuggestions } from "./useSuggestions";

const useStyles = makeStyles({
  list: { listStyle: "none", margin: 0, padding: 0, display: "flex", flexDirection: "column" },
  row: { display: "flex", alignItems: "center", gap: space.s3, paddingBlock: space.s2, borderBlockEndWidth: "1px", borderBlockEndStyle: "solid", borderBlockEndColor: tokens.colorNeutralStroke2 },
  text: { display: "flex", flexDirection: "column", minWidth: 0, flexGrow: 1 },
  name: { ...typeScale.bodyStrong },
  desc: { ...typeScale.body, color: tokens.colorNeutralForeground2 },
  search: { maxWidth: "360px" },
  hint: { margin: 0, color: tokens.colorNeutralForeground2, ...typeScale.body },
  added: { display: "inline-flex", alignItems: "center", gap: space.s1, color: tokens.colorNeutralForeground2, ...typeScale.body, flexShrink: 0 },
});

/** Where the server should look: the first folder rule, else `publish/`. */
export function publishDirOf(files: ReadonlyArray<{ source: string }>): string {
  return files.find((f) => /[\\/]$/.test(f.source) || !/[.*?]/.test(f.source))?.source || "publish/";
}

/** "Detected for your app": prerequisite findings of `installo/suggest`, one click each. */
export function DetectedSection() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const r = useSuggestions(publishDirOf(s.project.files));
  const have = new Set(readPrereqs(s.project.raw).map((x) => x.id));
  if (r.state !== "ok" || r.items.length === 0) return null;
  const present = (e: unknown) => (typeof e === "string" ? have.has(e) : typeof e === "object" && e !== null && have.has(String((e as { id?: string }).id ?? (e as { name?: string }).name ?? "")));
  const add = (entries: unknown[]) => store.edit((d) => composeEdits(d.text, entries.filter((e) => !present(e)).map((e) => (x) => x.insertItem(["prerequisites"], e))));
  return (
    <Section title={t("prq.detectedTitle")} description={t("prq.detectedIntro")}>
      <ul className={styles.list} aria-label={t("prq.detectedTitle")}>
        {r.items.map((it, n) => {
          const entries = suggestedEntries(it.yaml);
          const done = entries.every(present);
          return (
            <li key={n} className={styles.row}>
              <div className={styles.text}>
                <span className={styles.name}>{it.title}</span>
                <span className={styles.desc}>{it.reason}</span>
              </div>
              {done ? (
                <span className={styles.added}><Checkmark16Regular aria-hidden="true" />{t("prq.added")}</span>
              ) : (
                <Button icon={<Add16Regular />} aria-label={t("prq.addNamed", { name: it.title })} onClick={() => add(entries)}>{t("prq.add")}</Button>
              )}
            </li>
          );
        })}
      </ul>
    </Section>
  );
}

/** The catalog as a searchable pick list. */
export function CatalogSection() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const [q, setQ] = useState("");
  const have = new Set(readPrereqs(s.project.raw).map((x) => x.id));
  const needle = q.trim().toLowerCase();
  const rows = CATALOG.filter((c) => needle === "" || `${c.name} ${c.id} ${t(c.desc)}`.toLowerCase().includes(needle));
  return (
    <Section title={t("prq.catalogTitle")} description={t("prq.catalogIntro")}>
      <Input className={styles.search} value={q} contentBefore={<Search16Regular />} placeholder={t("prq.search")} aria-label={t("prq.search")} onChange={(_, d) => setQ(d.value)} />
      {rows.length === 0 ? (
        <p className={styles.hint}>{t("prq.noMatch")}</p>
      ) : (
        <ul className={styles.list} aria-label={t("prq.catalogTitle")}>
          {rows.map((c) => (
            <li key={c.id} className={styles.row}>
              <div className={styles.text}>
                <span className={`${styles.name} ltr`}>{c.name}</span>
                <span className={styles.desc}>{t(c.desc)}</span>
              </div>
              {have.has(c.id) ? (
                <Badge appearance="tint" color="success" icon={<Checkmark16Regular />}>{t("prq.added")}</Badge>
              ) : (
                <Button icon={<Add16Regular />} aria-label={t("prq.addNamed", { name: c.name })} onClick={() => store.edit((d) => d.insertItem(["prerequisites"], c.id))}>{t("prq.add")}</Button>
              )}
            </li>
          ))}
        </ul>
      )}
    </Section>
  );
}
