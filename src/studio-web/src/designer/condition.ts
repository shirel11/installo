// Pure model of a `when` condition for the friendly condition builder: parse the MSI text into rows and write rows back as text.
// Supported shape (what the native evaluator understands): a flat list of simple comparisons joined by AND only or OR only, never parenthesised.
//   ID = "value"   ID <> "value"   ID (not empty)   NOT ID (empty)   ID > 5   ID < 5   ID >= 5   ID <= 5
// Anything else (parentheses, mixed AND/OR, a number on the left, `= 5` without quotes...) is not parsed: the caller shows the raw text.

/** How a property is compared. `eq`/`ne` compare with a quoted text, `empty`/`notEmpty` need no value, the others compare numbers. */
export type ConditionOp = "eq" | "ne" | "empty" | "notEmpty" | "gt" | "lt" | "gte" | "lte";

/** One comparison: `prop` (a property name), the operator and the value (unused by `empty` and `notEmpty`). */
export interface ConditionRow {
  prop: string;
  op: ConditionOp;
  value: string;
}

/** A list of rows joined by ONE connective: `and` (all of these) or `or` (any of these). */
export interface Condition {
  join: "and" | "or";
  rows: ConditionRow[];
}

/** Why a row cannot be written: `quote` is a value with a double quote (MSI has no escape for it), `property` is a name that is not a property name. */
export type ConditionError = "quote" | "property";

export const NUMERIC_OPS: readonly ConditionOp[] = ["gt", "lt", "gte", "lte"];
const SYMBOL: Record<ConditionOp, string> = { eq: "=", ne: "<>", gt: ">", lt: "<", gte: ">=", lte: "<=", empty: "", notEmpty: "" };

/** True for operators that take a value. */
export const opNeedsValue = (op: ConditionOp): boolean => op !== "empty" && op !== "notEmpty";

/** MSI property names: letters, digits, underscore and period, not starting with a digit, and not a keyword. */
export const isPropertyName = (s: string): boolean => /^[A-Za-z_][A-Za-z0-9_.]*$/.test(s) && !/^(AND|OR|NOT|XOR|EQV|IMP)$/i.test(s);

const isInteger = (s: string): boolean => /^-?\d+$/.test(s);

/** The error that keeps this row from being written, or undefined. A row with no property or a missing value is not an error: it is just not complete yet (see isComplete). */
export function rowError(row: ConditionRow): ConditionError | undefined {
  if (row.value.includes('"') && opNeedsValue(row.op)) return "quote";
  if (row.prop !== "" && !isPropertyName(row.prop)) return "property";
  return undefined;
}

/** True when the row has a property and (if its operator needs one) a value, so it can be written. */
export const isComplete = (row: ConditionRow): boolean => row.prop !== "" && (!opNeedsValue(row.op) || row.value !== "");

/** The text of one complete row without errors. Numeric comparisons use an integer literal when the value is an integer, else a quoted text. */
export function formatRow(row: ConditionRow): string {
  if (row.op === "empty") return `NOT ${row.prop}`;
  if (row.op === "notEmpty") return row.prop;
  const numeric = NUMERIC_OPS.includes(row.op) && isInteger(row.value);
  return `${row.prop} ${SYMBOL[row.op]} ${numeric ? row.value : `"${row.value}"`}`;
}

/** The text of a condition, or `undefined` when there are no rows (the condition is cleared). The rows must be complete and error free (check with isComplete and rowError). */
export function formatCondition(c: Condition): string | undefined {
  if (c.rows.length === 0) return undefined;
  return c.rows.map(formatRow).join(c.join === "or" ? " OR " : " AND ");
}

type Token = { kind: "word" | "string" | "int" | "op"; text: string };

/** Splits the text into words, "strings", integers and comparison operators. Returns undefined for anything else (parentheses, other symbols, an open quote). */
function tokenize(text: string): Token[] | undefined {
  const out: Token[] = [];
  let i = 0;
  while (i < text.length) {
    const c = text[i]!;
    if (/\s/.test(c)) {
      i++;
    } else if (c === '"') {
      const end = text.indexOf('"', i + 1);
      if (end < 0) return undefined;
      out.push({ kind: "string", text: text.slice(i + 1, end) });
      i = end + 1;
    } else if (/[A-Za-z_]/.test(c)) {
      const m = /^[A-Za-z_][A-Za-z0-9_.]*/.exec(text.slice(i))!;
      out.push({ kind: "word", text: m[0] });
      i += m[0].length;
    } else if (/[0-9-]/.test(c)) {
      const m = /^-?\d+/.exec(text.slice(i));
      if (!m) return undefined;
      out.push({ kind: "int", text: m[0] });
      i += m[0].length;
    } else {
      const op = ["<>", "<=", ">=", "=", "<", ">"].find((o) => text.startsWith(o, i));
      if (!op) return undefined;
      out.push({ kind: "op", text: op });
      i += op.length;
    }
  }
  return out;
}

const OP_OF: Record<string, ConditionOp> = { "=": "eq", "<>": "ne", ">": "gt", "<": "lt", ">=": "gte", "<=": "lte" };
const keyword = (t: Token | undefined, word: string): boolean => t?.kind === "word" && t.text.toUpperCase() === word;

/**
 * Reads a condition text. An empty (or blank) text is a condition with no rows. Returns undefined when the text is not exactly the shape
 * `formatCondition` writes (so the simple editor would not show it faithfully): spaces and the case of AND, OR and NOT are tolerated.
 * Text it writes always reads back to the same rows.
 */
export function parseCondition(text: string): Condition | undefined {
  const tokens = tokenize(text);
  if (!tokens) return undefined;
  if (tokens.length === 0) return { join: "and", rows: [] };
  // Split on the connectives; every part must be one row.
  const parts: Token[][] = [[]];
  let join: "and" | "or" | undefined;
  for (const tok of tokens) {
    const isAnd = keyword(tok, "AND");
    const isOr = keyword(tok, "OR");
    if (isAnd || isOr) {
      const j = isAnd ? "and" : "or";
      if (join && join !== j) return undefined;
      join = j;
      parts.push([]);
    } else parts[parts.length - 1]!.push(tok);
  }
  const rows: ConditionRow[] = [];
  for (const p of parts) {
    const row = parseRow(p);
    if (!row) return undefined;
    rows.push(row);
  }
  return { join: join ?? "and", rows };
}

function parseRow(p: Token[]): ConditionRow | undefined {
  const name = (t: Token | undefined): string | undefined => (t?.kind === "word" && isPropertyName(t.text) ? t.text : undefined);
  if (p.length === 1) {
    const prop = name(p[0]);
    return prop ? { prop, op: "notEmpty", value: "" } : undefined;
  }
  if (p.length === 2 && keyword(p[0], "NOT")) {
    const prop = name(p[1]);
    return prop ? { prop, op: "empty", value: "" } : undefined;
  }
  if (p.length === 3 && p[1]!.kind === "op") {
    const prop = name(p[0]);
    const op = OP_OF[p[1]!.text];
    const v = p[2]!;
    if (!prop || !op) return undefined;
    if (v.kind === "string") return { prop, op, value: v.text };
    // An integer literal is what the builder writes for the numeric comparisons only.
    if (v.kind === "int" && NUMERIC_OPS.includes(op)) return { prop, op, value: v.text };
    return undefined;
  }
  return undefined;
}
