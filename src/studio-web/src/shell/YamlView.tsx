import { Button, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { useStore, useStudio, useT } from "../state/context";

const useStyles = makeStyles({
  wrap: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalS, minWidth: 0 },
  fill: { height: "100%", minHeight: 0 },
  pre: {
    margin: 0,
    padding: tokens.spacingHorizontalM,
    border: `1px solid ${tokens.colorNeutralStroke1}`,
    borderRadius: tokens.borderRadiusMedium,
    overflow: "auto",
    maxHeight: "70vh",
    fontFamily: "var(--installo-font-mono, Consolas, monospace)",
    fontSize: tokens.fontSizeBase200,
    direction: "ltr",
    textAlign: "left",
    backgroundColor: tokens.colorNeutralBackground2,
  },
  preFill: { maxHeight: "none", flexGrow: 1, minHeight: 0 },
  line: { display: "flex", gap: tokens.spacingHorizontalM },
  no: { color: tokens.colorNeutralForeground3, minWidth: "3ch", textAlign: "right", userSelect: "none" },
});

/** Read-only view of the document text. Editing text happens in the host's own editor ("Open in editor"). */
export function YamlView({ fill }: { fill?: boolean } = {}) {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const lines = s.text.split(/\r\n|\n|\r/);
  return (
    <div className={mergeClasses(styles.wrap, fill && styles.fill)}>
      <div>
        <Button size="small" onClick={() => store.client.revealText(0)}>{t("yaml.open")}</Button>
      </div>
      <pre className={mergeClasses(styles.pre, fill && styles.preFill)} tabIndex={0} aria-label={t("yaml.label")}>
        {lines.map((l, i) => (
          <div key={i} className={styles.line}>
            <span className={styles.no} aria-hidden="true">{i + 1}</span>
            <span>{l || " "}</span>
          </div>
        ))}
      </pre>
    </div>
  );
}
