// The install folder template (`installDir`): what the build accepts, ready-made values, and a live "resolves to" path.
// The rules mirror Installo.Core `InstallLayout.Parse` (INS3004): the value starts with one base folder in brackets, and only
// `[Manufacturer]` and `[ProductName]` may follow it, as folder names. Anything else with brackets is a build error.

/** One base folder the build accepts at the start of `installDir`. */
export interface BaseFolder {
  /** The property name, without brackets. */
  name: string;
  /** A friendly name key suffix (see `installdir.base.*` in the strings). */
  key: string;
  /** What it is on a typical computer. */
  path: string;
}

/** The base folders of Core (`InstallLayout.KnownRoots` plus the `[ProgramFiles]` alias that follows the platform and scope). */
export const BASE_FOLDERS: readonly BaseFolder[] = [
  { name: "ProgramFiles64Folder", key: "programFiles64", path: "C:\\Program Files" },
  { name: "ProgramFilesFolder", key: "programFiles32", path: "C:\\Program Files (x86)" },
  { name: "ProgramFiles", key: "programFilesAuto", path: "C:\\Program Files" },
  { name: "CommonFiles64Folder", key: "commonFiles64", path: "C:\\Program Files\\Common Files" },
  { name: "CommonFilesFolder", key: "commonFiles32", path: "C:\\Program Files (x86)\\Common Files" },
  { name: "CommonAppDataFolder", key: "commonAppData", path: "C:\\ProgramData" },
  { name: "LocalAppDataFolder", key: "localAppData", path: "%LOCALAPPDATA%" },
  { name: "AppDataFolder", key: "appData", path: "%APPDATA%" },
];

const BASE_NAMES = new Map(BASE_FOLDERS.map((b) => [b.name.toLowerCase(), b]));

/** The folder names that may follow the base folder. */
export const SEGMENT_PROPERTIES = ["Manufacturer", "ProductName"] as const;

/** Characters a folder name cannot have (the same set as `Path.GetInvalidFileNameChars` for names, without control characters). */
const INVALID_NAME = /[<>:"/\\|?*]/g;
const HAS_INVALID_NAME = /[<>:"/\\|?*]/;

/** What the build writes for a name: invalid characters removed, trimmed, no trailing dot; "Product" when nothing is left. */
export function safeFileName(text: string): string {
  // eslint-disable-next-line no-control-regex
  const cleaned = text.replace(INVALID_NAME, "").replace(/[\u0000-\u001f]/g, "").trim().replace(/\.+$/, "");
  return cleaned === "" ? "Product" : cleaned;
}

export type InstallDirIssue =
  /** No base folder at the start (an absolute path such as `C:\App`, or plain words). */
  | { kind: "noBase"; absolute: boolean }
  /** Starts with a bracket name that is not a base folder (`[ProductName]` first, or a made up name). */
  | { kind: "unknownBase"; name: string }
  /** A second base folder after the first. */
  | { kind: "extraBase"; name: string }
  /** A bracket name inside the path that is not `[Manufacturer]` or `[ProductName]`. */
  | { kind: "badProperty"; name: string }
  /** A folder name with a character a folder name cannot have, or `.`/`..`. */
  | { kind: "badSegment"; segment: string };

export interface ParsedInstallDir {
  /** The base folder property name as written (empty when there is none). */
  base: string;
  /** What follows the base folder (after the separator). */
  rest: string;
  issues: InstallDirIssue[];
}

/** Splits an `installDir` value and finds what the build would refuse. An empty value has no issues (the default applies). */
export function parseInstallDir(value: string): ParsedInstallDir {
  const text = value.trim();
  if (text === "") return { base: "", rest: "", issues: [] };
  const issues: InstallDirIssue[] = [];
  const m = /^\[([A-Za-z0-9_]+)\](?:[\\/]?(.*))?$/.exec(text);
  if (!m) {
    issues.push({ kind: "noBase", absolute: /^[A-Za-z]:[\\/]|^\\\\/.test(text) });
    return { base: "", rest: text, issues };
  }
  const base = m[1] ?? "";
  const rest = m[2] ?? "";
  if (!BASE_NAMES.has(base.toLowerCase())) issues.push({ kind: "unknownBase", name: base });
  for (const segment of rest.split(/[\\/]+/).filter((s) => s !== "")) {
    const props = [...segment.matchAll(/\[([^\]]*)\]/g)].map((x) => x[1] ?? "");
    const plain = segment.replace(/\[(Manufacturer|ProductName)\]/gi, "x");
    if (/[[\]]/.test(plain)) {
      const named = props.find((p) => !SEGMENT_PROPERTIES.some((s) => s.toLowerCase() === p.toLowerCase())) ?? "";
      issues.push(BASE_NAMES.has(named.toLowerCase()) ? { kind: "extraBase", name: named } : { kind: "badProperty", name: named });
    } else if (segment === "." || segment === ".." || HAS_INVALID_NAME.test(plain) || /[\u0000-\u001f]/.test(plain)) {
      issues.push({ kind: "badSegment", segment });
    }
  }
  return { base, rest, issues };
}

/**
 * The real path an `installDir` value gives, for a person to read: the base folder as on a typical computer, the manufacturer and
 * product name with the characters a folder cannot have removed. Empty when the value has no base folder the build accepts.
 */
export function resolveInstallDirPreview(value: string, manufacturer: string, productName: string, opts: { x86?: boolean; perUser?: boolean } = {}): string {
  const text = (value.trim() === "" ? "[ProgramFiles]\\[Manufacturer]\\[ProductName]" : value.trim())
    .replace(/\[Manufacturer\]/gi, safeFileName(manufacturer))
    .replace(/\[ProductName\]/gi, safeFileName(productName));
  const parsed = parseInstallDir(text);
  const base = BASE_NAMES.get(parsed.base.toLowerCase());
  if (!base) return "";
  let root = base.path;
  const parts = parsed.rest.split(/[\\/]+/).filter((s) => s !== "");
  if (base.name === "ProgramFiles") {
    if (opts.perUser) {
      root = "%LOCALAPPDATA%";
      parts.unshift("Programs");
    } else root = opts.x86 ? "C:\\Program Files (x86)" : "C:\\Program Files";
  }
  return [root, ...parts].join("\\");
}

/** Puts `base` (a property name without brackets) at the start of `value`, replacing the base folder that is there. */
export function setBaseFolder(value: string, base: string): string {
  const text = value.trim();
  const m = /^\[[A-Za-z0-9_]+\][\\/]?(.*)$/.exec(text);
  const rest = m ? (m[1] ?? "") : /^[A-Za-z]:[\\/]/.test(text) ? "" : text;
  return `[${base}]` + (rest === "" ? "" : "\\" + rest);
}

/** Ready-made full values, most common first. */
export function readyInstallDirs(): string[] {
  return [
    "[ProgramFiles64Folder]\\[Manufacturer]\\[ProductName]",
    "[ProgramFiles64Folder]\\[ProductName]",
    "[ProgramFilesFolder]\\[Manufacturer]\\[ProductName]",
    "[ProgramFilesFolder]\\[ProductName]",
    "[LocalAppDataFolder]\\Programs\\[ProductName]",
    "[CommonAppDataFolder]\\[Manufacturer]\\[ProductName]",
  ];
}
