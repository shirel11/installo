// The 12 catalog ids of `prerequisites` (schema enum), with human names. Names are product names and stay in English.
import type { StringKey } from "../../i18n";

export interface CatalogEntry {
  id: string;
  name: string;
  /** Plain description of who needs it. */
  desc: StringKey;
}

const dotnet = (v: number): CatalogEntry[] => [
  { id: `dotnet-runtime-${v}`, name: `.NET ${v} Runtime`, desc: "prq.cat.runtime" },
  { id: `dotnet-desktop-${v}`, name: `.NET ${v} Desktop Runtime`, desc: "prq.cat.desktop" },
  { id: `aspnetcore-${v}`, name: `ASP.NET Core ${v} Runtime`, desc: "prq.cat.aspnet" },
];

export const CATALOG: readonly CatalogEntry[] = [
  ...[8, 9, 10].flatMap(dotnet),
  { id: "vcredist-2015-2022", name: "Visual C++ Redistributable 2015-2022", desc: "prq.cat.vc" },
  { id: "webview2", name: "Microsoft Edge WebView2 Runtime", desc: "prq.cat.webview" },
  { id: "windows-app-sdk-2.7", name: "Windows App SDK 2.7", desc: "prq.cat.wasdk" },
];

export const catalogEntry = (id: string): CatalogEntry | undefined => CATALOG.find((c) => c.id === id);

export interface PrereqItem {
  index: number;
  kind: "catalog" | "custom";
  /** Catalog id, or the custom name. */
  id: string;
  /** True when written as a plain string. */
  shorthand: boolean;
  optional: boolean;
}

const isObj = (v: unknown): v is Record<string, unknown> => v !== null && typeof v === "object" && !Array.isArray(v);

export function readPrereqs(raw: Record<string, unknown>): PrereqItem[] {
  return (Array.isArray(raw.prerequisites) ? raw.prerequisites : []).map((v, index) => {
    if (typeof v === "string") return { index, kind: "catalog", id: v, shorthand: true, optional: false };
    const o = isObj(v) ? v : {};
    const id = typeof o.id === "string" ? o.id : "";
    return id !== "" ? { index, kind: "catalog", id, shorthand: false, optional: o.optional === true } : { index, kind: "custom", id: typeof o.name === "string" ? o.name : "", shorthand: false, optional: o.optional === true };
  });
}
