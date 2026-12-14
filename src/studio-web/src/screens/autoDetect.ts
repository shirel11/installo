import { RpcFailure } from "../host/client";
import type { StudioStore } from "../state/store";

/** Result of `installo/scanFolder` (paths are relative to the scanned folder, forward slashes). */
export interface ScanResult {
  exists: boolean;
  fileCount: number;
  totalBytes: number;
  executables: Array<{ path: string; productName?: string; companyName?: string; fileDescription?: string; fileVersion?: string; hasIcon?: boolean }>;
  icons: string[];
}

/** Result of `installo/resolveFiles`. */
export interface ResolveResult {
  files: Array<{ path: string; size: number }>;
  total: number;
}

/** Folders worth trying when the project has no files yet, relative to the YAML. Cheap to list, most likely first. */
export function commonPublishFolders(): string[] {
  const out = ["publish/", "bin/Release/publish/"];
  for (const tfm of ["net10.0-windows", "net10.0", "net9.0-windows", "net9.0", "net8.0-windows", "net8.0"]) {
    out.push(`bin/Release/${tfm}/publish/`, `bin/Release/${tfm}/win-x64/publish/`);
  }
  out.push("out/publish/", "dist/", "build/", "bin/Release/");
  return out;
}

/** Normalizes a path from a picker or the user: forward slashes, no `./` prefix, a trailing slash for folders. */
export function normSource(p: string, folder: boolean): string {
  let s = p.replace(/\\/g, "/").replace(/^(\.\/)+/, "");
  if (s === "." || s === "") return folder ? "./" : ".";
  if (folder && !s.endsWith("/")) s += "/";
  return s;
}

/** A target subfolder as written in the YAML: forward slashes, no `./` prefix, no edge slashes. */
export const normTarget = (t: string): string => t.replace(/\\/g, "/").replace(/^(\.\/)+/, "").replace(/^\.$/, "").replace(/^\/+|\/+$/g, "");

/** True when the source names a folder (not a file or a glob). */
export const isFolderSource = (src: string): boolean => /[\\/]$/.test(src) || (!/\.[A-Za-z0-9]{1,6}$/.test(src) && !/[*?]/.test(src));

/** Asks the server about a folder. `unavailable` means there is no server; `undefined` means it failed or the folder is missing. */
export async function scanFolder(store: StudioStore, folder: string): Promise<ScanResult | "unavailable" | undefined> {
  const uri = store.getState().uri;
  try {
    const r = await store.client.rpc<ScanResult>("installo/scanFolder", uri ? { uri, folder } : { folder });
    return r && r.exists ? { ...r, executables: r.executables ?? [], icons: r.icons ?? [] } : undefined;
  } catch (e) {
    return e instanceof RpcFailure && e.unavailable ? "unavailable" : undefined;
  }
}

/** Tries the common publish folders in turn and returns the first that holds an executable. */
export async function findBuildOutput(store: StudioStore): Promise<{ source: string; scan: ScanResult } | "unavailable" | undefined> {
  for (const folder of commonPublishFolders()) {
    const scan = await scanFolder(store, folder);
    if (scan === "unavailable") return scan;
    if (scan && scan.fileCount > 0 && scan.executables.length > 0) return { source: folder, scan };
  }
  return undefined;
}

export const joinPath = (...parts: string[]): string => parts.filter((p) => p && p !== "./" && p !== ".").join("/").replace(/\/{2,}/g, "/");
