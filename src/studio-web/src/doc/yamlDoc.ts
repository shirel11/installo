import { Document, Scalar, isAlias, isMap, isScalar, isSeq, parseDocument, stringify, type YAMLMap, type YAMLSeq } from "yaml";
import type { TextEdit } from "../host/protocol";

export type { TextEdit };
export type PathSegment = string | number;
export type Path = readonly PathSegment[];

/** Thrown when an edit cannot be expressed safely as a minimal text edit. */
export class EditError extends Error {
  constructor(
    message: string,
    readonly reason: "syntax" | "unsupported" | "missing" = "unsupported",
  ) {
    super(message);
    this.name = "EditError";
  }
}

export interface InsertKeyOptions {
  /** Canonical key order. A new key goes after the last existing key that comes earlier in this list. */
  order?: readonly string[];
  /** Explicit position among the existing keys. */
  index?: number;
}

export interface SourceLocation {
  /** Start of the node (the key for a map entry). */
  offset: number;
  /** End of its content. */
  end: number;
  /** False when the path does not exist and the nearest existing ancestor is reported. */
  exact: boolean;
}

type Collection = YAMLMap | YAMLSeq;
type AnyNode = unknown;

interface Entry {
  /** Start of the entry: the key of a map pair, or the dash of a sequence item. */
  start: number;
  /** End of the entry's content (no trailing whitespace). */
  end: number;
  /** True when something other than blanks precedes it on its line (for example `- ` before the first key). */
  inline: boolean;
}

/** Applies edits (all against the same text) from the last to the first. */
export function applyEdits(text: string, edits: readonly TextEdit[]): string {
  const sorted = [...edits].sort((a, b) => b.offset - a.offset);
  let out = text;
  for (const e of sorted) out = out.slice(0, e.offset) + e.text + out.slice(e.offset + e.length);
  return out;
}

/** The smallest single edit that turns `before` into `after`; an empty list when they are equal. */
export function diffToEdit(before: string, after: string): TextEdit[] {
  if (before === after) return [];
  let p = 0;
  const max = Math.min(before.length, after.length);
  while (p < max && before.charCodeAt(p) === after.charCodeAt(p)) p++;
  let s = 0;
  while (s < max - p && before.charCodeAt(before.length - 1 - s) === after.charCodeAt(after.length - 1 - s)) s++;
  return [{ offset: p, length: before.length - p - s, text: after.slice(p, after.length - s) }];
}

/** The text with LF line ends, as a textarea holds it. */
export const toLf = (text: string): string => text.replace(/\r\n|\r/g, "\n");

/** Like {@link diffToEdit} for an `after` that has LF line ends: `text` keeps its own line ends, and no CRLF or surrogate pair is split. */
export function diffLfToEdit(text: string, after: string): TextEdit[] {
  const before = toLf(text);
  const edit = diffToEdit(before, after)[0];
  if (!edit) return [];
  let start = edit.offset;
  let end = edit.offset + edit.length;
  let afterEnd = edit.offset + edit.text.length;
  if (/[\uD800-\uDBFF]/.test(before.charAt(start - 1))) start--;
  if (/[\uDC00-\uDFFF]/.test(before.charAt(end))) {
    end++;
    afterEnd++;
  }
  const at = (lfOffset: number): number => {
    let i = 0;
    for (let n = 0; n < lfOffset; n++) i += text[i] === "\r" && text[i + 1] === "\n" ? 2 : 1;
    return i;
  };
  const eol = text.includes("\r\n") ? "\r\n" : "\n";
  return [{ offset: at(start), length: at(end) - at(start), text: after.slice(start, afterEnd).replace(/\n/g, eol) }];
}

/**
 * Runs several edit steps in order (each against the result of the previous one) and returns them as
 * one edit against the original text. Used when one user action needs more than one primitive.
 */
export function composeEdits(text: string, steps: ReadonlyArray<(doc: YamlDoc) => TextEdit[]>): TextEdit[] {
  let current = text;
  for (const step of steps) current = applyEdits(current, step(new YamlDoc(current)));
  return diffToEdit(text, current);
}

/**
 * A parsed YAML document (eemeli/yaml, concrete syntax kept) with an edit API.
 * Every edit method returns text edits against {@link text} and never changes the instance.
 * Edits touch only the span they need: comments, key order, quoting style, indentation and the line
 * ending style of the rest of the file are left alone.
 */
export class YamlDoc {
  private readonly doc: Document.Parsed;
  private readonly eol: string;
  private readonly unit: number;
  private readonly indentSeq: boolean;

  /** @param rootOrder canonical order of top-level keys; new top-level keys are placed by it. */
  constructor(
    readonly text: string,
    private readonly rootOrder?: readonly string[],
  ) {
    this.doc = parseDocument(text, { keepSourceTokens: true, merge: true, prettyErrors: false, strict: false, uniqueKeys: false });
    this.eol = text.includes("\r\n") ? "\r\n" : "\n";
    const style = this.detectStyle();
    this.unit = style.unit;
    this.indentSeq = style.indentSeq;
  }

  // ---------------------------------------------------------------- reading

  /** Syntax errors reported by the parser, with UTF-16 offsets. */
  get errors(): { message: string; code: string; offset: number; length: number }[] {
    return this.doc.errors.map((e) => ({ code: e.code, message: e.message.split("\n")[0] ?? e.message, offset: e.pos[0], length: Math.max(1, e.pos[1] - e.pos[0]) }));
  }

  /** True for an empty file or a file with only comments. */
  get isEmpty(): boolean {
    return this.doc.contents == null || (isScalar(this.doc.contents) && this.doc.contents.value == null && this.errors.length === 0);
  }

  /** Plain JavaScript value of the whole document (aliases and merge keys resolved). `undefined` on errors. */
  toJS(): unknown {
    if (this.doc.errors.length > 0) return undefined;
    try {
      return this.doc.toJS({ maxAliasCount: 1000 });
    } catch {
      return undefined;
    }
  }

  /** Value at a path from the resolved document, `undefined` when absent. */
  get(path: Path): unknown {
    let cur: unknown = this.toJS();
    for (const seg of path) {
      if (cur == null || typeof cur !== "object") return undefined;
      cur = (cur as Record<string | number, unknown>)[seg];
    }
    return cur;
  }

  /** True when the path exists in the syntax tree (a key with a null value counts). */
  has(path: Path): boolean {
    return this.resolve(path) !== undefined;
  }

  /** Source style of a scalar: how it is written. */
  styleOf(path: Path): "PLAIN" | "QUOTE_DOUBLE" | "QUOTE_SINGLE" | "BLOCK_LITERAL" | "BLOCK_FOLDED" | undefined {
    const r = this.resolve(path);
    return r && isScalar(r.node) ? ((r.node.type as ReturnType<YamlDoc["styleOf"]>) ?? "PLAIN") : undefined;
  }

  /** True when the collection at `path` is written in flow style (`[a, b]`, `{a: 1}`). */
  isFlow(path: Path): boolean {
    const r = this.resolve(path);
    return !!r && (isMap(r.node) || isSeq(r.node)) && !!r.node.flow;
  }

  /** Where a path lives in the text. For a missing path the nearest existing ancestor is returned. */
  locate(path: Path): SourceLocation | undefined {
    for (let n = path.length; n >= 0; n--) {
      const sub = path.slice(0, n);
      const r = this.resolve(sub);
      if (!r) continue;
      if (n === 0) {
        const c = this.doc.contents as { range?: [number, number, number] } | null;
        return c?.range ? { offset: c.range[0], end: this.contentEnd(c.range), exact: n === path.length } : { offset: 0, end: 0, exact: n === path.length };
      }
      const key = r.keyNode;
      if (key?.range) {
        const end = r.node && !this.isNullNode(r.node) ? this.nodeEnd(r.node) : key.range[1];
        return { offset: key.range[0], end: Math.max(end, key.range[1]), exact: n === path.length };
      }
      const range = (r.node as { range?: [number, number, number] } | null)?.range;
      if (range) return { offset: range[0], end: this.contentEnd(range), exact: n === path.length };
    }
    return undefined;
  }

  /** The path of the innermost entry that contains `offset`. */
  pathAt(offset: number): PathSegment[] {
    const out: PathSegment[] = [];
    let node: AnyNode = this.doc.contents;
    for (;;) {
      if (isAlias(node)) break;
      if (isMap(node)) {
        const hit = node.items.find((p) => {
          const k = p.key as { range?: [number, number, number] } | null;
          if (!k?.range) return false;
          return offset >= k.range[0] && offset <= this.pairEnd(p as never);
        });
        if (!hit) break;
        out.push(String(isScalar(hit.key) ? hit.key.value : hit.key));
        node = hit.value;
      } else if (isSeq(node)) {
        let found = -1;
        node.items.forEach((it, i) => {
          const r = (it as { range?: [number, number, number] } | null)?.range;
          if (r && offset >= this.seqItemStart(node as YAMLSeq, i) && offset <= this.contentEnd(r)) found = i;
        });
        if (found < 0) break;
        out.push(found);
        node = node.items[found];
      } else break;
    }
    return out;
  }

  // ---------------------------------------------------------------- editing

  /**
   * Sets the value at `path`. An existing scalar is replaced in place (quoting style kept), an empty
   * value (`key:`) is filled, and a missing path is created (parents included) at the end of its map.
   */
  set(path: Path, value: unknown, opts: InsertKeyOptions = {}): TextEdit[] {
    this.requireEditable();
    if (path.length === 0) throw new EditError("Cannot replace the whole document", "unsupported");
    const r = this.resolve(path);
    if (r) {
      const node = r.node;
      if (node == null || this.isNullNode(node)) return this.fillEmpty(path, r, value);
      if (isScalar(node) || isAlias(node)) {
        if (value !== null && typeof value === "object") return this.replace(path, value);
        return this.replaceScalar(node as Scalar, value, isFlowContext(this.resolve(path.slice(0, -1))?.node));
      }
      if (value !== null && typeof value === "object") return this.replace(path, value);
      throw new EditError(`Cannot replace a ${isMap(node) ? "mapping" : "list"} with a scalar`, "unsupported");
    }
    // Missing: find the deepest existing ancestor and add the rest as a nested key.
    let n = path.length - 1;
    while (n > 0 && !this.resolve(path.slice(0, n))) n--;
    const parent = path.slice(0, n);
    const rest = path.slice(n);
    const first = rest[0];
    if (typeof first !== "string") throw new EditError("Cannot create a list item by index; use insertItem", "unsupported");
    const parentNode = n === 0 ? this.rootNodeOrNull() : this.resolve(parent)?.node;
    if (parentNode && isSeq(parentNode)) throw new EditError("Cannot add a key to a list", "unsupported");
    let nested: unknown = value;
    for (let i = rest.length - 1; i >= 1; i--) {
      const seg = rest[i]!;
      nested = typeof seg === "number" ? [nested] : { [seg]: nested };
    }
    return this.insertKey(parent, first, nested, parent.length === 0 ? opts : {});
  }

  /** Alias of {@link set} for scalar values. */
  setScalar(path: Path, value: string | number | boolean | null): TextEdit[] {
    return this.set(path, value);
  }

  /** Replaces the value at `path` with any JS value (for example a shorthand string item with a mapping). */
  replace(path: Path, value: unknown): TextEdit[] {
    this.requireEditable();
    const r = this.resolve(path);
    if (!r || r.node == null) throw new EditError("Nothing to replace at " + path.join("."), "missing");
    const node = r.node as { range?: [number, number, number] };
    if (!node.range) throw new EditError("Node has no source range", "unsupported");
    const start = node.range[0];
    const end = this.contentEnd(node.range);
    if (value === null || typeof value !== "object") return [{ offset: start, length: end - start, text: this.scalarText(value, this.styleOf(path)) }];
    const parent = this.resolve(path.slice(0, -1));
    if (parent && isSeq(parent.node) && !parent.node.flow && typeof path[path.length - 1] === "number") {
      // `- text` becomes `- key: v` with continuation lines under the item.
      const col = start - this.lineStart(start);
      const lines = this.blockLines(value);
      return [{ offset: start, length: end - start, text: lines.join(this.eol + " ".repeat(col)) }];
    }
    if (isFlowContext(parent?.node)) return [{ offset: start, length: end - start, text: this.flowText(value) }];
    // `key: text` becomes `key: [a, b]` (flow keeps the edit on one line).
    return [{ offset: start, length: end - start, text: this.flowText(value) }];
  }

  /**
   * Inserts `value` as an item of the list at `path` (end of the list when `index` is omitted).
   * A missing or empty list is created.
   */
  insertItem(path: Path, value: unknown, index?: number): TextEdit[] {
    this.requireEditable();
    const r = this.resolve(path);
    if (!r) {
      if (path.length === 0) throw new EditError("The document root is not a list", "unsupported");
      const last = path[path.length - 1];
      if (typeof last !== "string") throw new EditError("Cannot create a list inside a list item", "unsupported");
      return this.set(path, [value]);
    }
    const node = r.node;
    if (node == null || this.isNullNode(node)) return this.fillEmpty(path, r, [value]);
    if (!isSeq(node)) throw new EditError("Not a list: " + path.join("."), "unsupported");
    const i = index === undefined ? node.items.length : Math.max(0, Math.min(index, node.items.length));
    if (node.flow) return this.insertFlow(node, i, this.flowItemText(value, this.siblingStyle(node)));
    if (node.items.length === 0) return this.fillEmpty(path, r, [value]);
    return this.insertBlock(node, i, this.blockItemLines(value, this.siblingStyle(node)));
  }

  /** Adds `key: value` to the mapping at `path` (the document root for an empty path). */
  insertKey(path: Path, key: string, value: unknown, opts: InsertKeyOptions = {}): TextEdit[] {
    this.requireEditable();
    if (path.length === 0 && this.isEmpty) return this.insertIntoEmptyDocument(key, value);
    const r = path.length === 0 ? { node: this.rootNodeOrNull(), keyNode: undefined, pair: undefined } : this.resolve(path);
    if (!r) throw new EditError("Missing parent " + path.join("."), "missing");
    const node = r.node;
    if (node == null || this.isNullNode(node)) return this.fillEmpty(path, r as never, { [key]: value });
    if (!isMap(node)) throw new EditError("Not a mapping: " + path.join("."), "unsupported");
    if (node.items.some((p) => isScalar(p.key) && String(p.key.value) === key)) throw new EditError(`Key ${key} already exists`, "unsupported");
    const index = this.keyIndex(node, key, path.length === 0 && !opts.order && opts.index === undefined && this.rootOrder ? { order: this.rootOrder } : opts);
    if (node.flow) return this.insertFlow(node, index, `${this.keyText(key)}: ${this.flowText(value)}`);
    if (node.items.length === 0) return this.fillEmpty(path, r as never, { [key]: value });
    const lines = this.blockPairLines(key, value);
    const isRoot = path.length === 0;
    return this.insertBlock(node, index, lines, isRoot);
  }

  /** Removes the key or list item at `path`. Containers that become empty are removed too (unless `prune` is false). */
  remove(path: Path, prune = true): TextEdit[] {
    this.requireEditable();
    if (path.length === 0) throw new EditError("Cannot remove the document root", "unsupported");
    const parentPath = path.slice(0, -1);
    const parent = parentPath.length === 0 ? { node: this.rootNodeOrNull() } : this.resolve(parentPath);
    const seg = path[path.length - 1]!;
    if (!parent || !parent.node || (!isMap(parent.node) && !isSeq(parent.node))) throw new EditError("Nothing to remove at " + path.join("."), "missing");
    const coll = parent.node as Collection;
    const idx = this.indexIn(coll, seg);
    if (idx < 0) throw new EditError("Nothing to remove at " + path.join("."), "missing");
    if (!coll.flow && coll.items.length === 1 && prune && parentPath.length > 0 && this.resolve(parentPath)) {
      return this.remove(parentPath, prune);
    }
    if (coll.flow) return this.removeFlow(coll, idx);
    return this.removeBlock(coll, idx);
  }

  /** Removes item `index` of the list at `path`. */
  removeItem(path: Path, index: number, prune = true): TextEdit[] {
    return this.remove([...path, index], prune);
  }

  /** Moves a list item from one index to another (the final index of the item is `to`). */
  moveItem(path: Path, from: number, to: number): TextEdit[] {
    this.requireEditable();
    const r = this.resolve(path);
    if (!r || !isSeq(r.node)) throw new EditError("Not a list: " + path.join("."), "unsupported");
    const seq = r.node;
    const n = seq.items.length;
    if (from < 0 || from >= n || to < 0 || to >= n) throw new EditError("Index out of range", "missing");
    if (from === to) return [];
    const lo = Math.min(from, to);
    const hi = Math.max(from, to);
    const order = [...Array(n).keys()];
    const [moved] = order.splice(from, 1);
    order.splice(to, 0, moved!);
    if (seq.flow) {
      const ends = seq.items.map((it) => this.itemRange(it));
      const start = ends[lo]![0];
      const end = ends[hi]![1];
      const texts = ends.map(([s, e]) => this.text.slice(s, e));
      const seps: string[] = [];
      for (let i = lo; i < hi; i++) seps.push(this.text.slice(ends[i]![1], ends[i + 1]![0]));
      const pieces = order.slice(lo, hi + 1).map((i) => texts[i]!);
      let out = pieces[0]!;
      for (let i = 1; i < pieces.length; i++) out += seps[i - 1]! + pieces[i]!;
      return [{ offset: start, length: end - start, text: out }];
    }
    const entries = this.entries(seq);
    const blocks = entries.map((e, i) => {
      const s = this.blockStart(e, i === 0);
      const next = entries[i + 1];
      const stop = next ? this.blockStart(next, false) : this.afterEol(this.lineEndExcl(e.end));
      return { s, e: stop };
    });
    if (entries.slice(lo, hi + 1).some((e) => e.inline)) throw new EditError("Cannot move a nested list item", "unsupported");
    const spanStart = blocks[lo]!.s;
    const spanEnd = blocks[hi]!.e;
    const lastHasEol = /[\r\n]$/.test(this.text.slice(blocks[hi]!.s, blocks[hi]!.e));
    const parts = order.slice(lo, hi + 1).map((i) => {
      let t = this.text.slice(blocks[i]!.s, blocks[i]!.e);
      if (!/[\r\n]$/.test(t)) t += this.eol;
      return t;
    });
    let out = parts.join("");
    if (!lastHasEol && hi === n - 1) out = out.replace(/(\r?\n)$/, "");
    return [{ offset: spanStart, length: spanEnd - spanStart, text: out }];
  }

  /** Renames the key at `path` (the last segment must be a key). */
  renameKey(path: Path, newKey: string): TextEdit[] {
    this.requireEditable();
    const r = this.resolve(path);
    if (!r || !r.keyNode?.range) throw new EditError("No key at " + path.join("."), "missing");
    const parent = this.resolve(path.slice(0, -1));
    const coll = path.length === 1 ? this.rootNodeOrNull() : parent?.node;
    if (isMap(coll) && coll.items.some((p) => isScalar(p.key) && String(p.key.value) === newKey)) throw new EditError(`Key ${newKey} already exists`, "unsupported");
    const [s, e] = r.keyNode.range;
    const style = (r.keyNode as Scalar).type as string | undefined;
    return [{ offset: s, length: this.contentEnd([s, e, e]) - s, text: this.scalarText(newKey, style as never, true) }];
  }

  // ---------------------------------------------------------------- internals: lookup

  private requireEditable(): void {
    if (this.doc.errors.length > 0) throw new EditError("The YAML has syntax errors: " + (this.errors[0]?.message ?? ""), "syntax");
  }

  private rootNodeOrNull(): AnyNode {
    return this.doc.contents;
  }

  private isNullNode(node: AnyNode): boolean {
    if (!isScalar(node)) return false;
    if (node.value !== null) return false;
    const range = node.range;
    // An explicit `null` or `~` has text; an empty value has a zero-length range.
    return !range || range[1] === range[0];
  }

  private resolve(path: Path): { node: AnyNode; keyNode?: Scalar; pair?: unknown } | undefined {
    let node: AnyNode = this.doc.contents;
    let keyNode: Scalar | undefined;
    let pair: unknown;
    for (const seg of path) {
      if (isAlias(node)) node = node.resolve(this.doc);
      if (isMap(node)) {
        const p = node.items.find((x) => isScalar(x.key) && String(x.key.value) === String(seg));
        if (!p) return undefined;
        node = p.value;
        keyNode = p.key as Scalar;
        pair = p;
      } else if (isSeq(node)) {
        if (typeof seg !== "number" || seg < 0 || seg >= node.items.length) return undefined;
        node = node.items[seg];
        keyNode = undefined;
        pair = undefined;
      } else return undefined;
    }
    return { node, keyNode, pair };
  }

  private indexIn(coll: Collection, seg: PathSegment): number {
    if (isSeq(coll)) return typeof seg === "number" && seg >= 0 && seg < coll.items.length ? seg : -1;
    return coll.items.findIndex((p) => isScalar(p.key) && String(p.key.value) === String(seg));
  }

  private keyIndex(map: YAMLMap, key: string, opts: InsertKeyOptions): number {
    const n = map.items.length;
    if (opts.index !== undefined) return Math.max(0, Math.min(opts.index, n));
    if (!opts.order) return n;
    const rank = opts.order.indexOf(key);
    if (rank < 0) return n;
    let idx = 0;
    map.items.forEach((p, i) => {
      const r = isScalar(p.key) ? opts.order!.indexOf(String(p.key.value)) : -1;
      if (r >= 0 && r < rank) idx = i + 1;
    });
    // Keys we do not know the rank of stay where they are; if nothing precedes us, go first only
    // when an existing known key ranks after us, otherwise append.
    if (idx === 0) {
      const anyLater = map.items.some((p) => isScalar(p.key) && opts.order!.indexOf(String(p.key.value)) > rank);
      return anyLater ? 0 : n;
    }
    return idx;
  }

  // ---------------------------------------------------------------- internals: text geometry

  private lineStart(i: number): number {
    const j = this.text.lastIndexOf("\n", i - 1);
    return j < 0 ? 0 : j + 1;
  }

  private lineEndExcl(i: number): number {
    let j = i;
    while (j < this.text.length && this.text[j] !== "\n" && this.text[j] !== "\r") j++;
    return j;
  }

  private afterEol(i: number): number {
    if (i >= this.text.length) return this.text.length;
    if (this.text[i] === "\r" && this.text[i + 1] === "\n") return i + 2;
    return i + 1;
  }

  /**
   * Start of the lines an entry owns: its own first line, plus the full-line comments directly above it that are
   * aligned with it. The first entry of a collection owns no comments (they head the whole collection).
   */
  private blockStart(e: Entry, isFirst: boolean): number {
    let ls = this.lineStart(e.start);
    if (isFirst || e.inline) return ls;
    const col = e.start - ls;
    while (ls > 0) {
      const prev = this.lineStart(ls - 1);
      const m = /^([ \t]*)#/.exec(this.text.slice(prev, ls));
      if (!m || m[1]!.length !== col) break;
      ls = prev;
    }
    return ls;
  }

  private isBlankLine(lineStart: number): boolean {
    return /^[ \t]*(\r?\n|$)/.test(this.text.slice(lineStart, this.lineEndExcl(lineStart) + 2));
  }

  private contentEnd(range: readonly [number, number, number]): number {
    let e = range[1];
    while (e > range[0] && /\s/.test(this.text[e - 1]!)) e--;
    return e;
  }

  private nodeEnd(node: AnyNode): number {
    const range = (node as { range?: [number, number, number] }).range;
    return range ? this.contentEnd(range) : 0;
  }

  private itemRange(item: AnyNode): [number, number] {
    const r = (item as { range?: [number, number, number] }).range!;
    return [r[0], this.contentEnd(r)];
  }

  /** End of a map pair: end of its value, or just after the colon when the value is empty. */
  private pairEnd(p: { key: unknown; value: unknown }): number {
    const k = p.key as { range?: [number, number, number] };
    const keyEnd = k.range ? this.contentEnd(k.range) : 0;
    if (p.value == null || this.isNullNode(p.value)) {
      let j = keyEnd;
      while (j < this.text.length && this.text[j] !== ":" && this.text[j] !== "\n") j++;
      return this.text[j] === ":" ? j + 1 : keyEnd;
    }
    return Math.max(this.nodeEnd(p.value), keyEnd);
  }

  private seqItemStart(seq: YAMLSeq, i: number): number {
    const item = seq.items[i] as { range?: [number, number, number] } | null;
    const itemStart = item?.range ? item.range[0] : 0;
    if (seq.flow) return itemStart;
    const indent = (seq.srcToken as { indent?: number } | undefined)?.indent ?? 0;
    let ls = this.lineStart(itemStart);
    for (let guard = 0; guard < 50 && ls >= 0; guard++) {
      if (this.text[ls + indent] === "-" && /^[ \-]*$/.test(this.text.slice(ls, ls + indent))) return ls + indent;
      if (ls === 0) break;
      ls = this.lineStart(ls - 1);
    }
    return itemStart;
  }

  /** Extends an entry end over the full-line comments right below it that are indented deeper than the entry. */
  private withTrailingComments(end: number, col: number): number {
    let e = end;
    for (;;) {
      const next = this.afterEol(this.lineEndExcl(e));
      if (next >= this.text.length || next === e) break;
      const lineEnd = this.lineEndExcl(next);
      const m = /^([ \t]*)#/.exec(this.text.slice(next, lineEnd));
      if (!m || m[1]!.length <= col) break;
      e = lineEnd;
    }
    return e;
  }

  private entries(coll: Collection): Entry[] {
    const out: Entry[] = [];
    if (isMap(coll)) {
      for (const p of coll.items) {
        const k = p.key as { range?: [number, number, number] };
        const start = k.range?.[0] ?? 0;
        out.push({ start, end: this.withTrailingComments(this.pairEnd(p as never), start - this.lineStart(start)), inline: !/^[ \t]*$/.test(this.text.slice(this.lineStart(start), start)) });
      }
    } else {
      coll.items.forEach((it, i) => {
        const start = this.seqItemStart(coll, i);
        const range = (it as { range?: [number, number, number] } | null)?.range;
        const end = it == null || this.isNullNode(it) || !range ? start + 1 : Math.max(this.contentEnd(range), start + 1);
        out.push({ start, end: this.withTrailingComments(end, start - this.lineStart(start)), inline: !/^[ \t]*$/.test(this.text.slice(this.lineStart(start), start)) });
      });
    }
    return out;
  }

  private collectionIndent(coll: Collection): number {
    const tok = coll.srcToken as { indent?: number } | undefined;
    if (tok && typeof tok.indent === "number") return tok.indent;
    const first = this.entries(coll)[0];
    return first ? first.start - this.lineStart(first.start) : 0;
  }

  private detectStyle(): { unit: number; indentSeq: boolean } {
    let unit = 0;
    let indentSeq = true;
    const visit = (node: AnyNode, parentIndent: number, parentIsMapKey: boolean) => {
      if (isMap(node) || isSeq(node)) {
        const ind = (node.srcToken as { indent?: number } | undefined)?.indent;
        if (!node.flow && typeof ind === "number") {
          if (isSeq(node) && parentIsMapKey && ind === parentIndent) indentSeq = false;
          if (unit === 0 && ind > parentIndent && !(isSeq(node) && ind === parentIndent)) unit = ind - parentIndent;
          if (isMap(node)) for (const p of node.items) visit(p.value, ind, true);
          else for (const it of node.items) visit(it, ind + 2, false);
        }
      }
    };
    const root = this.doc.contents;
    if (isMap(root) || isSeq(root)) {
      const ind = (root.srcToken as { indent?: number } | undefined)?.indent ?? 0;
      if (isMap(root)) for (const p of root.items) visit(p.value, ind, true);
      else for (const it of root.items) visit(it, ind + 2, false);
    }
    return { unit: unit >= 1 && unit <= 8 ? unit : 2, indentSeq };
  }

  // ---------------------------------------------------------------- internals: serialization

  private stringifyOptions() {
    return { indent: this.unit, indentSeq: this.indentSeq, lineWidth: 0, minContentWidth: 0 } as const;
  }

  private trimEol(s: string): string {
    return s.replace(/\r?\n$/, "");
  }

  /** Text of a scalar (or a key) in the requested quoting style, one line. */
  private scalarText(value: unknown, style?: "PLAIN" | "QUOTE_DOUBLE" | "QUOTE_SINGLE" | "BLOCK_LITERAL" | "BLOCK_FOLDED", asKey = false, inFlow = false): string {
    if (value === null || typeof value !== "string") return this.trimEol(stringify(value, this.stringifyOptions()));
    const needsDouble = /[\r\n\u0000-\u001f]/.test(value);
    let type: "PLAIN" | "QUOTE_DOUBLE" | "QUOTE_SINGLE" = style === "QUOTE_DOUBLE" || style === "QUOTE_SINGLE" ? style : "PLAIN";
    if (style === "BLOCK_LITERAL" || style === "BLOCK_FOLDED") type = "QUOTE_DOUBLE";
    if (needsDouble) type = "QUOTE_DOUBLE";
    // In a flow collection `{`, `}`, `[`, `]` and `,` end a plain text, so such a text is quoted.
    else if (inFlow && type === "PLAIN" && /[[\]{},]/.test(value)) type = "QUOTE_SINGLE";
    const s = new Scalar(value);
    s.type = type;
    const out = this.trimEol(stringify(s, { ...this.stringifyOptions(), ...(asKey ? { simpleKeys: true } : {}) }));
    return out;
  }

  private keyText(key: string): string {
    return this.scalarText(key, "PLAIN", true);
  }

  private siblingStyle(seq: YAMLSeq): "PLAIN" | "QUOTE_DOUBLE" | "QUOTE_SINGLE" | undefined {
    for (const it of seq.items) if (isScalar(it) && typeof it.value === "string") return (it.type as never) ?? "PLAIN";
    return undefined;
  }

  /** Lines of `key: value` in block style, relative indentation only. */
  private blockPairLines(key: string, value: unknown): string[] {
    const doc = new Document({ [key]: value });
    const lines = this.trimEol(doc.toString(this.stringifyOptions())).split(/\r?\n/);
    return lines;
  }

  /** Lines of a block sequence item: `- ...`. */
  private blockItemLines(value: unknown, style?: "PLAIN" | "QUOTE_DOUBLE" | "QUOTE_SINGLE"): string[] {
    if (value === null || typeof value !== "object") return ["- " + this.scalarText(value, style)];
    const doc = new Document([value]);
    return this.applyDashGap(this.trimEol(doc.toString(this.stringifyOptions())).split(/\r?\n/));
  }

  /** Files such as `-   key: v` put more than one space after the dash; match that for new items. */
  private applyDashGap(lines: string[]): string[] {
    const gap = this.dashGap();
    if (gap <= 2 || !lines[0]?.startsWith("- ")) return lines;
    const extra = " ".repeat(gap - 2);
    return lines.map((l, i) => (i === 0 ? "-" + extra + l.slice(1) : extra + l));
  }

  private dashGap(): number {
    const find = (node: AnyNode): number => {
      if (isSeq(node) && !node.flow && node.items.length > 0) {
        const it = node.items[0] as { range?: [number, number, number] } | null;
        if (it?.range && isMap(it)) return it.range[0] - this.seqItemStart(node, 0);
      }
      if (isMap(node)) for (const p of node.items) { const g = find(p.value); if (g) return g; }
      if (isSeq(node)) for (const it of node.items) { const g = find(it); if (g) return g; }
      return 0;
    };
    return find(this.doc.contents);
  }

  /** Lines of a block collection or scalar, with relative indentation. */
  private blockLines(value: unknown): string[] {
    const doc = new Document(value);
    return this.trimEol(doc.toString(this.stringifyOptions())).split(/\r?\n/);
  }

  /** One-line flow text of any value. */
  private flowText(value: unknown): string {
    if (value === null || typeof value !== "object") return this.scalarText(value);
    const doc = new Document(value);
    yaml_flow(doc.contents);
    return this.trimEol(doc.toString({ ...this.stringifyOptions(), flowCollectionPadding: false })).replace(/\r?\n\s*/g, " ");
  }

  private flowItemText(value: unknown, style?: "PLAIN" | "QUOTE_DOUBLE" | "QUOTE_SINGLE"): string {
    return value !== null && typeof value === "object" ? this.flowText(value) : this.scalarText(value, style);
  }

  // ---------------------------------------------------------------- internals: edits

  private replaceScalar(node: Scalar | AnyNode, value: unknown, inFlow = false): TextEdit[] {
    const n = node as Scalar;
    const range = n.range;
    if (!range) throw new EditError("Node has no source range", "unsupported");
    if (isAlias(node)) {
      const s = range[0];
      const e = this.contentEnd(range);
      return [{ offset: s, length: e - s, text: this.scalarText(value) }];
    }
    // An empty quoted string (`""`) has no style worth keeping: it is what a cleared field writes, so the next value stays plain.
    const style = (n.value === "" ? undefined : n.type) as never;
    const text = this.scalarText(value, style, false, inFlow);
    const start = range[0];
    const end = this.contentEnd(range);
    if (this.text.slice(start, end) === text) return [];
    // A block scalar owns its header line and indented body: replace the whole body.
    return [{ offset: start, length: end - start, text }];
  }

  /** Fills `key:` (or an empty item) with a value. */
  private fillEmpty(path: Path, r: { node: AnyNode; keyNode?: Scalar; pair?: unknown }, value: unknown): TextEdit[] {
    if (path.length === 0 || (!r.keyNode && !isSeq(this.resolve(path.slice(0, -1))?.node))) {
      // The empty root (comments only) or an empty document.
      return this.insertIntoEmptyDocument(Object.keys(value as object)[0]!, (value as Record<string, unknown>)[Object.keys(value as object)[0]!]);
    }
    const isScalarValue = value === null || typeof value !== "object";
    if (r.keyNode) {
      const key = r.keyNode;
      const keyStart = key.range![0];
      const col = keyStart - this.lineStart(keyStart);
      const pairEnd = this.pairEnd({ key, value: r.node });
      if (isScalarValue) return [{ offset: pairEnd, length: 0, text: " " + this.scalarText(value) }];
      // An empty flow collection written explicitly (`[]`, `{}`) is a non-null node and handled elsewhere.
      const lines = this.blockLines(value);
      const parentIsSeqItemMap = false;
      void parentIsSeqItemMap;
      const ind = " ".repeat(col + (isArrayLike(value) && !this.indentSeq ? 0 : this.unit));
      return [{ offset: pairEnd, length: 0, text: lines.map((l) => this.eol + ind + l).join("") }];
    }
    // Empty list item: `-` alone.
    const seq = this.resolve(path.slice(0, -1))!.node as YAMLSeq;
    const i = path[path.length - 1] as number;
    const dash = this.seqItemStart(seq, i);
    return [{ offset: dash + 1, length: 0, text: " " + (isScalarValue ? this.scalarText(value) : this.flowText(value)) }];
  }

  private insertIntoEmptyDocument(key: string, value: unknown): TextEdit[] {
    const lines = this.blockPairLines(key, value);
    let prefix = "";
    if (this.text.length > 0 && !/[\r\n]$/.test(this.text)) prefix = this.eol;
    return [{ offset: this.text.length, length: 0, text: prefix + lines.join(this.eol) + this.eol }];
  }

  private insertBlock(coll: Collection, index: number, lines: string[], rootSection = false): TextEdit[] {
    const entries = this.entries(coll);
    const ind = " ".repeat(this.collectionIndent(coll));
    const n = entries.length;
    if (index < n) {
      const e = entries[index]!;
      if (e.inline) {
        const text = lines.map((l, k) => (k === 0 ? l : ind + l)).join(this.eol) + this.eol + ind;
        return [{ offset: e.start, length: 0, text }];
      }
      const at = this.blockStart(e, index === 0);
      let body = lines.map((l) => ind + l).join(this.eol) + this.eol;
      if (rootSection && this.rootUsesBlankLines(coll) && index > 0) body += this.eol;
      return [{ offset: at, length: 0, text: body }];
    }
    const last = entries[n - 1]!;
    const lineEnd = this.lineEndExcl(last.end);
    const body = lines.map((l) => ind + l).join(this.eol);
    if (lineEnd >= this.text.length) return [{ offset: this.text.length, length: 0, text: (rootSection && this.rootUsesBlankLines(coll) ? this.eol : "") + this.eol + body }];
    let at = this.afterEol(lineEnd);
    let text = body + this.eol;
    if (rootSection && this.rootUsesBlankLines(coll)) {
      // Keep sections separated by a blank line: go after the blank lines that follow the last entry.
      let probe = at;
      while (probe < this.text.length && /^[ \t]*(\r?\n)/.test(this.text.slice(probe, probe + 200))) {
        const m = /^[ \t]*(\r?\n)/.exec(this.text.slice(probe, probe + 200))!;
        probe += m[0].length;
      }
      if (probe > at) {
        // Blank lines follow: put the new section after them and give it its own trailing blank line only if more content follows.
        const more = probe < this.text.length;
        at = probe;
        text = body + this.eol + (more ? this.eol : "");
        if (!more) {
          // nothing follows: insert before the trailing blank lines instead, with a blank line above.
          at = this.afterEol(lineEnd);
          text = this.eol + body + this.eol;
        }
      } else {
        text = this.eol + body + this.eol;
      }
    }
    return [{ offset: at, length: 0, text }];
  }

  /** True when the root mapping separates its entries with blank lines. */
  private rootUsesBlankLines(coll: Collection): boolean {
    const entries = this.entries(coll);
    for (let i = 0; i + 1 < entries.length; i++) {
      const gap = this.text.slice(entries[i]!.end, entries[i + 1]!.start);
      if (/\r?\n[ \t]*\r?\n/.test(gap)) return true;
    }
    return false;
  }

  private insertFlow(coll: Collection, index: number, itemText: string): TextEdit[] {
    const range = (coll as { range?: [number, number, number] }).range!;
    const open = range[0];
    const close = this.contentEnd(range) - 1;
    if (coll.items.length === 0) {
      return [{ offset: open + 1, length: close - (open + 1), text: itemText }];
    }
    if (index < coll.items.length) {
      const [s] = this.flowItemRange(coll, index);
      return [{ offset: s, length: 0, text: itemText + ", " }];
    }
    const [, e] = this.flowItemRange(coll, coll.items.length - 1);
    return [{ offset: e, length: 0, text: ", " + itemText }];
  }

  private flowItemRange(coll: Collection, i: number): [number, number] {
    if (isMap(coll)) {
      const p = coll.items[i]!;
      const k = p.key as { range?: [number, number, number] };
      return [k.range?.[0] ?? 0, this.pairEnd(p as never)];
    }
    return this.itemRange(coll.items[i]);
  }

  private removeFlow(coll: Collection, idx: number): TextEdit[] {
    const ranges = coll.items.map((_, i) => this.flowItemRange(coll, i));
    const [s, e] = ranges[idx]!;
    if (ranges.length === 1) return [{ offset: s, length: e - s, text: "" }];
    if (idx + 1 < ranges.length) return [{ offset: s, length: ranges[idx + 1]![0] - s, text: "" }];
    const prevEnd = ranges[idx - 1]![1];
    return [{ offset: prevEnd, length: e - prevEnd, text: "" }];
  }

  private removeBlock(coll: Collection, idx: number): TextEdit[] {
    const entries = this.entries(coll);
    const e = entries[idx]!;
    if (e.inline) {
      const next = entries[idx + 1];
      if (next) return [{ offset: e.start, length: next.start - e.start, text: "" }];
      return [{ offset: e.start, length: e.end - e.start, text: "" }];
    }
    let from = this.blockStart(e, idx === 0);
    let to = this.afterEol(this.lineEndExcl(e.end));
    if (to >= this.text.length && !/[\r\n]$/.test(this.text) && from > 0) {
      // Last line without a line ending: take the previous line ending instead.
      from = this.text[from - 2] === "\r" ? from - 2 : from - 1;
      to = this.text.length;
    } else if (e.start - this.lineStart(e.start) === 0 && coll === this.doc.contents) {
      // A top-level section: do not leave two blank lines (or a blank line at the end of the file) behind.
      const blankBefore = from === 0 || this.isBlankLine(this.lineStart(from - 1));
      const blank = /^[ \t]*\r?\n/;
      if (blankBefore && to < this.text.length) {
        while (to < this.text.length) {
          const m = blank.exec(this.text.slice(to, to + 200));
          if (!m) break;
          to += m[0].length;
        }
      }
      if (to >= this.text.length) {
        while (from > 0 && this.isBlankLine(this.lineStart(from - 1))) from = this.lineStart(from - 1);
      }
    }
    return [{ offset: from, length: to - from, text: "" }];
  }
}

function isArrayLike(v: unknown): boolean {
  return Array.isArray(v);
}

function isFlowContext(node: AnyNode): boolean {
  return (isMap(node) || isSeq(node)) && !!node.flow;
}

/** Marks every collection of a node tree as flow style. */
function yaml_flow(node: unknown): void {
  if (isMap(node) || isSeq(node)) {
    node.flow = true;
    for (const it of node.items) {
      if (isMap(node)) yaml_flow((it as { value?: unknown }).value);
      else yaml_flow(it);
    }
  }
}
