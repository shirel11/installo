// Evaluates a `when` condition for the preview of a flow: only the properties the preview knows (the setup mode) have a value, so a condition that asks about
// anything else (a field the user has not typed yet) is "unknown" and its element is drawn as usual. The condition shape is the one the builder writes (condition.ts).
import { parseCondition, type ConditionRow } from "./condition";

/** The property that tells an upgrade from a new install: set (to the version found) during an upgrade, empty in a new install. */
export const OLDER_FOUND = "INSTALLO_OLDER_FOUND";

/** The flow the canvas and the strip preview. */
export type FlowView = "install" | "upgrade";

/** The properties of a flow: during an upgrade `INSTALLO_OLDER_FOUND` has a value, in a new install it has none. */
export const propertiesOfFlow = (view: FlowView): Record<string, string> => ({ [OLDER_FOUND]: view === "upgrade" ? "1" : "" });

function rowValue(row: ConditionRow, known: Readonly<Record<string, string>>): boolean | undefined {
  const v = known[row.prop];
  if (v === undefined) return undefined;
  switch (row.op) {
    case "notEmpty":
      return v !== "";
    case "empty":
      return v === "";
    case "eq":
      return v === row.value;
    case "ne":
      return v !== row.value;
    default: {
      const a = Number(v);
      const b = Number(row.value);
      if (v === "" || !Number.isFinite(a) || !Number.isFinite(b)) return undefined;
      return row.op === "gt" ? a > b : row.op === "lt" ? a < b : row.op === "gte" ? a >= b : a <= b;
    }
  }
}

/** `true` or `false` when the known properties decide the condition, `undefined` when they do not (or the text is not a shape the builder reads). An empty condition is true. */
export function evalWhen(text: string, known: Readonly<Record<string, string>>): boolean | undefined {
  if (text.trim() === "") return true;
  const c = parseCondition(text);
  if (!c) return undefined;
  const values = c.rows.map((r) => rowValue(r, known));
  if (c.join === "and") return values.includes(false) ? false : values.every((x) => x === true) ? true : undefined;
  return values.includes(true) ? true : values.every((x) => x === false) ? false : undefined;
}

/** True when the element is certainly not shown in the flow: its condition is false there. */
export const hiddenIn = (when: string, view: FlowView): boolean => evalWhen(when, propertiesOfFlow(view)) === false;
