// The install-time lane of the flow board: ONE wide node under the Progress card with what setup does while it installs.
// Columns run in the order they happen (before the files, the files, after the files, the end), then, apart, what runs when the product is removed.
// A step opens on the Install steps page, a script on the Scripts page; a step is moved between columns by dragging or with its Move to menu.
import { Button, Menu, MenuItem, MenuList, MenuPopover, MenuTrigger, Tooltip, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import {
  Add16Regular,
  ArrowMoveRegular,
  CodeText20Regular,
  Copy20Regular,
  Delete20Regular,
  DismissCircle20Regular,
  DocumentEdit20Regular,
  FolderAdd20Regular,
  FolderArrowRight20Regular,
  Play20Regular,
} from "@fluentui/react-icons";
import { Handle, Position, type Node, type NodeProps } from "@xyflow/react";
import { useMemo, useState, type ReactNode } from "react";
import type { StringKey } from "../../i18n";
import { WORK_STAGES, type WorkItem, type WorkStage } from "../../screens/experience/board";
import { moveToLane } from "../../screens/steps/edits";
import { readPageFields, stepModeNote, type StepKind } from "../../screens/steps/model";
import { kindTitle, sentence, stepSummary } from "../../screens/steps/summary";
import { useStore, useT } from "../../state/context";
import { space, typeScale } from "../../theme/tokens";
import { useBoard, type WorkLaneData } from "./types";

export type WorkNode = Node<WorkLaneData, "work">;

const k = (key: string): StringKey => key as StringKey;
/** The columns a step can be moved to (never the fixed "files" card). */
const MOVABLE = WORK_STAGES.filter((s) => s !== "files");
const ICONS: Record<StepKind | "script", ReactNode> = {
  copy: <Copy20Regular />,
  createFolder: <FolderAdd20Regular />,
  delete: <Delete20Regular />,
  writeFile: <DocumentEdit20Regular />,
  run: <Play20Regular />,
  closeApp: <DismissCircle20Regular />,
  script: <CodeText20Regular />,
};
const PHASE_LABEL: Record<string, StringKey> = { install: "scripts.whenInstall", upgrade: "scripts.whenUpgrade", uninstall: "scripts.whenUninstall", repair: "scripts.whenRepair" };

const useStyles = makeStyles({
  root: {
    width: "1100px",
    display: "flex",
    flexDirection: "column",
    gap: space.s3,
    padding: space.s4,
    boxSizing: "border-box",
    backgroundColor: tokens.colorNeutralBackground1,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusXLarge,
    boxShadow: tokens.shadow4,
  },
  head: { display: "flex", flexDirection: "column", gap: space.s1 },
  title: { margin: 0, ...typeScale.subtitle },
  sub: { margin: 0, ...typeScale.caption, color: tokens.colorNeutralForeground2 },
  columns: { display: "flex", alignItems: "stretch", gap: space.s3 },
  group: { display: "flex", flex: "4 1 0", minWidth: 0, gap: space.s3 },
  column: {
    flex: "1 1 0",
    minWidth: 0,
    display: "flex",
    flexDirection: "column",
    gap: space.s2,
    padding: space.s2,
    backgroundColor: tokens.colorNeutralBackground2,
    border: `1px solid ${tokens.colorTransparentStroke}`,
    borderRadius: tokens.borderRadiusLarge,
  },
  removed: { flex: "1 1 0", borderInlineStartWidth: "2px", borderInlineStartStyle: "dashed", borderInlineStartColor: tokens.colorNeutralStroke1, paddingInlineStart: space.s3 },
  over: { borderTopColor: tokens.colorBrandStroke1, borderBottomColor: tokens.colorBrandStroke1, borderInlineColor: tokens.colorBrandStroke1, backgroundColor: tokens.colorBrandBackground2 },
  colHead: { display: "flex", alignItems: "center", justifyContent: "space-between", gap: space.s1, minHeight: "28px" },
  colTitle: { margin: 0, ...typeScale.bodyStrong, minWidth: 0 },
  list: { listStyleType: "none", margin: 0, padding: 0, display: "flex", flexDirection: "column", gap: space.s2 },
  hint: { margin: 0, ...typeScale.caption, color: tokens.colorNeutralForeground2 },
  fixed: { display: "flex", flexDirection: "column", gap: space.s1, padding: space.s2, color: tokens.colorNeutralForeground2, ...typeScale.caption },
  fixedIcon: { color: tokens.colorBrandForeground2 },
  item: {
    display: "flex",
    flexDirection: "column",
    gap: space.s1,
    backgroundColor: tokens.colorNeutralBackground1,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusMedium,
    boxShadow: tokens.shadow2,
    ":hover": { borderTopColor: tokens.colorNeutralStroke1Hover, borderBottomColor: tokens.colorNeutralStroke1Hover, borderInlineColor: tokens.colorNeutralStroke1Hover },
  },
  step: { cursor: "grab" },
  dim: { opacity: 0.6, ":hover": { opacity: 1 }, ":focus-within": { opacity: 1 } },
  row: { display: "flex", alignItems: "center", gap: space.s1 },
  open: {
    flex: "1 1 0",
    minWidth: 0,
    display: "flex",
    alignItems: "center",
    gap: space.s2,
    padding: space.s2,
    textAlign: "start",
    background: "none",
    border: "none",
    color: "inherit",
    cursor: "pointer",
    borderRadius: tokens.borderRadiusMedium,
    ":focus-visible": { outline: `2px solid ${tokens.colorStrokeFocus2}` },
  },
  icon: { display: "inline-flex", flexShrink: 0, color: tokens.colorBrandForeground2 },
  texts: { display: "flex", flexDirection: "column", minWidth: 0 },
  kind: { ...typeScale.caption, color: tokens.colorNeutralForeground3 },
  text: { ...typeScale.body, overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" },
  note: { margin: 0, paddingInline: space.s2, paddingBlockEnd: space.s2, ...typeScale.caption, color: tokens.colorNeutralForeground2 },
});

/** One step or script as a compact row: icon, kind, the sentence (cut with a tooltip), a dimmed note when it does not run in this view, and the Move to menu of a step. */
function WorkRow({ item, view, fields, onDragStart }: { item: WorkItem; view: WorkLaneData["view"]; fields: ReturnType<typeof readPageFields>; onDragStart: (index: number) => void }) {
  const styles = useStyles();
  const t = useT();
  const store = useStore();
  const { edit, notify } = useBoard();
  const step = item.step;
  const isStep = item.kind === "step" && step !== undefined;
  const kind = isStep ? step.kind : undefined;
  const text = isStep ? sentence(stepSummary(step, fields, t)) : item.run ? t("board.work.runs", { file: item.run }) : t("board.work.runsScript");
  const title = isStep ? kindTitle("step", kind, t) : t("board.work.script");
  const phases = (item.phases ?? []).map((p) => t(PHASE_LABEL[p] ?? "scripts.whenInstall")).join(", ");
  const note = !item.runs ? (isStep ? (stepModeNote(step, view).note ? t(k(`steps.mode.note.${stepModeNote(step, view).note}`)) : t("steps.mode.note.notNow")) : t("steps.mode.note.notNow")) : undefined;
  const go = () => (isStep ? store.navigatePage("steps", ["steps", item.index]) : store.navigatePage("scripts", ["scripts", item.index]));
  const moveTo = (lane: WorkStage) => {
    edit(moveToLane(item.index, lane as "uninstall"));
    notify(t("steps.card.announce.lane", { lane: t(k(lane === "uninstall" ? "board.work.removed" : `steps.lane.${lane}.title`)) }));
  };
  const tip = isStep ? text : `${text}. ${phases}. ${t("board.work.scriptFixed")}`;
  return (
    <li
      className={mergeClasses(styles.item, isStep && styles.step, !item.runs && styles.dim)}
      data-work={`${item.kind}:${item.index}`}
      data-dimmed={item.runs ? undefined : ""}
      draggable={isStep}
      onDragStart={isStep ? (e) => (e.dataTransfer.setData("text/plain", String(item.index)), onDragStart(item.index)) : undefined}
    >
      <div className={styles.row}>
        <Tooltip content={tip} relationship="description" withArrow>
          <button type="button" className={mergeClasses(styles.open, "nodrag", "nowheel")} aria-label={t("board.work.open", { name: text })} onClick={go}>
            <span className={styles.icon} aria-hidden="true">
              {ICONS[isStep && kind ? kind : "script"]}
            </span>
            <span className={styles.texts}>
              <span className={styles.kind}>{title}</span>
              <span className={styles.text}>{text}</span>
            </span>
          </button>
        </Tooltip>
        {isStep && (
          <Menu>
            <MenuTrigger disableButtonEnhancement>
              <Button className="nodrag nowheel" appearance="subtle" size="small" icon={<ArrowMoveRegular />} aria-label={t("board.work.moveFor", { name: text })} title={t("board.work.moveTo")} />
            </MenuTrigger>
            <MenuPopover>
              <MenuList>
                {MOVABLE.filter((s) => s !== item.stage).map((s) => (
                  <MenuItem key={s} onClick={() => moveTo(s)}>
                    {t(k(s === "uninstall" ? "board.work.removed" : `steps.lane.${s}.title`))}
                  </MenuItem>
                ))}
              </MenuList>
            </MenuPopover>
          </Menu>
        )}
      </div>
      {note && <p className={styles.note}>{note}</p>}
    </li>
  );
}

/** The node of the board: the columns of what setup does while it installs. */
export function WorkLane({ data }: NodeProps<WorkNode>) {
  const styles = useStyles();
  const t = useT();
  const store = useStore();
  const { raw, edit, notify } = useBoard();
  const fields = useMemo(() => readPageFields(raw), [raw]);
  const [dragged, setDragged] = useState<number | undefined>();
  const [over, setOver] = useState<WorkStage | undefined>();
  const stepOf = (index: number) => data.work.beforeFiles.concat(data.work.afterFiles, data.work.end, data.work.uninstall).find((w) => w.kind === "step" && w.index === index);

  const column = (stage: WorkStage) => {
    const items = data.work[stage];
    const title = t(k(stage === "uninstall" ? "board.work.removed" : `steps.lane.${stage}.title`));
    const droppable = stage !== "files";
    const drop = () => {
      const from = dragged === undefined ? undefined : stepOf(dragged);
      setDragged(undefined);
      setOver(undefined);
      if (!from || from.stage === stage) return;
      edit(moveToLane(from.index, stage as "uninstall"));
      notify(t("steps.card.announce.lane", { lane: title }));
    };
    return (
      <section
        key={stage}
        className={mergeClasses(styles.column, stage === "uninstall" && styles.removed, over === stage && styles.over)}
        data-stage={stage}
        aria-labelledby={`work-${stage}`}
        onDragOver={droppable && dragged !== undefined ? (e) => (e.preventDefault(), setOver(stage)) : undefined}
        onDragLeave={droppable ? () => setOver((o) => (o === stage ? undefined : o)) : undefined}
        onDrop={droppable ? (e) => (e.preventDefault(), drop()) : undefined}
      >
        <div className={styles.colHead}>
          <h4 id={`work-${stage}`} className={styles.colTitle}>
            {title}
          </h4>
          {droppable && (
            <Button className="nodrag nowheel" appearance="subtle" size="small" icon={<Add16Regular />} aria-label={t("board.work.addTo", { lane: title })} title={t("board.work.add")} onClick={() => store.navigatePage("steps")} />
          )}
        </div>
        {stage === "files" ? (
          <div className={styles.fixed}>
            <FolderArrowRight20Regular className={styles.fixedIcon} aria-hidden="true" />
            <span>{t("board.work.filesAuto")}</span>
          </div>
        ) : items.length === 0 ? (
          <p className={styles.hint}>{t("board.work.empty")}</p>
        ) : (
          <ul className={styles.list}>
            {items.map((w) => (
              <WorkRow key={`${w.kind}:${w.index}`} item={w} view={data.view} fields={fields} onDragStart={setDragged} />
            ))}
          </ul>
        )}
      </section>
    );
  };

  return (
    <div className={styles.root} onDragEnd={() => (setDragged(undefined), setOver(undefined))}>
      <Handle type="target" id="in" position={Position.Top} />
      <div className={styles.head}>
        <h3 className={styles.title}>{t("board.work.title")}</h3>
        <p className={styles.sub}>{t("board.work.sub")}</p>
      </div>
      <div className={styles.columns}>
        <div className={styles.group}>{(["beforeFiles", "files", "afterFiles", "end"] as const).map(column)}</div>
        {column("uninstall")}
      </div>
    </div>
  );
}
