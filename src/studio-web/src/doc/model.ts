// Typed, forgiving read model of an installo.yaml project. It never throws: wrong shapes become empty values.

export interface FileRule {
  index: number;
  /** The `source` glob or path. */
  source: string;
  /** Install subfolder relative to the install folder ("" is the folder itself). */
  target: string;
  exclude: string[];
  feature: string;
  /** True when the entry is written as a plain string. */
  shorthand: boolean;
  /** True when `exclude` is written as a single string instead of a list. */
  excludeIsString: boolean;
}

export interface ShortcutItem {
  index: number;
  name: string;
  target: string;
  location: string;
  arguments: string;
  description: string;
  icon: string;
  workingDirectory: string;
}

export interface ProductModel {
  name: string;
  manufacturer: string;
  version: string;
  upgradeCode: string;
  description: string;
  icon: string;
  license: string;
  helpUrl: string;
  supportUrl: string;
  language: number | undefined;
}

export interface ProjectModel {
  /** False when there is nothing that looks like a project yet (empty file, no `product`). */
  hasProject: boolean;
  product: ProductModel;
  platform: string;
  scope: string;
  installDir: string;
  files: FileRule[];
  shortcuts: ShortcutItem[];
  /** Raw top-level value, for screens that only summarize. */
  raw: Record<string, unknown>;
}

const isObj = (v: unknown): v is Record<string, unknown> => v !== null && typeof v === "object" && !Array.isArray(v);

/** Text form of a scalar; empty for anything else. */
export function str(v: unknown): string {
  return typeof v === "string" ? v : typeof v === "number" || typeof v === "boolean" ? String(v) : "";
}

export function readProject(js: unknown): ProjectModel {
  const raw = isObj(js) ? js : {};
  const p = isObj(raw.product) ? raw.product : {};
  const files: FileRule[] = (Array.isArray(raw.files) ? raw.files : []).map((f, index) => {
    if (typeof f === "string") return { index, source: f, target: "", exclude: [], feature: "", shorthand: true, excludeIsString: false };
    const o = isObj(f) ? f : {};
    const ex = o.exclude;
    return {
      index,
      source: str(o.source),
      target: str(o.target),
      exclude: Array.isArray(ex) ? ex.map(str).filter((x) => x !== "") : typeof ex === "string" && ex !== "" ? [ex] : [],
      feature: str(o.feature),
      shorthand: false,
      excludeIsString: typeof ex === "string",
    };
  });
  const shortcuts: ShortcutItem[] = (Array.isArray(raw.shortcuts) ? raw.shortcuts : []).map((s, index) => {
    const o = isObj(s) ? s : {};
    return { index, name: str(o.name), target: str(o.target), location: str(o.location), arguments: str(o.arguments), description: str(o.description), icon: str(o.icon), workingDirectory: str(o.workingDirectory) };
  });
  return {
    hasProject: isObj(raw.product),
    product: {
      name: str(p.name),
      manufacturer: str(p.manufacturer),
      version: str(p.version),
      upgradeCode: str(p.upgradeCode),
      description: str(p.description),
      icon: str(p.icon),
      license: str(p.license),
      helpUrl: str(p.helpUrl),
      supportUrl: str(p.supportUrl),
      language: typeof p.language === "number" ? p.language : undefined,
    },
    platform: str(raw.platform),
    scope: str(raw.scope),
    installDir: str(raw.installDir),
    files,
    shortcuts,
    raw,
  };
}

/** Navigation topics of the shell. */
export type Topic = "start" | "overview" | "product" | "prerequisites" | "files" | "shortcuts" | "registry" | "services" | "experience" | "behavior" | "build" | "publish" | "values";

export const TOPICS: readonly Topic[] = ["start", "overview", "product", "prerequisites", "files", "shortcuts", "registry", "services", "experience", "behavior", "build", "publish", "values"];

/** Every top-level key of installo.schema.json belongs to exactly one topic (a test keeps this in step with the schema). */
export const TOPIC_OF_KEY: Record<string, Topic> = {
  $schema: "product",
  schemaVersion: "product",
  product: "product",
  platform: "product",
  scope: "product",
  installDir: "product",
  files: "files",
  features: "files",
  shortcuts: "shortcuts",
  fileAssociations: "shortcuts",
  protocols: "shortcuts",
  contextMenu: "shortcuts",
  registry: "registry",
  environment: "registry",
  services: "services",
  firewall: "services",
  scheduledTasks: "services",
  iis: "services",
  com: "services",
  instrumentation: "behavior",
  mergeModules: "files",
  instances: "behavior",
  sql: "behavior",
  ui: "experience",
  pages: "experience",
  prerequisites: "prerequisites",
  requirements: "prerequisites",
  drivers: "behavior",
  bundle: "prerequisites",
  upgrade: "behavior",
  properties: "behavior",
  urlReservations: "services",
  configEdits: "behavior",
  permissions: "behavior",
  fonts: "behavior",
  certificates: "behavior",
  iniFiles: "behavior",
  eventLogs: "behavior",
  scripts: "behavior",
  customActions: "behavior",
  module: "build",
  patch: "build",
  transforms: "build",
  steps: "behavior",
  checks: "behavior",
  signing: "build",
  updates: "build",
  outputs: "build",
  variables: "values",
  assets: "values",
  texts: "experience",
  profiles: "build",
  expect: "build",
};

/** Which screen owns a path. Paths outside the known keys go to Product. */
export function topicOfPath(path: readonly (string | number)[]): Topic {
  const first = path[0];
  return typeof first === "string" ? (TOPIC_OF_KEY[first] ?? "product") : "product";
}

/** Top-level keys that a topic shows, used by the generic summary screens. */
export function keysOfTopic(topic: Topic): string[] {
  return Object.entries(TOPIC_OF_KEY)
    .filter(([, t]) => t === topic)
    .map(([k]) => k);
}

/** A row of a read-only summary: label, detail, and the path it points to. */
export interface SummaryRow {
  label: string;
  detail: string;
  path: (string | number)[];
}

function describeItem(v: unknown): { label: string; detail: string } {
  if (!isObj(v)) return { label: str(v), detail: "" };
  const label = str(v.name) || str(v.id) || str(v.key) || str(v.file) || str(v.path) || str(v.url) || str(v.source) || str(v.program) || str(v.service) || str(v.registry) || "(item)";
  const rest = Object.entries(v)
    .filter(([, x]) => typeof x === "string" || typeof x === "number" || typeof x === "boolean")
    .map(([k, x]) => `${k}: ${String(x)}`)
    .filter((s) => !s.endsWith(`: ${label}`))
    .slice(0, 3);
  return { label, detail: rest.join(", ") };
}

/** Flat rows for a topic that has no editor yet. */
export function summarize(raw: Record<string, unknown>, topic: Topic): SummaryRow[] {
  const rows: SummaryRow[] = [];
  for (const key of keysOfTopic(topic)) {
    const v = raw[key];
    if (v === undefined) continue;
    if (Array.isArray(v)) v.forEach((item, i) => rows.push({ ...describeItem(item), path: [key, i] }));
    else if (isObj(v)) {
      const entries = Object.entries(v);
      if (entries.length === 0) rows.push({ label: key, detail: "", path: [key] });
      for (const [k, x] of entries) rows.push({ label: `${key}.${k}`, detail: typeof x === "object" ? "" : str(x), path: [key, k] });
    } else rows.push({ label: key, detail: str(v), path: [key] });
  }
  return rows;
}
