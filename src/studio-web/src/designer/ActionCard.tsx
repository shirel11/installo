// One action rule of a screen as a sentence in three rows: When (the trigger), If (a condition) and Then (what happens). Each part is chosen from dropdowns.
import { Select, Switch, makeStyles, tokens } from "@fluentui/react-components";
import { ArrowDown16Regular, ArrowUp16Regular, Copy16Regular, Delete16Regular, Warning16Regular } from "@fluentui/react-icons";
import { useState } from "react";
import { IconButton } from "../components";
import { SelectField, TextField } from "../components/fields";
import { str } from "../doc/model";
import type { StringKey } from "../i18n";
import { useStore, useStudio, useT } from "../state/context";
import { duplicateRule, moveRule, removeRule, replaceRule } from "../screens/experience/actionEdits";
import {
  MESSAGE_KINDS,
  THEN_KINDS,
  actionBody,
  gotoScreens,
  nextLabelKey,
  thenKindOf,
  triggersOf,
  whyThenNot,
  withAction,
  withTrigger,
  clickableNodes,
  fieldNodes,
  nextBlockId,
  type Rule,
  type ThenKind,
  type Trigger,
} from "../screens/experience/actions";
import { ActionValue } from "./ButtonProperties";
import { OpenFileFields } from "./OpenFileFields";
import { ConditionBuilder } from "./ConditionBuilder";
import { useConditionFields, useCurrentScreen } from "./WhenField";
import { useController } from "./useController";

const OTHER = "~other";

const useStyles = makeStyles({
  card: {
    display: "flex",
    flexDirection: "column",
    gap: "8px",
    minWidth: 0,
    padding: "8px",
    borderRadius: tokens.borderRadiusMedium,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    backgroundColor: tokens.colorNeutralBackground1,
  },
  row: { display: "grid", gridTemplateColumns: "36px minmax(0, 1fr)", columnGap: "6px", alignItems: "start", minWidth: 0 },
  key: { fontSize: "11px", lineHeight: "16px", paddingBlockStart: "6px", color: tokens.colorNeutralForeground3 },
  body: { display: "flex", flexDirection: "column", gap: "8px", minWidth: 0 },
  note: { margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground2 },
  warn: { display: "flex", gap: "4px", alignItems: "flex-start", margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorPaletteDarkOrangeForeground1 },
  foot: { display: "flex", gap: "2px", justifyContent: "flex-end", flexWrap: "wrap" },
});

/** The rule's own address in the document, for the fields inside it (`pages.0.actions.1.open`). */
const at = (rule: Rule, key: string) => [...rule.path, key];

export interface RuleCardProps {
  rule: Rule;
  /** The size of the screen's whole list (a move goes inside the whole list, also when the panel shows only some of the rules). */
  total: number;
}

/** The text of a field or link for the trigger list: its label, else its id. */
function nameOf(label: string, id: string): string {
  return label !== "" && !label.includes("${") ? label : id;
}

export function RuleCard({ rule, total }: RuleCardProps) {
  const t = useT();
  const store = useStore();
  const ctl = useController();
  const styles = useStyles();
  const { project } = useStudio();
  const { model } = ctl;
  const screen = model.screen;
  const fields = useConditionFields();
  const current = useCurrentScreen();
  const kind = thenKindOf(rule, screen);
  const [other, setOther] = useState(false);

  // ---- When
  const nextKey = nextLabelKey(screen);
  const options: { value: string; label: string; missing?: boolean }[] = [{ value: "enter", label: t("designer.actions.on.enter") }];
  if (triggersOf(screen).includes("next")) options.push({ value: "next", label: t(`designer.actions.on.${nextKey}` as StringKey) });
  for (const n of fieldNodes(model)) options.push({ value: `change:${n.field!.id}`, label: t("designer.actions.on.change", { name: nameOf(n.field!.label, n.field!.id) }) });
  for (const n of clickableNodes(model)) {
    const id = str(n.raw.id);
    const name = nameOf(n.summary, id || n.kind);
    options.push({ value: id === "" ? `click~${n.key}` : `click:${id}`, label: t("designer.actions.on.click", { name }) });
  }
  const triggerValue = rule.on === "change" || rule.on === "click" ? `${rule.on}:${rule.target}` : rule.on;
  const known = options.some((o) => o.value === triggerValue);
  if (!known) {
    const label = rule.on === "next" ? t(`designer.actions.on.${nextKey}` as StringKey) : rule.on === "change" || rule.on === "click" ? t("designer.actions.on.missing", { name: rule.target || "?" }) : t("designer.actions.on.choose");
    options.push({ value: triggerValue, label, missing: true });
  }

  const history = ctl.history;
  const apply = (builder: ReturnType<typeof replaceRule>) => {
    history.boundary();
    store.edit(builder);
  };
  const onTrigger = (value: string) => {
    if (value === triggerValue) return;
    if (value === "enter" || value === "next") return apply(replaceRule(model, rule.index, withTrigger(rule.raw, value as Trigger, "")));
    const sep = value.search(/[:~]/);
    const head = value.slice(0, sep);
    const target = value.slice(sep + 1);
    if (value[sep] === "~") {
      // A link that has no id yet gets one in the same edit.
      const node = clickableNodes(model).find((n) => n.key === target);
      if (!node) return;
      const id = nextBlockId(model, node.kind);
      return apply(replaceRule(model, rule.index, withTrigger(rule.raw, "click", id), { node, id }));
    }
    apply(replaceRule(model, rule.index, withTrigger(rule.raw, head as Trigger, target)));
  };

  // ---- Then
  // "Open a file" is always offered: a file carried in the installer opens on every screen (only the installed-file source is for the finish screen).
  const thenKinds = THEN_KINDS.filter((k) => k === "file" || whyThenNot(screen, k) === undefined || k === kind);
  const onKind = (k: ThenKind) => {
    if (k === kind) return;
    setOther(false);
    apply(replaceRule(model, rule.index, withAction(rule.raw, actionBody(k, gotoScreens(project.raw)[0] ?? ""))));
  };
  const commit = (key: string) => (value: string) => {
    history.boundary();
    store.setField(at(rule, key), value);
  };
  const stored = (key: string) => str(rule.raw[key]);
  const gotos = gotoScreens(project.raw);
  const setValue = stored("set");
  const propIsField = fields.some((f) => f.id === setValue);
  const showOther = other || (setValue !== "" && !propIsField);

  const warnings: string[] = [];
  if (rule.on === "next" && !triggersOf(screen).includes("next")) warnings.push(t("designer.actions.warn.next"));
  if ((rule.on === "change" || rule.on === "click") && !known) warnings.push(t("designer.actions.warn.target"));
  if (kind === "goto" && whyThenNot(screen, "goto")) warnings.push(t("designer.actions.why.goto"));

  const nameOfCard = t("designer.actions.card", { n: rule.index + 1 });
  const move = (to: number) => {
    history.boundary();
    store.edit(moveRule(model, rule.index, to));
    ctl.announce(t("designer.actions.announce.moved", { n: to + 1, total }));
  };
  const duplicate = () => {
    history.boundary();
    store.edit(duplicateRule(model, rule.index));
    ctl.announce(t("designer.actions.announce.duplicated", { n: rule.index + 1 }));
  };
  const remove = () => {
    history.boundary();
    store.edit(removeRule(model, rule.index));
    ctl.announce(t("designer.actions.announce.deleted", { n: rule.index + 1 }));
  };

  return (
    <li className={styles.card} role="group" aria-label={nameOfCard} data-rule-index={rule.index}>
      <div className={styles.row}>
        <span className={styles.key}>{t("designer.actions.when")}</span>
        <div className={styles.body}>
          <Select aria-label={t("designer.actions.trigger")} value={triggerValue} onChange={(_, d) => onTrigger(d.value)} data-rule-trigger="">
            {options.map((o) => (
              <option key={o.value} value={o.value}>
                {o.label}
              </option>
            ))}
          </Select>
        </div>
      </div>
      <div className={styles.row}>
        <span className={styles.key}>{t("designer.actions.if")}</span>
        <div className={styles.body} data-path={at(rule, "when").join(".")} onFocus={() => store.setActivePath(at(rule, "when"))}>
          <ConditionBuilder
            value={rule.when === "" ? undefined : rule.when}
            onChange={(next) => {
              history.boundary();
              store.setField(at(rule, "when"), next ?? "", { removeWhenEmpty: true });
            }}
            fields={fields}
            currentScreen={current}
            label={t("designer.actions.if")}
            hideLabel
          />
        </div>
      </div>
      <div className={styles.row}>
        <span className={styles.key}>{t("designer.actions.then")}</span>
        <div className={styles.body}>
          <Select aria-label={t("designer.actions.kind")} value={kind ?? ""} onChange={(_, d) => onKind(d.value as ThenKind)} data-rule-kind="">
            {kind === undefined && <option value="">{t("designer.actions.kind.choose")}</option>}
            {thenKinds.map((k) => (
              <option key={k} value={k}>
                {t(`designer.actions.kind.${k}` as StringKey)}
              </option>
            ))}
          </Select>
          {kind === "link" && <ActionValue path={at(rule, "open")} label={t("designer.button.action.open.url")} refType="any" placeholder="https://" value={stored("open")} requiredText={t("designer.button.action.open.required")} onCommit={commit("open")} />}
          {kind === "file" && <OpenFileFields rule={rule} screen={screen} />}
          {kind === "run" && (
            <>
              <ActionValue path={at(rule, "run")} label={t("designer.button.action.run.cmd")} refType="file" value={stored("run")} requiredText={t("designer.button.action.run.required")} onCommit={commit("run")} />
              <TextField path={at(rule, "args")} label={t("designer.button.action.run.args")} ltr refType="text" />
              <Switch label={t("designer.button.action.run.wait")} checked={rule.raw.wait === true} onChange={(_, d) => (history.boundary(), store.setField(at(rule, "wait"), d.checked ? true : "", { removeWhenEmpty: true }))} />
              <p className={styles.note}>{t("designer.button.action.run.explain")}</p>
            </>
          )}
          {kind === "goto" && (
            <Select aria-label={t("designer.button.action.goto.page")} value={stored("goto")} onChange={(_, d) => commit("goto")(d.value)}>
              {!gotos.includes(stored("goto")) && <option value={stored("goto")}>{stored("goto")}</option>}
              {gotos.map((x) => (
                <option key={x} value={x}>
                  {x}
                </option>
              ))}
            </Select>
          )}
          {kind === "set" && (
            <>
              <Select
                aria-label={t("designer.actions.set.property")}
                value={showOther ? OTHER : setValue}
                onChange={(_, d) => {
                  if (d.value === OTHER) setOther(true);
                  else {
                    setOther(false);
                    if (d.value !== "") commit("set")(d.value);
                  }
                }}
              >
                <option value="">{t("designer.cond.choose")}</option>
                {fields.map((f) => (
                  <option key={f.id} value={f.id}>
                    {f.label ? `${f.label} (${f.id})` : f.id}
                  </option>
                ))}
                <option value={OTHER}>{t("designer.cond.other")}</option>
              </Select>
              {showOther && <ActionValue path={at(rule, "set")} label={t("designer.actions.set.name")} refType="property" placeholder="MY_PROPERTY" value={setValue} requiredText={t("designer.actions.set.required")} onCommit={commit("set")} />}
              <TextField path={at(rule, "value")} label={t("designer.actions.set.value")} refType="any" />
              <p className={styles.note}>{t(screen === "finish" || screen === "fail" || screen === "cancel" ? "designer.actions.set.finishHint" : "designer.actions.set.hint")}</p>
            </>
          )}
          {kind === "message" && (
            <>
              <ActionValue path={at(rule, "message")} label={t("designer.actions.message.text")} refType="text" ltr={false} value={stored("message")} requiredText={t("designer.actions.message.required")} onCommit={commit("message")} />
              <TextField path={at(rule, "title")} label={t("designer.actions.message.title")} refType="text" />
              <SelectField path={at(rule, "kind")} label={t("designer.actions.message.kind")} emptyLabel={t("designer.actions.message.info")} options={MESSAGE_KINDS.filter((k) => k !== "info").map((k) => ({ value: k, label: t(`designer.actions.message.${k}` as StringKey) }))} />
            </>
          )}
          {kind === "copy" && <ActionValue path={at(rule, "copy")} label={t("designer.button.action.copy.text")} refType="any" value={stored("copy")} requiredText={t("designer.button.action.copy.required")} onCommit={commit("copy")} />}
        </div>
      </div>
      {warnings.map((w) => (
        <p key={w} className={styles.warn} role="note">
          <Warning16Regular />
          {w}
        </p>
      ))}
      <div className={styles.foot}>
        <IconButton label={t("designer.actions.up")} icon={<ArrowUp16Regular />} disabled={rule.index === 0} onClick={() => move(rule.index - 1)} />
        <IconButton label={t("designer.actions.down")} icon={<ArrowDown16Regular />} disabled={rule.index >= total - 1} onClick={() => move(rule.index + 1)} />
        <IconButton label={t("designer.actions.duplicate")} icon={<Copy16Regular />} onClick={duplicate} />
        <IconButton label={t("designer.actions.delete")} icon={<Delete16Regular />} onClick={remove} />
      </div>
    </li>
  );
}
