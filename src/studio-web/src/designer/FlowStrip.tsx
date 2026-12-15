import { DndContext, PointerSensor, closestCenter, useSensor, useSensors, type DragEndEvent } from "@dnd-kit/core";
import { SortableContext, horizontalListSortingStrategy, useSortable } from "@dnd-kit/sortable";
import { Button, Tooltip, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { Add16Regular, ChevronLeft16Regular, ChevronRight12Regular, ChevronRight16Regular, EyeOff16Regular, LockClosed16Regular } from "@fluentui/react-icons";
import { useEffect, useRef, useState, type KeyboardEvent, type ReactNode } from "react";
import { useT } from "../state/context";

/** One step of the flow strip. */
export interface Step {
  /** `welcome`, `custom:<index>`, `features`... */
  key: string;
  label: string;
  group: "install" | "other";
  /** What the tooltip says (status, condition, why it is locked). */
  tip: string;
  /** Index in `pages:` for a custom page. */
  page?: number;
  /** Skipped on purpose (`hidden: true`). */
  hidden?: boolean;
  /** Cannot be skipped; the tooltip says why. */
  locked?: boolean;
  /** Shown but edited elsewhere (the features screen). */
  external?: boolean;
}

const useStyles = makeStyles({
  wrap: { position: "relative", display: "flex", flexDirection: "column", gap: "8px", minWidth: 0, flexShrink: 0 },
  stripWrap: { position: "relative", minWidth: 0 },
  // One line that scrolls sideways; the fades and the arrows at its ends tell that there is more.
  strip: {
    display: "flex",
    flexWrap: "nowrap",
    alignItems: "center",
    columnGap: "4px",
    overflowX: "auto",
    overflowY: "hidden",
    scrollbarWidth: "thin",
    paddingBlockEnd: "4px",
    borderBlockEndWidth: "1px",
    borderBlockEndStyle: "solid",
    borderBlockEndColor: tokens.colorNeutralStroke2,
  },
  edge: { position: "absolute", top: 0, bottom: "5px", width: "40px", display: "flex", alignItems: "center", pointerEvents: "none", zIndex: 2 },
  edgeStart: { insetInlineStart: 0, justifyContent: "flex-start" },
  edgeEnd: { insetInlineEnd: 0, justifyContent: "flex-end" },
  edgeButton: { pointerEvents: "auto", minWidth: "24px", width: "24px", height: "28px", padding: 0, backgroundColor: tokens.colorNeutralBackground1, boxShadow: tokens.shadow4 },
  group: { display: "flex", alignItems: "center", gap: "2px", flexShrink: 0 },
  other: { marginInlineStart: "16px", paddingInlineStart: "16px", borderInlineStartWidth: "1px", borderInlineStartStyle: "solid", borderInlineStartColor: tokens.colorNeutralStroke2 },
  groupLabel: { fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground3, marginInlineEnd: "8px", whiteSpace: "nowrap" },
  step: {
    position: "relative",
    display: "inline-flex",
    alignItems: "center",
    gap: "4px",
    height: "32px",
    paddingInline: "10px",
    border: "none",
    borderRadius: "4px",
    backgroundColor: "transparent",
    color: tokens.colorNeutralForeground1,
    font: "inherit",
    fontSize: "13px",
    whiteSpace: "nowrap",
    cursor: "pointer",
    touchAction: "none",
    ":hover": { backgroundColor: tokens.colorSubtleBackgroundHover },
    ":focus-visible": { outline: `2px solid ${tokens.colorStrokeFocus2}`, outlineOffset: "-2px" },
    "::after": { content: '""', position: "absolute", insetInline: "8px", insetBlockEnd: "-1px", height: "2px", backgroundColor: "transparent" },
  },
  stepSelected: { fontWeight: 600, "::after": { backgroundColor: tokens.colorBrandForeground1 } },
  stepMuted: { color: tokens.colorNeutralForeground3 },
  stepQuiet: { color: tokens.colorNeutralForeground2 },
  stepDragging: { backgroundColor: tokens.colorNeutralBackground1Hover, zIndex: 2 },
  icon: { color: tokens.colorNeutralForeground3, display: "inline-flex" },
  sep: { color: tokens.colorNeutralForeground4, display: "inline-flex", flexShrink: 0 },
  rename: { height: "26px", width: "140px", paddingInline: "6px", font: "inherit", fontSize: "13px", color: tokens.colorNeutralForeground1, backgroundColor: tokens.colorNeutralBackground1, border: `1px solid ${tokens.colorBrandStroke1}`, borderRadius: "4px" },
  add: { flexShrink: 0, alignSelf: "center" },
  // The message floats over the content under the strip: it never pushes the canvas down.
  toast: {
    position: "absolute",
    insetBlockStart: "100%",
    insetInlineStart: 0,
    zIndex: 20,
    display: "flex",
    alignItems: "center",
    gap: "8px",
    paddingInline: "12px",
    paddingBlock: "4px",
    fontSize: "13px",
    color: tokens.colorNeutralForeground1,
    backgroundColor: tokens.colorNeutralBackground1,
    border: `1px solid ${tokens.colorNeutralStroke1}`,
    borderRadius: "4px",
    boxShadow: tokens.shadow8,
  },
});

export interface FlowStripProps {
  steps: Step[];
  selected: string;
  onSelect(key: string): void;
  onAdd(): void;
  onMove(from: number, to: number): void;
  onRename(page: number, title: string): void;
  onDelete(page: number): void;
  /** Shown after a deletion, with the way back. */
  toast?: { message: string; onUndo(): void } | undefined;
  onDismissToast(): void;
}

/** The installer's screens in order, grouped by what the user is doing. Custom pages are added, renamed, reordered and deleted here. */
export function FlowStrip(props: FlowStripProps) {
  const t = useT();
  const styles = useStyles();
  const { steps, selected } = props;
  const rootRef = useRef<HTMLDivElement>(null);
  const scrollRef = useRef<HTMLDivElement>(null);
  const [more, setMore] = useState({ start: false, end: false });
  const [renaming, setRenaming] = useState<string | null>(null);
  const sensors = useSensors(useSensor(PointerSensor, { activationConstraint: { distance: 4 } }));
  const rtl = typeof document !== "undefined" && document.documentElement.dir === "rtl";
  const customKeys = steps.filter((s) => s.page !== undefined).map((s) => s.key);

  // Which ends of the strip have more screens behind them.
  useEffect(() => {
    const el = scrollRef.current;
    if (!el) return;
    const apply = () => {
      const pos = Math.abs(el.scrollLeft);
      const next = { start: pos > 1, end: pos + el.clientWidth < el.scrollWidth - 1 };
      setMore((old) => (old.start === next.start && old.end === next.end ? old : next));
    };
    apply();
    el.addEventListener("scroll", apply, { passive: true });
    const ro = typeof ResizeObserver === "undefined" ? undefined : new ResizeObserver(apply);
    ro?.observe(el);
    return () => {
      el.removeEventListener("scroll", apply);
      ro?.disconnect();
    };
  }, [steps.length]);
  // The selected screen scrolls into view.
  useEffect(() => {
    scrollRef.current?.querySelector<HTMLElement>(`[data-step="${CSS.escape(selected)}"]`)?.scrollIntoView?.({ block: "nearest", inline: "nearest" });
  }, [selected]);
  const scrollStep = (forward: boolean) => scrollRef.current?.scrollBy?.({ left: (forward ? 1 : -1) * (rtl ? -1 : 1) * 240, behavior: "smooth" });

  const focusStep = (key: string) => requestAnimationFrame(() => rootRef.current?.querySelector<HTMLElement>(`[data-step="${CSS.escape(key)}"]`)?.focus());
  const go = (key: string) => {
    props.onSelect(key);
    focusStep(key);
  };
  const onKeyDown = (e: KeyboardEvent<HTMLElement>, step: Step) => {
    if (renaming) return;
    const at = steps.findIndex((s) => s.key === step.key);
    const forward = rtl ? "ArrowLeft" : "ArrowRight";
    const back = rtl ? "ArrowRight" : "ArrowLeft";
    if (e.altKey && step.page !== undefined && (e.key === "ArrowLeft" || e.key === "ArrowRight")) {
      // Alt+arrow moves a custom page; the arrow that points away from the start of the line moves it later.
      e.preventDefault();
      const to = step.page + (e.key === forward ? 1 : -1);
      if (to >= 0 && to < customKeys.length) {
        props.onMove(step.page, to);
        focusStep(`custom:${to}`);
      }
      return;
    }
    if (e.key === forward || e.key === back) {
      e.preventDefault();
      const next = steps[at + (e.key === forward ? 1 : -1)];
      if (next) go(next.key);
    } else if (e.key === "Home" || e.key === "End") {
      e.preventDefault();
      go(steps[e.key === "Home" ? 0 : steps.length - 1]!.key);
    } else if (e.key === "F2" && step.page !== undefined) {
      e.preventDefault();
      setRenaming(step.key);
    } else if (e.key === "Delete" && step.page !== undefined) {
      e.preventDefault();
      props.onDelete(step.page);
    }
  };

  const onDragEnd = (e: DragEndEvent) => {
    const a = String(e.active.id);
    const o = e.over ? String(e.over.id) : undefined;
    if (!o || a === o) return;
    const from = Number(a.slice("custom:".length));
    const to = Number(o.slice("custom:".length));
    props.onMove(from, to);
    focusStep(`custom:${to}`);
  };

  const renderStep = (step: Step, quiet: boolean): ReactNode => {
    const sel = step.key === selected;
    const common = { step, sel, quiet, styles };
    if (renaming === step.key && step.page !== undefined) {
      return (
        <RenameBox
          key={step.key}
          initial={step.label}
          className={styles.rename}
          label={t("designer.flow.renameLabel")}
          onDone={(value) => {
            setRenaming(null);
            if (value !== null && value.trim() !== "" && value !== step.label) props.onRename(step.page!, value.trim());
            focusStep(step.key);
          }}
        />
      );
    }
    return step.page !== undefined ? (
      <SortableStep key={step.key} {...common} onClick={() => go(step.key)} onDoubleClick={() => setRenaming(step.key)} onKeyDown={(e) => onKeyDown(e, step)} />
    ) : (
      <StepButton key={step.key} {...common} onClick={() => go(step.key)} onKeyDown={(e) => onKeyDown(e, step)} />
    );
  };

  const install = steps.filter((s) => s.group === "install");
  const other = steps.filter((s) => s.group === "other");
  // The "+ Screen" button stands where a new page lands: after the last custom page, or after the folder screen.
  const lastBefore = [...install].reverse().find((s) => s.page !== undefined || s.key === "folder" || s.key === "features")?.key;

  return (
    <div className={styles.wrap} ref={rootRef}>
      <DndContext sensors={sensors} collisionDetection={closestCenter} onDragEnd={onDragEnd}>
        <SortableContext items={customKeys} strategy={horizontalListSortingStrategy}>
          <div className={styles.stripWrap}>
          {more.start && (
            <div className={mergeClasses(styles.edge, styles.edgeStart)} style={{ backgroundImage: `linear-gradient(to ${rtl ? "left" : "right"}, ${tokens.colorNeutralBackground1}, transparent)` }}>
              <Tooltip content={t("designer.flow.scrollStart")} relationship="label">
                <Button className={styles.edgeButton} size="small" appearance="subtle" icon={rtl ? <ChevronRight16Regular /> : <ChevronLeft16Regular />} aria-label={t("designer.flow.scrollStart")} onClick={() => scrollStep(false)} data-flow-scroll="start" />
              </Tooltip>
            </div>
          )}
          {more.end && (
            <div className={mergeClasses(styles.edge, styles.edgeEnd)} style={{ backgroundImage: `linear-gradient(to ${rtl ? "right" : "left"}, ${tokens.colorNeutralBackground1}, transparent)` }}>
              <Tooltip content={t("designer.flow.scrollEnd")} relationship="label">
                <Button className={styles.edgeButton} size="small" appearance="subtle" icon={rtl ? <ChevronLeft16Regular /> : <ChevronRight16Regular />} aria-label={t("designer.flow.scrollEnd")} onClick={() => scrollStep(true)} data-flow-scroll="end" />
              </Tooltip>
            </div>
          )}
          <div className={styles.strip} ref={scrollRef} role="toolbar" aria-label={t("designer.flow")} aria-orientation="horizontal">
            <div className={styles.group} role="group" aria-label={t("designer.flow.install")}>
              <span className={styles.groupLabel} aria-hidden="true">
                {t("designer.flow.install")}
              </span>
              {install.map((s, i) => (
                <FlowItem key={s.key} last={i === install.length - 1}>
                  {renderStep(s, false)}
                  {s.key === lastBefore && (
                    <Tooltip content={t("designer.flow.addTip")} relationship="description">
                      <Button className={styles.add} size="small" appearance="subtle" icon={<Add16Regular />} onClick={props.onAdd}>
                        {t("designer.flow.add")}
                      </Button>
                    </Tooltip>
                  )}
                </FlowItem>
              ))}
            </div>
            <div className={mergeClasses(styles.group, styles.other)} role="group" aria-label={t("designer.flow.other")}>
              <span className={styles.groupLabel} aria-hidden="true">
                {t("designer.flow.other")}
              </span>
              {other.map((s) => renderStep(s, true))}
            </div>
          </div>
          </div>
        </SortableContext>
      </DndContext>
      {props.toast && (
        <div className={styles.toast} role="status">
          <span>{props.toast.message}</span>
          <Button size="small" appearance="subtle" onClick={() => props.toast!.onUndo()}>
            {t("designer.flow.undo")}
          </Button>
          <Button size="small" appearance="subtle" onClick={props.onDismissToast}>
            {t("designer.flow.dismiss")}
          </Button>
        </div>
      )}
    </div>
  );
}

function FlowItem({ children, last }: { children: ReactNode; last: boolean }) {
  const styles = useStyles();
  return (
    <>
      {children}
      {!last && (
        <span className={styles.sep} aria-hidden="true">
          <ChevronRight12Regular className="mirror" />
        </span>
      )}
    </>
  );
}

interface StepProps {
  step: Step;
  sel: boolean;
  quiet: boolean;
  styles: ReturnType<typeof useStyles>;
  onClick(): void;
  onKeyDown(e: KeyboardEvent<HTMLElement>): void;
}

function StepBody({ step, styles }: Pick<StepProps, "step" | "styles">) {
  return (
    <>
      {step.label}
      {step.hidden && (
        <span className={styles.icon} aria-hidden="true">
          <EyeOff16Regular />
        </span>
      )}
      {step.locked && (
        <span className={styles.icon} aria-hidden="true">
          <LockClosed16Regular />
        </span>
      )}
    </>
  );
}

function StepButton({ step, sel, quiet, styles, onClick, onKeyDown }: StepProps) {
  return (
    <Tooltip content={step.tip} relationship="description">
      <button
        type="button"
        className={mergeClasses(styles.step, sel && styles.stepSelected, (step.hidden || step.external) && styles.stepMuted, quiet && !sel && styles.stepQuiet)}
        aria-current={sel ? "step" : undefined}
        tabIndex={sel ? 0 : -1}
        data-step={step.key}
        onClick={onClick}
        onKeyDown={onKeyDown}
      >
        <StepBody step={step} styles={styles} />
      </button>
    </Tooltip>
  );
}

function SortableStep(props: StepProps & { onDoubleClick(): void }) {
  const { step, sel, quiet, styles, onClick, onKeyDown, onDoubleClick } = props;
  const { setNodeRef, listeners, transform, transition, isDragging } = useSortable({ id: step.key });
  const move: React.CSSProperties = { transform: transform ? `translate3d(${transform.x}px, ${transform.y}px, 0)` : undefined, transition };
  return (
    <Tooltip content={step.tip} relationship="description">
      <button
        ref={setNodeRef}
        type="button"
        style={move}
        className={mergeClasses(styles.step, sel && styles.stepSelected, quiet && !sel && styles.stepQuiet, isDragging && styles.stepDragging)}
        aria-current={sel ? "step" : undefined}
        tabIndex={sel ? 0 : -1}
        data-step={step.key}
        onPointerDown={listeners?.onPointerDown as React.PointerEventHandler<HTMLButtonElement> | undefined}
        onClick={onClick}
        onDoubleClick={onDoubleClick}
        onKeyDown={onKeyDown}
      >
        <StepBody step={step} styles={styles} />
      </button>
    </Tooltip>
  );
}

function RenameBox({ initial, className, label, onDone }: { initial: string; className: string; label: string; onDone(value: string | null): void }) {
  const ref = useRef<HTMLInputElement>(null);
  const [value, setValue] = useState(initial);
  const done = useRef(false);
  useEffect(() => {
    ref.current?.focus();
    ref.current?.select();
  }, []);
  const finish = (commit: boolean) => {
    if (done.current) return;
    done.current = true;
    onDone(commit ? value : null);
  };
  return (
    <input
      ref={ref}
      className={className}
      value={value}
      aria-label={label}
      onChange={(e) => setValue(e.target.value)}
      onKeyDown={(e) => {
        e.stopPropagation();
        if (e.key === "Enter") finish(true);
        else if (e.key === "Escape") finish(false);
      }}
      onBlur={() => finish(true)}
    />
  );
}
