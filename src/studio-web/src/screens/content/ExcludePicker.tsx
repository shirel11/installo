import { Button, Checkbox, Input, makeStyles, tokens } from "@fluentui/react-components";
import { Search16Regular } from "@fluentui/react-icons";
import { useMemo, useState } from "react";
import type { FileRule } from "../../doc/model";
import { useStore, useT } from "../../state/context";
import { space, typeScale } from "../../theme/tokens";
import { addExcludes, removeExclude } from "./excludeEdits";
import { excludes, isExcluded, quickPatterns } from "./exclude";
import { useRuleFiles } from "./useRuleFiles";

const useStyles = makeStyles({
  panel: { display: "flex", flexDirection: "column", gap: space.s3, paddingBlock: space.s3, borderBlockStartWidth: "1px", borderBlockStartStyle: "solid", borderBlockStartColor: tokens.colorNeutralStroke2 },
  title: { margin: 0, ...typeScale.bodyStrong },
  quick: { display: "flex", flexWrap: "wrap", gap: space.s2, alignItems: "center" },
  list: { listStyle: "none", margin: 0, padding: 0, maxHeight: "240px", overflowY: "auto", display: "flex", flexDirection: "column" },
  mono: { fontFamily: "var(--installo-font-mono, Consolas, monospace)", direction: "ltr", unicodeBidi: "isolate", overflowWrap: "anywhere" },
  note: { margin: 0, color: tokens.colorNeutralForeground2, ...typeScale.caption },
  row: { display: "flex", alignItems: "center", gap: space.s2, minWidth: 0 },
});

const LIMIT = 200;

/**
 * Helps to fill the exclusions of a rule: the files the rule really finds, quick patterns (`*.pdb`, documentation, whole folders) and
 * a check box per file. Typing a pattern stays possible in the box above it.
 */
export function ExcludePicker({ rule }: { rule: FileRule }) {
  const t = useT();
  const store = useStore();
  const styles = useStyles();
  const [query, setQuery] = useState("");
  const found = useRuleFiles(rule.source, true);
  const paths = found.state === "ok" ? found.paths : [];
  const quick = useMemo(() => quickPatterns(paths, rule.exclude), [paths, rule.exclude]); // eslint-disable-line react-hooks/exhaustive-deps
  const q = query.trim().toLowerCase();
  const matching = paths.filter((p) => q === "" || p.toLowerCase().includes(q));
  const shown = matching.slice(0, LIMIT);
  const left = paths.filter((p) => isExcluded(rule.exclude, p)).length;

  return (
    <div className={styles.panel} role="group" aria-label={t("pick.exclude.title")}>
      <h4 className={styles.title}>{t("pick.exclude.title")}</h4>
      {found.state === "unavailable" && <p className={styles.note}>{t("pick.exclude.unavailable")}</p>}
      {found.state === "ok" && paths.length === 0 && <p className={styles.note}>{t("pick.exclude.none")}</p>}
      {found.state === "ok" && paths.length > 0 && (
        <>
          {quick.length > 0 && (
            <div className={styles.quick} role="group" aria-label={t("pick.exclude.quick")}>
              {quick.map((p) => (
                <Button key={p.glob} size="small" aria-label={t("pick.exclude.quickHint", { glob: p.glob, count: p.count })} onClick={() => addExcludes(store, rule.index, rule.source, [p.glob])}>
                  <span className={styles.mono}>{t("pick.exclude.quickItem", { glob: p.glob, count: p.count })}</span>
                </Button>
              ))}
            </div>
          )}
          <Input size="small" value={query} contentBefore={<Search16Regular />} placeholder={t("pick.exclude.search")} aria-label={t("pick.exclude.search")} onChange={(_, d) => setQuery(d.value)} />
          <p className={styles.note} aria-live="polite">{t("pick.exclude.count", { excluded: left, total: paths.length })}</p>
          {shown.length === 0 && <p className={styles.note}>{t("pick.exclude.noMatch", { query })}</p>}
          <ul className={styles.list} aria-label={t("pick.exclude.title")}>
            {shown.map((p) => {
              const exact = rule.exclude.find((g) => g.replace(/\\/g, "/") === p);
              const by = exact ? undefined : rule.exclude.find((g) => excludes(g, p));
              return (
                <li key={p} className={styles.row}>
                  <Checkbox
                    checked={exact !== undefined || by !== undefined}
                    disabled={by !== undefined}
                    label={<span className={styles.mono}>{p}</span>}
                    aria-label={t("pick.exclude.file", { path: p })}
                    onChange={(_, d) => (d.checked ? addExcludes(store, rule.index, rule.source, [p]) : exact !== undefined && removeExclude(store, rule.index, exact))}
                  />
                  {by !== undefined && <span className={styles.note}>{t("pick.exclude.byPattern", { pattern: by })}</span>}
                </li>
              );
            })}
          </ul>
          {matching.length > shown.length && <p className={styles.note}>{t("pick.exclude.more", { count: matching.length - shown.length })}</p>}
        </>
      )}
    </div>
  );
}
