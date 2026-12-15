// Client-side localization of the diagnostics and suggestions that the server sends in English.
// The Hebrew catalog (he/diagnostics.ts) is keyed by diagnostic code; the specific values of a message (names, paths, values) are
// taken from its quoted parts and shown as left-to-right details, and the original message always stays available.
import type { Locale } from "../host/protocol";
import { heDiagnostics } from "./he/diagnostics";
import { isolateTokens, makeT } from "./index";

/** What a Hebrew UI shows for a diagnostic: the Hebrew sentence and the specific values from the original message. */
export interface LocalizedDiagnostic {
  /** The Hebrew explanation (code tokens already isolated). */
  text: string;
  /** Quoted values of the original message (file names, keys, values), to show left to right. */
  details: string[];
}

export interface DiagnosticInput {
  /** `INSxxxx`, an ICE name, or absent. */
  code?: string | undefined;
  /** The English message as the server (or the YAML parser) sent it. */
  message: string;
  /** For a YAML syntax error: the parser's error code, such as DUPLICATE_KEY. */
  yamlCode?: string | undefined;
}

/** Whether the Hebrew catalog explains this code. */
export const hasHebrewDiagnostic = (code: string | undefined): boolean => code !== undefined && Object.hasOwn(heDiagnostics, code.toUpperCase());

const QUOTED = /(?<![\w])(?:'([^'\n]{1,80})'|`([^`\n]{1,80})`|"([^"\n]{1,80})")(?![\w])/g;

/** The quoted parts of an English message, without duplicates (at most `max`). */
export function extractDetails(message: string, max = 4): string[] {
  const out: string[] = [];
  for (const m of message.matchAll(QUOTED)) {
    const v = (m[1] ?? m[2] ?? m[3] ?? "").trim();
    if (v !== "" && !out.includes(v)) out.push(v);
    if (out.length >= max) break;
  }
  return out;
}

/** The Hebrew form of a diagnostic, or undefined when the UI is not Hebrew or nothing explains it (show the message as it is). */
export function localizeDiagnostic(locale: Locale, d: DiagnosticInput): LocalizedDiagnostic | undefined {
  if (locale !== "he") return undefined;
  const t = makeT("he");
  if (d.yamlCode !== undefined) {
    const key = `yaml.${d.yamlCode}`;
    const known = (t as (k: string) => string)(key) !== key;
    const base = known ? (t as (k: string) => string)(key) : t("yaml.generic");
    const at = /line (\d+), column (\d+)/.exec(d.message);
    return { text: at ? `${base} (${t("yaml.at", { line: at[1] ?? "", column: at[2] ?? "" })})` : base, details: [] };
  }
  const code = d.code?.toUpperCase();
  if (code === undefined) return undefined;
  const sentence = heDiagnostics[code];
  if (sentence !== undefined) return { text: isolateTokens(sentence), details: extractDetails(d.message) };
  if (/^ICE\d+$/.test(code)) return { text: t("diag.ice"), details: [] };
  return undefined;
}

// ------------------------------------------------------------------------------------------------ suggestions

/** The parts of a suggestion that the Overview shows. */
export interface SuggestionLike {
  kind: string;
  title: string;
  reason: string;
}

export interface LocalizedSuggestion {
  title: string;
  reason: string;
  /** The English reason of the server, kept because it names the specific files and values. */
  original: string;
}

const TITLE_PATTERNS: Record<string, { re: RegExp; key: string; param: string }[]> = {
  service: [{ re: /^Install (.+) as a Windows service$/, key: "sug.kind.service.title", param: "name" }],
  firewall: [{ re: /^Allow inbound TCP (.+) for the web app$/, key: "sug.kind.firewall.title", param: "ports" }],
  license: [{ re: /^Show (.+) on the license page$/, key: "sug.kind.license.title", param: "name" }],
  mainExecutable: [
    { re: /^Add (.+) to PATH$/, key: "sug.kind.mainExecutable.path", param: "name" },
    { re: /^Start menu shortcut for (.+)$/, key: "sug.kind.mainExecutable.shortcut", param: "name" },
  ],
  configFile: [{ re: /^(.+): set values at install time$/, key: "sug.kind.configFile.title", param: "name" }],
};

/** Titles with no value in them, one per kind. */
const FIXED_TITLES: Record<string, string> = {
  urlReservation: "sug.kind.urlReservation.title",
  icon: "sug.kind.icon.title",
  signing: "sug.kind.signing.title",
  files: "sug.kind.files.title",
};

/** Hebrew title and reason of a suggestion by its kind; undefined when the UI is not Hebrew or the kind is not known (show it as it is). */
export function localizeSuggestion(locale: Locale, s: SuggestionLike): LocalizedSuggestion | undefined {
  if (locale !== "he") return undefined;
  const t = makeT("he") as (key: string, params?: Record<string, string | number>) => string;
  const reasonKey = `sug.kind.${s.kind}.reason`;
  if (t(reasonKey) === reasonKey) return undefined;
  let title: string | undefined;
  for (const p of TITLE_PATTERNS[s.kind] ?? []) {
    const m = p.re.exec(s.title);
    if (m) {
      title = t(p.key, { [p.param]: m[1] ?? "" });
      break;
    }
  }
  if (title === undefined && FIXED_TITLES[s.kind]) title = t(FIXED_TITLES[s.kind]!);
  if (title === undefined && s.kind === "prerequisite") title = t("sug.kind.prerequisite.title", { name: s.title });
  if (title === undefined) title = s.title;
  return { title, reason: t(reasonKey), original: s.reason };
}
