// Edits around named values: how often a name is used and renaming a key together with every reference to it.
import type { TextEdit, YamlDoc } from "../doc/yamlDoc";

/** The pattern the schema asks of a variable, asset and text key. */
export const KEY_PATTERN = /^[A-Za-z_][A-Za-z0-9_.-]*$/;

export type NamedSection = "variables" | "assets" | "texts";

const escapeRe = (s: string): string => s.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
const prefixOf = (section: NamedSection): string => (section === "assets" ? "asset:" : section === "texts" ? "text:" : "");

/** The regular expression of one reference. A literal dollar before the reference (an escape) is not a reference. */
function refPattern(section: NamedSection, name: string): RegExp {
  return new RegExp("(?<!\\$)\\$\\{\\s*" + prefixOf(section) + escapeRe(name) + "\\s*\\}", "g");
}

/** How many times a reference names the key in the whole text. */
export function countRefs(text: string, section: NamedSection, name: string): number {
  return name === "" ? 0 : (text.match(refPattern(section, name)) ?? []).length;
}

/**
 * Renames a key of a top-level section and rewrites every reference to it, as one set of edits.
 * The key keeps its position and comments; the references keep their quoting.
 */
export function renameWithRefs(doc: YamlDoc, section: NamedSection, from: string, to: string): TextEdit[] {
  if (from === to) return [];
  const edits: TextEdit[] = [...doc.renameKey([section, from], to)];
  for (const m of doc.text.matchAll(refPattern(section, from))) {
    edits.push({ offset: m.index ?? 0, length: m[0].length, text: "${" + prefixOf(section) + to + "}" });
  }
  return edits;
}

/**
 * Removes a key of a top-level section and, when `clearRefs` is set, every reference to it (the `${...}` text is taken out,
 * the rest of the value stays). A reference inside the removed entry itself is left to the removal.
 */
export function removeWithRefs(doc: YamlDoc, section: NamedSection, name: string, clearRefs: boolean): TextEdit[] {
  // Removing the last key also removes the empty section.
  const remove = doc.remove([section, name]);
  if (!clearRefs) return remove;
  const edits: TextEdit[] = [...remove];
  for (const m of doc.text.matchAll(refPattern(section, name))) {
    const at = m.index ?? 0;
    if (remove.some((e) => at < e.offset + e.length && at + m[0].length > e.offset)) continue;
    edits.push({ offset: at, length: m[0].length, text: "" });
  }
  return edits;
}
