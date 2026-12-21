// Pure model of the flow board: the screens of the Experience flow as cards on a grid, the arrows between them (Next, skips, jumps, results),
// what hangs on each screen (its action rules and the checks that run on its Next) and the work that runs while setup installs.
// The board is a second view of the same YAML: nothing here is stored apart from the document.
import { str } from "../../doc/model";
import { readChecks, readPageFields, readSteps, getIn, laneOf, runsIn, type CheckItem, type PathField, type StepItem, type StepLane } from "../steps/model";
import { readPageModel, readScreenModel, type Path, type ScreenModel } from "./blocks";
import { readRules, type Rule } from "./actions";
import { readPages, type BuiltIn, type CustomPage } from "./flow";

/** Which setup the board shows (the same switch as the flow strip). */
export type BoardView = "install" | "upgrade";

/** One screen as the Experience screen lists it (the same items as the flow strip, see `Step`). */
export interface BoardScreen {
  key: string;
  group: "install" | "other";
  /** Index in `pages:` for a custom page. */
  page?: number;
  /** `hidden: true`: never shown. */
  hidden?: boolean;
  /** Not part of the view being shown (the other setup, or its condition does not hold in this view). */
  off?: string;
  /** The features screen (edited with the files). */
  external?: boolean;
}

export type EdgeKind = "next" | "skip" | "goto" | "result" | "repair";

export interface BoardEdge {
  id: string;
  from: string;
  to: string;
  kind: EdgeKind;
  /** next into a branch: which side. result: ok, fail or cancel. goto: the trigger (`next`, `enter`, `click`, `button`). */
  label?: string;
  /** The condition of the branch side or of the rule. */
  when?: string;
  /** goto only: where the jump is written (the rule map, or the custom button map), so the board can remove it. */
  path?: Path;
  /** goto only: a rule of `actions:` or a footer button. */
  source?: "rule" | "button";
  /** goto from a click rule: the element id; from a footer button: its id. */
  element?: string;
}

/** Two pages side by side: the first holds `when: X`, the second `when: NOT X` (or `NOT (X)`). Next goes to exactly one of them. */
export interface BoardBranch {
  /** The key of the first page of the pair (the "yes" side). */
  group: string;
  side: "yes" | "no";
  condition: string;
}

/** A check that runs when Next is clicked on a screen. `field` is set for a check of a field (it tests the field's answer). */
export interface BoardCheck {
  item: CheckItem;
  listPath: Path;
  field?: PathField;
}

/** The columns of the install-time lane, in the order they run. `files` is a fixed card ("your files are copied"). */
export const WORK_STAGES = ["beforeFiles", "files", "afterFiles", "end", "uninstall"] as const;
export type WorkStage = (typeof WORK_STAGES)[number];

/** A step or a script on the install-time lane. */
export interface WorkItem {
  kind: "step" | "script";
  index: number;
  path: Path;
  stage: WorkStage;
  /** Runs in the view being shown; otherwise it is drawn dimmed. */
  runs: boolean;
  step?: StepItem;
  /** Script: the installed file it runs and its phases. */
  run?: string;
  phases?: string[];
}

export interface BoardCell {
  col: number;
  row: number;
}

export interface BoardModel {
  /** Grid place of every screen key (LTR: column 0 is the first screen; the view mirrors it for right to left). */
  cells: Record<string, BoardCell>;
  edges: BoardEdge[];
  branches: Record<string, BoardBranch>;
  /** Action rules by screen key. */
  actions: Record<string, Rule[]>;
  checks: Record<string, BoardCheck[]>;
  /** The install-time work by stage (every stage is present, maybe empty). */
  work: Record<WorkStage, WorkItem[]>;
}

const isObj = (v: unknown): v is Record<string, unknown> => v !== null && typeof v === "object" && !Array.isArray(v);

/** The screen a `goto` value, a check `on` or a page id names, as a board key. */
export function keyOfScreen(name: string, pages: readonly CustomPage[]): string | undefined {
  const page = pages.find((p) => p.id !== "" && p.id === name);
  if (page) return `custom:${page.index}`;
  return ["welcome", "license", "folder", "features", "ready"].includes(name) ? name : undefined;
}

/** The `goto` value that names a board key (a page id or a standard screen), or undefined when the key cannot be jumped to. */
export function gotoValueOf(key: string, pages: readonly CustomPage[]): string | undefined {
  if (key.startsWith("custom:")) {
    const id = pages[Number(key.slice("custom:".length))]?.id ?? "";
    return id === "" ? undefined : id;
  }
  return ["welcome", "license", "folder", "features", "ready"].includes(key) ? key : undefined;
}

/** The condition with an outer `NOT` (and its brackets) taken off, or undefined when it is not negated. */
function negated(when: string): string | undefined {
  const m = /^NOT\s+(.+)$/i.exec(when.trim());
  if (!m) return undefined;
  const inner = m[1]!.trim();
  return /^\(.*\)$/.test(inner) ? inner.slice(1, -1).trim() : inner;
}

/** True when `b` is exactly the negation of `a` (`X` and `NOT X`, or `X` and `NOT (X)`), spaces and case of NOT aside. */
export function complementary(a: string, b: string): boolean {
  const norm = (s: string) => s.replace(/\s+/g, " ").trim();
  const nb = negated(b);
  return a.trim() !== "" && nb !== undefined && norm(nb) === norm(a);
}

/** The screen model of a board key (undefined for the features screen). */
export function modelOf(key: string, raw: Record<string, unknown>, pages: readonly CustomPage[]): ScreenModel | undefined {
  if (key.startsWith("custom:")) {
    const page = pages[Number(key.slice("custom:".length))];
    return page ? readPageModel(page) : undefined;
  }
  return key === "features" ? undefined : readScreenModel(raw, key as BuiltIn);
}

/** Builds the board of one view from the document and the screens the Experience screen lists. */
export function buildBoard(raw: Record<string, unknown>, screens: readonly BoardScreen[], view: BoardView): BoardModel {
  const pages = readPages(raw);
  const cells: Record<string, BoardCell> = {};
  const edges: BoardEdge[] = [];
  const branches: Record<string, BoardBranch> = {};
  const seen = new Set<string>();
  const addEdge = (e: Omit<BoardEdge, "id">) => {
    const id = `${e.kind}:${e.from}>${e.to}${e.label ? `:${e.label}` : ""}${e.element ? `:${e.element}` : ""}`;
    if (seen.has(id)) return;
    seen.add(id);
    edges.push({ id, ...e });
  };

  // ---- the install chain, as columns (a branch pair shares one column)
  const chain = screens.filter((s) => s.group === "install");
  const columns: BoardScreen[][] = [];
  for (let i = 0; i < chain.length; i++) {
    const a = chain[i]!;
    const b = chain[i + 1];
    const pa = a.page !== undefined ? pages[a.page] : undefined;
    const pb = b?.page !== undefined ? pages[b.page] : undefined;
    if (pa && pb && complementary(pa.when, pb.when)) {
      branches[a.key] = { group: a.key, side: "yes", condition: pa.when.trim() };
      branches[b!.key] = { group: a.key, side: "no", condition: pb.when.trim() };
      columns.push([a, b!]);
      i++;
    } else {
      columns.push([a]);
    }
  }
  columns.forEach((col, c) => col.forEach((s, r) => (cells[s.key] = { col: c, row: r })));

  const optional = (s: BoardScreen): boolean => {
    if (s.hidden || s.off) return true;
    const page = s.page !== undefined ? pages[s.page] : undefined;
    if (page && page.when.trim() !== "" && !branches[s.key]) return true;
    return s.key === "license" && str(getIn(raw, ["product", "license"])).trim() === "";
  };

  // Next between neighbouring columns; into a branch, each arrow carries its side.
  for (let c = 0; c + 1 < columns.length; c++) {
    for (const from of columns[c]!) {
      for (const to of columns[c + 1]!) {
        const br = branches[to.key];
        addEdge({ from: from.key, to: to.key, kind: "next", ...(br ? { label: br.side, when: br.condition } : {}) });
      }
    }
  }
  // A screen that may not be shown gets an arrow around it, over a whole run of such screens.
  for (let c = 1; c + 1 < columns.length; c++) {
    const col = columns[c]!;
    if (col.length !== 1 || !optional(col[0]!)) continue;
    if (c > 1 && columns[c - 1]!.length === 1 && optional(columns[c - 1]![0]!)) continue; // not the start of a run
    let end = c;
    while (end + 1 < columns.length - 1 && columns[end + 1]!.length === 1 && optional(columns[end + 1]![0]!)) end++;
    const from = columns[c - 1]![0]!;
    const to = columns[end + 1]![0]!;
    const page = col[0]!.page !== undefined ? pages[col[0]!.page] : undefined;
    addEdge({ from: from.key, to: to.key, kind: "skip", ...(page?.when ? { when: page.when } : {}) });
  }

  // ---- the other screens: the results of the install and the maintenance screen
  const progress = cells.progress;
  if (progress) {
    const at = (key: string, col: number, row: number) => {
      if (screens.some((s) => s.key === key) && !cells[key]) cells[key] = { col, row };
    };
    at("fail", progress.col + 1, 1);
    at("cancel", progress.col + 1, 2);
    at("maint", Math.max(0, progress.col - 1), 2);
    for (const [key, label] of [
      ["finish", "ok"],
      ["fail", "fail"],
      ["cancel", "cancel"],
    ] as const) {
      if (cells[key]) addEdge({ from: "progress", to: key, kind: "result", label });
    }
    if (cells.maint) addEdge({ from: "maint", to: "progress", kind: "repair" });
  }

  // ---- what hangs on each screen: rules, jumps and checks
  const actions: Record<string, Rule[]> = {};
  for (const s of screens) {
    const model = modelOf(s.key, raw, pages);
    if (!model) continue;
    const rules = readRules(model, raw);
    if (rules.length > 0) actions[s.key] = rules;
    for (const rule of rules) {
      if (rule.key !== "goto") continue;
      const to = keyOfScreen(str(rule.raw.goto), pages);
      if (to) addEdge({ from: s.key, to, kind: "goto", label: rule.on || "next", ...(rule.when ? { when: rule.when } : {}), path: rule.path, source: "rule", ...(rule.target ? { element: rule.target } : {}) });
    }
    for (const b of model.buttons) {
      const action = b.raw.action;
      if (b.virtual || b.std || b.actionKind !== "goto" || !isObj(action)) continue;
      const to = keyOfScreen(str(action.goto), pages);
      if (to) addEdge({ from: s.key, to, kind: "goto", label: "button", ...(b.when ? { when: b.when } : {}), path: b.path, source: "button", element: b.id });
    }
  }

  const checks: Record<string, BoardCheck[]> = {};
  const push = (key: string | undefined, c: BoardCheck) => {
    if (key) (checks[key] ??= []).push(c);
  };
  for (const item of readChecks(raw.checks)) push(keyOfScreen(item.on || "ready", pages), { item, listPath: ["checks"] });
  for (const field of readPageFields(raw)) {
    const listPath = [...field.path, "checks"];
    for (const item of readChecks(getIn(raw, listPath))) push(`custom:${field.pageIndex}`, { item, listPath, field });
  }

  return { cells, edges, branches, actions, checks, work: buildWork(raw, view) };
}

const SCRIPT_PHASES = ["install", "upgrade", "repair", "uninstall"];

/** The steps and scripts of the install-time lane, by the stage they run in. */
export function buildWork(raw: Record<string, unknown>, view: BoardView): Record<WorkStage, WorkItem[]> {
  const work = Object.fromEntries(WORK_STAGES.map((s) => [s, [] as WorkItem[]])) as Record<WorkStage, WorkItem[]>;
  for (const step of readSteps(raw)) {
    const lane: StepLane = laneOf(step);
    work[lane].push({ kind: "step", index: step.index, path: ["steps", step.index], stage: lane, runs: lane === "uninstall" ? true : runsIn(step, view), step });
  }
  (Array.isArray(raw.scripts) ? raw.scripts : []).forEach((s, index) => {
    const o = isObj(s) ? s : {};
    const listed = Array.isArray(o.when) ? o.when.map(str) : typeof o.when === "string" && o.when !== "" ? [o.when] : [];
    const phases = SCRIPT_PHASES.filter((p) => listed.includes(p));
    const known = phases.length === 0 ? ["install"] : phases;
    const onlyUninstall = known.length === 1 && known[0] === "uninstall";
    const stage: WorkStage = onlyUninstall ? "uninstall" : "end";
    work[stage].push({ kind: "script", index, path: ["scripts", index], stage, runs: onlyUninstall || known.includes(view), run: str(o.run), phases: known });
  });
  return work;
}
