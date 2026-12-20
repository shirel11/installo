// The small chips at the foot of a screen card: the condition, the checks, the actions and "Add a branch". Each one is a button that opens a popover.
import { Button, Popover, PopoverSurface, PopoverTrigger, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { ArrowSplit16Regular, Checkmark16Regular, Dismiss16Regular, Filter16Regular, Flash16Regular, ShieldCheckmark16Regular } from "@fluentui/react-icons";
import { useState, type ReactElement, type ReactNode } from "react";
import { str } from "../../../doc/model";
import type { StringKey, TFunction } from "../../../i18n";
import { nextLabelKey, thenKindOf, type Rule } from "../../../screens/experience/actions";
import type { BoardBranch, BoardCheck } from "../../../screens/experience/board";
import { addBranch } from "../../../screens/experience/boardEdits";
import type { ScreenModel } from "../../../screens/experience/blocks";
import { getIn, readPageFields } from "../../../screens/steps/model";
import { checkSummary, kindTitle } from "../../../screens/steps/summary";
import { seedLanguage, seedTexts } from "../../seed";
import { useStore, useStudio, useT } from "../../../state/context";
import { ConditionBuilder } from "../../ConditionBuilder";
import { WhenField, useConditionFields } from "../../WhenField";
import { useBoard } from "../types";

const useStyles = makeStyles({
  // `nodrag` keeps the canvas from dragging the card when a chip is pressed.
  chip: { minWidth: "unset", height: "22px", paddingInline: "6px", columnGap: "3px", fontSize: "11px", fontWeight: tokens.fontWeightRegular, flex: "0 1 auto", overflow: "hidden", maxWidth: "100%" },
  chipText: { overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap", minWidth: 0 },
  surface: { display: "flex", flexDirection: "column", gap: "8px", width: "300px", maxWidth: "min(300px, 80vw)" },
  head: { margin: 0, fontSize: "13px", fontWeight: 600 },
  note: { margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground2 },
  list: { margin: 0, padding: 0, paddingInlineStart: "16px", display: "flex", flexDirection: "column", gap: "6px", fontSize: "12px", lineHeight: "16px" },
  itemTitle: { fontWeight: 600, display: "block" },
  code: { fontFamily: "var(--installo-font-mono, Consolas, monospace)", overflowWrap: "anywhere" },
  buttons: { display: "flex", gap: "8px", flexWrap: "wrap" },
});

/** Clicks and double clicks inside a popover must not reach the card (a double click there would open the designer). */
const keepInside = { onClick: (e: { stopPropagation(): void }) => e.stopPropagation(), onDoubleClick: (e: { stopPropagation(): void }) => e.stopPropagation() };

interface ChipProps {
  icon: ReactElement;
  text: string;
  aria: string;
  heading: string;
  children: ReactNode | ((close: () => void) => ReactNode);
  dataChip: string;
}

/** A chip button that opens a popover with `children`. */
function Chip({ icon, text, aria, heading, children, dataChip }: ChipProps) {
  const styles = useStyles();
  const [open, setOpen] = useState(false);
  return (
    <Popover open={open} onOpenChange={(_, d) => setOpen(d.open)} positioning="below-start" trapFocus>
      <PopoverTrigger disableButtonEnhancement>
        <Button size="small" appearance="outline" className={mergeClasses(styles.chip, "nodrag")} icon={icon} aria-label={aria} title={aria} data-board-chip={dataChip}>
          <span className={styles.chipText}>{text}</span>
        </Button>
      </PopoverTrigger>
      <PopoverSurface aria-label={heading} {...keepInside}>
        <div className={styles.surface}>
          <h4 className={styles.head}>{heading}</h4>
          {typeof children === "function" ? children(() => setOpen(false)) : children}
        </div>
      </PopoverSurface>
    </Popover>
  );
}

/** The condition of a custom page; the popover edits the `when:` of the page in the document. */
export function ConditionChip({ page, when }: { page: number; when: string }) {
  const t = useT();
  return (
    <Chip icon={<Filter16Regular />} text={t("board.card.cond.chip", { when })} aria={t("board.card.cond.aria", { when })} heading={t("board.card.cond.title")} dataChip="condition">
      <WhenField path={["pages", page, "when"]} label={t("board.card.cond.title")} />
    </Chip>
  );
}

/** One side of a branch: "Yes" or "No" with the condition. It only tells; the condition is edited on the first screen of the pair. */
export function BranchChip({ branch }: { branch: BoardBranch }) {
  const t = useT();
  const styles = useStyles();
  const { raw } = useBoard();
  const yes = branch.side === "yes";
  // Both sides show the condition of the first page (the "no" page holds its opposite).
  const first = Number(branch.group.slice("custom:".length));
  const whenOfFirst = str(getIn(raw, ["pages", first, "when"])).trim();
  const when = whenOfFirst !== "" ? whenOfFirst : branch.condition;
  return (
    <Chip
      icon={yes ? <Checkmark16Regular /> : <Dismiss16Regular />}
      text={t(yes ? "board.card.branch.yes" : "board.card.branch.no", { when })}
      aria={t(yes ? "board.card.branch.yesAria" : "board.card.branch.noAria", { when })}
      heading={t(yes ? "board.card.yes" : "board.card.no")}
      dataChip={`branch-${branch.side}`}
    >
      <code className={styles.code} dir="ltr">
        {when}
      </code>
      <p className={styles.note}>{t(yes ? "board.card.branch.yesNote" : "board.card.branch.noNote")}</p>
    </Chip>
  );
}

const count = (t: TFunction, one: StringKey, many: StringKey, n: number) => (n === 1 ? t(one) : t(many, { n }));

/** The checks that run when Next is clicked on the screen, each as a sentence. */
export function ChecksChip({ checks }: { checks: BoardCheck[] }) {
  const t = useT();
  const styles = useStyles();
  const store = useStore();
  const { raw } = useBoard();
  const fields = readPageFields(raw);
  return (
    <Chip
      icon={<ShieldCheckmark16Regular />}
      text={count(t, "board.card.checks.one", "board.card.checks.many", checks.length)}
      aria={t("board.card.checks.aria", { n: checks.length })}
      heading={t("board.card.checks.title")}
      dataChip="checks"
    >
      {(close) => (
        <>
          <ul className={styles.list}>
            {checks.map((c) => (
              <li key={`${c.listPath.join(".")}.${c.item.index}`}>
                <span className={styles.itemTitle}>{kindTitle("check", c.item.kind, t)}</span>
                {checkSummary(c.item, c.field ? "field" : "top", fields, t)}
              </li>
            ))}
          </ul>
          <div className={styles.buttons}>
            <Button
              size="small"
              appearance="primary"
              onClick={() => {
                close();
                store.navigatePage("steps");
              }}
            >
              {t("board.card.checks.edit")}
            </Button>
          </div>
        </>
      )}
    </Chip>
  );
}

/** One rule as a short line: when it happens and what it does. */
export function ruleLine(rule: Rule, screen: ScreenModel["screen"] | undefined, t: TFunction): string {
  const next = nextLabelKey(screen ?? "welcome");
  const name = rule.target || "?";
  const on =
    rule.on === "next"
      ? t(`designer.actions.on.${next}` as StringKey)
      : rule.on === "change"
        ? t("designer.actions.on.change", { name })
        : rule.on === "click"
          ? t("designer.actions.on.click", { name })
          : t("designer.actions.on.enter");
  const kind = screen ? thenKindOf(rule, screen) : undefined;
  const value = kind === "link" || kind === "file" ? str(rule.raw.open) : kind === "run" || kind === "goto" || kind === "set" || kind === "copy" ? str(rule.raw[kind]) : "";
  const then = t(`board.card.do.${kind ?? "none"}` as StringKey, { value });
  const line = t("board.card.rule", { on, then });
  return rule.when.trim() === "" ? line : t("board.card.rule.if", { rule: line, when: rule.when.trim() });
}

/** The action rules of the screen, one short line each, and the way to the designer's action panel. */
export function ActionsChip({ rules, screenKey, screen }: { rules: Rule[]; screenKey: string; screen: ScreenModel["screen"] | undefined }) {
  const t = useT();
  const styles = useStyles();
  const { open } = useBoard();
  return (
    <Chip
      icon={<Flash16Regular />}
      text={count(t, "board.card.actions.one", "board.card.actions.many", rules.length)}
      aria={t("board.card.actions.aria", { n: rules.length })}
      heading={t("board.card.actions.title")}
      dataChip="actions"
    >
      {(close) => (
        <>
          <ul className={styles.list}>
            {rules.map((r) => (
              <li key={r.index}>{ruleLine(r, screen, t)}</li>
            ))}
          </ul>
          <div className={styles.buttons}>
            <Button
              size="small"
              appearance="primary"
              onClick={() => {
                close();
                open(screenKey);
              }}
            >
              {t("board.card.actions.edit")}
            </Button>
          </div>
        </>
      )}
    </Chip>
  );
}

/** "Add a branch": asks for the condition, then the page is shown when it holds and a new page right after it when it does not. */
export function BranchAdd({ page, pageId, name }: { page: number; pageId: string; name: string }) {
  const t = useT();
  const styles = useStyles();
  const { raw, edit, notify } = useBoard();
  const { locale } = useStudio();
  const fields = useConditionFields();
  const [open, setOpen] = useState(false);
  const [cond, setCond] = useState("");
  const apply = () => {
    const seed = seedTexts(seedLanguage((p) => getIn(raw, p), locale));
    const builder = addBranch(raw, page, cond, { title: seed.page, text: seed.text });
    if (!builder) return;
    edit(builder);
    notify(t("board.card.branch.done", { name }));
    setOpen(false);
  };
  return (
    <Popover
      open={open}
      onOpenChange={(_, d) => {
        setOpen(d.open);
        if (d.open) setCond("");
      }}
      positioning="below-end"
      trapFocus
    >
      <PopoverTrigger disableButtonEnhancement>
        <Button size="small" appearance="subtle" className={mergeClasses(styles.chip, "nodrag")} icon={<ArrowSplit16Regular />} aria-label={t("board.card.branch.add")} title={t("board.card.branch.add")} data-board-chip="branch-add" />
      </PopoverTrigger>
      <PopoverSurface aria-label={t("board.card.branch.title")} {...keepInside}>
        <div className={styles.surface}>
          <h4 className={styles.head}>{t("board.card.branch.title")}</h4>
          <p className={styles.note}>{t("board.card.branch.note")}</p>
          <ConditionBuilder value={cond === "" ? undefined : cond} onChange={(next) => setCond(next ?? "")} fields={fields} currentScreen={pageId || undefined} label={t("board.card.branch.label")} />
          <div className={styles.buttons}>
            <Button size="small" appearance="primary" disabled={cond.trim() === ""} onClick={apply} data-board-branch-apply="">
              {t("board.card.branch.apply")}
            </Button>
            <Button size="small" appearance="outline" onClick={() => setOpen(false)}>
              {t("board.card.branch.cancel")}
            </Button>
          </div>
        </div>
      </PopoverSurface>
    </Popover>
  );
}
