import { DndContext, PointerSensor, closestCenter, useSensor, useSensors, type DragEndEvent } from "@dnd-kit/core";
import { SortableContext, horizontalListSortingStrategy, useSortable } from "@dnd-kit/sortable";
import { Button, Checkbox, Popover, PopoverSurface, PopoverTrigger, Tooltip, ToggleButton, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import { Add16Regular, Flow16Regular, ChevronLeft16Regular, ChevronRight12Regular, ChevronRight16Regular, EyeOff16Regular, LockClosed16Regular } from "@fluentui/react-icons";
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
  /** The screen is not part of the flow being previewed: it is drawn dimmed, with this short badge ("Upgrade only"). */
  off?: string;
}

/** A screen the "Simplify the upgrade flow" helper proposes to leave out of upgrades. */
export interface Proposal {
  key: string;
  label: string;
}

const useStyles = makeStyles({
  wrap: { position: "relative", display: "flex", flexDirection: "column", gap: "8px", minWidth: 0, flexShrink: 0 },
  row: { display: "flex", alignItems: "flex-start", columnGap: "12px", minWidth: 0 },
  stripWrap: { position: "relative", minWidth: 0, flex: "1 1 0" },
  switchBox: { display: "flex", alignItems: "center", columnGap: "4px", flexShrink: 0, height: "32px" },
  switchGroup: { display: "flex", columnGap: "2px", padding: "2px", borderRadius: "6px", backgroundColor: tokens.colorNeutralBackground3 },
  switchItem: { minWidth: "unset", height: "26px", borderRadius: "4px" },
  simplify: { display: "flex", flexDirection: "column", gap: "8px", maxWidth: "300px" },
  simplifyHead: { margin: 0, fontSize: "13px", fontWeight: 600 },
  simplifyNote: { margin: 0, fontSize: "12px", lineHeight: "16px", color: tokens.colorNeutralForeground2 },
  simplifyRow: { display: "flex", gap: "8px", flexWrap: "wrap" },
  stepOff: { opacity: 0.5 },
  badge: { fontSize: "11px", lineHeight: "16px", paddingInline: "6px", borderRadius: "8px", backgroundColor: tokens.colorNeutralBackground3, color: tokens.colorNeutralForeground2, border: `1px solid ${tokens.colorNeutralStroke2}` },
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
  /** The flow the strip and the canvas preview, and the way to change it. */
  view: "install" | "upgrade";
  onView(view: "install" | "upgrade"): void;
  /** What "Simplify the upgrade flow" proposes, and what it does with the ones the person keeps ticked. */
  proposals: Proposal[];
  onSimplify(keys: string[]): void;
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
      <div className={styles.row}>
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
      <FlowSwitch view={props.view} onView={props.onView} proposals={props.proposals} onSimplify={props.onSimplify} />
      </div>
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

/** "New install | Upgrade": which flow the strip and the canvas preview, and the helper that leaves screens out of upgrades. */
function FlowSwitch({ view, onView, proposals, onSimplify }: Pick<FlowStripProps, "view" | "onView" | "proposals" | "onSimplify">) {
  const t = useT();
  const styles = useStyles();
  const [open, setOpen] = useState(false);
  const [picked, setPicked] = useState<string[]>([]);
  const toggle = (next: boolean) => {
    // The proposals start ticked: the helper suggests, the person confirms each screen.
    if (next) setPicked(proposals.map((p) => p.key));
    setOpen(next);
  };
  return (
    <div className={styles.switchBox} data-flow-switch="">
      <div className={styles.switchGroup} role="group" aria-label={t("designer.flowview.label")}>
        <ToggleButton size="small" className={styles.switchItem} appearance="subtle" checked={view === "install"} onClick={() => onView("install")} data-flow-view="install">
          {t("designer.flowview.install")}
        </ToggleButton>
        <ToggleButton size="small" className={styles.switchItem} appearance="subtle" checked={view === "upgrade"} onClick={() => onView("upgrade")} data-flow-view="upgrade">
          {t("designer.flowview.upgrade")}
        </ToggleButton>
      </div>
      <Popover open={open} onOpenChange={(_, d) => toggle(d.open)} positioning="below-end" trapFocus>
        <PopoverTrigger disableButtonEnhancement>
          <Tooltip content={t("designer.flowview.simplify")} relationship="label">
            <Button size="small" appearance="subtle" icon={<Flow16Regular />} aria-label={t("designer.flowview.simplify")} data-flow-simplify="" />
          </Tooltip>
        </PopoverTrigger>
        <PopoverSurface aria-label={t("designer.flowview.simplify")}>
          <div className={styles.simplify}>
            <h4 className={styles.simplifyHead}>{t("designer.flowview.simplify")}</h4>
            {proposals.length === 0 ? (
              <p className={styles.simplifyNote} data-simplify-none="">
                {t("designer.flowview.nothing")}
              </p>
            ) : (
              <>
                <p className={styles.simplifyNote}>{t("designer.flowview.simplifyNote")}</p>
                {proposals.map((p) => (
                  <Checkbox key={p.key} label={t("designer.flowview.skipIn", { name: p.label })} checked={picked.includes(p.key)} onChange={(_, d) => setPicked(d.checked ? [...picked, p.key] : picked.filter((x) => x !== p.key))} data-simplify-item={p.key} />
                ))}
                <p className={styles.simplifyNote}>{t("designer.flowview.keepsValue")}</p>
                <div className={styles.simplifyRow}>
                  <Button
                    size="small"
                    appearance="primary"
                    disabled={picked.length === 0}
                    onClick={() => {
                      setOpen(false);
                      onSimplify(picked);
                    }}
                    data-simplify-apply=""
                  >
                    {t("designer.flowview.apply")}
                  </Button>
                  <Button size="small" appearance="outline" onClick={() => setOpen(false)}>
                    {t("designer.flowview.cancel")}
                  </Button>
                </div>
              </>
            )}
          </div>
        </PopoverSurface>
      </Popover>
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
      {step.off !== undefined && (
        <span className={styles.badge} data-flow-badge="">
          {step.off}
        </span>
      )}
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
        className={mergeClasses(styles.step, sel && styles.stepSelected, (step.hidden || step.external) && styles.stepMuted, quiet && !sel && styles.stepQuiet, step.off !== undefined && styles.stepOff)}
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
        className={mergeClasses(styles.step, sel && styles.stepSelected, quiet && !sel && styles.stepQuiet, isDragging && styles.stepDragging, step.off !== undefined && styles.stepOff)}
        data-flow-off={step.off !== undefined ? "" : undefined}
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
