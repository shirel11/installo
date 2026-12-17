// Document edits of the screen actions. Same rules as blockEdits.ts: every function returns a builder for `store.edit`,
// one user action is one composed edit (one undo), and the `actions:` key goes away when its last rule does.
import { composeEdits, type TextEdit, type YamlDoc } from "../../doc/yamlDoc";
import { actionsPath, readRuleList, rulesTargeting, type Rule } from "./actions";
import { materialize } from "./blockEdits";
import type { BlockNode, Path, ScreenModel } from "./blocks";

export type Builder = (doc: YamlDoc) => TextEdit[];
type Step = (doc: YamlDoc) => TextEdit[];

const run = (steps: Step[]): Builder => (d) => composeEdits(d.text, steps);

/** Steps that make room for rules: a custom page that still has the old `fields:` and `actions:` lists (test buttons) is converted to blocks first. */
function prepare(model: ScreenModel): Step[] {
  return model.shape === "legacy" ? materialize(model) : [];
}

/** Writes `id` on a block (the target of click rules). */
export function setBlockId(node: BlockNode, id: string): Builder {
  return (d) => (node.dataPath === undefined ? [] : d.set([...node.dataPath, "id"], id));
}

/** Writes the `when` of a block (or of a field); an empty condition takes the key out. */
export function setBlockWhen(node: BlockNode, when: string): Builder {
  const dp = node.dataPath;
  return (d) => {
    if (dp === undefined) return [];
    const path = [...dp, "when"];
    if (when === "") return d.has(path) ? d.remove(path) : [];
    return d.set(path, when);
  };
}

/** Adds a rule at `index` (the end of the list by default). `idFor` is a link block without an id: the id is written on it in the same edit. */
export function addRule(model: ScreenModel, rule: Record<string, unknown>, opts: { index?: number; idFor?: { node: BlockNode; id: string } } = {}): Builder {
  const at = actionsPath(model);
  const steps: Step[] = [];
  if (opts.idFor) steps.push(setBlockId(opts.idFor.node, opts.idFor.id));
  steps.push(...prepare(model));
  steps.push((d) => (d.has(at) ? d.insertItem(at, rule, opts.index) : d.set(at, [rule])));
  return run(steps);
}

/** Removes the rule at `index`; the `actions:` key goes with the last one. */
export function removeRule(model: ScreenModel, index: number): Builder {
  return removeRules(model, [index]);
}

/** Removes several rules (indexes of the list as it is now) in one edit. */
export function removeRules(model: ScreenModel, indexes: readonly number[]): Builder {
  const at = actionsPath(model);
  const sorted = [...new Set(indexes)].sort((a, b) => b - a);
  return (d) => {
    const list = d.get(at);
    if (!Array.isArray(list) || sorted.length === 0) return [];
    if (sorted.length >= list.length) return d.has(at) ? d.remove(at) : [];
    return composeEdits(d.text, sorted.map((i): Step => (x) => x.removeItem(at, i, false)));
  };
}

/** Moves the rule at `from` so that it ends up at index `to`. */
export function moveRule(model: ScreenModel, from: number, to: number): Builder {
  const at = actionsPath(model);
  return (d) => (from === to ? [] : d.moveItem(at, from, to));
}

/** A copy of the rule, right after it. */
export function duplicateRule(model: ScreenModel, index: number): Builder {
  const at = actionsPath(model);
  return (d) => {
    const item = d.get([...at, index]);
    if (item === undefined) return [];
    return d.insertItem(at, JSON.parse(JSON.stringify(item)) as unknown, index + 1);
  };
}

/** Replaces the rule at `index` with a new map (a new trigger, or another action); `idFor` as in {@link addRule}. */
export function replaceRule(model: ScreenModel, index: number, rule: Record<string, unknown>, idFor?: { node: BlockNode; id: string }): Builder {
  const path: Path = [...actionsPath(model), index];
  const steps: Step[] = [];
  if (idFor) steps.push(setBlockId(idFor.node, idFor.id));
  steps.push((d) => d.replace(path, rule));
  return run(steps);
}

/** The edit of deleting a block: the rules that name it (or a block inside it) as their target go in the same edit. */
export function removeBlockWithRules(model: ScreenModel, rules: readonly Rule[], ids: readonly string[], remove: Builder): { builder: Builder; removed: number } {
  const hit = rulesTargeting(rules, ids);
  if (hit.length === 0) return { builder: remove, removed: 0 };
  return { builder: run([removeRules(model, hit.map((r) => r.index)), remove]), removed: hit.length };
}

/** A field was renamed: the `target` of every `change` rule of the project that named it follows. Conditions are left as they are. */
export function renameTargets(raw: Record<string, unknown>, from: string, to: string): Step {
  const lists: Path[] = [];
  const pages = Array.isArray(raw.pages) ? raw.pages : [];
  for (let i = 0; i < pages.length; i++) lists.push(["pages", i, "actions"]);
  const ui = raw.ui !== null && typeof raw.ui === "object" ? (raw.ui as Record<string, unknown>) : {};
  const screens = ui.screens !== null && typeof ui.screens === "object" ? (ui.screens as Record<string, unknown>) : {};
  for (const name of Object.keys(screens)) lists.push(["ui", "screens", name, "actions"]);
  return (d) => {
    const steps: Step[] = [];
    for (const path of lists) {
      for (const r of readRuleList(d.get(path), path)) {
        // The old `actions:` of a page that still has `fields:` are test buttons and have no `on`.
        if (r.on === "change" && r.target === from) steps.push((x) => x.set([...r.path, "target"], to));
      }
    }
    return steps.length === 0 ? [] : composeEdits(d.text, steps);
  };
}
