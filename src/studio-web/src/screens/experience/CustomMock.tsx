import { makeStyles, tokens } from "@fluentui/react-components";
import { useT } from "../../state/context";
import type { CustomPage, PageFieldModel } from "./flow";

const useStyles = makeStyles({
  root: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalS },
  frame: {
    display: "flex",
    flexDirection: "column",
    gap: tokens.spacingVerticalM,
    padding: tokens.spacingHorizontalXL,
    minHeight: "240px",
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusLarge,
    backgroundColor: tokens.colorNeutralBackground1,
    boxShadow: tokens.shadow4,
  },
  title: { margin: 0, fontSize: tokens.fontSizeBase500, fontWeight: tokens.fontWeightSemibold },
  desc: { margin: 0, color: tokens.colorNeutralForeground2 },
  when: { margin: 0, color: tokens.colorNeutralForeground3, fontSize: tokens.fontSizeBase200 },
  row: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalXXS },
  label: { fontSize: tokens.fontSizeBase300 },
  input: {
    minHeight: "28px",
    display: "flex",
    alignItems: "center",
    padding: `0 ${tokens.spacingHorizontalS}`,
    border: `1px solid ${tokens.colorNeutralStroke1}`,
    borderBottomColor: tokens.colorNeutralStrokeAccessible,
    borderRadius: tokens.borderRadiusMedium,
    color: tokens.colorNeutralForeground3,
  },
  hint: { color: tokens.colorNeutralForeground3, fontSize: tokens.fontSizeBase200 },
  radios: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalXXS },
  check: { display: "flex", alignItems: "center", gap: tokens.spacingHorizontalS },
  box: { width: "14px", height: "14px", border: `1px solid ${tokens.colorNeutralStrokeAccessible}`, borderRadius: tokens.borderRadiusSmall },
  dot: { width: "14px", height: "14px", border: `1px solid ${tokens.colorNeutralStrokeAccessible}`, borderRadius: "50%" },
  note: { margin: 0, color: tokens.colorNeutralForeground2, fontSize: tokens.fontSizeBase200 },
});

/** Drawn when `installo/preview` cannot render this page: password fields show dots, choices up to 4 show radio buttons, as the real UI does. */
function MockField({ f }: { f: PageFieldModel }) {
  const t = useT();
  const styles = useStyles();
  const label = `${f.label || f.id || "?"}${f.required ? " *" : ""}`;
  if (f.type === "checkbox") {
    return (
      <div className={styles.row}>
        <div className={styles.check}>
          <span className={styles.box} aria-hidden="true" />
          <span className={styles.label}>{label}</span>
        </div>
        {f.hint && <span className={styles.hint}>{f.hint}</span>}
      </div>
    );
  }
  const sample = f.type === "password" ? "\u2022\u2022\u2022\u2022\u2022\u2022" : f.defaultValue !== undefined ? String(f.defaultValue) : t(`experience.type.${f.type}`);
  return (
    <div className={styles.row}>
      <span className={styles.label}>{label}</span>
      {f.type === "choice" && f.options.length > 0 && f.options.length <= 4 ? (
        <div className={styles.radios}>
          {f.options.map((o, i) => (
            <span key={i} className={styles.check}>
              <span className={styles.dot} aria-hidden="true" />
              {o}
            </span>
          ))}
        </div>
      ) : (
        <div className={`${styles.input} ltr`}>{f.type === "choice" ? (f.options[0] ?? "") : sample}</div>
      )}
      {f.hint && <span className={styles.hint}>{f.hint}</span>}
    </div>
  );
}

/** Schematic of a custom page: title, description and every field as a labelled input. */
export function CustomMock({ page }: { page: CustomPage }) {
  const t = useT();
  const styles = useStyles();
  return (
    <div className={styles.root}>
      <div className={styles.frame} role="group" aria-label={t("experience.mock.label", { page: page.title || page.id })}>
        <>
          <h4 className={styles.title}>{page.title || page.id || "?"}</h4>
          {page.description && <p className={styles.desc}>{page.description}</p>}
          {page.fields.length === 0 && <p className={styles.desc}>{t("experience.mock.empty")}</p>}
          {page.fields.map((f) => (
            <MockField key={f.index} f={f} />
          ))}
          {page.when && <p className={styles.when}>{t("experience.mock.when")} <bdi className="ltr">{page.when}</bdi></p>}
        </>
      </div>
      <p className={styles.note}>{t("experience.mock.note")}</p>
    </div>
  );
}
