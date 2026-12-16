// A text field of the properties pane that knows about the languages of the project (see docs/ui-blocks.md "Texts"):
// - the canvas shows another language than the default: the text typed here is a translation, so it is saved as a text key (default language = the old text);
// - the canvas shows the default language and the project has more: a plain text is shown in every language, with a one-click way to translate it.
import { Button, makeStyles, tokens } from "@fluentui/react-components";
import { Warning12Filled } from "@fluentui/react-icons";
import { useEffect, useRef, useState } from "react";
import { ValueInput } from "../components";
import { FieldShell, TextField, type CommonProps } from "../components/fields";
import { str } from "../doc/model";
import { useStudio, useT } from "../state/context";
import type { RefType } from "../state/references";
import type { Path } from "../screens/experience/blocks";
import type { ButtonItem } from "../screens/experience/buttons";
import { wholeKey } from "./textKeys";
import { useController } from "./useController";

const useStyles = makeStyles({
  note: { display: "flex", alignItems: "center", flexWrap: "wrap", columnGap: "4px", margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground2 },
  warn: { color: tokens.colorPaletteMarigoldForeground2, flexShrink: 0 },
});

type Extra = { placeholder?: string; multiline?: boolean; refType?: RefType | null; /** The built-in text a standard screen shows while the document has none. */ builtIn?: "title" | "description" };

/** The note under a plain text: the button that turns it into a text key, and (with more than one language) a quiet warning that the text is not translated. */
export function TranslateNote({ path, value, button }: { path: Path; value: string; button?: ButtonItem }) {
  const ctl = useController();
  const t = useT();
  const styles = useStyles();
  if (value.trim() === "" || wholeKey(value) !== undefined) return null;
  const several = ctl.languages.length >= 2;
  return (
    <p className={styles.note} data-translate-note="" data-literal-warning={several ? "" : undefined}>
      {several && <Warning12Filled className={styles.warn} aria-hidden="true" />}
      {several ? t("designer.key.literal") : t("designer.key.oneLanguage")}
      <Button size="small" appearance="transparent" onClick={() => ctl.translateNow({ path, previous: value, button })}>
        {t("designer.key.toKey")}
      </Button>
    </p>
  );
}

function TranslatingField(props: CommonProps & Extra & { value: string }) {
  const { path, value, multiline, placeholder, builtIn, required } = props;
  const ctl = useController();
  const t = useT();
  const styles = useStyles();
  const [draft, setDraft] = useState(value);
  const dirty = useRef(false);
  useEffect(() => {
    if (!dirty.current) setDraft(value);
  }, [value]);
  const commit = () => {
    if (!dirty.current) return;
    dirty.current = false;
    if (draft === value) return;
    ctl.saveText({ path: [...path] as Path, previous: value || (builtIn ? ctl.builtIn(builtIn) : ""), value: draft, optional: !required });
  };
  return (
    <>
      <FieldShell {...props}>
        <ValueInput
          value={draft}
          onChange={(v) => {
            dirty.current = true;
            setDraft(v);
          }}
          onBlur={commit}
          type={props.refType === null ? undefined : (props.refType ?? "text")}
          placeholder={placeholder}
          ltr={props.ltr}
          multiline={multiline}
        />
      </FieldShell>
      <p className={styles.note} data-translating-note="">
        {t("designer.key.translating", { lang: t(`designer.key.lang.${ctl.lang}`) })}
      </p>
    </>
  );
}

/** Same as `TextField`, for a text that is written in the language of the project. */
export function LangField(props: CommonProps & Extra) {
  const ctl = useController();
  const { doc } = useStudio();
  const raw = doc.get(props.path);
  const value = typeof raw === "string" ? raw : str(raw);
  const { builtIn, ...rest } = props;
  if (ctl.translating && wholeKey(value) === undefined) return <TranslatingField {...props} value={value} />;
  return (
    <>
      <TextField {...rest} />
      <TranslateNote path={[...props.path] as Path} value={value} />
    </>
  );
}
