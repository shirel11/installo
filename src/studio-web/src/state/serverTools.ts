// Helpers around the server rpcs that Studio uses next to the document: explain, quick fixes, suggestions, import.
// Every call goes through the store's host client; none of them throws for "no server" (they resolve to an empty answer instead).
import { parse } from "yaml";
import { topicOfPath } from "../doc/model";
import { composeEdits, type TextEdit, type YamlDoc } from "../doc/yamlDoc";
import { RpcFailure } from "../host/client";
import { useEffect, useState } from "react";
import type { ServerDiagnostic } from "./buildTypes";
import { canBuild } from "./buildRunner";
import { useStore, useStudio } from "./context";
import { offsetAt, type Problem, type Severity } from "./problems";
import type { StudioStore } from "./store";

const SEVERITIES: readonly Severity[] = ["error", "warning", "info"];

/** A diagnostic of the server as a Problem. The field it points to is found from its range in `doc`. */
export function diagnosticToProblem(d: ServerDiagnostic, id: string, doc: YamlDoc, text: string): Problem {
  const severity = SEVERITIES.includes(d.severity as Severity) ? (d.severity as Severity) : "error";
  const offset = d.range ? offsetAt(text, d.range.start.line, d.range.start.character) : undefined;
  const found = offset !== undefined && doc.errors.length === 0 ? doc.pathAt(offset) : undefined;
  const path = found && found.length > 0 ? found : undefined;
  return { id, source: "host", severity, code: d.code, message: d.message ?? "", offset, path, topic: path ? topicOfPath(path) : "product", href: d.href };
}

// ---------------------------------------------------------------------------------------------- explain

/** Result of `installo/explain { code }`. */
export interface CodeExplanation {
  kind?: string;
  found?: boolean;
  code?: string;
  severity?: string;
  meaning?: string;
  area?: string;
  href?: string;
}

const explained = new WeakMap<StudioStore, Map<string, Promise<CodeExplanation | undefined>>>();

/** What a diagnostic code means, from the server. Cached per code; undefined when the server cannot say. */
export function explainCode(store: StudioStore, code: string): Promise<CodeExplanation | undefined> {
  let cache = explained.get(store);
  if (!cache) explained.set(store, (cache = new Map()));
  let p = cache.get(code);
  if (!p) {
    p = store.client.rpc<CodeExplanation>("installo/explain", { code }).then(
      (r) => (r && r.found !== false ? r : undefined),
      () => undefined,
    );
    cache.set(code, p);
  }
  return p;
}

// ---------------------------------------------------------------------------------------------- quick fixes

export interface QuickFix {
  code?: string;
  title: string;
  diagnostic?: ServerDiagnostic;
  edits: Array<{ range: { start: { line: number; character: number }; end: { line: number; character: number } }; newText: string }>;
}

const fixCache = new WeakMap<StudioStore, { key: unknown; version: number; promise: Promise<QuickFix[]> }>();

/** The quick fixes of the open document (`installo/quickFixes`). One request per text version and diagnostics list. */
export function loadQuickFixes(store: StudioStore): Promise<QuickFix[]> {
  const s = store.getState();
  const hit = fixCache.get(store);
  if (hit && hit.key === s.hostDiagnostics && hit.version === s.version) return hit.promise;
  const promise = store.client.rpc<{ fixes?: QuickFix[] }>("installo/quickFixes", s.uri ? { uri: s.uri } : { text: s.text }).then(
    (r) => (Array.isArray(r?.fixes) ? r.fixes : []),
    () => [] as QuickFix[],
  );
  fixCache.set(store, { key: s.hostDiagnostics, version: s.version, promise });
  return promise;
}

/** The quick fixes of the document while a server is there. Reloaded when the diagnostics change. */
export function useQuickFixes(): QuickFix[] {
  const store = useStore();
  const s = useStudio();
  const [fixes, setFixes] = useState<QuickFix[]>([]);
  const server = canBuild(store);
  const hasWork = s.problems.some((p) => p.severity !== "info" && p.code?.startsWith("INS")) || !!s.lastBuild?.diagnostics.some((d) => d.code?.startsWith("INS"));
  useEffect(() => {
    if (!server || !hasWork) {
      setFixes([]);
      return;
    }
    let live = true;
    void loadQuickFixes(store).then((f) => live && setFixes(f));
    return () => {
      live = false;
    };
  }, [store, server, hasWork, s.hostDiagnostics, s.version, s.lastBuild]);
  return fixes;
}

const lineOfOffset = (text: string, offset: number): number => {
  let line = 0;
  for (let i = 0; i < offset && i < text.length; i++) {
    if (text[i] === "\n" || (text[i] === "\r" && text[i + 1] !== "\n")) line++;
  }
  return line;
};

/** The fixes that belong to a problem: same code, and the same line when both know it. */
export function fixesFor(fixes: readonly QuickFix[], p: Problem, text: string): QuickFix[] {
  if (!p.code) return [];
  return fixes.filter((f) => {
    if (f.code !== p.code) return false;
    const line = f.diagnostic?.range?.start.line ?? (f.diagnostic?.line !== undefined ? f.diagnostic.line - 1 : undefined);
    if (line === undefined || p.offset === undefined) return true;
    return line === lineOfOffset(text, p.offset);
  });
}

/** Applies the edits of a fix to the document through the edit queue (so it is one undo step in the host). */
export function applyQuickFix(store: StudioStore, fix: QuickFix): void {
  store.edit((d) =>
    fix.edits.map((e): TextEdit => {
      const start = offsetAt(d.text, e.range.start.line, e.range.start.character);
      const end = offsetAt(d.text, e.range.end.line, e.range.end.character);
      return { offset: start, length: Math.max(0, end - start), text: e.newText };
    }),
  );
}

// ---------------------------------------------------------------------------------------------- suggestions

export interface Suggestion {
  kind: string;
  title: string;
  reason: string;
  /** A snippet with one top level key to merge into the project. */
  yaml: string;
  confidence: "high" | "medium" | "low" | string;
  section: string;
}

export const suggestionKey = (s: Suggestion): string => `${s.kind}:${s.title}`;

const isObj = (v: unknown): v is Record<string, unknown> => v !== null && typeof v === "object" && !Array.isArray(v);
const same = (a: unknown, b: unknown): boolean => JSON.stringify(a) === JSON.stringify(b);

/** The first `files` rule that names a folder (no wildcard), as the server wants it for `installo/suggest`. */
export function publishFolderOf(raw: Record<string, unknown>): string | undefined {
  const files = Array.isArray(raw.files) ? raw.files : [];
  for (const f of files) {
    const source = typeof f === "string" ? f : isObj(f) && typeof f.source === "string" ? f.source : "";
    if (source === "" || /[*?]/.test(source)) continue;
    if (/[\\/]$/.test(source) || !/\.[A-Za-z0-9]{1,5}$/.test(source)) return source;
  }
  return undefined;
}

/**
 * Merges a suggestion's snippet into the document: a missing key is added, a list gets the new items (those not there yet),
 * a mapping gets the keys that are missing. Existing values are never replaced.
 * Returns undefined when the snippet holds no YAML (a comment only), and an empty list when everything is already there.
 */
export function mergeSnippet(doc: YamlDoc, snippet: string): TextEdit[] | undefined {
  let value: unknown;
  try {
    value = parse(snippet);
  } catch {
    return undefined;
  }
  if (!isObj(value)) return undefined;
  const steps: Array<(d: YamlDoc) => TextEdit[]> = [];
  for (const [key, v] of Object.entries(value)) {
    steps.push((d) => {
      if (!d.has([key])) return d.insertKey([], key, v);
      const cur = d.get([key]);
      if (Array.isArray(v) && Array.isArray(cur)) return composeEdits(d.text, v.filter((item) => !cur.some((c) => same(c, item))).map((item) => (x: YamlDoc) => x.insertItem([key], item)));
      if (cur === null || cur === undefined) return d.set([key], v);
      if (isObj(v) && isObj(cur)) {
        return composeEdits(
          d.text,
          Object.entries(v).map(([k, item]) => (x: YamlDoc): TextEdit[] => {
            const have = x.get([key, k]);
            if (!x.has([key, k]) || have === null) return x.set([key, k], item);
            if (Array.isArray(item) && Array.isArray(have)) return composeEdits(x.text, item.filter((i) => !have.some((c) => same(c, i))).map((i) => (y: YamlDoc) => y.insertItem([key, k], i)));
            return [];
          }),
        );
      }
      return [];
    });
  }
  return composeEdits(doc.text, steps);
}

/** Suggestions of the server for the publish folder of the project. Loaded once per folder; empty without a server. */
export function useSuggestions(folder: string | undefined): { items: Suggestion[]; loading: boolean } {
  const store = useStore();
  const [state, setState] = useState<{ folder?: string; items: Suggestion[]; loading: boolean }>({ items: [], loading: false });
  const server = canBuild(store);
  useEffect(() => {
    if (!server || !folder) {
      setState({ items: [], loading: false });
      return;
    }
    let live = true;
    setState((x) => ({ ...x, loading: true }));
    const uri = store.getState().uri;
    store.client.rpc<{ suggestions?: Suggestion[] }>("installo/suggest", { publishDir: folder, ...(uri ? { uri } : {}) }).then(
      (r) => live && setState({ folder, items: Array.isArray(r?.suggestions) ? r.suggestions : [], loading: false }),
      () => live && setState({ folder, items: [], loading: false }),
    );
    return () => {
      live = false;
    };
  }, [store, server, folder]);
  return state;
}

// ---------------------------------------------------------------------------------------------- misc

/** The file system path of a `file:` document URI, or undefined for anything else. */
export function pathOfUri(uri: string): string | undefined {
  if (!uri.startsWith("file:")) return undefined;
  try {
    const p = decodeURIComponent(new URL(uri).pathname);
    return /^\/[A-Za-z]:/.test(p) ? p.slice(1) : p;
  } catch {
    return undefined;
  }
}

/** Replaces the whole text of the document (used to open an imported or generated YAML as the project). */
export function replaceDocument(store: StudioStore, yaml: string): void {
  store.edit((d) => [{ offset: 0, length: d.text.length, text: yaml }]);
}

/** The message of a failed rpc, in plain words. */
export function rpcMessage(e: unknown): string {
  return e instanceof RpcFailure || e instanceof Error ? e.message : String(e);
}
