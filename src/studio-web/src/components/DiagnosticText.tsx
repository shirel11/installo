import { makeStyles, tokens } from "@fluentui/react-components";
import { localizeDiagnostic, type DiagnosticInput } from "../i18n/diagnostics";
import { useStudio, useT } from "../state/context";
import { space, typeScale } from "../theme/tokens";

const useStyles = makeStyles({
  block: { display: "flex", flexDirection: "column", gap: space.s1, minWidth: 0, textAlign: "start" },
  details: { display: "inline-flex", flexWrap: "wrap", gap: space.s1, marginInlineStart: space.s2 },
  detail: { fontFamily: "var(--installo-font-mono, Consolas, monospace)", color: tokens.colorNeutralForeground2, ...typeScale.caption },
  original: { ...typeScale.caption, color: tokens.colorNeutralForeground3, overflowWrap: "anywhere" },
});

/**
 * The text of a diagnostic. English UI: the message as it is. Hebrew UI with a known code: the Hebrew explanation, the specific
 * values of the message as left-to-right details, and the original message on a second line, so no information is lost.
 */
export function DiagnosticText(props: DiagnosticInput) {
  const { locale } = useStudio();
  const t = useT();
  const styles = useStyles();
  const local = localizeDiagnostic(locale, props);
  // A message that is already Hebrew (schema, reference and YAML problems) gets its direction from the language: bdi would take it from an isolated token at its start.
  if (!local) return <bdi dir={/[\u0590-\u05FF]/.test(props.message) ? "rtl" : undefined}>{props.message}</bdi>;
  return (
    <span className={styles.block}>
      <span>
        {local.text}
        {local.details.length > 0 && (
          <span className={styles.details}>
            {local.details.map((d) => (
              <bdi key={d} dir="ltr" className={styles.detail}>{d}</bdi>
            ))}
          </span>
        )}
      </span>
      <span className={styles.original} dir="auto" lang="en" title={t("diag.original")}>{props.message}</span>
    </span>
  );
}

/** Plain text form for an accessible name: the Hebrew explanation when there is one, else the message. */
export function diagnosticLabel(locale: "en" | "he", input: DiagnosticInput): string {
  return localizeDiagnostic(locale, input)?.text ?? input.message;
}
