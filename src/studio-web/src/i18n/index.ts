import { en, type StringKey } from "./en";
import { he } from "./he";
import type { Locale } from "../host/protocol";

export type { StringKey };
export type TFunction = (key: StringKey, params?: Record<string, string | number>) => string;

const tables: Record<Locale, Record<StringKey, string>> = { en, he };

/** Translator: `{name}` placeholders are replaced from params. Falls back to English, then to the key. */
export function makeT(locale: Locale): TFunction {
  const table = tables[locale] ?? en;
  return (key, params) => {
    const raw = table[key] ?? en[key] ?? key;
    return params ? raw.replace(/\{(\w+)\}/g, (_, n: string) => String(params[n] ?? `{${n}}`)) : raw;
  };
}

export const isRtl = (locale: Locale): boolean => locale === "he";
