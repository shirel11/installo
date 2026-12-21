// The files the installer puts in the install folder, for the "Installed file" picker: loaded through `installo/resolveFiles`
// (the same request the Files screen uses), shown as a folder tree that starts collapsed, or as a flat list while searching.
import { useEffect, useState } from "react";
import type { FileRule } from "../doc/model";
import { RpcFailure } from "../host/client";
import { installEntries, buildTree, type Entry, type TreeNode } from "../screens/content/tree";
import type { ResolveResult } from "../screens/autoDetect";
import { useStore, useStudio } from "./context";
import type { StudioStore } from "./store";

export type InstalledFiles =
  | { state: "loading" }
  | { state: "unavailable" }
  | { state: "error"; message: string }
  | { state: "ok"; entries: Entry[]; total: number; truncated: boolean };

const cache = new WeakMap<StudioStore, { key: string; promise: Promise<InstalledFiles> }>();

/** Asks for the files of every rule of `files` (once per set of rules and store). */
function loadInstalledFiles(store: StudioStore, rules: readonly FileRule[]): Promise<InstalledFiles> {
  const active = rules.filter((r) => r.source !== "");
  const key = JSON.stringify([store.getState().uri, active.map((r) => [r.source, r.target, r.exclude])]);
  const hit = cache.get(store);
  if (hit && hit.key === key) return hit.promise;
  const uri = store.getState().uri;
  const promise: Promise<InstalledFiles> =
    active.length === 0
      ? Promise.resolve({ state: "ok", entries: [], total: 0, truncated: false })
      : Promise.all(active.map((r) => store.client.rpc<ResolveResult>("installo/resolveFiles", { ...(uri ? { uri } : {}), source: r.source, exclude: r.exclude }))).then(
          (results): InstalledFiles => {
            const entries: Entry[] = [];
            let total = 0;
            let truncated = false;
            results.forEach((res, n) => {
              const files = (res?.files ?? []).map((f) => (typeof f === "string" ? { path: f as string, size: 0 } : f));
              const count = typeof res?.total === "number" ? res.total : files.length;
              if (count > files.length) truncated = true;
              total += count;
              entries.push(...installEntries(active[n]!, files));
            });
            return { state: "ok", entries, total, truncated };
          },
          (e: unknown): InstalledFiles => (e instanceof RpcFailure && e.unavailable ? { state: "unavailable" } : { state: "error", message: e instanceof Error ? e.message : String(e) }),
        );
  cache.set(store, { key, promise });
  return promise;
}

/** The installed files of the project. Loads while `enabled` (when a picker is open). */
export function useInstalledFiles(enabled: boolean): InstalledFiles {
  const store = useStore();
  const { project } = useStudio();
  const [r, setR] = useState<InstalledFiles>({ state: "loading" });
  const rules = project.files;
  const key = JSON.stringify(rules.map((x) => [x.source, x.target, x.exclude]));
  useEffect(() => {
    if (!enabled) return;
    let live = true;
    setR((p) => (p.state === "ok" ? p : { state: "loading" }));
    void loadInstalledFiles(store, rules).then((x) => live && setR(x));
    return () => {
      live = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [enabled, key, store]);
  return r;
}

// ---------------------------------------------------------------------------------------------- rows

export type FileKind = "program" | "library" | "image" | "document" | "web" | "config" | "archive" | "data" | "other";

const KINDS: Array<[FileKind, string[]]> = [
  ["program", ["exe", "msi", "bat", "cmd", "ps1", "com", "scr"]],
  ["library", ["dll", "sys", "ocx", "lib", "so", "node"]],
  ["image", ["png", "jpg", "jpeg", "gif", "bmp", "ico", "svg", "webp", "tif", "tiff"]],
  ["document", ["txt", "md", "rtf", "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "chm"]],
  ["web", ["html", "htm", "url", "css", "js", "mjs"]],
  ["config", ["json", "xml", "config", "ini", "yaml", "yml", "toml", "manifest", "resx", "cfg", "props"]],
  ["archive", ["zip", "cab", "7z", "rar", "gz", "tar", "nupkg"]],
  ["data", ["db", "sqlite", "mdb", "dat", "bin", "csv", "log"]],
];

/** What kind of file a name is, by its extension, for the icon. */
export function fileKind(name: string): FileKind {
  const ext = /\.([^./\\]+)$/.exec(name.toLowerCase())?.[1] ?? "";
  return KINDS.find(([, exts]) => exts.includes(ext))?.[0] ?? "other";
}

export interface FileRow {
  kind: "folder" | "file";
  /** Full install-relative path with forward slashes. */
  path: string;
  name: string;
  depth: number;
  expanded?: boolean;
  /** File: size in bytes. Folder: the number of files below. */
  size: number;
  count: number;
  /** In a search result: the folder of the file. */
  dir?: string;
}

/** Cap on the files a search lists (the list is windowed, so this only bounds the work). */
export const MAX_SEARCH_RESULTS = 500;

const hasExt = (name: string, exts: readonly string[]): boolean => {
  const ext = /\.[^./\\]+$/.exec(name.toLowerCase())?.[0] ?? "";
  return exts.some((e) => e.toLowerCase() === ext || e.toLowerCase() === ext.slice(1));
};

/** Files of a tree that pass the extension filter (all when `extensions` is empty). */
function matchesExt(name: string, extensions?: readonly string[]): boolean {
  return !extensions || extensions.length === 0 || hasExt(name, extensions);
}

/**
 * The rows to show. With no query: the tree, folders first, only the children of expanded folders. With a query: the files whose
 * path contains every word of the query, as a flat list (best matches by name first), at most `MAX_SEARCH_RESULTS`.
 */
export function visibleRows(root: TreeNode, expanded: ReadonlySet<string>, query: string, extensions?: readonly string[]): { rows: FileRow[]; more: number } {
  const words = query.trim().toLowerCase().split(/\s+/).filter(Boolean);
  if (words.length > 0) {
    const all: FileRow[] = [];
    const walk = (n: TreeNode) => {
      for (const f of n.files) {
        const p = f.path.toLowerCase();
        if (!matchesExt(f.name, extensions) || !words.every((w) => p.includes(w))) continue;
        const dir = f.path.includes("/") ? f.path.slice(0, f.path.lastIndexOf("/")) : "";
        all.push({ kind: "file", path: f.path, name: f.name, depth: 0, size: f.size, count: 1, dir });
      }
      n.folders.forEach(walk);
    };
    walk(root);
    const score = (r: FileRow) => (r.name.toLowerCase().startsWith(words[0]!) ? 0 : r.name.toLowerCase().includes(words[0]!) ? 1 : 2);
    all.sort((a, b) => score(a) - score(b) || a.path.localeCompare(b.path));
    return { rows: all.slice(0, MAX_SEARCH_RESULTS), more: Math.max(0, all.length - MAX_SEARCH_RESULTS) };
  }
  const rows: FileRow[] = [];
  const walk = (n: TreeNode, depth: number) => {
    for (const f of n.folders) {
      const hasMatch = !extensions || extensions.length === 0 || countMatching(f, extensions) > 0;
      if (!hasMatch) continue;
      const open = expanded.has(f.path);
      rows.push({ kind: "folder", path: f.path, name: f.name, depth, expanded: open, size: f.size, count: f.count });
      if (open) walk(f, depth + 1);
    }
    for (const f of n.files) if (matchesExt(f.name, extensions)) rows.push({ kind: "file", path: f.path, name: f.name, depth, size: f.size, count: 1 });
  };
  walk(root, 0);
  return { rows, more: 0 };
}

function countMatching(n: TreeNode, extensions: readonly string[]): number {
  return n.files.filter((f) => hasExt(f.name, extensions)).length + n.folders.reduce((a, f) => a + countMatching(f, extensions), 0);
}

/** The tree of the entries (a small wrapper so the component does not import the Files screen helpers). */
export const treeOf = (entries: readonly Entry[]): TreeNode => buildTree(entries);

/** The folder of a path (`bin/app/x.exe` gives `bin/app`), or an empty text. */
export const parentOf = (path: string): string => (path.includes("/") ? path.slice(0, path.lastIndexOf("/")) : "");
