// Adding a translatable text from an input: the languages of the project, a key suggested from the typed text, and the edit
// that writes the entry into `texts` (the same shape the Translations screen writes).
import type { TextEdit, YamlDoc } from "../doc/yamlDoc";
import { languageOf } from "../screens/look/languages";

const isObj = (v: unknown): v is Record<string, unknown> => v !== null && typeof v === "object" && !Array.isArray(v);

/** The languages of the project: `ui.languages`, else the product language, else English. The first is the default language. */
export function projectLanguages(doc: YamlDoc): string[] {
  const v = doc.get(["ui", "languages"]);
  const listed = Array.isArray(v) ? v.filter((x): x is string => typeof x === "string" && x !== "") : [];
  if (listed.length > 0) return listed;
  return [languageOf(doc.get(["product", "language"]))?.culture ?? "en"];
}

/** The keys already in `texts`. */
export function existingTextKeys(doc: YamlDoc): string[] {
  const t = doc.get(["texts"]);
  return isObj(t) ? Object.keys(t) : [];
}

/**
 * A key suggested from a text: lower case words joined by underscores (snake_case), at most 4 words, unique among `taken`
 * (a number is added when the name is used). A text with no Latin words (Hebrew only) gives `text`.
 */
export function suggestTextKey(text: string, taken: Iterable<string>): string {
  const words = text
    .normalize("NFKD")
    .replace(/\$\{[^}]*\}|\[[^\]]*\]/g, " ")
    .replace(/[^\p{L}\p{N}]+/gu, " ")
    .trim()
    .toLowerCase()
    .split(/\s+/)
    .filter((w) => /^[a-z0-9]+$/.test(w))
    .slice(0, 4);
  const base = words.length > 0 ? words.join("_") : "text";
  const used = new Set([...taken].map((k) => k.toLowerCase()));
  if (!used.has(base)) return base;
  for (let n = 2; ; n++) if (!used.has(`${base}_${n}`)) return `${base}_${n}`;
}

export type KeyProblem = "empty" | "chars" | "taken";

/** Why a key cannot be used: empty, a character that does not belong in a reference (`}`, `:`, spaces), or already in `texts`. */
export function keyProblem(key: string, taken: Iterable<string>): KeyProblem | undefined {
  if (key.trim() === "") return "empty";
  if (!/^[A-Za-z0-9_.-]+$/.test(key)) return "chars";
  return [...taken].some((k) => k.toLowerCase() === key.toLowerCase()) ? "taken" : undefined;
}

/** The reference to a text key as it is written in a value. */
export const textRef = (key: string): string => "${text:" + key + "}";

/**
 * Edits that add `texts.<key>`: a plain string when the project has one language, otherwise one entry per language that has a
 * value, in the order of the project languages. A language left empty is not written (the Translations screen shows it as missing).
 */
export function addTranslationEdits(doc: YamlDoc, key: string, values: Readonly<Record<string, string>>, languages: readonly string[]): TextEdit[] {
  const entry: Record<string, string> = {};
  for (const l of languages) if ((values[l] ?? "").trim() !== "") entry[l] = values[l]!;
  const value: string | Record<string, string> = languages.length <= 1 ? (entry[languages[0] ?? ""] ?? "") : entry;
  const now = doc.get(["texts"]);
  return isObj(now) && Object.keys(now).length > 0 ? doc.insertKey(["texts"], key, value) : doc.set(["texts"], { [key]: value });
}
