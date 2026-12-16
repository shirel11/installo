import type { Topic } from "../doc/model";
import { topicOfPath } from "../doc/model";
import { pageById, pageOfCode, pageOfPath, type PageId } from "../doc/nav";
import type { PathSegment, YamlDoc } from "../doc/yamlDoc";
import type { TFunction } from "../i18n";
import { validateProject, type SchemaIssue } from "../schema/validate";
import type { ServerDiagnostic } from "./buildTypes";
import { checkTokens, localCatalog } from "./references";

export type Severity = "error" | "warning" | "info";

export interface Problem {
  id: string;
  source: "host" | "schema" | "yaml" | "refs" | "build";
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
  hostDiagnostics.forEach((d, i) => out.push(hostProblem(d, `host:${i}:${d.code ?? ""}`, "host", doc, text)));
  if (doc.errors.length === 0 && !doc.isEmpty) out.push(...danglingReferences(doc, t));
  return out;
}

/** One diagnostic of the language server or of a build as a Problem: its field is found from its range, its page from its code. */
export function hostProblem(d: LspDiagnostic, id: string, source: "host" | "build", doc: YamlDoc, text: string): Problem {
  const offset = d.range ? offsetAt(text, d.range.start.line, d.range.start.character) : undefined;
  const found = offset !== undefined && doc.errors.length === 0 ? doc.pathAt(offset) : undefined;
  const code = d.code !== undefined ? String(d.code) : undefined;
  // The signing area is fixed under Signing wherever the file sits; other areas decide only when the YAML gives no place.
  const areaPage = pageOfCode(code);
  const page = areaPage !== undefined && (areaPage === "signing" || !found || found.length === 0) ? areaPage : undefined;
  const path = page === undefined ? found : found && found.length > 0 && pageOfPath(found) === page ? found : undefined;
  return {
    id,
    source,
    severity: severityOf(d.severity),
    code,
    message: d.message,
    offset,
    path: path && path.length > 0 ? path : undefined,
    topic: path && path.length > 0 ? topicOfPath(path) : page ? pageTopic(page) : "product",
    page,
    href: d.codeDescription?.href,
  };
}

/** A diagnostic of a build result in the shape of the language server's. A 1-based line and column (no range) is used only for the YAML file itself. */
export function buildToLsp(d: ServerDiagnostic, yamlName: string): LspDiagnostic {
  const sev = d.severity === "warning" ? 2 : d.severity === "info" ? 3 : 1;
  let range = d.range;
  if (!range && d.line !== undefined && d.line > 0) {
    const name = d.file?.replace(/\\/g, "/").split("/").pop();
    if (!name || name.toLowerCase() === yamlName.toLowerCase()) range = { start: { line: d.line - 1, character: Math.max(0, (d.column ?? 1) - 1) } };
  }
  return { range, severity: sev, code: d.code, message: d.message ?? "", codeDescription: d.href ? { href: d.href } : undefined };
}

const sameText = (p: Problem): string => `${p.code ?? ""}|${p.message.replace(/\s+/g, " ").trim()}`;
const sameKey = (p: Problem): string => `${p.code ?? ""}|${p.offset ?? (p.path ? p.path.join(".") : p.page ?? "")}|${p.message.replace(/\s+/g, " ").trim()}`;

/**
 * The problems of the editor plus the diagnostics of the last build, in that order. A build diagnostic that says the same thing as an
 * editor problem (same code, same place, same message; a build diagnostic without a place matches on code and message) is dropped, so nothing is listed twice. The rest are marked `source: "build"`.
 */
export function mergeBuildProblems(editor: Problem[], build: readonly ServerDiagnostic[], doc: YamlDoc, text: string, yamlName: string): Problem[] {
  if (build.length === 0) return editor;
  const seen = new Set(editor.map(sameKey));
  const texts = new Set(editor.map(sameText));
  const out = [...editor];
  build.forEach((d, i) => {
    const p = hostProblem(buildToLsp(d, yamlName), `build:${i}:${d.code ?? ""}`, "build", doc, text);
    const key = sameKey(p);
    // A build diagnostic without a place that says what an editor problem says is the same finding.
    const placeless = p.offset === undefined && !p.path;
    if (seen.has(key) || (placeless && texts.has(sameText(p)))) return;
    seen.add(key);
    out.push(p);
  });
  return out;
}

/** True when the last build reported diagnostics for a text the document no longer has (they are not in the Problems list any more). */
export function buildProblemsStale(s: { lastBuild: { diagnostics: readonly unknown[]; text: string } | undefined; text: string; build: { status: string } }): boolean {
  return !!s.lastBuild && s.lastBuild.diagnostics.length > 0 && s.lastBuild.text !== s.text && s.build.status !== "running";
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
