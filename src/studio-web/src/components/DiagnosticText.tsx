import { Button, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { useState } from "react";
import { localizeDiagnostic, type DiagnosticInput } from "../i18n/diagnostics";
import { useStudio, useT } from "../state/context";
import { space, typeScale } from "../theme/tokens";
import { projectFolder, shapeMessage } from "./diagnosticMessage";

const useStyles = makeStyles({
  block: { display: "flex", flexDirection: "column", gap: space.s1, minWidth: 0, textAlign: "start" },
  details: { display: "inline-flex", flexWrap: "wrap", gap: space.s1, marginInlineStart: space.s2 },
  detail: { fontFamily: "var(--installo-font-mono, Consolas, monospace)", color: tokens.colorNeutralForeground2, ...typeScale.caption },
  files: { display: "flex", flexDirection: "column", alignItems: "flex-start", gap: space.s1, minWidth: 0 },
  indent: { paddingInlineStart: "36px" },
  fileList: { listStyle: "none", margin: 0, paddingBlock: 0, paddingInline: space.s3, display: "flex", flexDirection: "column", gap: "2px" },
  file: { fontFamily: "var(--installo-font-mono, Consolas, monospace)", ...typeScale.caption, color: tokens.colorNeutralForeground2, overflowWrap: "anywhere", textAlign: "start" },
  original: { ...typeScale.caption, color: tokens.colorNeutralForeground3, overflowWrap: "anywhere" },
});

/**
 * The text of a diagnostic. English UI: the message as it is. Hebrew UI with a known code: the Hebrew explanation, the specific
 * values of the message as left-to-right details, and the original message on a second line, so no information is lost.
 */
export function DiagnosticText(props: DiagnosticInput) {
  const { locale, uri } = useStudio();
  const t = useT();
  const styles = useStyles();
  // The sentence without the list of files (see DiagnosticFiles) and with the paths relative to the project.
  const shaped = shapeMessage(props.message, projectFolder(uri));
  const local = localizeDiagnostic(locale, { ...props, message: shaped.text });
  // A message that is already Hebrew (schema, reference and YAML problems) gets its direction from the language: bdi would take it from an isolated token at its start.
  if (!local) return <bdi dir={/[\u0590-\u05FF]/.test(props.message) ? "rtl" : undefined}>{shaped.text}</bdi>;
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
      <span className={styles.original} dir="auto" lang="en" title={t("diag.original")}>{shaped.text}</span>
    </span>
  );
}

/** Plain text form for an accessible name: the Hebrew explanation when there is one, else the message. */
export function diagnosticLabel(locale: "en" | "he", input: DiagnosticInput): string {
  return localizeDiagnostic(locale, input)?.text ?? shapeMessage(input.message, undefined).text;
}

/**
 * The files a message lists ("13 files are not signed: 'a', 'b' and 10 more"): collapsed behind a count, with the paths relative to the
 * project folder and always left to right. Renders nothing for a message without a list. Put it next to the row, not inside a button.
 */
export function DiagnosticFiles({ message, indent }: { message: string; /** Line up with the text of a row that has an icon before it. */ indent?: boolean }) {
  const { uri } = useStudio();
  const t = useT();
  const styles = useStyles();
  const [open, setOpen] = useState(false);
  const { files, more } = shapeMessage(message, projectFolder(uri));
  if (files.length === 0) return null;
  const total = files.length + more;
  return (
    <div className={mergeClasses(styles.files, indent && styles.indent)}>
      <Button size="small" appearance="transparent" aria-expanded={open} onClick={() => setOpen(!open)}>
        {open ? t("diag.filesHide") : t("diag.filesShow", { count: total })}
      </Button>
      {open && (
        <ul className={styles.fileList} aria-label={t("diag.files", { count: total })}>
          {files.map((f) => (
            <li key={f} className={styles.file}><bdi dir="ltr">{f}</bdi></li>
          ))}
          {more > 0 && <li className={styles.file}>{t("diag.filesMore", { count: more })}</li>}
        </ul>
      )}
    </div>
  );
}
