import { composeEdits, type TextEdit, type YamlDoc } from "../../doc/yamlDoc";
import type { StudioStore } from "../../state/store";

/** Turns a shorthand `- publish/` item into `- source: publish/` so keys can be added to it. */
export function convertShorthand(index: number, source: string) {
  return (d: YamlDoc): TextEdit[] => (typeof d.get(["files", index]) === "string" ? d.replace(["files", index], { source }) : []);
}

const listOf = (v: unknown): string[] => (Array.isArray(v) ? v.map(String) : typeof v === "string" && v !== "" ? [v] : []);

/** Adds exclusion globs to a rule (the ones it already has are skipped). Works on the newest text, so several calls in a row are safe. */
export function addExcludes(store: StudioStore, index: number, source: string, globs: readonly string[]): void {
  store.edit((d) => {
    const path = ["files", index, "exclude"] as const;
    const cur = d.get(path);
    const have = listOf(cur);
    const add = [...new Set(globs.map((g) => g.trim()).filter((g) => g !== "" && !have.includes(g)))];
    if (add.length === 0) return [];
    const steps: Array<(x: YamlDoc) => TextEdit[]> = [convertShorthand(index, source)];
    if (typeof cur === "string") steps.push((x) => x.set(path, [cur, ...add]));
    else if (Array.isArray(cur)) for (const g of add) steps.push((x) => x.insertItem(path, g));
    else steps.push((x) => x.set(path, add));
    return composeEdits(d.text, steps);
  });
}

/** Removes one exclusion glob from a rule; the key goes away with its last glob. */
export function removeExclude(store: StudioStore, index: number, glob: string): void {
  store.edit((d) => {
    const path = ["files", index, "exclude"] as const;
    const have = listOf(d.get(path));
    const n = have.indexOf(glob);
    if (n < 0) return [];
    return have.length === 1 || typeof d.get(path) === "string" ? d.remove(path) : d.removeItem(path, n);
  });
}
