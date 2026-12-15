import type { Topic } from "../doc/model";
import { topicOfPath } from "../doc/model";
import { pageById, pageOfCode, pageOfPath, type PageId } from "../doc/nav";
import type { PathSegment, YamlDoc } from "../doc/yamlDoc";
import type { TFunction } from "../i18n";
import { validateProject, type SchemaIssue } from "../schema/validate";
import { checkTokens, localCatalog } from "./references";

export type Severity = "error" | "warning" | "info";

export interface Problem {
  id: string;
  source: "host" | "schema" | "yaml" | "refs";
  /** For a YAML syntax error: the parser's error code (DUPLICATE_KEY, BAD_INDENT ...), used to show it in the UI language. */
  yamlCode?: string;
  severity: Severity;
  code?: string;
  message: string;
  /** Character offset in the YAML text, when known. */
  offset?: number;
  path?: PathSegment[];
  topic: Topic;
  /** The page that fixes it, when the code decides (a diagnostic without a usable location, or an area such as signing). */
  page?: PageId;
  /** For a schema problem: which rule was broken (an empty required value is only shown on its field after the user touched it). */
  issue?: SchemaIssue["key"];
  href?: string;
}

/** Counts of the problems by severity: the one source of the numbers in the header, the Problems panel and the Overview. */
export interface ProblemTally {
  errors: number;
  warnings: number;
  notes: number;
  /** Errors and warnings: what "problems to fix" means. */
  toFix: number;
}

/** "1 error, 1 warning" (and "2 notes" when `withNotes`): says what is counted. */
export function problemSummary(t: TFunction, c: ProblemTally, withNotes: boolean): string {
  const parts = [
    c.errors > 0 ? t("problems.errors", { count: c.errors }) : "",
    c.warnings > 0 ? t("problems.warnings", { count: c.warnings }) : "",
    withNotes && c.notes > 0 ? t("problems.notes", { count: c.notes }) : "",
  ].filter((x) => x !== "");
  return parts.join(", ");
}

export function tally(problems: readonly Pick<Problem, "severity">[]): ProblemTally {
  const errors = problems.filter((p) => p.severity === "error").length;
  const warnings = problems.filter((p) => p.severity === "warning").length;
  const notes = problems.length - errors - warnings;
  return { errors, warnings, notes, toFix: errors + warnings };
}

/** A diagnostic as `textDocument/publishDiagnostics` sends it. */
export interface LspDiagnostic {
  range?: { start: { line: number; character: number }; end?: { line: number; character: number } };
  severity?: number;
  code?: string | number;
  source?: string;
  message: string;
  codeDescription?: { href?: string };
}

/** Offset of a zero-based line and UTF-16 character; lines end with LF, CRLF or a lone CR. */
export function offsetAt(text: string, line: number, character: number): number {
  let offset = 0;
  let l = 0;
  while (l < line && offset < text.length) {
    const ch = text[offset]!;
    offset++;
    if (ch === "\r" && text[offset] === "\n") offset++;
    if (ch === "\n" || ch === "\r") l++;
  }
  let end = offset;
  while (end < text.length && text[end] !== "\n" && text[end] !== "\r") end++;
  return Math.min(offset + character, end);
}

const severityOf = (n: number | undefined): Severity => (n === 1 ? "error" : n === 2 ? "warning" : "info");

/** Message of a schema issue. With `named`, an empty value says which field it is (for the Problems panel, where the field is not next to it). */
export function issueMessage(t: TFunction, issue: SchemaIssue, named = false): string {
  if (named && issue.key === "empty") {
    const field = [...issue.path].reverse().find((x) => typeof x === "string");
    if (field !== undefined) return t("issue.emptyField", { field: String(field) });
  }
  const last = issue.path[issue.path.length - 1];
  if (issue.key === "pattern" && typeof last === "string") {
    const specific = patternKeys[last];
    if (specific) return t(specific);
  }
  return t(`issue.${issue.key}` as never, issue.params);
}

const patternKeys: Record<string, "issue.pattern.version" | "issue.pattern.upgradeCode" | "issue.pattern.url" | "issue.pattern.id"> = {
  version: "issue.pattern.version",
  upgradeCode: "issue.pattern.upgradeCode",
  url: "issue.pattern.url",
  id: "issue.pattern.id",
};

export function computeProblems(doc: YamlDoc, text: string, hostDiagnostics: LspDiagnostic[], t: TFunction): Problem[] {
  const out: Problem[] = [];
  for (const [i, e] of doc.errors.entries()) {
    out.push({ id: `yaml:${i}`, source: "yaml", severity: "error", yamlCode: e.code, message: e.message, offset: e.offset, topic: "product" });
  }
  if (doc.errors.length === 0 && !doc.isEmpty) {
    const js = doc.toJS();
    validateProject(js).forEach((issue, i) => {
      const loc = doc.locate(issue.path);
      out.push({
        id: `schema:${i}:${issue.path.join(".")}`,
        source: "schema",
        severity: "error",
        code: "SCHEMA",
        message: issueMessage(t, issue, true),
        issue: issue.key,
        offset: loc?.offset,
        path: issue.path,
        topic: topicOfPath(issue.path),
      });
    });
  }
  hostDiagnostics.forEach((d, i) => {
    const offset = d.range ? offsetAt(text, d.range.start.line, d.range.start.character) : undefined;
    const found = offset !== undefined && doc.errors.length === 0 ? doc.pathAt(offset) : undefined;
    const code = d.code !== undefined ? String(d.code) : undefined;
    // The signing area is fixed under Signing wherever the file sits; other areas decide only when the YAML gives no place.
    const areaPage = pageOfCode(code);
    const page = areaPage !== undefined && (areaPage === "signing" || !found || found.length === 0) ? areaPage : undefined;
    const path = page === undefined ? found : found && found.length > 0 && pageOfPath(found) === page ? found : undefined;
    out.push({
      id: `host:${i}:${d.code ?? ""}`,
      source: "host",
      severity: severityOf(d.severity),
      code,
      message: d.message,
      offset,
      path: path && path.length > 0 ? path : undefined,
      topic: path && path.length > 0 ? topicOfPath(path) : page ? pageTopic(page) : "product",
      page,
      href: d.codeDescription?.href,
    });
  });
  if (doc.errors.length === 0 && !doc.isEmpty) out.push(...danglingReferences(doc, t));
  return out;
}

/** Problems whose path is exactly `path` (for field-level messages). */
export function problemsAt(problems: Problem[], path: readonly PathSegment[]): Problem[] {
  return problems.filter((p) => p.path && p.path.length === path.length && p.path.every((s, i) => s === path[i]));
}

export function countByTopic(problems: Problem[]): Partial<Record<Topic, number>> {
  const out: Partial<Record<Topic, number>> = {};
  for (const p of problems) if (p.severity !== "info") out[p.topic] = (out[p.topic] ?? 0) + 1;
  return out;
}

function pageTopic(page: PageId): Topic {
  return pageById(page).topic;
}

/** Every `${...}` in a text value that names no variable, asset or text key of the project. */
export function danglingReferences(doc: YamlDoc, t: TFunction): Problem[] {
  const js = doc.toJS();
  const catalog = localCatalog(isRecord(js) ? js : {});
  const out: Problem[] = [];
  const visit = (v: unknown, path: PathSegment[]): void => {
    if (typeof v === "string") {
      if (!v.includes("${")) return;
      // `$${...}` is an escape, not a reference.
      const text = v.replace(/\$\$\{/g, "");
      for (const c of checkTokens(text, catalog)) {
        if (c.known) continue;
        out.push({
          id: `refs:${path.join(".")}:${c.token}`,
          source: "refs",
          severity: "warning",
          code: "REF",
          message: c.suggestion ? t("issue.refUnknownSuggest", { token: c.token, suggestion: c.suggestion }) : t("issue.refUnknown", { token: c.token }),
          offset: doc.locate(path)?.offset,
          path,
          topic: topicOfPath(path),
        });
      }
    } else if (Array.isArray(v)) v.forEach((x, i) => visit(x, [...path, i]));
    else if (isRecord(v)) for (const [k, x] of Object.entries(v)) visit(x, [...path, k]);
  };
  visit(js, []);
  return out;
}

const isRecord = (v: unknown): v is Record<string, unknown> => v !== null && typeof v === "object" && !Array.isArray(v);
