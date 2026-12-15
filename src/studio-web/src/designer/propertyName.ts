// The rule for the name of a field (a public MSI property). The authority is Installo.Core (`PropertyNameRules.Pattern`):
// an upper-case letter or underscore, then upper-case letters, digits or underscores, at most 40 characters, not starting with INSTALLO_,
// and not one of the names Windows Installer owns. `installo/references` sends the same rule as `rules.propertyName`; this file is the fallback.

/** `PropertyNameRules.Pattern` of Installo.Core. */
export const PROPERTY_PATTERN = "^(?!INSTALLO_)[A-Z_][A-Z0-9_]{0,39}$";
export const PROPERTY_MAX = 40;
/** `PropertyNameRules.Reserved` of Installo.Core. */
export const RESERVED_PROPERTIES: readonly string[] = [
  "INSTALLDIR", "TARGETDIR", "ALLUSERS", "REINSTALL", "REINSTALLMODE", "REMOVE", "ADDLOCAL", "ADDSOURCE", "ADVERTISE",
  "ARPNOMODIFY", "ARPNOREMOVE", "ARPNOREPAIR", "ARPSYSTEMCOMPONENT", "SecureCustomProperties", "MsiHiddenProperties",
];

export interface PropertyRules {
  /** Regular expression of the whole rule (from the server). */
  pattern?: string;
  max?: number;
  reserved?: readonly string[];
}

export type PropertyIssue = "empty" | "start" | "chars" | "long" | "reserved" | "duplicate" | "format";

export interface PropertyCheck {
  /** The problem with the name once it is upper-cased, or `undefined` when it is fine. */
  issue?: PropertyIssue;
  /** What the name becomes when it is saved. */
  saved: string;
  /** True when the only difference is the case: the name is saved in upper case, which is not an error. */
  willUppercase: boolean;
  max: number;
}

function regexOf(pattern: string | undefined): RegExp {
  try {
    return new RegExp(pattern ?? PROPERTY_PATTERN);
  } catch {
    return new RegExp(PROPERTY_PATTERN);
  }
}

/** Checks a name as typed. `taken` holds the names of the other fields. */
export function checkPropertyName(name: string, taken: ReadonlySet<string>, rules: PropertyRules = {}): PropertyCheck {
  const max = rules.max ?? PROPERTY_MAX;
  const saved = name.toUpperCase();
  const base = { saved, willUppercase: name !== saved, max };
  if (name === "") return { ...base, issue: "empty", willUppercase: false };
  if (!/^[A-Z_]/.test(saved)) return { ...base, issue: "start" };
  if (/[^A-Z0-9_]/.test(saved)) return { ...base, issue: "chars" };
  if (saved.length > max) return { ...base, issue: "long" };
  if ((rules.reserved ?? RESERVED_PROPERTIES).includes(saved) || saved.startsWith("INSTALLO_")) return { ...base, issue: "reserved" };
  if (!regexOf(rules.pattern).test(saved)) return { ...base, issue: "format" };
  if (taken.has(saved)) return { ...base, issue: "duplicate" };
  return base;
}

/** A valid name made from any text (a label): `Server name` becomes `SERVER_NAME`. Empty when nothing usable is left. */
export function suggestPropertyName(text: string, max = PROPERTY_MAX): string {
  let n = text
    .normalize("NFKD")
    .toUpperCase()
    .replace(/[^A-Z0-9]+/g, "_")
    .replace(/^_+|_+$/g, "");
  if (n === "") return "";
  if (/^[0-9]/.test(n)) n = `_${n}`;
  return n.slice(0, max).replace(/_+$/, "");
}
