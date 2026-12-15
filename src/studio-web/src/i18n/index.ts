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

/** Puts left-to-right isolates around the code tokens of a Hebrew template (placeholders such as {name} are left alone). */
export function isolateTokens(template: string): string {
  return template.replace(TOKEN, (m) => (m.startsWith("{") ? m : LRI + m + PDI));
}

/** A file size such as "4.9 KB" given as a parameter: kept as one left-to-right unit in Hebrew text so it is not flipped to "KB 4.9". */
const SIZE = /^\d+(?:\.\d+)? (?:B|KB|MB|GB)$/;

const isolated = new Map<string, string>();

/**
 * Translator: `{name}` placeholders are replaced from params. A plural is written `{count|one text|other text}`;
 * the first text is used when the number is 1, the second otherwise, and `#` stands for the number itself.
 * Hebrew templates get their code tokens isolated (see TOKEN). Falls back to English, then to the key.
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
        return locale === "he" && SIZE.test(v) ? LRI + v + PDI : v;
      });
  };
}

export const isRtl = (locale: Locale): boolean => locale === "he";
