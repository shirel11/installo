// Everything a field can refer to (variables, assets, text keys, installer values, answers, features, services, accounts).
// The server answers `installo/references`; without a server the same lists are derived from the document.
import { useEffect, useMemo, useState } from "react";
import type { YamlDoc } from "../doc/yamlDoc";
import type { StringKey, TFunction } from "../i18n";
import { useStore, useStudio } from "./context";
import type { StudioStore } from "./store";

/**
 * What a field holds. It decides which references the insert list offers:
 * text (visible words), path (folders and files), file (one file), icon and image (picture files), property (a name of an
 * installer value), account (a Windows account), feature, service, condition (an expression), installDir (the install folder
 * template: one base folder, then only [Manufacturer] and [ProductName]), any (everything).
 */
export type RefType = "any" | "text" | "path" | "file" | "icon" | "image" | "property" | "account" | "feature" | "service" | "condition" | "installDir";

export interface ReferenceItem {
  name: string;
  /** The exact text to put in the field. */
  insert: string;
  kind: string;
  type: string;
  description: string;
  value?: string | null;
  page?: string | null;
  label?: string | null;
  /**
   * How choosing the item changes the field: `replace` puts it in place of the whole value, `root` swaps the base folder at the
   * start of an install folder and keeps the rest. Without it the item is inserted at the caret (or replaces, by the field type).
   */
  mode?: "replace" | "root";
}

export interface ReferenceGroup {
  id: string;
  title: string;
  items: ReferenceItem[];
}

export interface ReferenceCatalog {
  groups: ReferenceGroup[];
  rules?: { propertyName?: string; propertyNameMaxLength?: number; reservedPropertyNames?: string[] };
}

const EMPTY: ReferenceCatalog = { groups: [] };

type Raw = Record<string, unknown>;
const isObj = (v: unknown): v is Raw => typeof v === "object" && v !== null && !Array.isArray(v);
const str = (v: unknown): string | undefined => (typeof v === "string" ? v : typeof v === "number" ? String(v) : undefined);
const list = (v: unknown): unknown[] => (Array.isArray(v) ? v : []);
const entries = (v: unknown): Array<[string, unknown]> => (isObj(v) ? Object.entries(v) : []);

/** Extension to asset type: icon, image, text or other. Same rule as the server. */
export function assetType(path: string): string {
  const ext = /\.[^./\\]+$/.exec(path.toLowerCase())?.[0] ?? "";
  if (ext === ".ico") return "icon";
  if ([".png", ".jpg", ".jpeg", ".bmp", ".gif", ".svg"].includes(ext)) return "image";
  if ([".txt", ".md", ".markdown", ".rtf"].includes(ext)) return "text";
  return "other";
}

const BUILTIN: Array<[string, string, string?]> = [
  ["INSTALLDIR", "The folder the product is installed in.", "path"],
  ["ProductName", "The product name.", "text"],
  ["ProductVersion", "The product version.", "text"],
  ["Manufacturer", "The manufacturer.", "text"],
  ["ProgramFiles64Folder", "Program Files: 64-bit programs."],
  ["ProgramFilesFolder", "Program Files (x86): 32-bit programs."],
  ["CommonAppDataFolder", "ProgramData: data shared by all users."],
  ["LocalAppDataFolder", "AppData\\Local of the user."],
  ["AppDataFolder", "AppData\\Roaming of the user."],
  ["WindowsFolder", "The Windows folder."],
  ["System64Folder", "The 64-bit system folder."],
  ["TempFolder", "The Temp folder of the user."],
  ["DesktopFolder", "The Desktop of the current user."],
  ["ProgramMenuFolder", "The Start menu Programs folder."],
  ["StartupFolder", "The Startup folder."],
  ["PersonalFolder", "The Documents folder of the user."],
];

const ACCOUNTS: Array<[string, string]> = [
  ["Users", "All users of the computer."],
  ["Administrators", "The administrators of the computer."],
  ["Everyone", "Everyone, including guests."],
  ["SYSTEM", "The Local System account."],
  ["Local Service", "A service account with few rights."],
  ["Network Service", "A service account that can use the network."],
  ["Authenticated Users", "Everyone who signed in."],
];

/** The default-language text of a `texts` entry: a plain string, or the first translation. */
export function textPreview(entry: unknown, culture?: string): string | undefined {
  if (typeof entry === "string") return entry;
  if (!isObj(entry)) return undefined;
  const pick = culture ? entry[culture] : undefined;
  return str(pick) ?? str(Object.values(entry)[0]);
}

/** Builds the catalog from the document alone (used when the server cannot answer). */
export function localCatalog(raw: Raw): ReferenceCatalog {
  const vars = new Map<string, ReferenceItem>();
  const addVar = (name: string, value: unknown, description: string) => {
    if (!vars.has(name)) vars.set(name, { name, insert: "${" + name + "}", kind: "variable", type: "text", description, value: str(value) ?? null });
  };
  for (const [n, v] of entries(raw.variables)) addVar(n, isObj(v) ? v.value : v, "A variable of this project.");
  for (const [profile, values] of entries(raw.profiles)) for (const [n, v] of entries(values)) addVar(n, v, `A variable set by the profile '${profile}'.`);
  for (const n of ["git.tag", "git.version", "git.commit", "git.shortCommit", "git.branch"]) addVar(n, undefined, "A Git value.");
  vars.set("env:NAME", { name: "env:NAME", insert: "${env:NAME}", kind: "variable", type: "text", description: "An environment variable of the build computer (replace NAME)." });

  const assets: ReferenceItem[] = [];
  for (const [name, v] of entries(raw.assets)) {
    const path = isObj(v) ? str(v.path) : str(v);
    if (!path) continue;
    assets.push({ name, insert: "${asset:" + name + "}", kind: "asset", type: assetType(path), description: (isObj(v) ? str(v.description) : undefined) ?? `The file ${path}.`, value: path });
  }

  const defaultCulture = str(isObj(raw.product) ? raw.product.language : undefined);
  const texts: ReferenceItem[] = entries(raw.texts).map(([key, v]) => ({
    name: key,
    insert: "${text:" + key + "}",
    kind: "text",
    type: "text",
    description: isObj(v) ? `A text in: ${Object.keys(v).join(", ")}.` : "A text that is the same in every language.",
    value: textPreview(v, defaultCulture) ?? null,
  }));

  const features: ReferenceItem[] = [];
  const walk = (fs: unknown[]) => {
    for (const f of fs) {
      if (!isObj(f)) continue;
      const id = str(f.id);
      if (id) features.push({ name: id, insert: id, kind: "feature", type: "feature", description: str(f.title) ? `The feature '${str(f.title)}'.` : "A feature.", value: str(f.title) ?? null });
      walk(list(f.features));
    }
  };
  walk(list(raw.features));

  const services: ReferenceItem[] = [];
  const accounts: ReferenceItem[] = ACCOUNTS.map(([name, description]) => ({ name, insert: name, kind: "account", type: "account", description }));
  for (const s of list(raw.services)) {
    const name = isObj(s) ? str(s.name) : undefined;
    if (!name) continue;
    services.push({ name, insert: name, kind: "service", type: "service", description: "A service of this project.", value: isObj(s) ? (str(s.account) ?? null) : null });
    accounts.push({ name: "NT SERVICE\\" + name, insert: "NT SERVICE\\" + name, kind: "account", type: "account", description: `The own account of the service '${name}'.` });
  }

  const fields: ReferenceItem[] = [];
  const seen = new Set<string>();
  const addField = (f: unknown, page?: string) => {
    if (!isObj(f)) return;
    const id = str(f.id);
    if (id && !seen.has(id)) {
      seen.add(id);
      fields.push({ name: id, insert: `[${id}]`, kind: "field", type: "property", description: "The answer of the end user.", value: str(f.default) ?? null, page: page ?? null, label: str(f.label) ?? null });
    }
  };
  const blocks = (bs: unknown, page?: string) => {
    for (const b of list(bs)) {
      if (!isObj(b)) continue;
      addField(b.field, page);
      blocks(b.blocks, page);
      for (const c of list(b.columns)) blocks(c, page);
    }
  };
  for (const p of list(raw.pages)) if (isObj(p)) { for (const f of list(p.fields)) addField(f, str(p.id)); blocks(p.blocks, str(p.id)); }
  const screens = isObj(raw.ui) ? raw.ui.screens : undefined;
  for (const [name, def] of entries(screens)) if (isObj(def)) blocks(def.blocks, "ui.screens." + name);

  const g = (id: string, title: string, items: ReferenceItem[]): ReferenceGroup => ({ id, title, items });
  return {
    groups: [
      g("variables", "Variables", [...vars.values()]),
      g("assets", "Files (assets)", assets),
      g("texts", "Translatable texts", texts),
      g("builtin", "Installer values", BUILTIN.map(([n, d, t]) => ({ name: n, insert: `[${n}]`, kind: "builtin", type: t ?? "path", description: d }))),
      g("fields", "Answers from installer pages", fields),
      g("features", "Features", features),
      g("services", "Services", services),
      g("accounts", "Accounts for permissions", accounts),
    ],
  };
}

/**
 * Makes sure the product values (`[Manufacturer]`, `[ProductName]`, `[ProductVersion]`) are in the installer values, each with the
 * current value of the project as its preview. Works on the server answer and on the local one alike.
 */
export function withProductValues(catalog: ReferenceCatalog, raw: Raw): ReferenceCatalog {
  const product = isObj(raw.product) ? raw.product : {};
  const local = localCatalog(raw);
  const values: Record<string, string | undefined> = {
    Manufacturer: str(product.manufacturer),
    ProductName: str(product.name),
    ProductVersion: str(product.version),
  };
  const defaults = new Map((local.groups.find((g) => g.id === "builtin")?.items ?? []).map((i) => [i.name, i]));
  const groups = catalog.groups.some((g) => g.id === "builtin") ? catalog.groups : [...catalog.groups, { id: "builtin", title: "Installer values", items: [] }];
  return {
    ...catalog,
    groups: groups.map((g) => {
      if (g.id !== "builtin") return g;
      const items = g.items.map((i) => (i.name in values && !i.value && values[i.name] ? { ...i, value: resolveRefs(values[i.name]!, local) } : i));
      for (const name of PRODUCT_VALUES) {
        const base = defaults.get(name);
        if (base && !items.some((i) => i.name === name)) items.unshift({ ...base, value: values[name] ? resolveRefs(values[name]!, local) : null });
      }
      return { ...g, items };
    }),
  };
}

const cache = new WeakMap<StudioStore, { key: string; promise: Promise<ReferenceCatalog> }>();

/** The catalog for the current document: asks the server once per document version and falls back to the document. */
export function loadCatalog(store: StudioStore): Promise<ReferenceCatalog> {
  const { version, uri, doc } = store.getState();
  const key = `${uri}#${version}`;
  const hit = cache.get(store);
  if (hit && hit.key === key) return hit.promise;
  const raw = doc.toJS() as Raw;
  const local = withProductValues(localCatalog(raw), raw);
  const promise = store.client.rpc<ReferenceCatalog>("installo/references", uri ? { uri } : {}).then(
    (r) => (r && Array.isArray(r.groups) ? withProductValues(r, raw) : local),
    () => local,
  );
  cache.set(store, { key, promise });
  return promise;
}

/** The catalog, loaded when `wanted` is true (when a list opens or a value holds a reference). Undefined while loading. */
export function useReferences(wanted: boolean): ReferenceCatalog | undefined {
  const store = useStore();
  const { version } = useStudio();
  const [catalog, setCatalog] = useState<ReferenceCatalog | undefined>(undefined);
  useEffect(() => {
    if (!wanted) return;
    let live = true;
    void loadCatalog(store).then((c) => live && setCatalog(c));
    return () => {
      live = false;
    };
  }, [wanted, store, version]);
  return catalog;
}

// ---------------------------------------------------------------------------------------------- filtering

const REPLACES: readonly RefType[] = ["feature", "service", "account"];
/** True for types whose value is one name: choosing a reference replaces the value instead of inserting at the caret. */
export const replacesValue = (type: RefType): boolean => REPLACES.includes(type);

const PRODUCT_VALUES = ["Manufacturer", "ProductName", "ProductVersion"];

/** True when an item of the catalog fits a field of `type`. */
export function fits(item: ReferenceItem, type: RefType): boolean {
  if (type === "any") return true;
  const t = item.type;
  const isAsset = item.kind === "asset";
  switch (type) {
    case "text":
      return item.kind === "variable" || item.kind === "text" || t === "text" || t === "property";
    case "path":
      return item.kind === "variable" || t === "path" || t === "property" || isAsset || (item.kind === "builtin" && PRODUCT_VALUES.includes(item.name));
    case "installDir":
      return item.kind === "builtin" && (item.name === "Manufacturer" || item.name === "ProductName");
    case "file":
      return item.kind === "variable" || isAsset || t === "path" || t === "property";
    case "icon":
    case "image":
      return item.kind === "variable" || (isAsset && (t === "icon" || t === "image")) || t === "property";
    case "property":
      return t === "property" || item.kind === "variable" || (item.kind === "builtin");
    case "account":
      return t === "account" || item.kind === "variable" || t === "property";
    case "feature":
      return t === "feature";
    case "service":
      return t === "service";
    case "condition":
      return t === "property" || t === "feature" || item.kind === "builtin";
  }
}

/** The groups that have at least one item fitting `type`, filtered by a search text (name, insert, description, value). */
export function filterGroups(groups: readonly ReferenceGroup[], type: RefType, query: string): ReferenceGroup[] {
  const q = query.trim().toLowerCase();
  const out: ReferenceGroup[] = [];
  for (const g of groups) {
    const items = g.items.filter((i) => fits(i, type) && (q === "" || [i.name, i.insert, i.description, i.value ?? "", i.label ?? ""].some((s) => s.toLowerCase().includes(q))));
    if (items.length > 0) out.push({ ...g, items });
  }
  return out;
}

// ---------------------------------------------------------------------------------------------- tokens

/** `${...}` references inside a value, with their offsets. */
export function findTokens(value: string): Array<{ token: string; name: string; index: number }> {
  const out: Array<{ token: string; name: string; index: number }> = [];
  for (const m of value.matchAll(/\$\{\s*([^}]*?)\s*\}/g)) out.push({ token: m[0], name: m[1] ?? "", index: m.index ?? 0 });
  return out;
}

export interface TokenCheck {
  token: string;
  known: boolean;
  /** The reference to use instead, when the token is unknown and a similar one exists. */
  suggestion?: string;
  /** The resolved value when the catalog knows it. */
  value?: string;
}

function distance(a: string, b: string): number {
  const d = Array.from({ length: a.length + 1 }, (_, i) => [i, ...new Array<number>(b.length).fill(0)]);
  for (let j = 1; j <= b.length; j++) d[0]![j] = j;
  for (let i = 1; i <= a.length; i++)
    for (let j = 1; j <= b.length; j++) d[i]![j] = Math.min(d[i - 1]![j]! + 1, d[i]![j - 1]! + 1, d[i - 1]![j - 1]! + (a[i - 1] === b[j - 1] ? 0 : 1));
  return d[a.length]![b.length]!;
}

/** Checks every `${...}` of a value against the catalog. `${env:...}` is always accepted (the build computer decides). */
export function checkTokens(value: string, catalog: ReferenceCatalog): TokenCheck[] {
  const all = catalog.groups.flatMap((g) => g.items).filter((i) => i.insert.startsWith("${"));
  const byInsert = new Map(all.map((i) => [i.insert, i]));
  const seen = new Set<string>();
  const out: TokenCheck[] = [];
  for (const { token, name } of findTokens(value)) {
    if (seen.has(token)) continue;
    seen.add(token);
    const canonical = "${" + name + "}";
    const hit = byInsert.get(canonical);
    if (hit || (name.startsWith("env:") && name.length > 4)) {
      out.push({ token, known: true, value: hit?.value ?? undefined });
      continue;
    }
    const best = all.filter((i) => !i.insert.includes("NAME")).map((i) => ({ i, d: distance(i.insert.toLowerCase(), canonical.toLowerCase()) })).sort((a, b) => a.d - b.d)[0];
    out.push({ token, known: false, suggestion: best && best.d <= Math.max(3, Math.floor(canonical.length / 3)) ? best.i.insert : undefined });
  }
  return out;
}

/**
 * The description of a picker item in the user's language. The server (and the local fallback) write English; for the built-in
 * items (installer values, accounts, Git values, and the standard descriptions of variables, texts, files, features, services and
 * answers) the client has its own text, found by group and name. Anything else is shown as sent.
 */
export function localizedDescription(t: TFunction, locale: string, group: string, item: ReferenceItem): string {
  if (locale === "en") return item.description;
  const tr = (key: string, params?: Record<string, string | number>): string | undefined => {
    const v = t(key as StringKey, params);
    return v === key ? undefined : v;
  };
  const d = item.description;
  switch (group) {
    case "builtin":
      return tr(`ref.builtin.${item.name}`) ?? d;
    case "accounts":
      return tr(`ref.account.${item.name}`) ?? (item.name.startsWith("NT SERVICE\\") ? tr("ref.account.virtual", { name: item.name.slice("NT SERVICE\\".length) }) : undefined) ?? d;
    case "variables": {
      if (item.name.startsWith("git.")) return tr("ref.var.git") ?? d;
      if (item.name === "env:NAME") return tr("ref.var.env") ?? d;
      if (d === "A variable of this project.") return tr("ref.var.project") ?? d;
      const profile = /^A variable set by the profile '(.*)'\.$/.exec(d)?.[1];
      return profile !== undefined ? (tr("ref.var.profile", { profile }) ?? d) : d;
    }
    case "texts": {
      if (d === "A text that is the same in every language.") return tr("ref.text.same") ?? d;
      const langs = /^A text in: (.*)\.$/.exec(d)?.[1];
      return langs !== undefined ? (tr("ref.text.langs", { langs }) ?? d) : d;
    }
    case "assets": {
      const path = /^The file (.*)\.$/.exec(d)?.[1];
      return path !== undefined ? (tr("ref.asset.file", { path }) ?? d) : d;
    }
    case "features": {
      if (d === "A feature.") return tr("ref.feature.plain") ?? d;
      const title = /^The feature '(.*)'\.$/.exec(d)?.[1];
      return title !== undefined ? (tr("ref.feature.named", { title }) ?? d) : d;
    }
    case "services":
      return d === "A service of this project." ? (tr("ref.service.project") ?? d) : d;
    case "fields":
      return d === "The answer of the end user." ? (tr("ref.field.answer") ?? d) : d;
    default:
      return d;
  }
}

/** Replaces the `${...}` references of a value whose value the catalog knows (a text key shows its default text); other references stay as written. */
export function resolveRefs(value: string, catalog: ReferenceCatalog): string {
  if (!value.includes("${")) return value;
  const byInsert = new Map(catalog.groups.flatMap((g) => g.items).filter((i) => i.insert.startsWith("${")).map((i) => [i.insert, i]));
  return value.replace(/(?<!\$)\$\{\s*([^}]*?)\s*\}/g, (all, name: string) => byInsert.get("${" + name + "}")?.value ?? all);
}

/** Inserts `text` over the selection [start, end) of `value`. */
export function insertAt(value: string, start: number, end: number, text: string): { value: string; caret: number } {
  const s = Math.max(0, Math.min(start, value.length));
  const e = Math.max(s, Math.min(end, value.length));
  return { value: value.slice(0, s) + text + value.slice(e), caret: s + text.length };
}

export { EMPTY as EMPTY_CATALOG };

// ---------------------------------------------------------------------------------------------- text keys

/** A key for a text: lower case words joined by dots, at most 4 words, unique among `existing`. */
export function makeTextKey(text: string, existing: Iterable<string>): string {
  const words = text
    .normalize("NFKD")
    .replace(/[^\p{L}\p{N}]+/gu, " ")
    .trim()
    .toLowerCase()
    .split(/\s+/)
    .filter((w) => /^[a-z0-9]+$/.test(w))
    .slice(0, 4);
  const base = words.length > 0 ? words.join(".") : "text";
  const taken = new Set(existing);
  if (!taken.has(base)) return base;
  for (let n = 2; ; n++) if (!taken.has(`${base}.${n}`)) return `${base}.${n}`;
}

/** Adds a text key (a plain string, same in every language until translated). Returns the edits for a builder. */
export function textKeysOf(doc: YamlDoc): string[] {
  const t = doc.get(["texts"]);
  return isObj(t) ? Object.keys(t) : [];
}

/** A group of choices from plain values (file names, port numbers). */
export function choiceGroup(id: string, title: string, values: readonly string[], description = "", type = "path"): ReferenceGroup {
  return { id, title, items: [...new Set(values)].map((v) => ({ name: v, insert: v, kind: "choice", type, description, value: null })) };
}

/** The product name as people read it: a `${text:brand}` or variable reference is replaced by its value. */
export function useProductName(): string {
  const { project } = useStudio();
  return useMemo(() => resolveRefs(project.product.name, localCatalog(project.raw)), [project.product.name, project.raw]);
}
