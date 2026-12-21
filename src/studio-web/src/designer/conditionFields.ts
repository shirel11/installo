// The fields of the project a condition can ask about, read from the document (pages and standard screens, `fields:` and `field:` blocks).
import { str } from "../doc/model";
import { readField, type FieldType } from "../screens/experience/flow";

/** A field of the project as the condition builder lists it. */
export interface ConditionField {
  /** The property name the field writes (`DB_AUTH`). */
  id: string;
  /** The label the user sees; empty when it is a translation key (the id is shown alone). */
  label: string;
  type: FieldType;
  /** The choices of a `choice` field. */
  options: string[];
  /** The screen the field is on: the id of a custom page, or the name of a standard screen (`welcome`...). */
  screen: string;
  /** The name of that screen for the user. */
  screenTitle: string;
}

const isObj = (v: unknown): v is Record<string, unknown> => v !== null && typeof v === "object" && !Array.isArray(v);

/**
 * Every field of every custom page and standard screen, in document order, the first of a repeated id only.
 * `builtInTitle` names a standard screen (`welcome`) for the user; a custom page is named by its title, then its id.
 */
export function conditionFields(raw: Record<string, unknown>, builtInTitle: (screen: string) => string): ConditionField[] {
  const out: ConditionField[] = [];
  const seen = new Set<string>();
  const add = (f: unknown, screen: string, screenTitle: string) => {
    const m = readField(f, 0);
    if (m.id === "" || seen.has(m.id)) return;
    seen.add(m.id);
    out.push({ id: m.id, label: m.label.includes("${") ? "" : m.label, type: m.type, options: m.options, screen, screenTitle });
  };
  const walk = (list: unknown, screen: string, title: string) => {
    for (const item of Array.isArray(list) ? list : []) {
      if (!isObj(item)) continue;
      if (isObj(item.field)) add(item.field, screen, title);
      if (Array.isArray(item.blocks)) walk(item.blocks, screen, title);
      if (Array.isArray(item.columns)) item.columns.forEach((c) => walk(c, screen, title));
    }
  };
  for (const p of Array.isArray(raw.pages) ? raw.pages : []) {
    if (!isObj(p)) continue;
    const id = str(p.id);
    const title = str(p.title).includes("${") || str(p.title) === "" ? id : str(p.title);
    for (const f of Array.isArray(p.fields) ? p.fields : []) add(f, id, title);
    walk(p.blocks, id, title);
  }
  const ui = isObj(raw.ui) ? raw.ui : {};
  for (const [name, s] of Object.entries(isObj(ui.screens) ? ui.screens : {})) if (isObj(s)) walk(s.blocks, name, builtInTitle(name));
  return out;
}
