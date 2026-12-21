import { Button, Field, Input, Text, Textarea, makeStyles, tokens } from "@fluentui/react-components";
import { ArrowLeft16Regular, ArrowRight16Regular } from "@fluentui/react-icons";
import { useMemo, useState, type KeyboardEvent } from "react";
import { languageLabel, languageOf } from "../screens/look/languages";
import { isRtlCulture } from "../screens/texts/textsModel";
import { useStore, useStudio, useT } from "../state/context";
import { addTranslationEdits, existingTextKeys, keyProblem, projectLanguages, suggestTextKey, textRef } from "../state/translations";

const useStyles = makeStyles({
  panel: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalS, width: "380px", maxWidth: "90vw" },
  head: { display: "flex", alignItems: "center", gap: tokens.spacingHorizontalXS },
  title: { flexGrow: 1, fontWeight: tokens.fontWeightSemibold },
  intro: { color: tokens.colorNeutralForeground3 },
  mono: { fontFamily: "var(--installo-font-mono, Consolas, monospace)" },
  values: { display: "flex", flexDirection: "column", gap: tokens.spacingVerticalS, maxHeight: "260px", overflowY: "auto", paddingInlineEnd: tokens.spacingHorizontalXS },
  actions: { display: "flex", gap: tokens.spacingHorizontalS, justifyContent: "flex-end", paddingTop: tokens.spacingVerticalXS, borderTop: `1px solid ${tokens.colorNeutralStroke2}` },
  note: { color: tokens.colorNeutralForeground3 },
});

export interface NewTranslationPanelProps {
  /** Text to start with: it fills the default language ("Make this text translatable"). */
  initialText?: string;
  /** Called after the entry was written into `texts`, with the key and the reference to put in the input (`${text:key}`). */
  onSaved: (key: string, reference: string) => void;
  /** Esc or the cancel button. */
  onCancel: () => void;
  /** Shows a back arrow in the header (when the panel is one view of a larger floating window). */
  onBack?: () => void;
  /** Use the "Make this text translatable" title instead of "New translation". */
  make?: boolean;
}

/**
 * The content of the "New translation" floating window: a key suggested from the text (snake_case, unique), one text per language
 * of the project in the right direction, and Save, which writes the entry into `texts` (the same entry the Translations screen
 * shows) and hands back the `${text:key}` reference. Ctrl+Enter saves, Esc cancels.
 */
export function NewTranslationPanel({ initialText = "", onSaved, onCancel, onBack, make }: NewTranslationPanelProps) {
  const t = useT();
  const styles = useStyles();
  const store = useStore();
  const { doc, locale } = useStudio();
  const rtlUi = locale === "he";
  const languages = useMemo(() => projectLanguages(doc), [doc]);
  const taken = useMemo(() => existingTextKeys(doc), [doc]);
  const def = languages[0] ?? "en";
  const [values, setValues] = useState<Record<string, string>>({ [def]: initialText });
  const [key, setKey] = useState(() => (initialText.trim() === "" ? "" : suggestTextKey(initialText, taken)));
  const [keyTouched, setKeyTouched] = useState(false);
  const [tried, setTried] = useState(false);

  const problem = keyProblem(key, taken);
  const defaultMissing = (values[def] ?? "").trim() === "";
  const keyMessage = problem && (tried || problem !== "empty") ? t(`inputs.tr.key.${problem}`) : undefined;
  const defaultMessage = tried && defaultMissing ? t("inputs.tr.defaultRequired", { language: label(def) }) : undefined;

  function label(culture: string): string {
    const l = languageOf(culture);
    return l ? languageLabel(l, locale) : culture;
  }

  const setValue = (culture: string, text: string) => {
    setValues((v) => ({ ...v, [culture]: text }));
    if (culture === def && !keyTouched) setKey(text.trim() === "" ? "" : suggestTextKey(text, taken));
  };

  const save = () => {
    setTried(true);
    if (problem || defaultMissing) return;
    store.edit((d) => addTranslationEdits(d, key, values, languages));
    store.notify("info", t("inputs.tr.saved", { key }));
    onSaved(key, textRef(key));
  };

  const onKey = (e: KeyboardEvent) => {
    if (e.key === "Escape") {
      e.preventDefault();
      e.stopPropagation();
      onCancel();
    } else if (e.key === "Enter" && (e.ctrlKey || e.metaKey)) {
      e.preventDefault();
      save();
    }
  };

  return (
    <div className={styles.panel} onKeyDown={onKey} role="group" aria-label={make ? t("inputs.tr.titleMake") : t("inputs.tr.title")}>
      <div className={styles.head}>
        {onBack && <Button appearance="subtle" size="small" icon={rtlUi ? <ArrowRight16Regular /> : <ArrowLeft16Regular />} aria-label={t("inputs.tr.back")} onClick={onBack} />}
        <Text className={styles.title}>{make ? t("inputs.tr.titleMake") : t("inputs.tr.title")}</Text>
      </div>
      <Text size={200} className={styles.intro}>
        {t("inputs.tr.intro")}
      </Text>
      <div className={styles.values}>
        {languages.map((culture, i) => (
          <Field key={culture} label={t("inputs.tr.value", { language: label(culture) })} hint={i === 0 && languages.length > 1 ? t("inputs.tr.defaultHint") : undefined} validationState={culture === def && defaultMessage ? "error" : "none"} validationMessage={culture === def ? defaultMessage : undefined}>
            <Textarea
              autoFocus={i === 0}
              rows={2}
              resize="vertical"
              value={values[culture] ?? ""}
              dir={isRtlCulture(culture) ? "rtl" : "ltr"}
              lang={culture}
              onChange={(_, d) => setValue(culture, d.value)}
            />
          </Field>
        ))}
      </div>
      <Field label={t("inputs.tr.key")} hint={t("inputs.tr.keyHint")} validationState={keyMessage ? "error" : "none"} validationMessage={keyMessage}>
        <Input
          className={styles.mono}
          dir="ltr"
          value={key}
          placeholder="welcome_title"
          onChange={(_, d) => {
            setKey(d.value);
            setKeyTouched(true);
          }}
        />
      </Field>
      {languages.length > 1 && (
        <Text size={200} className={styles.note}>
          {t("inputs.tr.missingNote")}
        </Text>
      )}
      <div className={styles.actions}>
        <Button appearance="secondary" size="small" onClick={onCancel}>
          {t("inputs.tr.cancel")}
        </Button>
        <Button appearance="primary" size="small" onClick={save}>
          {t("inputs.tr.save")}
        </Button>
      </div>
    </div>
  );
}
