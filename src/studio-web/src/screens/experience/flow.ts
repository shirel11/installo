// Pure model of the installer flow shown on the Experience screen: which screens exist, in which order and why.
import { str } from "../../doc/model";

export type FieldType = "text" | "password" | "number" | "port" | "path" | "choice" | "checkbox" | "url" | "email";

/** Field types the schema supports (`pageField.type`). */
export const FIELD_TYPES: readonly FieldType[] = ["text", "password", "number", "port", "path", "choice", "checkbox", "url", "email"];

export interface PageFieldModel {
  index: number;
  id: string;
  label: string;
  type: FieldType;
  required: boolean;
  hint: string;
  options: string[];
  defaultValue: string | number | boolean | undefined;
}

export interface CustomPage {
  index: number;
  id: string;
  title: string;
  description: string;
  when: string;
  fields: PageFieldModel[];
  /** The page mapping as the document holds it (blocks, actions and anything else). */
  raw: Record<string, unknown>;
}

const isObj = (v: unknown): v is Record<string, unknown> => v !== null && typeof v === "object" && !Array.isArray(v);

/** Forgiving read of one field mapping (an item of `fields:` or the value of a `field:` block). */
export function readField(f: unknown, index: number): PageFieldModel {
  const fo = isObj(f) ? f : {};
  const type = FIELD_TYPES.find((x) => x === fo.type) ?? "text";
  const d = fo.default;
  return {
    index,
    id: str(fo.id),
    label: str(fo.label),
    type,
    required: fo.required === true,
    hint: str(fo.hint),
    options: Array.isArray(fo.options) ? fo.options.map(str) : [],
    defaultValue: typeof d === "string" || typeof d === "number" || typeof d === "boolean" ? d : undefined,
  };
}

/** Forgiving read of the top-level `pages:` list. */
export function readPages(raw: Record<string, unknown>): CustomPage[] {
  const list = Array.isArray(raw.pages) ? raw.pages : [];
  return list.map((p, index) => {
    const o = isObj(p) ? p : {};
    const fields = (Array.isArray(o.fields) ? o.fields : []).map((f, fi) => readField(f, fi));
    return { index, id: str(o.id), title: str(o.title), description: str(o.description), when: str(o.when), fields, raw: o };
  });
}

/** The built-in screens of the embedded installer UI. */
export type BuiltIn = "welcome" | "license" | "folder" | "ready" | "progress" | "finish" | "maint" | "fail" | "cancel";

/** Page name that `installo/preview` accepts for each built-in screen. */
export const PREVIEW_PAGE: Record<BuiltIn, string> = {
  welcome: "welcome",
  license: "license",
  folder: "folder",
  ready: "ready",
  progress: "progress",
  finish: "ok",
  maint: "maint",
  fail: "fail",
  cancel: "cancel",
};

export type Status = "always" | "licenseOn" | "licenseOff" | "custom" | "customWhen" | "maint" | "fail" | "cancel";

export interface FlowItem {
  /** Stable key for selection: a built-in name or `custom:<index>`. */
  key: string;
  builtIn?: BuiltIn;
  page?: CustomPage;
  status: Status;
  group: "flow" | "other";
}

/** The screens in the order the end user sees them. Custom pages sit between the install folder and Ready pages. */
export function buildFlow(project: { product: { license: string } }, pages: CustomPage[]): FlowItem[] {
  const hasLicense = project.product.license.trim() !== "";
  const flow: FlowItem[] = [
    { key: "welcome", builtIn: "welcome", status: "always", group: "flow" },
    { key: "license", builtIn: "license", status: hasLicense ? "licenseOn" : "licenseOff", group: "flow" },
    { key: "folder", builtIn: "folder", status: "always", group: "flow" },
    ...pages.map((page): FlowItem => ({ key: `custom:${page.index}`, page, status: page.when ? "customWhen" : "custom", group: "flow" })),
    { key: "ready", builtIn: "ready", status: "always", group: "flow" },
    { key: "progress", builtIn: "progress", status: "always", group: "flow" },
    { key: "finish", builtIn: "finish", status: "always", group: "flow" },
    { key: "maint", builtIn: "maint", status: "maint", group: "other" },
    { key: "fail", builtIn: "fail", status: "fail", group: "other" },
    { key: "cancel", builtIn: "cancel", status: "cancel", group: "other" },
  ];
  return flow;
}

/** First `base + n` that no page uses as id. */
export function uniquePageId(pages: CustomPage[]): string {
  const used = new Set(pages.map((p) => p.id));
  let n = pages.length + 1;
  while (used.has(`page${n}`)) n++;
  return `page${n}`;
}

/** Property names are unique across all pages. */
export function uniqueFieldId(pages: CustomPage[]): string {
  const used = new Set(pages.flatMap((p) => p.fields.map((f) => f.id)));
  let n = 1;
  while (used.has(`FIELD_${n}`)) n++;
  return `FIELD_${n}`;
}
