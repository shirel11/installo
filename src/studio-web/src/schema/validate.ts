import { deref, rootSchema, schemaAt, type JsonSchema } from "./index";

export type Path = readonly (string | number)[];

/** One schema violation. `key` is an i18n key under `issue.`, `params` fill its placeholders. */
export interface SchemaIssue {
  path: (string | number)[];
  key: "required" | "unknownKey" | "type" | "enum" | "pattern" | "empty" | "minItems" | "const" | "oneOf" | "minimum" | "minProperties" | "maxProperties";
  params: Record<string, string>;
}

const typeOf = (v: unknown): string => (v === null ? "null" : Array.isArray(v) ? "array" : Number.isInteger(v) ? "integer" : typeof v);

function matchesType(v: unknown, t: string): boolean {
  const actual = typeOf(v);
  return actual === t || (t === "number" && actual === "integer");
}

function equal(a: unknown, b: unknown): boolean {
  return typeof a === "string" && typeof b === "string" ? a === b : a === b;
}

/**
 * Picks the branch of a oneOf/anyOf to report for a value that fits none of them: among the branches whose
 * type fits, the one whose required and known keys match the most keys of an object value (so an incomplete
 * custom button is judged as a custom button, not as a standard one). -1 when no branch type fits.
 */
function bestBranch(list: JsonSchema[], value: unknown): number {
  let best = -1;
  let bestScore = -1;
  list.forEach((b, i) => {
    const d = deref(b);
    const types = d.type === undefined ? [] : Array.isArray(d.type) ? d.type : [d.type];
    const typed = types.length > 0;
    if (typed && !types.some((t) => matchesType(value, t))) return;
    let score = 0;
    if (value !== null && typeof value === "object" && !Array.isArray(value)) {
      const keys = Object.keys(value);
      score = keys.filter((k) => d.properties && k in d.properties).length + 2 * (d.required ?? []).filter((r) => keys.includes(r)).length;
      score -= keys.filter((k) => d.properties && !(k in d.properties) && d.additionalProperties === false).length * 0.5;
    }
    if (!typed && score <= 0) return;
    if (score > bestScore) {
      best = i;
      bestScore = score;
    }
  });
  return best;
}

function check(schema: JsonSchema, value: unknown, path: (string | number)[], out: SchemaIssue[]): void {
  const s = deref(schema);
  if (s.oneOf || s.anyOf) {
    const list = (s.oneOf ?? s.anyOf)!;
    const branches = list.map((b) => {
      const issues: SchemaIssue[] = [];
      check(b, value, path, issues);
      return issues;
    });
    if (branches.some((b) => b.length === 0)) return;
    const best = bestBranch(list, value);
    if (best >= 0 && branches[best]) out.push(...branches[best]!);
    else out.push({ path, key: "oneOf", params: {} });
    return;
  }
  if (s.const !== undefined && !equal(value, s.const)) {
    out.push({ path, key: "const", params: { value: String(s.const) } });
    return;
  }
  if (s.enum && !s.enum.some((e) => equal(e, value))) {
    out.push({ path, key: "enum", params: { values: s.enum.filter((e) => typeof e === "string").join(", ") } });
    return;
  }
  if (s.type !== undefined) {
    const types = Array.isArray(s.type) ? s.type : [s.type];
    if (!types.some((t) => matchesType(value, t))) {
      out.push({ path, key: "type", params: { expected: types.join(" | "), actual: typeOf(value) } });
      return;
    }
  }
  if (typeof value === "string") {
    if (s.minLength !== undefined && value.length < s.minLength) out.push({ path, key: "empty", params: {} });
    else if (s.pattern && !new RegExp(s.pattern).test(value)) out.push({ path, key: "pattern", params: {} });
  } else if (typeof value === "number") {
    if (s.minimum !== undefined && value < s.minimum) out.push({ path, key: "minimum", params: { min: String(s.minimum) } });
  } else if (Array.isArray(value)) {
    if (s.minItems !== undefined && value.length < s.minItems) out.push({ path, key: "minItems", params: { min: String(s.minItems) } });
    if (s.items) value.forEach((v, i) => check(s.items!, v, [...path, i], out));
  } else if (value !== null && typeof value === "object") {
    const obj = value as Record<string, unknown>;
    const keys = Object.keys(obj);
    for (const r of s.required ?? []) if (!(r in obj)) out.push({ path: [...path, r], key: "required", params: { key: r } });
    if (s.minProperties !== undefined && keys.length < s.minProperties) out.push({ path, key: "minProperties", params: { min: String(s.minProperties) } });
    if (s.maxProperties !== undefined && keys.length > s.maxProperties) out.push({ path, key: "maxProperties", params: { max: String(s.maxProperties) } });
    for (const k of keys) {
      const sub = s.properties?.[k];
      if (sub) check(sub, obj[k], [...path, k], out);
      else if (s.additionalProperties === false) out.push({ path: [...path, k], key: "unknownKey", params: { key: k } });
      else if (s.additionalProperties && typeof s.additionalProperties === "object") check(s.additionalProperties, obj[k], [...path, k], out);
    }
  }
}

/** Validates a whole project value against installo.schema.json. */
export function validateProject(value: unknown): SchemaIssue[] {
  const out: SchemaIssue[] = [];
  check(rootSchema, value, [], out);
  return out;
}

/**
 * Validates one draft value (what the user is typing) against the schema of the field at `path`.
 * Returns the issues of the value itself, not of the rest of the document.
 */
export function validateField(path: Path, value: unknown): SchemaIssue[] {
  const s = schemaAt(path);
  if (!s) return [];
  const out: SchemaIssue[] = [];
  check(s, value, [...path], out);
  return out;
}
