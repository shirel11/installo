// The installer languages Core ships (docs/languages.md) and the texts it knows (the keys of the English language file).
import english from "../../../../Installo.Core/Build/Ui/Languages/en.json";

export interface Language {
  /** Culture name as written in `ui.languages`. */
  culture: string;
  english: string;
  native: string;
  lcid: number;
}

/** The eleven built-in languages, the same list as the schema enum of `ui.languages`. */
export const LANGUAGES: readonly Language[] = [
  { culture: "en", english: "English", native: "English", lcid: 1033 },
  { culture: "he", english: "Hebrew", native: "\u05E2\u05D1\u05E8\u05D9\u05EA", lcid: 1037 },
  { culture: "de", english: "German", native: "Deutsch", lcid: 1031 },
  { culture: "fr", english: "French", native: "Fran\u00E7ais", lcid: 1036 },
  { culture: "es", english: "Spanish", native: "Espa\u00F1ol", lcid: 3082 },
  { culture: "it", english: "Italian", native: "Italiano", lcid: 1040 },
  { culture: "pt-BR", english: "Portuguese (Brazil)", native: "Portugu\u00EAs (Brasil)", lcid: 1046 },
  { culture: "ru", english: "Russian", native: "\u0420\u0443\u0441\u0441\u043A\u0438\u0439", lcid: 1049 },
  { culture: "ar", english: "Arabic", native: "\u0627\u0644\u0639\u0631\u0628\u064A\u0629", lcid: 1025 },
  { culture: "ja", english: "Japanese", native: "\u65E5\u672C\u8A9E", lcid: 1041 },
  { culture: "zh-CN", english: "Chinese (Simplified)", native: "\u7B80\u4F53\u4E2D\u6587", lcid: 2052 },
];

/**
 * The name of a language: English first in the English UI ("Hebrew (עברית)"), the native name first in the Hebrew UI ("עברית (Hebrew)").
 * In the Hebrew UI each name is isolated, so a Latin name next to Hebrew text keeps its order and its parentheses.
 */
export function languageLabel(l: Language, locale: string = "en"): string {
  if (l.native === l.english) return l.english;
  if (locale === "he") return `\u2068${l.native}\u2069 (\u2066${l.english}\u2069)`;
  return `${l.english} (${l.native})`;
}

/** The language a `product.language` value (an LCID number or a culture name) stands for. */
export function languageOf(value: unknown): Language | undefined {
  if (typeof value === "number") return LANGUAGES.find((l) => l.lcid === value);
  if (typeof value === "string" && value !== "") {
    const v = value.toLowerCase();
    if (/^\d+$/.test(v)) return LANGUAGES.find((l) => l.lcid === Number(v));
    return LANGUAGES.find((l) => l.culture.toLowerCase() === v) ?? LANGUAGES.find((l) => l.culture.toLowerCase() === v.split("-")[0]);
  }
  return undefined;
}

/** The texts the installer has, key to English text. */
export const KNOWN_TEXTS: Readonly<Record<string, string>> = Object.fromEntries(Object.entries(english as Record<string, unknown>).filter(([k, v]) => !k.startsWith("_") && typeof v === "string")) as Record<string, string>;

export const KNOWN_KEYS: readonly string[] = Object.keys(KNOWN_TEXTS);

const PLACEHOLDER = /\[[A-Za-z0-9_.]+\]|%[A-Za-z]+%|%\d/g;

/** The placeholders of a text, sorted: a replacement should have the same ones as the original. */
export const placeholdersOf = (text: string): string[] => (text.match(PLACEHOLDER) ?? []).slice().sort();

/** True when the replacement has other placeholders than the original. */
export function placeholdersDiffer(original: string, replacement: string): boolean {
  const a = placeholdersOf(original).join("|");
  const b = placeholdersOf(replacement).join("|");
  return a !== b;
}

/** Known keys that contain the search text (in the key or in the English text), best matches first. */
export function searchTexts(query: string, limit = 8): string[] {
  const q = query.trim().toLowerCase();
  if (q === "") return [];
  const hits = KNOWN_KEYS.filter((k) => k.toLowerCase().includes(q) || KNOWN_TEXTS[k]!.toLowerCase().includes(q));
  hits.sort((a, b) => Number(b.toLowerCase().startsWith(q)) - Number(a.toLowerCase().startsWith(q)) || a.localeCompare(b));
  return hits.slice(0, limit);
}
