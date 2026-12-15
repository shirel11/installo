import { en, type StringKey } from "./en";
import { he } from "./he";
import type { Locale } from "../host/protocol";

export type { StringKey };
export type TFunction = (key: StringKey, params?: Record<string, string | number>) => string;

const tables: Record<Locale, Record<StringKey, string>> = { en, he };

const LRI = "\u2066";
const PDI = "\u2069";

/**
 * Code-like Latin tokens that sit inside a Hebrew sentence: a `${text:key}` reference, a #RRGGBB color, a [PROPERTY], a file extension
 * such as .sln, a dotted name such as ui.strings, a version such as 1.4.0. Without isolation the bidi algorithm moves their
 * punctuation to the wrong end ("(text:key)$", "RRGGBB#").
 */
const TOKEN = /\$\{[^}]*\}|#[0-9A-Fa-f]{3,8}\b|\[[A-Za-z_%][A-Za-z0-9_%.]*\]|(?<![\w.])\.[A-Za-z][A-Za-z0-9]{1,5}\b|\b[A-Za-z][\w-]*(?:[.:][\w-]+)+\b|\b\d+(?:\.\d+)+\b/g;

/**
 * Puts left-to-right isolates around the code of a Hebrew template. Two passes: (1) a run of Latin words that holds a code-like word
 * (a path, a flag, a name with symbols) becomes one left-to-right unit; (2) the remaining ${...}, #RRGGBB, [PROPERTY], .ext, dotted
 * names and versions are wrapped one by one. Placeholders such as {name} are left alone (their values are isolated by the translator).
 */
export function isolateTokens(template: string): string {
  const runs = isolateCodeRuns(template);
  return runs
    .split(/(\u2066[^\u2069]*\u2069)/)
    .map((part, i) => (i % 2 === 1 ? part : part.replace(TOKEN, (m) => (m.startsWith("{") ? m : LRI + m + PDI))))
    .join("");
}

const HEBREW_LETTER = /[\u0590-\u05FF]/;
const WORDY = /[A-Za-z0-9]/;
/** A Latin word whose punctuation would flip in Hebrew text: a path, a flag, a name with symbols (/i, %V, C:\dir, A=B, Ctrl+K, @Name). */
const CODEY = /[\\/%@&<>=+*~#$_:\[\]]|^-{1,2}[A-Za-z]|[A-Za-z0-9]\.[A-Za-z0-9*]/;
const PLACEHOLDER = /\{\w+\}/g;

/** The number of characters at the end of `chunk` that belong to the sentence, not to the code: final punctuation and an unbalanced ")". */
function trailingPunctuation(chunk: string): number {
  let n = 0;
  while (n < chunk.length) {
    const c = chunk[chunk.length - 1 - n]!;
    if (c === "." && chunk[chunk.length - 2 - n] === ".") break; // an ellipsis is part of the text, not the end of the sentence
    if (".,;:!?".includes(c)) n++;
    else if (c === ")" && (chunk.match(/\)/g)?.length ?? 0) > (chunk.match(/\(/g)?.length ?? 0)) n++;
    else break;
  }
  return n;
}

/** The number of characters at the start of `chunk` that belong to the sentence: an unbalanced "(". */
function leadingPunctuation(chunk: string): number {
  let n = 0;
  while (n < chunk.length && chunk[n] === "(" && (chunk.match(/\(/g)?.length ?? 0) > (chunk.match(/\)/g)?.length ?? 0)) n++;
  return n;
}

/**
 * First pass of isolateTokens: a run of Latin words (no Hebrew) that holds at least one code-like word is wrapped as one
 * left-to-right unit, so the words keep their order. Sentence punctuation around the run (a final period, an unbalanced bracket)
 * stays outside. Text that is already isolated or marked by hand (U+200E, U+200F) is left alone.
 */
function isolateCodeRuns(text: string): string {
  const parts = text.split(/(\s+)/);
  const plain = (c: string): boolean => {
    const bare = c.replace(PLACEHOLDER, "x");
    return bare !== "" && WORDY.test(bare) && !HEBREW_LETTER.test(bare) && !/[{}\u2066-\u2069\u200E\u200F]/.test(bare);
  };
  let i = 0;
  while (i < parts.length) {
    if (!plain(parts[i]!)) {
      i += 2;
      continue;
    }
    let j = i;
    // The run goes on over the following Latin words, and stops after a word that ends the sentence.
    while (j + 2 < parts.length && plain(parts[j + 2]!) && !/[.!?]$/.test(parts[j]!)) j += 2;
    let codey = false;
    for (let k = i; k <= j; k += 2) {
      const chunk = parts[k]!.replace(PLACEHOLDER, "x");
      const core = chunk.slice(0, chunk.length - trailingPunctuation(chunk));
      if (CODEY.test(core)) codey = true;
    }
    if (codey) {
      const first = parts[i]!;
      const last = parts[j]!;
      const lead = leadingPunctuation(first);
      const tail = trailingPunctuation(last);
      if (i === j) parts[i] = first.slice(0, lead) + LRI + first.slice(lead, first.length - tail) + PDI + first.slice(first.length - tail);
      else {
        parts[i] = first.slice(0, lead) + LRI + first.slice(lead);
        parts[j] = last.slice(0, last.length - tail) + PDI + last.slice(last.length - tail);
      }
    }
    i = j + 2;
  }
  return parts.join("");
}

const HEBREW = /[\u0590-\u05FF]/;
const LATIN = /[A-Za-z]/;
const ISOLATES = /[\u2066-\u2069]/;

/**
 * Whether a parameter value is a Latin or code-like token (a ${ref}, a [PROPERTY], a path, a file name, a version, a color, a YAML key,
 * a size such as "4.9 KB"). In a Hebrew sentence such a value is wrapped in left-to-right isolates so its punctuation stays where it was written.
 * Plain numbers, values with Hebrew letters and values that are already isolated are left alone.
 */
export function needsIsolation(value: string): boolean {
  return value !== "" && (LATIN.test(value) || /\d[.:/\\]\d/.test(value)) && !HEBREW.test(value) && !ISOLATES.test(value);
}

/** Wraps a code-like value for use inside Hebrew text (see needsIsolation). */
export function isolateValue(value: string): string {
  return needsIsolation(value) ? LRI + value + PDI : value;
}

const isolated = new Map<string, string>();

/**
 * Translator: `{name}` placeholders are replaced from params. A plural is written `{count|one text|other text}`;
 * the first text is used when the number is 1, the second otherwise, and `#` stands for the number itself.
 * Hebrew templates get their code tokens isolated (see TOKEN), and so do code-like parameter values (see needsIsolation); English output is unchanged. Falls back to English, then to the key.
 */
export function makeT(locale: Locale): TFunction {
  const table = tables[locale] ?? en;
  return (key, params) => {
    let raw = table[key] ?? en[key] ?? key;
    if (locale === "he" && table[key] !== undefined) {
      const hit = isolated.get(key);
      if (hit !== undefined) raw = hit;
      else {
        raw = isolateTokens(raw);
        isolated.set(key, raw);
      }
    }
    if (!params) return raw;
    return raw
      .replace(/\{(\w+)\|([^{}|]*)\|([^{}|]*)\}/g, (_, n: string, one: string, other: string) => {
        const v = params[n];
        return (Number(v) === 1 ? one : other).replace(/#/g, String(v));
      })
      .replace(/\{(\w+)\}/g, (_, n: string) => {
        const v = String(params[n] ?? `{${n}}`);
        return locale === "he" ? isolateValue(v) : v;
      });
  };
}

export const isRtl = (locale: Locale): boolean => locale === "he";
