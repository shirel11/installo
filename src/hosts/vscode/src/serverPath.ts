import * as path from "node:path";

/** How to start `installo serve`. */
export interface ServerCommand {
  /** Executable to spawn. */
  command: string;
  /** Arguments placed before `serve --stdio`, for example the dll path when running through dotnet. */
  prefixArgs: string[];
  /** Where the command came from, for the output channel. */
  source: "setting" | "path" | "repo";
}

/** Environment the resolver needs. Injected so the logic is testable without touching the disk. */
export interface ResolveEnv {
  /** The `installo.serverPath` setting (may be empty). */
  setting: string;
  /** Value of the PATH environment variable. */
  pathVar: string;
  /** `win32` or another platform name. */
  platform: string;
  /** Folders to search upward from for the repository build output (see repoSearchRoots). */
  searchRoots: string[];
  /** True when the file exists. */
  exists(file: string): boolean;
}

/** Relative path of the Debug build output of the CLI inside the repository. */
export const repoDllRelative = path.join("src", "Installo.Cli", "bin", "Debug", "net10.0-windows", "installo.dll");

/**
 * Set to `1` by developers of Installo to also run a repository build found above the workspace folders. An environment variable and not a
 * setting: a workspace can bring its own settings, and a dll planted in a workspace must never be run because that workspace says so.
 */
export const developerVariable = "INSTALLO_DEV_SERVER";

/** Where a repository build may be looked for: above the extension itself (F5, tests), and above the workspace only for an opted in developer. */
export function repoSearchRoots(extensionPath: string, workspaceFolders: string[], developer: string | undefined): string[] {
  return developer === "1" ? [...workspaceFolders, extensionPath] : [extensionPath];
}

/** Builds the command for a setting value or a found file: `.dll` files run through dotnet. */
function commandFor(file: string, source: ServerCommand["source"]): ServerCommand {
  if (file.toLowerCase().endsWith(".dll")) {
    return { command: "dotnet", prefixArgs: [file], source };
  }
  return { command: file, prefixArgs: [], source };
}

/** Looks for `installo` in the PATH folders. */
export function findOnPath(env: Pick<ResolveEnv, "pathVar" | "platform" | "exists">): string | undefined {
  const win = env.platform === "win32";
  const sep = win ? ";" : ":";
  const names = win ? ["installo.exe"] : ["installo"];
  for (const dir of env.pathVar.split(sep).filter((d) => d.length > 0)) {
    for (const name of names) {
      const candidate = path.join(dir.replace(/^"|"$/g, ""), name);
      if (env.exists(candidate)) {
        return candidate;
      }
    }
  }
  return undefined;
}

/** Walks up from each root looking for the repository build output of the CLI. */
export function findRepoDll(roots: string[], exists: (file: string) => boolean): string | undefined {
  for (const root of roots) {
    let dir = path.resolve(root);
    for (;;) {
      const candidate = path.join(dir, repoDllRelative);
      if (exists(candidate)) {
        return candidate;
      }
      const parent = path.dirname(dir);
      if (parent === dir) {
        break;
      }
      dir = parent;
    }
  }
  return undefined;
}

/**
 * Finds the server: the `installo.serverPath` setting, else `installo` on PATH,
 * else a repository Debug build above the search roots, run through `dotnet`. Returns undefined when nothing is found.
 * A setting that points to a missing file is reported by returning undefined too (no silent fallback).
 */
export function resolveServer(env: ResolveEnv): ServerCommand | undefined {
  const setting = env.setting.trim();
  if (setting.length > 0) {
    return env.exists(setting) ? commandFor(setting, "setting") : undefined;
  }
  const onPath = findOnPath(env);
  if (onPath) {
    return commandFor(onPath, "path");
  }
  const dll = findRepoDll(env.searchRoots, env.exists);
  return dll ? commandFor(dll, "repo") : undefined;
}
