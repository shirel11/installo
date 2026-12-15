// Pure helpers for the result tree: what the install folder will hold.
import type { FileRule } from "../../doc/model";
import { isFolderSource, joinPath, normTarget } from "../autoDetect";

export interface Entry {
  /** Path inside the install folder, forward slashes. */
  path: string;
  size: number;
  /** The rule (index in `files`) that brings the file and its path relative to the rule source; only for a folder or glob rule, where leaving the file out makes sense. */
  rule?: number;
  rel?: string;
}

export interface TreeFile {
  name: string;
  path: string;
  size: number;
  rule?: number;
  rel?: string;
}

export interface TreeNode {
  name: string;
  path: string;
  /** Total bytes and file count of everything below. */
  size: number;
  count: number;
  folders: TreeNode[];
  files: TreeFile[];
}

const hasGlob = (s: string) => /[*?]/.test(s);
const baseName = (p: string) => p.split(/[\\/]/).filter(Boolean).pop() ?? p;

/** Where the files of a rule land inside the install folder. */
export function installEntries(rule: FileRule, files: ReadonlyArray<{ path: string; size: number }>): Entry[] {
  const target = normTarget(rule.target);
  const single = !isFolderSource(rule.source) && !hasGlob(rule.source);
  return files.map((f) => {
    const rel = f.path.replace(/\\/g, "/");
    return { path: joinPath(target, single ? baseName(rule.source) : rel), size: f.size, ...(single ? {} : { rule: rule.index, rel }) };
  });
}

export function buildTree(entries: readonly Entry[]): TreeNode {
  const root: TreeNode = { name: "", path: "", size: 0, count: 0, folders: [], files: [] };
  const seen = new Set<string>();
  for (const e of entries) {
    if (seen.has(e.path)) continue;
    seen.add(e.path);
    const parts = e.path.split("/").filter(Boolean);
    let node = root;
    node.size += e.size;
    node.count++;
    for (let i = 0; i < parts.length - 1; i++) {
      const p = parts.slice(0, i + 1).join("/");
      let next = node.folders.find((f) => f.path === p);
      if (!next) node.folders.push((next = { name: parts[i]!, path: p, size: 0, count: 0, folders: [], files: [] }));
      next.size += e.size;
      next.count++;
      node = next;
    }
    node.files.push({ name: parts[parts.length - 1] ?? e.path, path: e.path, size: e.size, rule: e.rule, rel: e.rel });
  }
  const sort = (n: TreeNode) => {
    n.folders.sort((a, b) => a.name.localeCompare(b.name));
    n.files.sort((a, b) => a.name.localeCompare(b.name));
    n.folders.forEach(sort);
  };
  sort(root);
  return root;
}

/** "12 KB", "4.2 MB". In Hebrew text the translator keeps it as one left-to-right unit (see makeT). */
export function formatSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  const units = ["KB", "MB", "GB"];
  let v = bytes / 1024;
  let i = 0;
  while (v >= 1024 && i < units.length - 1) {
    v /= 1024;
    i++;
  }
  return `${v >= 100 || Number.isInteger(v) ? Math.round(v) : v.toFixed(1)} ${units[i]}`;
}

/** The program the shortcuts or the product name point to, else the first executable at the top of the install folder. */
export function mainExecutable(entries: readonly Entry[], shortcutTargets: readonly string[], productName: string): string | undefined {
  const exes = entries.filter((e) => /\.exe$/i.test(e.path));
  const norm = (s: string) => s.replace(/\\/g, "/").toLowerCase();
  for (const t of shortcutTargets) {
    const hit = exes.find((e) => norm(e.path) === norm(t));
    if (hit) return hit.path;
  }
  const flat = (s: string) => s.toLowerCase().replace(/[^a-z0-9]/g, "");
  const byName = exes.find((e) => !e.path.includes("/") && flat(e.path.replace(/\.exe$/i, "")) === flat(productName));
  return (byName ?? exes.find((e) => !e.path.includes("/")))?.path;
}
