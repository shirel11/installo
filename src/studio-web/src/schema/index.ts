import schemaJson from "../../../../schema/installo.schema.json";

/** The subset of JSON Schema that installo.schema.json uses. */
export interface JsonSchema {
  $ref?: string;
  type?: string | string[];
  enum?: unknown[];
  const?: unknown;
  description?: string;
  default?: unknown;
  pattern?: string;
  minLength?: number;
  minItems?: number;
  minimum?: number;
  minProperties?: number;
  maxProperties?: number;
  required?: string[];
  properties?: Record<string, JsonSchema>;
  additionalProperties?: boolean | JsonSchema;
  items?: JsonSchema;
  oneOf?: JsonSchema[];
  anyOf?: JsonSchema[];
}

export const rootSchema = schemaJson as unknown as JsonSchema & { $defs: Record<string, JsonSchema> };

/** Follows a local `$ref`. */
export function deref(s: JsonSchema): JsonSchema {
  let cur = s;
  for (let i = 0; i < 10 && cur.$ref; i++) {
    const name = cur.$ref.replace("#/$defs/", "");
    const target = rootSchema.$defs[name];
    if (!target) break;
    cur = { ...target, ...(cur.description && !target.description ? { description: cur.description } : {}) };
  }
  return cur;
}

/**
 * The schema of the value at a path. For `oneOf` (a string shorthand or an object) the object branch is
 * used when the path goes deeper, and the first branch that fits otherwise.
 */
export function schemaAt(path: readonly (string | number)[], from: JsonSchema = rootSchema): JsonSchema | undefined {
  let cur: JsonSchema | undefined = deref(from);
  for (const seg of path) {
    if (!cur) return undefined;
    cur = deref(cur);
    if (cur.oneOf) {
      const branch = cur.oneOf.map(deref).find((b) => (typeof seg === "number" ? b.items : b.properties || b.additionalProperties));
      if (branch) cur = branch;
    }
    if (typeof seg === "number") cur = cur.items;
    else if (cur.properties && seg in cur.properties) cur = cur.properties[seg];
    else if (cur.additionalProperties && typeof cur.additionalProperties === "object") cur = cur.additionalProperties;
    else return undefined;
  }
  return cur ? deref(cur) : undefined;
}

export interface FieldInfo {
  description?: string;
  type?: string;
  enumValues?: string[];
  default?: unknown;
  required: boolean;
}

/** What the context panel shows about a field. */
export function fieldInfo(path: readonly (string | number)[]): FieldInfo | undefined {
  const s = schemaAt(path);
  if (!s) return undefined;
  const parent = schemaAt(path.slice(0, -1));
  const last = path[path.length - 1];
  const t = s.type ?? (s.enum ? "enum" : undefined);
  return {
    description: s.description,
    type: Array.isArray(t) ? t.join(" | ") : t,
    enumValues: s.enum?.filter((v): v is string => typeof v === "string"),
    default: s.default,
    required: typeof last === "string" && !!parent?.required?.includes(last),
  };
}

/** Top-level key order of the schema, used to place new top-level keys. */
export const TOP_LEVEL_ORDER: readonly string[] = Object.keys(rootSchema.properties ?? {});
