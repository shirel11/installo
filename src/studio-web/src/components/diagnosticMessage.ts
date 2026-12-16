// Makes the long messages of the server readable: paths relative to the project folder, and a list of files taken out of the sentence.

/** A message split into the sentence and the files it lists. */
export interface ShapedMessage {
  /** The message without the file list, with the remaining paths relative to the project folder. */
  text: string;
  /** The listed files, relative to the project folder. Empty when the message lists fewer than two. */
  files: string[];
  /** Files the server counted but did not name ("and 10 more"). */
  more: number;
}

const QUOTED_PATH = /'([^'\r\n]*[\\/][^'\r\n]*)'/g;

/** The folder of the project file for a `file:` URI of the host (no trailing separator), or undefined. */
export function projectFolder(uri: string): string | undefined {
  if (!uri.startsWith("file:")) return undefined;
  try {
    const p = decodeURIComponent(new URL(uri).pathname);
    const path = /^\/[A-Za-z]:/.test(p) ? p.slice(1) : p;
    const cut = path.lastIndexOf("/");
    return cut > 0 ? path.slice(0, cut) : undefined;
  } catch {
    return undefined;
  }
}

/** `path` relative to `folder` when it is inside it (separators and case are compared loosely), else unchanged. */
export function relativeTo(path: string, folder: string | undefined): string {
  if (!folder) return path;
  const norm = (x: string) => x.replace(/\\/g, "/").replace(/\/+$/, "");
  const f = norm(folder);
  const p = norm(path);
  if (p.length > f.length && p.slice(0, f.length).toLowerCase() === f.toLowerCase() && p[f.length] === "/") return path.slice(f.length + 1);
  return path;
}

/** The longest run of quoted paths that follow each other as a list (separated by commas or "and"), as indexes into `matches`. */
function longestRun(message: string, matches: RegExpMatchArray[]): [number, number] {
  let best: [number, number] = [0, 0];
  let start = 0;
  for (let i = 1; i <= matches.length; i++) {
    const joined = i < matches.length && /^\s*(?:,\s*)?(?:and\s+)?$/.test(message.slice(matches[i - 1]!.index! + matches[i - 1]![0].length, matches[i]!.index));
    if (!joined) {
      if (i - start > best[1] - best[0]) best = [start, i];
      start = i;
    }
  }
  return best;
}

/** Splits a message into its sentence and the list of quoted files (two or more in a row), and makes the other paths relative to `folder`. */
export function shapeMessage(message: string, folder: string | undefined): ShapedMessage {
  const matches = [...message.matchAll(QUOTED_PATH)];
  const [from, to] = longestRun(message, matches);
  if (to - from >= 2) {
    const first = matches[from]!;
    const last = matches[to - 1]!;
    const lead = message.slice(0, first.index!).replace(/[\s:]+$/, "");
    let tail = message.slice(last.index! + last[0].length);
    const extra = /^\s*(?:,\s*)?and (\d+) more\b\.?/.exec(tail);
    let more = 0;
    if (extra) {
      more = Number(extra[1]);
      tail = tail.slice(extra[0].length);
    }
    tail = tail.replace(/^[\s.,;]+/, "");
    return { text: `${lead}.${tail ? " " + tail : ""}`, files: matches.slice(from, to).map((m) => relativeTo(m[1]!, folder)), more };
  }
  return { text: message.replace(QUOTED_PATH, (_, p: string) => `'${relativeTo(p, folder)}'`), files: [], more: 0 };
}
