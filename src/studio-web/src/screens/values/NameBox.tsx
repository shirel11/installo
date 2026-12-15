import { Input, makeStyles, tokens } from "@fluentui/react-components";
import { useId } from "react";
import { useStore, useT } from "../../state/context";
import { KEY_PATTERN, renameWithRefs, type NamedSection } from "../../state/refEdits";
import { useCommitDraft } from "../system/parts";

const useStyles = makeStyles({
  root: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalXXS, minWidth: 0 },
  mono: { fontFamily: "var(--installo-font-mono, Consolas, monospace)" },
  error: { margin: 0, color: tokens.colorPaletteRedForeground1, fontSize: tokens.fontSizeBase200 },
});

/**
 * The name of an entry of `variables`, `assets` or `texts`. Renaming happens when the user leaves the box or presses Enter and keeps
 * the entry in place with its comments; every reference to the old name in the document is rewritten to the new one.
 */
export function NameBox({ section, name, siblings, label, invalidText }: { section: NamedSection; name: string; siblings: readonly string[]; label: string; invalidText?: string }) {
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const errId = useId();
  const problem = (raw: string): string | undefined => {
    const next = raw.trim();
    if (next === name) return undefined;
    if (next === "") return t("issue.empty");
    if (siblings.includes(next)) return t("map.nameTaken");
    if (!KEY_PATTERN.test(next)) return invalidText ?? t("var.nameInvalid");
    return undefined;
  };
  const commit = (value: string) => {
    const next = value.trim();
    if (next === name) return;
    if (problem(value)) return false;
    store.edit((d) => renameWithRefs(d, section, name, next));
  };
  const d = useCommitDraft(name, commit);
  const message = problem(d.draft);
  return (
    <div className={styles.root}>
      <Input
        className={styles.mono}
        dir="ltr"
        value={d.draft}
        aria-label={label}
        aria-invalid={message ? true : undefined}
        aria-describedby={message ? errId : undefined}
        onChange={(_, data) => d.onChange(data.value)}
        onBlur={d.onBlur}
        onKeyDown={(e) => e.key === "Enter" && commit(d.draft)}
      />
      {message && (
        <p id={errId} className={styles.error} role="alert">
          {message}
        </p>
      )}
    </div>
  );
}
