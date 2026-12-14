import type { PathSegment } from "../doc/yamlDoc";

export interface SearchHit {
  path: PathSegment[];
  /** Key path in dotted form. */
  label: string;
  /** The matching text. */
  text: string;
}

/** Global search over the project model: matches key names and scalar values, case-insensitive. */
export function searchModel(raw: unknown, query: string, limit = 30): SearchHit[] {
  const q = query.trim().toLowerCase();
  if (q.length === 0) return [];
  const hits: SearchHit[] = [];
  const walk = (v: unknown, path: PathSegment[]): void => {
    if (hits.length >= limit) return;
    if (Array.isArray(v)) {
      v.forEach((x, i) => walk(x, [...path, i]));
    } else if (v !== null && typeof v === "object") {
      for (const [k, x] of Object.entries(v)) {
        const p = [...path, k];
        if (k.toLowerCase().includes(q) && (x === null || typeof x !== "object")) hits.push({ path: p, label: label(p), text: String(x ?? "") });
        else walk(x, p);
      }
    } else if (v !== undefined && v !== null && String(v).toLowerCase().includes(q)) {
      hits.push({ path, label: label(path), text: String(v) });
    }
  };
  walk(raw, []);
  return hits.slice(0, limit);
}

const label = (p: PathSegment[]): string => p.map((s) => (typeof s === "number" ? `[${s}]` : s)).join(".").replace(/\.\[/g, "[");
