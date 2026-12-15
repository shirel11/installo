// Text keys on the canvas: a text that is `${text:key}` is drawn with the translation of the language the canvas shows, and an in-place edit of it
// changes that translation (the `texts:` entry) and leaves the reference alone.
import type { TextEdit, YamlDoc } from "../doc/yamlDoc";
import type { Path } from "../screens/experience/blocks";

const isObj = (v: unknown): v is Record<string, unknown> => v !== null && typeof v === "object" && !Array.isArray(v);
const REF = /\$\{text:([^}]+)\}/g;

/** The key when the whole value is one reference, otherwise `undefined`. */
export function wholeKey(value: string): string | undefined {
  const m = /^\$\{text:([^}]+)\}$/.exec(value.trim());
  return m?.[1];
}

/** The translation key of `entry` that serves `lang` (`he` serves `he`, `he-IL`...), if the entry is a map. */
export function languageKey(entry: unknown, lang: string): string | undefined {
  if (!isObj(entry)) return undefined;
  const keys = Object.keys(entry);
  return keys.find((k) => k.toLowerCase() === lang) ?? keys.find((k) => k.toLowerCase().startsWith(lang + "-"));
}

/** The text of one entry in `lang`: the translation, the plain string, or the first translation as a fallback. */
export function textIn(entry: unknown, lang: string): string | undefined {
  if (typeof entry === "string") return entry;
  if (!isObj(entry)) return undefined;
  const k = languageKey(entry, lang);
  const pick = k ? entry[k] : Object.values(entry)[0];
  return typeof pick === "string" ? pick : undefined;
}

/** Replaces every `${text:key}` of a text with its translation in `lang`; unknown keys stay as they are. */
export function resolveTextKeys(texts: unknown, lang: string): (text: string) => string {
  const map = isObj(texts) ? texts : {};
  return (text) => (text.includes("${text:") ? text.replace(REF, (m, key: string) => textIn(map[key], lang) ?? m) : text);
}

/** Where an edit of the text of `key` in `lang` is written: the plain string, or the language's entry of the map (new when it has none). */
export function translationPath(texts: unknown, key: string, lang: string): Path {
  const entry = isObj(texts) ? texts[key] : undefined;
  if (isObj(entry)) return ["texts", key, languageKey(entry, lang) ?? lang];
  return ["texts", key];
}

/** The base of a culture name: `he-IL` and `he` are both `he`. */
export const baseCulture = (culture: string): string => culture.toLowerCase().split("-")[0] ?? "";

/** The reference to a text key as it is written in a text. */
export const keyRef = (key: string): string => "${text:" + key + "}";

/** Edits that add the entry `texts.<key>` (a text per language), creating `texts` when the project has none. */
export function addTextEntryEdits(doc: YamlDoc, key: string, entry: Record<string, string>): TextEdit[] {
  const now = doc.get(["texts"]);
  return isObj(now) && Object.keys(now).length > 0 ? doc.insertKey(["texts"], key, entry) : doc.set(["texts"], { [key]: entry });
}
