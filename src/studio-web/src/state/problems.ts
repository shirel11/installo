import type { Topic } from "../doc/model";
import { topicOfPath } from "../doc/model";
import type { PathSegment, YamlDoc } from "../doc/yamlDoc";
import type { TFunction } from "../i18n";
import { validateProject, type SchemaIssue } from "../schema/validate";

export type Severity = "error" | "warning" | "info";

export interface Problem {
  id: string;
  source: "host" | "schema" | "yaml";
  severity: Severity;
  code?: string;
  message: string;
  /** Character offset in the YAML text, when known. */
  offset?: number;
  path?: PathSegment[];
  topic: Topic;
  href?: string;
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

export function issueMessage(t: TFunction, issue: SchemaIssue): string {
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
    out.push({ id: `yaml:${i}`, source: "yaml", severity: "error", message: e.message, offset: e.offset, topic: "product" });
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
        message: issueMessage(t, issue),
        offset: loc?.offset,
        path: issue.path,
        topic: topicOfPath(issue.path),
      });
    });
  }
  hostDiagnostics.forEach((d, i) => {
    const offset = d.range ? offsetAt(text, d.range.start.line, d.range.start.character) : undefined;
    const path = offset !== undefined && doc.errors.length === 0 ? doc.pathAt(offset) : undefined;
    out.push({
      id: `host:${i}:${d.code ?? ""}`,
      source: "host",
      severity: severityOf(d.severity),
      code: d.code !== undefined ? String(d.code) : undefined,
      message: d.message,
      offset,
      path: path && path.length > 0 ? path : undefined,
      topic: path && path.length > 0 ? topicOfPath(path) : "product",
      href: d.codeDescription?.href,
    });
  });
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
