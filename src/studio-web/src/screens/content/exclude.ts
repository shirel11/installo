// Pure helpers for the exclusion picker. Glob rules follow the build (`Glob.Exclude`): a pattern without a slash matches any one path
// segment at any depth, a pattern with a slash matches from the start of the path including everything below a matched folder.
// `*` and `?` stay inside a segment, `**` crosses segments, case is ignored.

function translate(p: string): string {
  let out = "";
  for (let i = 0; i < p.length; i++) {
    const c = p[i]!;
    if (c === "*" && p[i + 1] === "*") {
      if (p[i + 2] === "/") {
        out += "(?:.*/)?";
        i += 2;
      } else {
        out += ".*";
        i += 1;
      }
    } else if (c === "*") out += "[^/]*";
    else if (c === "?") out += "[^/]";
    else out += c.replace(/[.+^${}()|[\]\\]/g, "\\$&");
  }
  return out;
}

const normalize = (p: string): string => p.replace(/\\/g, "/").replace(/^(\.\/)+/, "").replace(/^\/+/, "");

/** True when an exclusion pattern removes the file (path relative to the source folder, any slash style). */
export function excludes(pattern: string, relativePath: string): boolean {
  const g = normalize(pattern);
  const path = normalize(relativePath);
  if (g === "") return false;
  if (g.includes("/")) return new RegExp("^" + translate(g) + "(?:/.*)?$", "i").test(path);
  const re = new RegExp("^" + translate(g) + "$", "i");
  return path.split("/").some((s) => re.test(s));
}

/** True when any pattern of the list removes the file. */
export const isExcluded = (patterns: readonly string[], path: string): boolean => patterns.some((p) => excludes(p, path));

export interface QuickPattern {
  /** The glob to add. */
  glob: string;
  /** What it is, for the label: extension, documentation or folder. */
  kind: "extension" | "docs" | "folder";
  /** Files of the list it would remove (not already removed). */
  count: number;
}

const DOC_EXTS = [".xml", ".pdb", ".md", ".txt"];

/**
 * Patterns worth offering for a file list: every extension that occurs at least twice or is a debug/doc kind (`*.pdb`, `*.xml`),
 * and every top-level folder that holds files. Patterns that remove nothing new, or are already in `current`, are left out.
 */
export function quickPatterns(paths: readonly string[], current: readonly string[]): QuickPattern[] {
  const remaining = paths.filter((p) => !isExcluded(current, p));
  const byExt = new Map<string, number>();
  const byFolder = new Map<string, number>();
  for (const p of remaining) {
    const n = normalize(p);
    const ext = /\.[^./]+$/.exec(n)?.[0]?.toLowerCase();
    if (ext) byExt.set(ext, (byExt.get(ext) ?? 0) + 1);
    const slash = n.indexOf("/");
    if (slash > 0) {
      const f = n.slice(0, slash);
      byFolder.set(f, (byFolder.get(f) ?? 0) + 1);
    }
  }
  const out: QuickPattern[] = [];
  for (const [ext, count] of byExt) {
    if (count >= 2 || DOC_EXTS.includes(ext)) out.push({ glob: "*" + ext, kind: DOC_EXTS.includes(ext) && ext !== ".pdb" ? "docs" : "extension", count });
  }
  for (const [f, count] of byFolder) out.push({ glob: f + "/**", kind: "folder", count });
  const rank = (q: QuickPattern) => (q.glob === "*.pdb" ? 0 : q.kind === "docs" ? 1 : q.kind === "extension" ? 2 : 3);
  return out.sort((a, b) => rank(a) - rank(b) || b.count - a.count || a.glob.localeCompare(b.glob)).slice(0, 12);
}
