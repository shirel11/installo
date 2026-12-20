// The cards of the Install steps page and of the Checks section of a field: a one line plain sentence when closed, friendly controls when open.
// Steps and checks are edited in place, by address in the document, so every change is one edit and the YAML stays tidy.
import { Button, Checkbox, Field, Input, Select, makeStyles, tokens } from "@fluentui/react-components";
import { ArrowDown16Regular, ArrowUp16Regular, ChevronDown16Regular, ChevronRight16Regular, Copy16Regular, Delete16Regular, Warning16Regular } from "@fluentui/react-icons";
import { useId, useState, type ReactNode } from "react";
import { ItemCard, type ItemAction } from "../../components/ItemCard";
import { SelectField, TextField } from "../../components/fields";
import { Grid } from "../../components/layout";
import { TokenListField } from "../../components/TokenList";
import { WhenField } from "../../designer/WhenField";
import type { StringKey } from "../../i18n";
import { useStore, useT } from "../../state/context";
import { space, typeScale } from "../../theme/tokens";
import { folderChoices } from "./data";
import {
  detachCheck,
  duplicateListItem,
  moveListItem,
  moveToLane,
  removeListItem,
  replaceListItem,
  setModes,
  STEPS_PATH,
  withCheckKind,
  withStepKind,
  type SeedContext,
} from "./edits";
import {
  CHECK_KINDS,
  RUN_MODES,
  STEP_KINDS,
  checkHints,
  relativeEntry,
  stepHints,
  uniqueStepId,
  type CheckContext,
  type CheckItem,
  type CheckKind,
  type Hint,
  type Path,
  type PathField,
  type RunMode,
  type Stage,
  type StepItem,
  type StepKind,
  type StepLane,
} from "./model";
import { checkSummary, kindTitle, stepSummary } from "./summary";

const k = (key: string): StringKey => key as StringKey;

const useStyles = makeStyles({
  body: { display: "flex", flexDirection: "column", gap: space.s4, minWidth: 0 },
  fieldset: { border: "none", margin: 0, padding: 0, minWidth: 0 },
  legend: { padding: 0, fontWeight: 600, marginBlockEnd: space.s1 },
  checks: { display: "flex", flexWrap: "wrap", alignItems: "center", columnGap: space.s4, rowGap: space.s1 },
  hint: { display: "flex", gap: space.s2, alignItems: "flex-start", margin: 0, ...typeScale.caption, color: tokens.colorPaletteDarkOrangeForeground1 },
  hints: { display: "flex", flexDirection: "column", gap: space.s1 },
  note: { margin: 0, ...typeScale.caption, color: tokens.colorNeutralForeground2 },
  more: { display: "flex", flexDirection: "column", gap: space.s3 },
  subject: { display: "flex", flexDirection: "column", alignItems: "flex-start", gap: space.s1, padding: space.s3, borderRadius: tokens.borderRadiusMedium, backgroundColor: tokens.colorNeutralBackground3, minWidth: 0 },
  subjectLabel: { ...typeScale.caption, fontWeight: 600, color: tokens.colorNeutralForeground2 },
  subjectValue: { margin: 0, overflowWrap: "anywhere" },
  moreButton: { alignSelf: "flex-start", marginInlineStart: `calc(${space.s2} * -1)` },
});

/** A native choice that is not bound to a key of its own (the kind of the item, the lane). */
function ChoiceField({ label, value, onChange, options, hint }: { label: string; value: string; onChange: (value: string) => void; options: ReadonlyArray<{ value: string; label: string }>; hint?: string }) {
  return (
    <Field label={label} hint={hint}>
      <Select value={value} onChange={(_, d) => onChange(d.value)}>
        {options.map((o) => (
          <option key={o.value} value={o.value}>
            {o.label}
          </option>
        ))}
      </Select>
    </Field>
  );
}

/** The problems of an item, under its fields. */
function Hints({ hints, onFix }: { hints: readonly Hint[]; onFix?: (fix: NonNullable<Hint["fix"]>) => void }) {
  const t = useT();
  const styles = useStyles();
  if (hints.length === 0) return null;
  return (
    <div className={styles.hints} data-hints="">
      {hints.map((h) => (
        <p key={h.key + JSON.stringify(h.params ?? {})} className={styles.hint} role="note">
          <Warning16Regular />
          <span>
            {t(k(h.key), h.params)}
            {h.fix && onFix && (
              <>
                {" "}
                <Button size="small" appearance="transparent" onClick={() => onFix(h.fix!)}>
                  {t(k(`steps.card.fix.${h.fix}`))}
                </Button>
              </>
            )}
          </span>
        </p>
      ))}
    </div>
  );
}

/** "Advanced": a disclosure that is always there (the page is the friendly path), for the rarely used keys. */
function AdvancedBlock({ children }: { children: ReactNode }) {
  const t = useT();
  const styles = useStyles();
  const [open, setOpen] = useState(false);
  const panel = useId();
  return (
    <div className={styles.more}>
      <Button className={styles.moreButton} appearance="transparent" size="small" aria-expanded={open} aria-controls={panel} icon={open ? <ChevronDown16Regular /> : <ChevronRight16Regular className="mirror" />} onClick={() => setOpen(!open)}>
        {t("steps.card.advanced")}
      </Button>
      {open && (
        <div id={panel} className={styles.more}>
          {children}
        </div>
      )}
    </div>
  );
}

/** The actions every card has: move up and down inside its lane, duplicate, delete. */
function cardActions(opts: { name: string; t: ReturnType<typeof useT>; up?: () => void; down?: () => void; duplicate: () => void; remove: () => void }): ItemAction[] {
  const { name, t } = opts;
  const list: ItemAction[] = [];
  if (opts.up || opts.down) {
    list.push({ id: "up", label: t("steps.card.moveUp", { name }), icon: <ArrowUp16Regular />, menu: true, disabled: !opts.up, onClick: () => opts.up?.() });
    list.push({ id: "down", label: t("steps.card.moveDown", { name }), icon: <ArrowDown16Regular />, menu: true, disabled: !opts.down, onClick: () => opts.down?.() });
  }
  list.push({ id: "duplicate", label: t("steps.card.duplicate", { name }), icon: <Copy16Regular />, menu: true, onClick: opts.duplicate });
  list.push({ id: "remove", label: t("steps.card.delete", { name }), icon: <Delete16Regular />, onClick: opts.remove });
  return list;
}

export interface CardBase {
  /** Whether the card is open. */
  open: boolean;
  onOpenChange: (open: boolean) => void;
  /** Index to move to inside the document list, or undefined at the edge of the lane. */
  moveUp?: number;
  moveDown?: number;
  /** Told after a change that moves the card, so the page can keep it open: the new index. */
  onMoved: (index: number) => void;
  onRemoved: () => void;
  onDuplicated: (index: number) => void;
  announce: (message: string) => void;
  seed: SeedContext;
  fields: readonly PathField[];
}

// ------------------------------------------------------------------------- steps

export interface StepCardProps extends CardBase {
  step: StepItem;
  ids: ReadonlyMap<string, number>;
  /** Moved to another lane by the "When it happens" choice. */
  onLane: (lane: StepLane) => void;
}

const STAGE_OPTIONS: StepLane[] = ["beforeFiles", "afterFiles", "end", "uninstall"];

/** One step: the sentence when closed, the controls of its kind when open. */
export function StepCard(props: StepCardProps) {
  const { step, ids, open, onOpenChange, fields, seed } = props;
  const t = useT();
  const store = useStore();
  const styles = useStyles();
  const path: Path = [...STEPS_PATH, step.index];
  const at = (key: string): Path => [...path, key];
  const kind = step.kind;
  const hints = stepHints(step, { ids });
  const title = kindTitle("step", kind, t);
  const sentence = stepSummary(step, fields, t);
  const choices = folderChoices(fields, t);
  const lane: StepLane = step.on.length === 1 && step.on[0] === "uninstall" ? "uninstall" : step.at;

  const changeKind = (next: StepKind) => {
    if (next === kind) return;
    store.edit(replaceListItem(STEPS_PATH, step.index, withStepKind(step.raw, next, seed)));
  };
  const toggleMode = (mode: RunMode, on: boolean) => {
    const set = new Set(step.on);
    if (on) set.add(mode);
    else set.delete(mode);
    const next = RUN_MODES.filter((m) => set.has(m));
    if (next.length === 0) return;
    store.edit(setModes(step.index, next));
  };
  const changeLane = (next: StepLane) => {
    if (next === lane) return;
    store.edit(moveToLane(step.index, next as Stage | "uninstall"));
    props.onLane(next);
  };
  const fix = (f: NonNullable<Hint["fix"]>) => {
    if (f === "addId") store.setField([...path, "id"], uniqueStepId(kind ?? "step", ids.keys()));
  };

  const body = (
    <div className={styles.body}>
      <Grid>
        <ChoiceField label={t("steps.card.kind")} value={kind ?? ""} onChange={(v) => changeKind(v as StepKind)} options={[...(kind ? [] : [{ value: "", label: t("steps.kind.none") }]), ...STEP_KINDS.map((x) => ({ value: x, label: t(k(`steps.step.${x}`)) }))]} />
        <ChoiceField label={t("steps.card.when")} value={lane} onChange={(v) => changeLane(v as StepLane)} options={STAGE_OPTIONS.map((x) => ({ value: x, label: t(k(`steps.lane.option.${x}`)) }))} />
      </Grid>
      {kind === "copy" && (
        <>
          <Grid>
            <TextField path={at("copy")} label={t("steps.f.copy.from")} hint={t("steps.f.copy.fromHint")} required ltr refType="path" choices={choices} />
            <TextField path={at("to")} label={t("steps.f.copy.to")} hint={t("steps.f.copy.toHint")} required ltr refType="path" choices={choices} />
          </Grid>
          <Grid>
            <TokenListField path={at("include")} label={t("steps.f.include")} hint={t("steps.f.includeHint")} placeholder="*.dll" />
            <TokenListField path={at("exclude")} label={t("steps.f.exclude")} hint={t("steps.f.excludeHint")} placeholder="*.pdb" />
          </Grid>
          <Grid>
            <SelectField path={at("overwrite")} label={t("steps.f.overwrite")} emptyLabel={t("steps.f.overwrite.always")} options={[{ value: "never", label: t("steps.f.overwrite.never") }, { value: "newer", label: t("steps.f.overwrite.newer") }]} />
            <SelectField path={at("onUninstall")} label={t("steps.f.onUninstall")} emptyLabel={t("steps.f.onUninstall.remove")} options={[{ value: "keep", label: t("steps.f.onUninstall.keep") }]} />
          </Grid>
        </>
      )}
      {kind === "createFolder" && (
        <Grid>
          <TextField path={at("createFolder")} label={t("steps.f.createFolder")} required ltr refType="path" choices={choices} />
          <SelectField path={at("onUninstall")} label={t("steps.f.onUninstall")} emptyLabel={t("steps.f.onUninstall.remove")} options={[{ value: "keep", label: t("steps.f.onUninstall.keep") }]} />
        </Grid>
      )}
      {kind === "delete" && (
        <>
          <Grid>
            <TextField path={at("delete")} label={t("steps.f.delete")} hint={t("steps.f.deleteHint")} required ltr refType="path" choices={choices} />
          </Grid>
          <Grid>
            <TokenListField path={at("include")} label={t("steps.f.include")} hint={t("steps.f.includeHint")} placeholder="*.log" />
            <TokenListField path={at("exclude")} label={t("steps.f.exclude")} hint={t("steps.f.excludeHint")} />
          </Grid>
        </>
      )}
      {kind === "writeFile" && (
        <>
          <Grid>
            <TextField path={at("writeFile")} label={t("steps.f.writeFile")} required ltr refType="path" choices={choices} />
            <SelectField path={at("overwrite")} label={t("steps.f.overwrite")} emptyLabel={t("steps.f.overwrite.always")} options={[{ value: "never", label: t("steps.f.overwrite.never") }, { value: "newer", label: t("steps.f.overwrite.newer") }]} />
          </Grid>
          <TextField path={at("content")} label={t("steps.f.content")} multiline refType="text" required />
          <Grid>
            <SelectField path={at("onUninstall")} label={t("steps.f.onUninstall")} emptyLabel={t("steps.f.onUninstall.remove")} options={[{ value: "keep", label: t("steps.f.onUninstall.keep") }]} />
          </Grid>
        </>
      )}
      {kind === "run" && (
        <Grid>
          <TextField path={at("run")} label={t("steps.f.run")} hint={t("steps.f.runHint")} required ltr refType="file" />
          <TextField path={at("arguments")} label={t("steps.f.arguments")} ltr refType="any" />
        </Grid>
      )}
      {kind === "closeApp" && (
        <Grid>
          <TextField path={at("closeApp")} label={t("steps.f.closeApp")} hint={t("steps.f.closeAppHint")} required ltr refType="any" placeholder="Sample.exe" />
        </Grid>
      )}
      <fieldset className={styles.fieldset}>
        <legend className={styles.legend}>{t("steps.card.modes")}</legend>
        <div className={styles.checks}>
          {RUN_MODES.map((m) => (
            <Checkbox key={m} label={t(k(`steps.card.modes.${m}`))} checked={step.on.includes(m)} onChange={(_, d) => toggleMode(m, d.checked === true)} />
          ))}
        </div>
      </fieldset>
      <TextField path={at("status")} label={t("steps.card.status")} hint={t("steps.card.statusHint")} refType="text" />
      <WhenField path={at("when")} label={t("steps.card.only")} />
      <Hints hints={hints} onFix={fix} />
      <AdvancedBlock>
        <Grid>
          <TextField path={at("id")} label={t("steps.card.id")} hint={t("steps.card.idHint")} required ltr refType={null} />
          <SelectField path={at("onError")} label={t("steps.card.onError")} emptyLabel={t("steps.card.onError.fail")} options={[{ value: "continue", label: t("steps.card.onError.continue") }]} />
        </Grid>
        {kind === "writeFile" && (
          <Grid>
            <SelectField path={at("encoding")} label={t("steps.f.encoding")} emptyLabel="utf8" options={["utf8bom", "utf16", "ansi"].map((x) => ({ value: x, label: x }))} />
          </Grid>
        )}
        {kind === "run" && (
          <>
            <Grid>
              <TextField path={at("rollback")} label={t("steps.f.rollback")} hint={t("steps.f.rollbackHint")} ltr refType="file" />
              <TextField path={at("rollbackArguments")} label={t("steps.f.rollbackArguments")} ltr refType="any" />
            </Grid>
            <Checkbox
              label={t("steps.f.asUser")}
              checked={step.raw.asUser === true}
              onChange={(_, d) => store.setField([...path, "asUser"], d.checked === true ? true : "", { removeWhenEmpty: true })}
            />
          </>
        )}
      </AdvancedBlock>
    </div>
  );

  const remove = () => {
    store.edit(removeListItem(STEPS_PATH, step.index));
    props.announce(t("steps.card.announce.deleted", { name: title }));
    props.onRemoved();
  };
  const duplicate = () => {
    const used = [...ids.keys()];
    store.edit(duplicateListItem(STEPS_PATH, step.index, (copy) => (copy.id = uniqueStepId(String(step.id || kind || "step"), used))));
    props.announce(t("steps.card.announce.duplicated", { name: title }));
    props.onDuplicated(step.index + 1);
  };
  const move = (to: number | undefined) => {
    if (to === undefined) return;
    store.edit(moveListItem(STEPS_PATH, step.index, to));
    props.onMoved(to);
  };

  return (
    <ItemCard
      title={title}
      summary={hints.length > 0 ? t("steps.card.needs", { hint: t(k(hints[0]!.key), hints[0]!.params) }) : sentence}
      expanded={open}
      onExpandedChange={props.onOpenChange}
      actions={cardActions({ name: title, t, up: props.moveUp !== undefined ? () => move(props.moveUp) : undefined, down: props.moveDown !== undefined ? () => move(props.moveDown) : undefined, duplicate, remove })}
      moreLabel={t("item.moreActions", { name: title })}
    >
      {body}
    </ItemCard>
  );
}

// ------------------------------------------------------------------------- checks

export interface CheckCardProps extends CardBase {
  check: CheckItem;
  /** The list the check is in: `["checks"]`, or the `checks` of a field. */
  listPath: Path;
  scope: "top" | "field";
  /** The type of the field of a field level check. */
  fieldType?: PathField["type"];
  /** The field of a field level check, to say what is checked and to turn it into a general check. */
  subject?: { id: string; name: string; page: string; pageId: string };
  context: CheckContext;
  /** Screens and pages a top level check may wait for, with their names. */
  screenOptions: ReadonlyArray<{ value: string; label: string }>;
  /** `${asset:Name}` scripts of the project. */
  scripts: ReadonlyArray<{ name: string; insert: string; path: string }>;
  onOpenScripts?: () => void;
}

const BOOL_LABELS: Partial<Record<CheckKind, [string, string, string]>> = {
  folderExists: ["steps.c.exists", "steps.c.folder.yes", "steps.c.folder.no"],
  fileExists: ["steps.c.exists", "steps.c.file.yes", "steps.c.file.no"],
  empty: ["steps.c.exists", "steps.c.empty.yes", "steps.c.empty.no"],
};

/** The whole number of megabytes: a bad text is shown and not written, an empty one is left alone (the kind key must stay). */
function MegabytesField({ path, label, value }: { path: Path; label: string; value: unknown }) {
  const t = useT();
  const store = useStore();
  const external = typeof value === "number" ? String(value) : typeof value === "string" ? value : "";
  const [draft, setDraft] = useState(external);
  const [shown, setShown] = useState(external);
  if (shown !== external) {
    setShown(external);
    setDraft(external);
  }
  const valid = /^[1-9][0-9]{0,8}$/.test(draft.trim());
  const commit = () => {
    if (valid) store.setField([...path], Number(draft.trim()));
  };
  return (
    <Field label={label} validationState={draft.trim() !== "" && !valid ? "error" : "none"} validationMessage={draft.trim() !== "" && !valid ? t("steps.c.freeSpaceBad") : undefined}>
      <Input
        value={draft}
        inputMode="numeric"
        dir="ltr"
        onChange={(_, d) => setDraft(d.value)}
        onBlur={commit}
        onKeyDown={(e) => {
          if (e.key === "Enter") commit();
        }}
      />
    </Field>
  );
}

/** One check: the sentence when closed, the controls of its kind when open. */
export function CheckCard(props: CheckCardProps) {
  const { check, listPath, scope, context, open, fields, seed, scripts } = props;
  const t = useT();
  const store = useStore();
  const styles = useStyles();
  const path: Path = [...listPath, check.index];
  const at = (key: string): Path => [...path, key];
  const kind = check.kind;
  const hints = checkHints(check, scope, context);
  const subject = scope === "field" ? props.subject : undefined;
  const isFolder = props.fieldType === "path";
  // A general check whose value is exactly a folder field ("[TOOLKIT_PATH]") tests that folder too.
  const topValue = scope === "top" ? check.value.trim() : "";
  const folderOfValue = fields.find((f) => f.type === "path" && `[${f.id}]` === topValue);
  const folderName = subject && isFolder ? subject.name : folderOfValue ? folderOfValue.label || folderOfValue.id : undefined;
  const title = kind && BOOL_LABELS[kind] && check.kindValue === false ? t(k(`steps.check.${kind}.no`)) : kindTitle("check", kind, t);
  const sentence = checkSummary(check, scope, fields, t, subject ? t(isFolder ? "steps.subject.folderIn" : "steps.subject.answerIn", { name: subject.name }) : undefined);
  const choices = folderChoices(fields, t);
  const scriptChoices = scripts.length > 0 ? [{ id: "steps-scripts", title: t("steps.c.script"), items: scripts.map((s) => ({ name: s.name, insert: s.insert, kind: "choice", type: "file", mode: "replace" as const, description: s.path, value: null })) }] : [];

  const changeKind = (next: CheckKind) => {
    if (next === kind) return;
    store.edit(replaceListItem(listPath, check.index, withCheckKind(check.raw, next, scope, seed)));
  };
  const boolLabels = kind ? BOOL_LABELS[kind] : undefined;

  const detach = () => {
    if (!subject) return;
    store.edit(detachCheck(listPath, check.index, subject.id, subject.pageId));
    props.announce(t("steps.c.detached"));
    props.onRemoved();
  };

  const body = (
    <div className={styles.body}>
      {subject && (
        <div className={styles.subject}>
          <span className={styles.subjectLabel}>{t("steps.c.subject")}</span>
          <p className={styles.subjectValue}>
            {t(isFolder ? "steps.c.subject.folder" : "steps.c.subject.answer", { name: subject.name, page: subject.page })} <code dir="ltr">[{subject.id}]</code>
          </p>
          <p className={styles.note}>{t("steps.c.subjectHint")}</p>
          <Button size="small" onClick={detach}>
            {t("steps.c.detach")}
          </Button>
        </div>
      )}
      {folderName !== undefined && kind === "fileExists" && (
        <div className={styles.subject}>
          <p className={styles.note}>{t("steps.c.fileInFolderHint", { name: folderName })}</p>
          <Button size="small" onClick={() => changeKind("contains")}>
            {t("steps.c.fileInFolder")}
          </Button>
        </div>
      )}
      <ChoiceField label={t("steps.card.checkKind")} value={kind ?? ""} onChange={(v) => changeKind(v as CheckKind)} options={[...(kind ? [] : [{ value: "", label: t("steps.kind.none") }]), ...CHECK_KINDS.map((x) => ({ value: x, label: t(k(`steps.check.${x}`)) }))]} />
      {scope === "top" && (
        <Grid>
          <TextField path={at("value")} label={t("steps.c.value")} hint={t("steps.c.valueHint")} required ltr refType="path" choices={choices} />
          <SelectField path={at("on")} label={t("steps.c.on")} emptyLabel={t("experience.page.ready")} options={props.screenOptions.filter((o) => o.value !== "ready")} />
        </Grid>
      )}
      {boolLabels && kind && (
        <ChoiceField
          label={t(k(boolLabels[0]))}
          value={check.kindValue === false ? "no" : "yes"}
          onChange={(v) => store.setField(at(kind), v === "yes")}
          options={[
            { value: "yes", label: t(k(boolLabels[1])) },
            { value: "no", label: t(k(boolLabels[2])) },
          ]}
        />
      )}
      {(kind === "contains" || kind === "notContains") && <TokenListField path={at(kind)} label={t("steps.c.list")} hint={t("steps.c.listHint")} placeholder={"bin\\Tool.exe"} required normalize={relativeEntry} />}
      {kind === "freeSpaceMb" && <MegabytesField path={at("freeSpaceMb")} label={t("steps.c.freeSpace")} value={check.kindValue} />}
      {kind === "matches" && <TextField path={at("matches")} label={t("steps.c.pattern")} required ltr refType={null} placeholder="^[A-Z]{3}-[0-9]+$" />}
      {(kind === "equals" || kind === "notEquals") && <TextField path={at(kind)} label={t("steps.c.text")} hint={t("steps.c.textHint")} required refType="any" />}
      {kind === "script" && (
        <>
          <Grid>
            <TextField path={at("script")} label={t("steps.c.script")} hint={t("steps.c.scriptHint")} required ltr refType="file" choices={scriptChoices} choicesOnly />
            <TextField path={at("arguments")} label={t("steps.f.arguments")} ltr refType="any" />
          </Grid>
          {scripts.length === 0 && (
            <p className={styles.note}>
              {t("steps.c.scriptNone")}{" "}
              {props.onOpenScripts && (
                <Button size="small" appearance="transparent" onClick={props.onOpenScripts}>
                  {t("steps.c.scriptGo", { page: t("nav.values") })}
                </Button>
              )}
            </p>
          )}
        </>
      )}
      <TextField path={at("message")} label={t("steps.c.message")} hint={t("steps.c.messageHint")} required refType="text" />
      <SelectField
        path={at("severity")}
        label={t("steps.c.severity")}
        hint={t("steps.c.severityHint")}
        emptyLabel={t("steps.c.severity.error")}
        options={[{ value: "warning", label: t("steps.c.severity.warning") }]}
      />
      <Hints hints={hints} />
      <AdvancedBlock>
        <WhenField path={at("when")} label={t("steps.card.checkOnly")} />
        <Grid>
          <TextField path={at("id")} label={t("steps.card.checkId")} hint={t("steps.card.idHint")} ltr refType={null} />
        </Grid>
        <p className={styles.note}>{t("steps.c.alsoStart")}</p>
      </AdvancedBlock>
    </div>
  );

  const remove = () => {
    store.edit(removeListItem(listPath, check.index));
    props.announce(t("steps.card.announce.deleted", { name: title }));
    props.onRemoved();
  };
  const duplicate = () => {
    store.edit(
      duplicateListItem(listPath, check.index, (copy) => {
        delete copy.id;
      }),
    );
    props.announce(t("steps.card.announce.duplicated", { name: title }));
    props.onDuplicated(check.index + 1);
  };
  const move = (to: number | undefined) => {
    if (to === undefined) return;
    store.edit(moveListItem(listPath, check.index, to));
    props.onMoved(to);
  };

  return (
    <ItemCard
      title={title}
      summary={hints.length > 0 ? t("steps.card.needs", { hint: t(k(hints[0]!.key), hints[0]!.params) }) : sentence}
      expanded={open}
      onExpandedChange={props.onOpenChange}
      actions={cardActions({ name: title, t, up: props.moveUp !== undefined ? () => move(props.moveUp) : undefined, down: props.moveDown !== undefined ? () => move(props.moveDown) : undefined, duplicate, remove })}
      moreLabel={t("item.moreActions", { name: title })}
    >
      {body}
    </ItemCard>
  );
}
