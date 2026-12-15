// Properties of a footer button: its text, and for a standard one whether it is shown, for a custom one what it does.
import { Button, Select, Switch, makeStyles, tokens } from "@fluentui/react-components";
import { ArrowLeft16Regular, ArrowRight16Regular, Delete16Regular, LockClosed16Regular, Open16Regular } from "@fluentui/react-icons";
import { useEffect, useRef, useState, type ReactNode } from "react";
import { ValueInput } from "../components";
import { FieldShell, SelectField, TextField } from "../components/fields";
import { str } from "../doc/model";
import { composeEdits } from "../doc/yamlDoc";
import { useStore, useStudio, useT } from "../state/context";
import type { RefType } from "../state/references";
import { ACTION_KINDS, BUTTON_SIDES, BUTTON_STYLES, actionKindOf, validButtonId, whyNotHide, type ActionKind, type ButtonItem } from "../screens/experience/buttons";
import { readPages } from "../screens/experience/flow";
import { TranslateNote } from "./LangField";
import { PropertyAdvanced } from "./propertyAdvanced";
import { wholeKey } from "./textKeys";
import { useController } from "./useController";

const useStyles = makeStyles({
  head: { display: "flex", flexDirection: "column", gap: "2px" },
  title: { margin: 0, fontSize: "16px", lineHeight: "24px", fontWeight: 600 },
  sub: { margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground3 },
  group: { display: "flex", flexDirection: "column", gap: "12px", minWidth: 0 },
  groupHead: { margin: 0, fontSize: "12px", lineHeight: "16px", fontWeight: 600, color: tokens.colorNeutralForeground2 },
  note: { margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground2 },
  lock: { display: "flex", gap: "6px", alignItems: "flex-start", margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground2 },
  row: { display: "flex", gap: "8px", alignItems: "center", flexWrap: "wrap" },
  footer: { display: "flex", gap: "8px", flexWrap: "wrap", paddingBlockStart: "12px", borderBlockStartWidth: "1px", borderBlockStartStyle: "solid", borderBlockStartColor: tokens.colorNeutralStroke2 },
  fill: { flexGrow: 1, minWidth: 0 },
});

function Group({ title, children }: { title: string; children: ReactNode }) {
  const styles = useStyles();
  return (
    <div className={styles.group} role="group" aria-label={title}>
      <h4 className={styles.groupHead}>{title}</h4>
      {children}
    </div>
  );
}

/** The text of a button. Goes through the controller, which writes the default footer first when needed. */
function TextInput({ item, placeholder }: { item: ButtonItem; placeholder: string }) {
  const ctl = useController();
  const t = useT();
  const styles = useStyles();
  const [draft, setDraft] = useState(item.text);
  const dirty = useRef(false);
  const timer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  useEffect(() => {
    if (!dirty.current) setDraft(item.text);
    else if (item.text === draft) dirty.current = false;
  }, [item.text, draft]);
  useEffect(() => () => clearTimeout(timer.current), []);
  // The canvas shows another language than the default: the text typed here is a translation, saved as a text key when the field is left.
  const translating = ctl.translating && wholeKey(item.text) === undefined;
  const commit = (v: string) => {
    clearTimeout(timer.current);
    dirty.current = false;
    if (v === item.text) return;
    if (translating) ctl.saveText({ path: [...item.path, "text"], previous: item.text || (item.std ? ctl.builtIn(item.std) : item.id), value: v, optional: true, button: item });
    else ctl.setButtonText(item, v);
  };
  return (
    <>
      <FieldShell path={[...item.path, "text"]} label={t("designer.button.text")} required={!item.std}>
        <ValueInput
          type="text"
          value={draft}
          placeholder={placeholder}
          onChange={(v) => {
            dirty.current = true;
            setDraft(v);
            clearTimeout(timer.current);
            if (!translating) timer.current = setTimeout(() => commit(v), 500);
          }}
          onBlur={() => dirty.current && commit(draft)}
        />
      </FieldShell>
      {translating ? (
        <p className={styles.note} data-translating-note="">
          {t("designer.key.translating", { lang: t(`designer.key.lang.${ctl.lang}`) })}
        </p>
      ) : (
        <TranslateNote path={[...item.path, "text"]} value={item.text} button={item} />
      )}
    </>
  );
}

/** What a new action of each kind starts with when that is a valid value of its own; `run` and `copy` have none (the user has to say), so they are not written until they have a value. */
const START_ACTION: Partial<Record<ActionKind, string>> = { open: "https://example.com" };

/**
 * The one required value of an action (the program to run, the text to copy, the address to open). It is only written when it has a value: an empty
 * one would be an invalid document, so the field keeps its text on the screen, says it is required, and the button stays as it is meanwhile.
 */
function ActionValue({ path, label, value, requiredText, ltr = true, refType, placeholder, helpKey, onCommit }: { path: (string | number)[]; label: string; value: string; requiredText: string; ltr?: boolean; refType: RefType; placeholder?: string; helpKey?: "designer.help.linkUrl"; onCommit(value: string): void }) {
  const [draft, setDraft] = useState(value);
  const [touched, setTouched] = useState(false);
  const dirty = useRef(false);
  const timer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  useEffect(() => {
    if (!dirty.current) setDraft(value);
  }, [value]);
  useEffect(() => () => clearTimeout(timer.current), []);
  const commit = (v: string) => {
    clearTimeout(timer.current);
    dirty.current = false;
    if (v.trim() !== "" && v !== value) onCommit(v);
  };
  const empty = draft.trim() === "";
  return (
    <FieldShell path={path} label={label} helpKey={helpKey} required message={empty && (touched || value === "") ? requiredText : undefined}>
      <ValueInput
        type={refType}
        value={draft}
        ltr={ltr}
        placeholder={placeholder}
        onChange={(v) => {
          dirty.current = true;
          setTouched(true);
          setDraft(v);
          clearTimeout(timer.current);
          timer.current = setTimeout(() => commit(v), 400);
        }}
        onBlur={() => dirty.current && commit(draft)}
      />
    </FieldShell>
  );
}

function ActionEditor({ item }: { item: ButtonItem }) {
  const t = useT();
  const store = useStore();
  const ctl = useController();
  const styles = useStyles();
  const { doc, project } = useStudio();
  const base = [...item.path, "action"];
  const docKind = item.actionKind ?? actionKindOf(doc.get(base)) ?? "open";
  // A kind chosen but not filled in yet lives here, not in the document: the button keeps the action it has until the new one has its value.
  const [pending, setPending] = useState<ActionKind | null>(null);
  useEffect(() => {
    if (pending && docKind === pending) setPending(null);
  }, [pending, docKind]);
  const kind = pending ?? docKind;
  const a = doc.get(base);
  const action = a !== null && typeof a === "object" && !Array.isArray(a) ? (a as Record<string, unknown>) : {};
  const stored = (k: ActionKind) => (pending === null && docKind === k ? str(action[k]) : "");
  const pages = readPages(project.raw).map((p) => p.id).filter((x) => x !== "");
  const screens = [...pages, "welcome", "license", "folder", "features", "ready"];
  /** Writes the value of an action kind; another kind than the one in the document takes its place (the old key is taken out first, so the YAML stays in block style). */
  const write = (k: ActionKind, value: string) => {
    if (docKind === k && pending === null) store.setField([...base, k], value);
    else store.edit((d) => composeEdits(d.text, [(x) => (x.has(base) ? x.remove(base) : []), (x) => x.set([...base, k], value)]));
  };
  const setKind = (k: ActionKind) => {
    if (k === kind) return;
    const start = k === "goto" ? (screens[0] ?? "") : START_ACTION[k];
    if (start !== undefined && start !== "") {
      setPending(null);
      write(k, start);
    } else setPending(k === docKind ? null : k);
  };
  const url = str(action.open);
  const test = () => {
    if (/^https:\/\/\S+$/i.test(url)) window.open(url, "_blank", "noopener,noreferrer");
    else ctl.announce(t("designer.button.test.bad"));
  };
  const explain = t(`designer.button.action.${kind}.explain` as never);
  return (
    <Group title={t("designer.button.action")}>
      <FieldShell path={base} label={t("designer.button.action.kind")} required>
        <Select value={kind} onChange={(_, d) => setKind(d.value as ActionKind)} data-action-kind="">
          {ACTION_KINDS.map((k) => (
            <option key={k} value={k}>
              {t(`designer.button.action.${k}` as never)}
            </option>
          ))}
        </Select>
      </FieldShell>
      <p className={styles.note}>{explain}</p>
      {kind === "open" && (
        <>
          <ActionValue path={[...base, "open"]} label={t("designer.button.action.open.url")} helpKey="designer.help.linkUrl" refType="any" placeholder="https://" value={stored("open")} requiredText={t("designer.button.action.open.required")} onCommit={(v) => write("open", v)} />
          <div className={styles.row}>
            <Button size="small" icon={<Open16Regular />} onClick={test} data-action-test="">
              {t("designer.button.test")}
            </Button>
            <span className={styles.note}>{t("designer.button.test.tip")}</span>
          </div>
        </>
      )}
      {kind === "run" && (
        <>
          <ActionValue path={[...base, "run"]} label={t("designer.button.action.run.cmd")} refType="file" value={stored("run")} requiredText={t("designer.button.action.run.required")} onCommit={(v) => write("run", v)} />
          {pending === null && (
            <>
              <TextField path={[...base, "args"]} label={t("designer.button.action.run.args")} ltr refType="text" />
              <div className={styles.row}>
                <Switch label={t("designer.button.action.run.wait")} checked={action.wait === true} onChange={(_, d) => store.setField([...base, "wait"], d.checked ? true : "", { removeWhenEmpty: true })} />
              </div>
            </>
          )}
        </>
      )}
      {kind === "goto" && (
        <FieldShell path={[...base, "goto"]} label={t("designer.button.action.goto.page")} required>
          <Select value={str(action.goto)} onChange={(_, d) => store.setField([...base, "goto"], d.value)}>
            {!screens.includes(str(action.goto)) && <option value={str(action.goto)}>{str(action.goto)}</option>}
            {screens.map((x) => (
              <option key={x} value={x}>
                {x}
              </option>
            ))}
          </Select>
        </FieldShell>
      )}
      {kind === "copy" && <ActionValue path={[...base, "copy"]} label={t("designer.button.action.copy.text")} refType="any" value={stored("copy")} requiredText={t("designer.button.action.copy.required")} onCommit={(v) => write("copy", v)} />}
    </Group>
  );
}

/** Properties pane of the selected footer button. */
export function ButtonProperties({ item }: { item: ButtonItem }) {
  const t = useT();
  const styles = useStyles();
  const ctl = useController();
  const rtl = typeof document !== "undefined" && document.documentElement.dir === "rtl";
  const why = whyNotHide(item);
  const total = ctl.model.buttons.length;
  // The text the button really has on the screen (the main button of the last screen reads Install, not "Main button").
  const defaultLabel = item.std ? ctl.builtIn(item.std, ctl.lang) : "";
  return (
    <>
      <div className={styles.head}>
        <h3 className={styles.title}>{ctl.buttonName(item)}</h3>
        <p className={styles.sub}>{item.std ? t("designer.button.propsStd") : t("designer.button.propsCustom")}</p>
      </div>
      {item.hidden && <p className={styles.note}>{t("designer.button.hiddenNote")}</p>}
      <Group title={t("designer.props.content")}>
        <TextInput item={item} placeholder={item.std ? t("designer.button.textDefault", { text: defaultLabel }) : ""} />
      </Group>
      {item.std ? (
        <Group title={t("designer.props.behavior")}>
          <Switch label={t("designer.button.visible")} checked={!item.hidden} disabled={why !== undefined} onChange={() => ctl.toggleButtonHidden(item)} />
          {why && (
            <p className={styles.lock}>
              <LockClosed16Regular />
              {t("designer.button.mainNote")}
            </p>
          )}
        </Group>
      ) : (
        <>
          <ActionEditor item={item} />
          <p className={styles.note} data-classic-note="">
            {t(item.actionKind === "goto" ? "designer.button.classicNoteGoto" : "designer.button.classicNote")}
          </p>
          <Group title={t("designer.props.layout")}>
            <FieldShell path={[...item.path, "side"]} label={t("designer.button.side")}>
              <Select value={item.side} onChange={(_, d) => ctl.setButtonSide(item, d.value === "start" ? "start" : "end")} data-button-side="">
                {BUTTON_SIDES.map((x) => (
                  <option key={x} value={x}>
                    {t(`designer.button.side.${x}` as never)}
                  </option>
                ))}
              </Select>
            </FieldShell>
            <SelectField
              path={[...item.path, "style"]}
              label={t("designer.button.style")}
              emptyLabel={t("designer.button.style.default")}
              options={BUTTON_STYLES.filter((x) => x !== "default").map((x) => ({ value: x, label: t(`designer.button.style.${x}` as never) }))}
            />
          </Group>
          <PropertyAdvanced>
            <TextField path={[...item.path, "id"]} label={t("designer.button.id")} ltr required />
            {item.id !== "" && !validButtonId(item.id) && <p className={styles.note}>{t("issue.pattern.id")}</p>}
            <TextField path={[...item.path, "when"]} label={t("designer.button.when")} helpKey="designer.help.when" ltr />
          </PropertyAdvanced>
        </>
      )}
      <div className={styles.footer}>
        <Button size="small" appearance="outline" icon={rtl ? <ArrowRight16Regular /> : <ArrowLeft16Regular />} disabledFocusable={item.index === 0} onClick={() => ctl.stepButton(item, -1)}>
          {t("designer.button.moveEarlier")}
        </Button>
        <Button size="small" appearance="outline" icon={rtl ? <ArrowLeft16Regular /> : <ArrowRight16Regular />} disabledFocusable={item.index >= total - 1} onClick={() => ctl.stepButton(item, 1)}>
          {t("designer.button.moveLater")}
        </Button>
        {!item.std && (
          <Button size="small" appearance="outline" icon={<Delete16Regular />} onClick={() => ctl.removeButton(item)}>
            {t("designer.button.delete")}
          </Button>
        )}
      </div>
    </>
  );
}
