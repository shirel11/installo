// Reads the text of a .reg file (Windows Registry Editor export) into `registry:` entries. Runs in the browser: no files are touched.

export type RegType = "string" | "expandString" | "dword" | "qword" | "multiString" | "binary";

/** One `registry:` item as it is written to the YAML. */
export interface RegEntry {
  root: string;
  key: string;
  /** Left out for the default value of the key. */
  name?: string;
  value: string | number;
  /** Left out for plain text. */
  type?: RegType;
}

export interface RegParseResult {
  entries: RegEntry[];
  /** Lines the project cannot express: deletions, values of a type Installo does not know, keys without a value. */
  skipped: number;
}

const ROOTS: Record<string, string> = {
  HKEY_LOCAL_MACHINE: "HKLM",
  HKEY_CURRENT_USER: "HKCU",
  HKEY_CLASSES_ROOT: "HKCR",
  HKEY_USERS: "HKU",
  HKLM: "HKLM",
  HKCU: "HKCU",
  HKCR: "HKCR",
  HKU: "HKU",
};

/** Decodes the bytes of a .reg file: UTF-16 with a byte order mark (what regedit writes), otherwise UTF-8. */
export function decodeReg(buf: ArrayBuffer): string {
  const bytes = new Uint8Array(buf);
  if (bytes.length >= 2 && bytes[0] === 0xff && bytes[1] === 0xfe) return new TextDecoder("utf-16le").decode(bytes.subarray(2));
  if (bytes.length >= 2 && bytes[0] === 0xfe && bytes[1] === 0xff) return new TextDecoder("utf-16be").decode(bytes.subarray(2));
  const text = new TextDecoder("utf-8").decode(bytes);
  return text.charCodeAt(0) === 0xfeff ? text.slice(1) : text;
}

/** Reads a double quoted .reg string starting at the opening quote of `s`. Returns the text and what follows the closing quote. */
function readQuoted(s: string): { text: string; rest: string } | undefined {
  if (s[0] !== '"') return undefined;
  let out = "";
  for (let i = 1; i < s.length; i++) {
    const c = s[i]!;
    if (c === "\\" && i + 1 < s.length) {
      out += s[i + 1];
      i++;
    } else if (c === '"') return { text: out, rest: s.slice(i + 1) };
    else out += c;
  }
  return undefined;
}

const hexBytes = (s: string): number[] | undefined => {
  const parts = s.split(",").map((x) => x.trim()).filter((x) => x !== "");
  const out: number[] = [];
  for (const p of parts) {
    if (!/^[0-9A-Fa-f]{1,2}$/.test(p)) return undefined;
    out.push(parseInt(p, 16));
  }
  return out;
};

/** UTF-16LE bytes to text, up to the terminating zero (or all of it). */
const utf16 = (bytes: number[]): string => {
  let out = "";
  for (let i = 0; i + 1 < bytes.length; i += 2) {
    const code = bytes[i]! | (bytes[i + 1]! << 8);
    out += String.fromCharCode(code);
  }
  return out;
};

function parseValue(raw: string): { value: string | number; type?: RegType } | undefined {
  const v = raw.trim();
  if (v.startsWith('"')) {
    const q = readQuoted(v);
    return q ? { value: q.text } : undefined;
  }
  const dword = /^dword:([0-9A-Fa-f]{1,8})$/i.exec(v);
  if (dword) return { value: parseInt(dword[1]!, 16), type: "dword" };
  const hex = /^hex(?:\(([0-9A-Fa-f]+)\))?:(.*)$/is.exec(v);
  if (hex) {
    const kind = (hex[1] ?? "3").toLowerCase();
    const bytes = hexBytes(hex[2]!);
    if (!bytes) return undefined;
    if (kind === "3") return { value: bytes.map((b) => b.toString(16).padStart(2, "0")).join(""), type: "binary" };
    if (kind === "2") return { value: utf16(bytes).replace(/\0+$/, ""), type: "expandString" };
    if (kind === "7") {
      const items = utf16(bytes).split("\0");
      // The list ends with an empty item and a terminator.
      while (items.length > 0 && items[items.length - 1] === "") items.pop();
      return { value: items.join("\n"), type: "multiString" };
    }
    if (kind === "b") {
      let n = 0n;
      for (let i = Math.min(bytes.length, 8) - 1; i >= 0; i--) n = (n << 8n) | BigInt(bytes[i]!);
      // A 64 bit number can exceed what a JavaScript number keeps exactly: keep the digits as text then.
      return n <= BigInt(Number.MAX_SAFE_INTEGER) ? { value: Number(n), type: "qword" } : { value: n.toString(), type: "qword" };
    }
    return undefined;
  }
  return undefined;
}

/** Joins lines that end with a backslash (long hex values) and drops comments and the header. */
function logicalLines(text: string): string[] {
  const out: string[] = [];
  let pending = "";
  for (const line of text.split(/\r?\n/)) {
    const t = pending === "" ? line.trim() : line.trim();
    if (pending === "" && (t === "" || t.startsWith(";"))) continue;
    if (t.endsWith("\\") && /^(?:"[^"]*"|@)\s*=\s*hex/i.test(pending + t) ) {
      pending += t.slice(0, -1);
      continue;
    }
    if (pending !== "") {
      out.push(pending + t);
      pending = "";
    } else out.push(t);
  }
  if (pending !== "") out.push(pending);
  return out;
}

/** Parses a .reg file. Keys become `root` and `key`; a value of a deleted key or a deleted value is skipped. */
export function parseReg(text: string): RegParseResult {
  const entries: RegEntry[] = [];
  let skipped = 0;
  let current: { root: string; key: string } | undefined;
  let currentHadValue = false;
  const closeKey = () => {
    if (current && !currentHadValue) skipped++;
  };
  for (const line of logicalLines(text)) {
    if (/^(Windows Registry Editor Version|REGEDIT4)/i.test(line)) continue;
    if (line.startsWith("[")) {
      closeKey();
      currentHadValue = false;
      const inner = line.replace(/^\[/, "").replace(/\]\s*$/, "");
      if (inner.startsWith("-")) {
        current = undefined;
        skipped++;
        continue;
      }
      const slash = inner.indexOf("\\");
      const hive = ROOTS[(slash < 0 ? inner : inner.slice(0, slash)).toUpperCase()];
      if (!hive || slash < 0) {
        current = undefined;
        skipped++;
        continue;
      }
      current = { root: hive, key: inner.slice(slash + 1) };
      continue;
    }
    if (!current) {
      if (line !== "") skipped++;
      continue;
    }
    let name: string | undefined;
    let rest: string;
    if (line.startsWith("@")) {
      const eq = line.indexOf("=");
      if (eq < 0) continue;
      rest = line.slice(eq + 1);
    } else {
      const q = readQuoted(line);
      if (!q) {
        skipped++;
        continue;
      }
      name = q.text;
      const eq = q.rest.indexOf("=");
      if (eq < 0) {
        skipped++;
        continue;
      }
      rest = q.rest.slice(eq + 1);
    }
    if (rest.trim() === "-") {
      skipped++;
      continue;
    }
    const parsed = parseValue(rest);
    if (!parsed) {
      skipped++;
      continue;
    }
    currentHadValue = true;
    const entry: RegEntry = { root: current.root, key: current.key, ...(name ? { name } : {}), value: parsed.value, ...(parsed.type ? { type: parsed.type } : {}) };
    entries.push(entry);
  }
  closeKey();
  return { entries, skipped };
}
