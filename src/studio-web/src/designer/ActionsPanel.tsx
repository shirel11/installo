// The "Actions" section of the properties pane: the rules of the screen (or of the selected field or link) as cards, and the quick buttons that add one.
import { Button, Select, Tooltip, makeStyles, tokens } from "@fluentui/react-components";
import {
  ChevronDown16Regular,
  ChevronRight16Regular,
  Comment16Regular,
  Copy16Regular,
  Document16Regular,
  Edit16Regular,
  Eye16Regular,
  Flash16Regular,
  Link16Regular,
  Navigation16Regular,
  Play16Regular,
} from "@fluentui/react-icons";
import { useState, type ReactElement } from "react";
import type { StringKey } from "../i18n";
import { addRule, setBlockWhen } from "../screens/experience/actionEdits";
import { defaultCondition, elementOf, newRule, rulesOfElement, screenAcceptsActions, whyThenNot, type ThenKind } from "../screens/experience/actions";
import { flatten, isRequiredPart, type BlockNode, type ScreenModel } from "../screens/experience/blocks";
import { useStore, useStudio, useT } from "../state/context";
import { RuleCard } from "./ActionCard";
import { ConditionBuilder } from "./ConditionBuilder";
import { useNames } from "./names";
import { useController } from "./useController";
import { useConditionFields, useCurrentScreen } from "./WhenField";

const useStyles = makeStyles({
  root: { display: "flex", flexDirection: "column", gap: "8px", minWidth: 0 },
  head: { justifyContent: "flex-start", paddingInline: "0", fontWeight: 600, color: tokens.colorNeutralForeground2 },
  body: { display: "flex", flexDirection: "column", gap: "12px", minWidth: 0 },
  note: { margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground2 },
  empty: { display: "flex", flexDirection: "column", gap: "4px" },
  list: { display: "flex", flexDirection: "column", gap: "8px", margin: 0, padding: 0, listStyleType: "none" },
  add: { display: "flex", flexDirection: "column", gap: "6px", minWidth: 0 },
  addHead: { margin: 0, fontSize: "12px", lineHeight: "16px", fontWeight: 600, color: tokens.colorNeutralForeground2 },
  grid: { display: "grid", gridTemplateColumns: "repeat(2, minmax(0, 1fr))", gap: "4px" },
  quick: { justifyContent: "flex-start", minWidth: 0, fontWeight: 400 },
  picker: { display: "flex", flexDirection: "column", gap: "8px", minWidth: 0, padding: "8px", borderRadius: tokens.borderRadiusMedium, border: `1px solid ${tokens.colorNeutralStroke2}`, backgroundColor: tokens.colorNeutralBackground1 },
  pickerRow: { display: "flex", gap: "6px", alignItems: "center", flexWrap: "wrap" },
  grow: { flex: "1 1 120px", minWidth: 0 },
  buttons: { display: "flex", gap: "8px", flexWrap: "wrap" },
});

const ICONS: Record<ThenKind | "showHide", ReactElement> = {
  link: <Link16Regular />,
  file: <Document16Regular />,
  run: <Play16Regular />,
  goto: <Navigation16Regular />,
  set: <Edit16Regular />,
  message: <Comment16Regular />,
  showHide: <Eye16Regular />,
  copy: <Copy16Regular />,
};

/** The quick buttons in the order of the design. */
const QUICK: readonly (ThenKind | "showHide")[] = ["link", "file", "run", "goto", "set", "message", "showHide", "copy"];

/** Blocks whose "Show only when" the picker can write: real blocks (not the built-in layout), except spacers and required parts. */
function shownOnly(model: ScreenModel, without?: BlockNode): BlockNode[] {
  return flatten(model).filter((n) => n.dataPath !== undefined && !n.virtual && n.kind !== "spacer" && !(n.kind === "part" && isRequiredPart(model, n)) && n.key !== without?.key);
}

/** The panel remembers whether it was left open from one selection to the next. */
let remembered = true;

/** "Show [element] only when [condition]": writes the `when` of the chosen block. */
function ShowHidePicker({ node, onClose }: { node?: BlockNode; onClose(): void }) {
  const t = useT();
  const store = useStore();
  const ctl = useController();
  const names = useNames();
  const styles = useStyles();
  const fields = useConditionFields();
  const current = useCurrentScreen();
  const candidates = shownOnly(ctl.model, node);
  const [key, setKey] = useState(candidates[0]?.key ?? "");
  const chosen = candidates.find((n) => n.key === key);
  const startCondition = (n: BlockNode | undefined): string => (n && n.when !== "" ? n.when : node?.kind === "field" && node.field && node.field.id !== "" ? defaultCondition(node.field) : "");
  const [condition, setCondition] = useState<string | undefined>(() => startCondition(candidates[0]) || undefined);
  const pick = (k: string) => {
    setKey(k);
    setCondition(startCondition(candidates.find((n) => n.key === k)) || undefined);
  };
  const apply = () => {
    if (!chosen) return;
    ctl.history.boundary();
    store.edit(setBlockWhen(chosen, condition ?? ""));
    ctl.announce(t("designer.actions.announce.shown", { name: names.blockName(chosen) }));
    onClose();
  };
  return (
    <div className={styles.picker} role="group" aria-label={t("designer.actions.showHide.title")} data-show-hide="">
      <div className={styles.pickerRow}>
        <span>{t("designer.actions.showHide.show")}</span>
        <Select className={styles.grow} aria-label={t("designer.actions.showHide.element")} value={key} onChange={(_, d) => pick(d.value)}>
          {candidates.map((n) => (
            <option key={n.key} value={n.key}>
              {names.blockName(n)}
            </option>
          ))}
        </Select>
      </div>
      <ConditionBuilder key={key} value={condition} onChange={setCondition} fields={fields} currentScreen={current} label={t("designer.actions.showHide.when")} />
      <p className={styles.note}>{t("designer.actions.showHide.hint")}</p>
      <div className={styles.buttons}>
        <Button size="small" appearance="primary" disabled={!chosen} onClick={apply}>
          {t("designer.actions.showHide.apply")}
        </Button>
        <Button size="small" appearance="outline" onClick={onClose}>
          {t("designer.actions.showHide.cancel")}
        </Button>
      </div>
    </div>
  );
}

/**
 * The actions of the screen. With a field or a link selected (`node`) it lists the rules that involve it and pre-fills the new ones for it;
 * "All actions of this screen" switches to the whole list.
 */
export function ActionsPanel({ node }: { node?: BlockNode }) {
  const t = useT();
  const store = useStore();
  const ctl = useController();
  const styles = useStyles();
  const { project } = useStudio();
  const { model, rules } = ctl;
  const screen = model.screen;
  const [open, setOpen] = useState(remembered);
  const [showAll, setShowAll] = useState(false);
  const [picking, setPicking] = useState(false);
  const toggle = () => {
    remembered = !open;
    setOpen(!open);
  };
  const el = node ? elementOf(node) : undefined;
  const own = el ? rulesOfElement(rules, el) : [];
  const list = node && !showAll ? own : rules;
  const title = rules.length > 0 ? t("designer.actions.titleN", { n: rules.length }) : t("designer.actions.title");

  const add = (kind: ThenKind) => {
    const made = newRule(model, project.raw, kind, node);
    ctl.history.boundary();
    store.edit(addRule(model, made.rule, { idFor: made.idFor }));
    ctl.announce(t("designer.actions.announce.added", { name: t(`designer.actions.kind.${kind}` as StringKey) }));
  };
  const hasShowHide = shownOnly(model, node).length > 0;
  const whyNot = (k: ThenKind | "showHide"): string | undefined => {
    if (k === "showHide") return hasShowHide ? undefined : t("designer.actions.why.showHide");
    // A file carried in the installer opens everywhere: only its installed-file source depends on the screen.
    const why = k === "file" ? undefined : whyThenNot(screen, k);
    return why === undefined ? undefined : t(`designer.actions.why.${why}` as StringKey);
  };
  const reasons = QUICK.map((k) => whyNot(k)).filter((x): x is string => x !== undefined);

  return (
    <section className={styles.root} aria-label={t("designer.actions.title")} data-actions-panel="">
      <Button className={styles.head} appearance="transparent" size="small" aria-expanded={open} icon={open ? <ChevronDown16Regular /> : <ChevronRight16Regular className="mirror" />} onClick={toggle}>
        <Flash16Regular />
        &nbsp;{title}
      </Button>
      {open &&
        (!screenAcceptsActions(screen) ? (
          <p className={styles.note} data-actions-none="">
            {t("designer.actions.none.progress")}
          </p>
        ) : (
          <div className={styles.body}>
            {node && rules.length > 0 && (
              <Button size="small" appearance="transparent" className={styles.head} onClick={() => setShowAll(!showAll)} data-actions-scope="">
                {showAll ? t("designer.actions.showOwn") : t("designer.actions.showAll", { n: rules.length })}
              </Button>
            )}
            {list.length === 0 ? (
              <div className={styles.empty} data-actions-empty="">
                <p className={styles.note}>{node ? t("designer.actions.emptyElement") : t("designer.actions.empty")}</p>
                <p className={styles.note}>{t("designer.actions.example")}</p>
              </div>
            ) : (
              <ol className={styles.list} aria-label={t("designer.actions.title")}>
                {list.map((r) => (
                  <RuleCard key={r.index} rule={r} total={rules.length} />
                ))}
              </ol>
            )}
            <div className={styles.add} role="group" aria-label={t("designer.actions.add")}>
              <h5 className={styles.addHead}>{t("designer.actions.add")}</h5>
              <div className={styles.grid}>
                {QUICK.map((k) => {
                  const why = whyNot(k);
                  const label = t(`designer.actions.kind.${k}` as StringKey);
                  const button = (
                    <Button
                      key={k}
                      className={styles.quick}
                      size="small"
                      appearance="outline"
                      icon={ICONS[k]}
                      disabledFocusable={why !== undefined}
                      data-quick={k}
                      onClick={() => (k === "showHide" ? setPicking(true) : add(k))}
                    >
                      {label}
                    </Button>
                  );
                  return why ? (
                    <Tooltip key={k} content={why} relationship="description">
                      {button}
                    </Tooltip>
                  ) : (
                    button
                  );
                })}
              </div>
              {reasons.map((r) => (
                <p key={r} className={styles.note}>
                  {r}
                </p>
              ))}
            </div>
            {picking && hasShowHide && <ShowHidePicker node={node} onClose={() => setPicking(false)} />}
          </div>
        ))}
    </section>
  );
}
