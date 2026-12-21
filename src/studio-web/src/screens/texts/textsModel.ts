// Pure helpers of the Translations page: reading `texts`, editing a cell, and the CSV exchange format.
import type { TextEdit, YamlDoc } from "../../doc/yamlDoc";

export interface TextRow {
  key: string;
  /** A plain string: the same in every language. */
  plain: boolean;
  /** Text per language of the project (undefined: no translation). A plain string shows in the default language only. */
  values: Record<string, string | undefined>;
  /**
   * Languages of the project without a value. A key is missing a translation when at least one language has no value and the
   * key is not a single value for all languages; a brand-new key with no text at all counts as missing in every language.
   */
  missing: string[];
}

const RTL = new Set(["he", "ar", "fa", "ur", "yi", "ps", "sd", "ug", "dv"]);

/** True for a language written right to left (by the part of the culture name before the dash). */
export const isRtlCulture = (culture: string): boolean => RTL.has(culture.toLowerCase().split("-")[0] ?? "");

const isObj = (v: unknown): v is Record<string, unknown> => v !== null && typeof v === "object" && !Array.isArray(v);
const asText = (v: unknown): string | undefined => (typeof v === "string" ? v : typeof v === "number" || typeof v === "boolean" ? String(v) : undefined);

/** Finds the entry of a culture in a map, ignoring case. */
function pick(map: Record<string, unknown>, culture: string): string | undefined {
  const exact = asText(map[culture]);
  if (exact !== undefined) return exact;
  const hit = Object.keys(map).find((k) => k.toLowerCase() === culture.toLowerCase());
  return hit === undefined ? undefined : asText(map[hit]);
}

/** The rows of the grid, in file order. */
export function readTexts(raw: unknown, languages: readonly string[]): TextRow[] {
  if (!isObj(raw)) return [];
  const def = languages[0] ?? "en";
  return Object.entries(raw).map(([key, v]) => {
    if (isObj(v)) {
      const values: Record<string, string | undefined> = {};
      for (const l of languages) {
        const text = pick(v, l);
        values[l] = text === "" ? undefined : text;
      }
      return { key, plain: false, values, missing: languages.filter((l) => values[l] === undefined) };
    }
    const text = asText(v) ?? "";
    // A single value for all languages is complete; an empty one (a new key) is missing everywhere.
    return { key, plain: true, values: { [def]: text === "" ? undefined : text }, missing: text === "" ? [...languages] : [] };
  });
}

/** A key name that ends in a number: text1, text2, ... (the first one not taken). */
export function numberedKey(base: string, taken: readonly string[]): string {
  let n = 1;
  while (taken.includes(`${base}${n}`)) n++;
  return `${base}${n}`;
}

/** A row matches a search text in its key or in any of its texts. */
export function rowMatches(row: TextRow, query: string): boolean {
  const q = query.trim().toLowerCase();
  return q === "" || row.key.toLowerCase().includes(q) || Object.values(row.values).some((v) => v?.toLowerCase().includes(q));
}

/** The key an existing entry uses for a culture (keeps the spelling already in the file). */
function keyFor(map: Record<string, unknown>, culture: string): string {
  return Object.keys(map).find((k) => k.toLowerCase() === culture.toLowerCase()) ?? culture;
}

/** Edits that put `value` in the cell of `key` and `culture`. An empty value removes the translation. */
export function setCellEdits(doc: YamlDoc, key: string, culture: string, value: string, languages: readonly string[]): TextEdit[] {
  const def = languages[0] ?? "en";
  const entry = doc.get(["texts", key]);
  if (!isObj(entry)) {
    const current = asText(entry) ?? "";
    if (culture === def || languages.length <= 1) return current === value ? [] : doc.set(["texts", key], value);
    if (value === "") return [];
    const next: Record<string, string> = {};
    if (current !== "") next[def] = current;
    next[culture] = value;
    const ordered: Record<string, string> = {};
    for (const l of languages) if (next[l] !== undefined) ordered[l] = next[l]!;
    return doc.replace(["texts", key], ordered);
  }
  const k = keyFor(entry, culture);
  if (value === "") {
    if (!(k in entry)) return [];
    const others = Object.keys(entry).filter((x) => x !== k);
    return others.length === 0 ? doc.replace(["texts", key], "") : doc.remove(["texts", key, k], false);
  }
  return asText(entry[k]) === value ? [] : doc.set(["texts", key, k], value);
}

/** Edits that add an empty key at the end of `texts`. */
export function addKeyEdits(doc: YamlDoc, key: string): TextEdit[] {
  const now = doc.get(["texts"]);
  return isObj(now) && Object.keys(now).length > 0 ? doc.insertKey(["texts"], key, "") : doc.set(["texts"], { [key]: "" });
}

// ---------------------------------------------------------------------------------------------- CSV

/** One CSV text: a header (key, then one column per language) and one line per key. Starts with a byte order mark so Excel reads Hebrew. */
export function toCsv(rows: readonly TextRow[], languages: readonly string[], builtIn: readonly BuiltInGroup[] = []): string {
  const q = (s: string) => (/[",\r\n;]/.test(s) || s !== s.trim() ? `"${s.replace(/"/g, '""')}"` : s);
  const def = languages[0] ?? "en";
  const lines = [["key", ...languages].map(q).join(",")];
  for (const r of rows) lines.push([r.key, ...languages.map((l) => (r.plain ? (l === def ? (r.values[def] ?? "") : "") : (r.values[l] ?? "")))].map(q).join(","));
  // Built-in texts follow with the key `builtin:<Key>` (a colon cannot be in a text key) and the text in use: the edit, else the shipped one.
  for (const g of builtIn) for (const r of g.rows) lines.push([BUILTIN_PREFIX + r.key, ...languages.map((l) => effectiveText(r, l))].map(q).join(","));
  return "\uFEFF" + lines.join("\r\n") + "\r\n";
}

/** Parses CSV text (comma or semicolon separated, quotes doubled). The delimiter is taken from the first line. */
export function parseCsv(input: string): string[][] {
  const textIn = input.replace(/^\uFEFF/, "");
  const firstLine = textIn.split(/\r?\n/, 1)[0] ?? "";
  const delimiter = firstLine.includes(",") ? "," : firstLine.includes(";") ? ";" : ",";
  const rows: string[][] = [];
  let row: string[] = [];
  let field = "";
  let quoted = false;
  for (let i = 0; i < textIn.length; i++) {
    const c = textIn[i]!;
    if (quoted) {
      if (c === '"') {
        if (textIn[i + 1] === '"') {
          field += '"';
          i++;
        } else quoted = false;
      } else field += c;
    } else if (c === '"' && field === "") quoted = true;
    else if (c === delimiter) {
      row.push(field);
      field = "";
    } else if (c === "\n" || c === "\r") {
      if (c === "\r" && textIn[i + 1] === "\n") i++;
      row.push(field);
      field = "";
      if (row.some((x) => x !== "")) rows.push(row);
      row = [];
    } else field += c;
  }
  row.push(field);
  if (row.some((x) => x !== "")) rows.push(row);
  return rows;
}

export interface CsvImport {
  /** Cells to write: key, culture, text. */
  cells: Array<{ key: string; culture: string; value: string }>;
  keys: number;
  /** Columns that are not a language of the project. */
  ignored: string[];
}

/** Reads a CSV of the export format. Only columns named like a language of the project are used. */
export function readCsv(input: string, languages: readonly string[]): CsvImport {
  const rows = parseCsv(input);
  const header = rows[0] ?? [];
  const result: CsvImport = { cells: [], keys: 0, ignored: [] };
  const columns = header.map((h) => languages.find((l) => l.toLowerCase() === h.trim().toLowerCase()));
  header.forEach((h, i) => {
    if (i > 0 && !columns[i] && h.trim() !== "") result.ignored.push(h.trim());
  });
  for (const row of rows.slice(1)) {
    const key = (row[0] ?? "").trim();
    if (key === "") continue;
    result.keys++;
    row.forEach((value, i) => {
      const culture = columns[i];
      if (i > 0 && culture && value !== "") result.cells.push({ key, culture, value });
    });
  }
  return result;
}

// ---------------------------------------------------------------------------------------------- built-in texts

/**
 * The built-in installer texts (titles, subtitles, buttons, labels of every screen). An edit is an override stored in the project as
 * `ui.strings.<culture>.<Key>` (for example `ui.strings.he.Eui.WelcomeTitle`), which the build and the preview already apply.
 */
export interface BuiltInCatalog {
  groups: Array<{ id: string; texts: Array<{ key: string; texts: Record<string, string> }> }>;
}

export interface BuiltInRow {
  /** The key of `ui.strings`, for example `Eui.WelcomeTitle`. */
  key: string;
  /** Shipped text per culture. */
  defaults: Record<string, string>;
  /** Text the project overrides, per language of the project (undefined: the shipped text is used). */
  overrides: Record<string, string | undefined>;
}

export interface BuiltInGroup {
  /** Screen id from the server, for example `welcome`. */
  id: string;
  rows: BuiltInRow[];
}

/** Prefix of a built-in key in the CSV exchange format. */
export const BUILTIN_PREFIX = "builtin:";

/** The shipped text of a row for a culture (English when the language has none). */
export function defaultText(row: BuiltInRow, culture: string): string {
  const hit = row.defaults[culture] ?? Object.entries(row.defaults).find(([k]) => k.toLowerCase() === culture.toLowerCase())?.[1];
  return hit ?? row.defaults["en"] ?? "";
}

/** The text in use: the override, else the shipped text. */
export function effectiveText(row: BuiltInRow, culture: string): string {
  return row.overrides[culture] ?? defaultText(row, culture);
}

/** True when the project overrides the text in this language. */
export const isModified = (row: BuiltInRow, culture: string): boolean => row.overrides[culture] !== undefined;

/** The groups and rows of the server catalog, with the overrides of `ui.strings` of the project. */
export function readBuiltIn(catalog: BuiltInCatalog | undefined, rawStrings: unknown, languages: readonly string[]): BuiltInGroup[] {
  if (!catalog) return [];
  const strings = isObj(rawStrings) ? rawStrings : {};
  const byCulture = (culture: string): Record<string, unknown> => {
    const hit = Object.keys(strings).find((k) => k.toLowerCase() === culture.toLowerCase());
    const v = hit === undefined ? undefined : strings[hit];
    return isObj(v) ? v : {};
  };
  const maps = Object.fromEntries(languages.map((l) => [l, byCulture(l)]));
  return catalog.groups.map((g) => ({
    id: g.id,
    rows: g.texts.map((t) => ({
      key: t.key,
      defaults: t.texts,
      overrides: Object.fromEntries(languages.map((l) => [l, asText(maps[l]![t.key])])),
    })),
  }));
}

/** A row matches a search text in its key, its shipped text in any language of the project, or its override. */
export function builtInMatches(row: BuiltInRow, query: string, languages: readonly string[]): boolean {
  const q = query.trim().toLowerCase();
  return q === "" || row.key.toLowerCase().includes(q) || languages.some((l) => effectiveText(row, l).toLowerCase().includes(q) || defaultText(row, l).toLowerCase().includes(q));
}

/** The path of an override. */
const overridePath = (culture: string, key: string): string[] => ["ui", "strings", culture, key];

/** The culture spelling already used under `ui.strings` (case-insensitive), else the given one. */
function stringsCulture(doc: YamlDoc, culture: string): string {
  const now = doc.get(["ui", "strings"]);
  return (isObj(now) ? Object.keys(now).find((k) => k.toLowerCase() === culture.toLowerCase()) : undefined) ?? culture;
}

/** Edits that remove the override of a text, so the shipped text is used again. */
export function resetBuiltInEdits(doc: YamlDoc, key: string, culture: string): TextEdit[] {
  const path = overridePath(stringsCulture(doc, culture), key);
  return doc.has(path) ? doc.remove(path) : [];
}

/** Edits that put `value` in the cell. A value equal to the shipped text, or empty, removes the override. */
export function setBuiltInEdits(doc: YamlDoc, row: BuiltInRow, culture: string, value: string): TextEdit[] {
  if (value === "" || value === defaultText(row, culture)) return resetBuiltInEdits(doc, row.key, culture);
  const path = overridePath(stringsCulture(doc, culture), row.key);
  return asText(doc.get(path)) === value ? [] : doc.set(path, value);
}

/** Separates the cells of a CSV import into project texts and built-in texts (keys `builtin:<Key>` that the catalog knows). */
export function splitBuiltInCells(
  cells: ReadonlyArray<{ key: string; culture: string; value: string }>,
  groups: readonly BuiltInGroup[],
): { texts: Array<{ key: string; culture: string; value: string }>; builtIn: Array<{ row: BuiltInRow; culture: string; value: string }> } {
  const known = new Map(groups.flatMap((g) => g.rows).map((r) => [r.key, r] as const));
  const texts: Array<{ key: string; culture: string; value: string }> = [];
  const builtIn: Array<{ row: BuiltInRow; culture: string; value: string }> = [];
  for (const c of cells) {
    if (!c.key.startsWith(BUILTIN_PREFIX)) texts.push(c);
    else {
      const row = known.get(c.key.slice(BUILTIN_PREFIX.length));
      if (row) builtIn.push({ row, culture: c.culture, value: c.value });
    }
  }
  return { texts, builtIn };
}
