import { makeStyles, tokens } from "@fluentui/react-components";
import { fieldInfo } from "../schema";
import { problemsAt } from "../state/problems";
import { useStudio, useT } from "../state/context";
import type { StringKey } from "../i18n";
import { helpKeyFor } from "../screens/helpKeys";

const useStyles = makeStyles({
  h: { margin: `0 0 ${tokens.spacingVerticalS}`, fontSize: tokens.fontSizeBase300 },
  path: { fontFamily: "var(--installo-font-mono, Consolas, monospace)", color: tokens.colorNeutralForeground2, overflowWrap: "anywhere" },
  p: { margin: `${tokens.spacingVerticalS} 0` },
  dl: { margin: 0, display: "grid", gridTemplateColumns: "auto 1fr", gap: `${tokens.spacingVerticalXXS} ${tokens.spacingHorizontalS}` },
  err: { color: tokens.colorPaletteRedForeground1 },
});

/** Right panel: plain-language explanation of the field that has the focus, from the help texts and the schema. */
export function ContextPanel() {
  const s = useStudio();
  const t = useT();
  const styles = useStyles();
  const path = s.activePath;
  if (!path) {
    return (
      <div>
        <h2 className={styles.h}>{t("context.title")}</h2>
        <p className={styles.p}>{t("context.empty")}</p>
      </div>
    );
  }
  const info = fieldInfo(path);
  const key = helpKeyFor(path);
  const probs = problemsAt(s.problems, path);
  return (
    <div>
      <h2 className={styles.h}>{t("context.title")}</h2>
      <div className={`${styles.path} ltr`}>{path.filter((x) => typeof x === "string").join(".")}</div>
      {key && <p className={styles.p}>{t(key as StringKey)}</p>}
      {info?.description && !key && <p className={styles.p}>{info.description}</p>}
      <dl className={styles.dl}>
        {info?.type && (<><dt>{t("context.type")}</dt><dd>{info.type}</dd></>)}
        {info?.enumValues && (<><dt>{t("context.allowed")}</dt><dd>{info.enumValues.join(", ")}</dd></>)}
        {info?.default !== undefined && (<><dt>{t("context.default")}</dt><dd className="ltr">{String(info.default)}</dd></>)}
        {info && (<><dt>{t("context.required")}</dt><dd>{info.required ? t("common.yes") : t("common.no")}</dd></>)}
      </dl>
      {probs.map((p) => (
        <p key={p.id} className={styles.err}>{p.message}</p>
      ))}
    </div>
  );
}
