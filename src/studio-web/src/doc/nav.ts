// Navigation by task. A page shows one or more top-level YAML keys; groups hold pages. Problem badges roll up to the group.
import { TOPIC_OF_KEY, type Topic } from "./model";
import type { StringKey } from "../i18n";

export type PageId =
  | "start" | "overview" | "product" | "values"
  | "files" | "parts" | "shortcuts" | "filetypes" | "steps"
  | "prerequisites" | "experience" | "texts"
  | "services" | "registry" | "firewall" | "tasks" | "permissions" | "scripts" | "drivers" | "upgrades" | "look"
  | "iis" | "sql" | "com" | "misc" | "instances" | "customActions"
  | "results" | "signing" | "outputs" | "updates" | "variables" | "tools" | "expect" | "patches";

export type GroupId = "overview" | "product" | "values" | "install" | "prerequisites" | "experience" | "system" | "distribute";

export interface NavPage {
  id: PageId;
  /** The screen component that renders it (and the problems topic). */
  topic: Topic;
  title: StringKey;
  /** One line under the title when the page is a sub-page of a shared screen. */
  intro?: StringKey;
  /** Top-level YAML keys this page owns. Undefined: the whole screen. */
  keys?: readonly string[];
  /** Hidden from the menu unless Advanced is on, or the page has content or problems. */
  advanced?: boolean;
}

export interface NavGroup {
  id: GroupId;
  title: StringKey;
  /** Sub-pages. A group without sub-pages is a page itself (`page`). */
  pages: readonly NavPage[];
  page?: NavPage;
}

const P = (id: PageId, topic: Topic, title: StringKey, extra: Partial<NavPage> = {}): NavPage => ({ id, topic, title, ...extra });

export const NAV: readonly NavGroup[] = [
  { id: "overview", title: "nav.overview", pages: [], page: P("overview", "overview", "nav.overview") },
  { id: "product", title: "nav.product", pages: [], page: P("product", "product", "nav.product") },
  { id: "values", title: "nav.values", pages: [], page: P("values", "values", "nav.values", { keys: ["variables", "assets"], intro: "page.values.intro" }) },
  {
    id: "install",
    title: "nav.install",
    pages: [
      P("files", "files", "nav.files", { keys: ["files", "mergeModules"] }),
      P("parts", "files", "nav.parts", { keys: ["features"], intro: "page.parts.intro" }),
      P("shortcuts", "shortcuts", "nav.shortcuts", { keys: ["shortcuts"] }),
      P("filetypes", "shortcuts", "nav.filetypes", { keys: ["fileAssociations", "protocols", "contextMenu"], intro: "page.filetypes.intro" }),
      P("steps", "behavior", "nav.steps", { keys: ["steps", "checks"], intro: "page.steps.intro" }),
    ],
  },
  { id: "prerequisites", title: "nav.prerequisites", pages: [], page: P("prerequisites", "prerequisites", "nav.prerequisites", { keys: ["prerequisites", "bundle", "requirements"] }) },
  { id: "experience", title: "nav.screens", pages: [P("experience", "experience", "nav.screenList"), P("look", "experience", "nav.look", { keys: [], intro: "page.look.intro" }), P("texts", "experience", "nav.texts", { keys: ["texts"], intro: "page.texts.intro" })] },
  {
    id: "system",
    title: "nav.system",
    pages: [
      P("services", "services", "nav.services", { keys: ["services"], intro: "page.services.intro" }),
      P("registry", "registry", "nav.registry", { keys: ["registry", "environment"], intro: "page.registry.intro" }),
      P("firewall", "services", "nav.firewall", { keys: ["firewall", "urlReservations"], intro: "page.firewall.intro" }),
      P("tasks", "services", "nav.tasks", { keys: ["scheduledTasks"], intro: "page.tasks.intro" }),
      P("permissions", "behavior", "nav.permissions", { keys: ["permissions"], intro: "page.permissions.intro" }),
      P("scripts", "behavior", "nav.scripts", { keys: ["configEdits", "scripts"], intro: "page.scripts.intro" }),
      P("drivers", "behavior", "nav.drivers", { keys: ["drivers"], intro: "page.drivers.intro" }),
      P("upgrades", "behavior", "nav.upgrades", { keys: ["upgrade", "properties"], intro: "page.upgrades.intro" }),
      P("iis", "services", "nav.iis", { keys: ["iis"], advanced: true, intro: "page.iis.intro" }),
      P("sql", "behavior", "nav.sql", { keys: ["sql"], advanced: true, intro: "page.sql.intro" }),
      P("customActions", "behavior", "nav.customActions", { keys: ["customActions"], advanced: true, intro: "page.customActions.intro" }),
      P("com", "services", "nav.com", { keys: ["com"], advanced: true, intro: "page.com.intro" }),
      P("misc", "behavior", "nav.misc", { keys: ["fonts", "certificates", "iniFiles", "eventLogs", "instrumentation"], advanced: true, intro: "page.misc.intro" }),
      P("instances", "behavior", "nav.instances", { keys: ["instances"], advanced: true, intro: "page.instances.intro" }),
    ],
  },
  {
    id: "distribute",
    title: "nav.distribute",
    pages: [
      P("results", "publish", "nav.results", { intro: "page.results.intro" }),
      P("signing", "build", "nav.signing", { keys: ["signing"], intro: "page.signing.intro" }),
      P("outputs", "build", "nav.outputs", { keys: ["outputs"], intro: "page.outputs.intro" }),
      P("updates", "build", "nav.updates", { keys: ["updates"], intro: "page.updates.intro" }),
      P("variables", "build", "nav.variables", { keys: ["profiles"], intro: "page.variables.intro" }),
      P("tools", "publish", "nav.tools", { intro: "page.tools.intro" }),
      P("expect", "build", "nav.expect", { keys: ["expect"], advanced: true, intro: "page.expect.intro" }),
      P("patches", "build", "nav.patches", { keys: ["patch", "transforms", "module"], advanced: true, intro: "page.patches.intro" }),
    ],
  },
];

export const START_PAGE: NavPage = { id: "start", topic: "start", title: "nav.start" };

export const ALL_PAGES: readonly NavPage[] = [START_PAGE, ...NAV.flatMap((g) => (g.page ? [g.page] : g.pages))];

export const pageById = (id: PageId): NavPage => ALL_PAGES.find((p) => p.id === id) ?? START_PAGE;

export function groupOfPage(id: PageId): NavGroup | undefined {
  return NAV.find((g) => g.page?.id === id || g.pages.some((p) => p.id === id));
}

const PAGE_OF_KEY: Record<string, PageId> = {};
for (const p of ALL_PAGES) for (const k of p.keys ?? []) PAGE_OF_KEY[k] = p.id;

/** The first page that renders a topic. */
export function defaultPageOfTopic(topic: Topic): PageId {
  return ALL_PAGES.find((p) => p.topic === topic)?.id ?? "overview";
}

/** The keys of `ui` that the Look and languages page edits (the rest of `ui` belongs to the screen designer). */
const LOOK_UI_KEYS: readonly string[] = ["style", "logo", "launchAfterInstall", "languages", "strings"];
const isLookPath = (path: readonly (string | number)[] | undefined): boolean => path?.[0] === "ui" && typeof path[1] === "string" && LOOK_UI_KEYS.includes(path[1]);

/** The page for a screen request: an explicit page, else the page that owns the first key of the path, else the topic's first page. */
export function resolvePage(topic: Topic, path?: readonly (string | number)[], explicit?: PageId): PageId {
  if (explicit && pageById(explicit).topic === topic) return explicit;
  if (isLookPath(path) && topic === "experience") return "look";
  const key = path?.[0];
  if (typeof key === "string") {
    const id = PAGE_OF_KEY[key];
    if (id && pageById(id).topic === topic) return id;
  }
  return defaultPageOfTopic(topic);
}

/** The page that owns a path (for problems). */
export function pageOfPath(path: readonly (string | number)[] | undefined): PageId {
  if (isLookPath(path)) return "look";
  const key = path?.[0];
  if (typeof key === "string") {
    const id = PAGE_OF_KEY[key];
    if (id) return id;
    const topic = TOPIC_OF_KEY[key];
    if (topic) return defaultPageOfTopic(topic);
  }
  return "product";
}

/**
 * The page that fixes a diagnostic, by the area of its code (INS + 4 digits). Used when a diagnostic has no usable location
 * in the YAML, and for areas whose location is not where the fix is (an unsigned file is fixed under Signing).
 * Undefined for a code that has no area page (parsing and identifiers: the location decides).
 */
export function pageOfCode(code: string | undefined): PageId | undefined {
  const m = /^INS(\d)(\d{3})$/.exec(code ?? "");
  if (!m) return undefined;
  const area = Number(m[1]);
  const rest = Number(m[2]);
  switch (area) {
    case 3:
      return "results";
    case 4:
      return "upgrades";
    case 5:
      return "signing";
    case 6:
      // 6150 to 6199 are transforms, 6200 to 6299 are patches.
      if (rest >= 150 && rest < 300) return "patches";
      return rest >= 100 && rest < 150 ? "upgrades" : "outputs";
    case 7:
      return "expect";
    case 8:
    case 9:
      return "tools";
    default:
      return undefined;
  }
}

/** True when the page has content in the project (any of its keys is present). */
export function pageHasContent(page: NavPage, raw: Record<string, unknown>): boolean {
  return (page.keys ?? []).some((k) => raw[k] !== undefined);
}

export interface PageProblems {
  count: number;
  errors: number;
}

/** Problem totals per page (info findings do not count). A path decides the page; a problem without a path goes to Product. */
export function countByPage(problems: readonly { severity: string; path?: readonly (string | number)[]; page?: PageId }[]): Partial<Record<PageId, PageProblems>> {
  const out: Partial<Record<PageId, PageProblems>> = {};
  for (const p of problems) {
    if (p.severity === "info") continue;
    const id = p.page ?? pageOfPath(p.path);
    const c = (out[id] ??= { count: 0, errors: 0 });
    c.count++;
    if (p.severity === "error") c.errors++;
  }
  return out;
}

/** Totals for a group: the sum of its pages. */
export function countByGroup(group: NavGroup, pages: Partial<Record<PageId, PageProblems>>): PageProblems {
  const ids = group.page ? [group.page.id] : group.pages.map((p) => p.id);
  return ids.reduce<PageProblems>((a, id) => ({ count: a.count + (pages[id]?.count ?? 0), errors: a.errors + (pages[id]?.errors ?? 0) }), { count: 0, errors: 0 });
}
