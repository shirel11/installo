import { composeEdits, type TextEdit, type YamlDoc } from "../doc/yamlDoc";
import type { AppKind, InspectedProject } from "../host/rpcTypes";
import { newProjectLaunch } from "../designer/ordinary";
import { newGuid } from "./guid";

export type TemplateId = "wpf" | "service" | "aspnet" | "console";

export interface WizardAnswers {
  template: TemplateId;
  /** Folder with the build output, relative to the YAML file. */
  folder: string;
  name: string;
  manufacturer: string;
  scope: "perMachine" | "perUser";
  shortcut: boolean;
  /** Main executable inside the folder. */
  exe: string;
  /** Product version; empty or missing means 1.0.0. */
  version?: string;
  description?: string;
  /** Icon file relative to the YAML file; used for the product and the shortcuts. */
  icon?: string;
  /** Shortcut name; empty means the product name. */
  shortcutName?: string;
  /** Where shortcuts go. When missing, the old `shortcut` flag decides (Start menu only). */
  shortcutLocations?: ShortcutLocation[];
  /** License file (.rtf or .md) relative to the YAML file; empty means no license page. */
  license?: string;
  /** Offer "Launch now" for the main executable on the finish page. */
  launchAfterInstall?: boolean;
  /** Globs left out of the files rule. Default `["*.pdb"]`. */
  exclude?: string[];
}

export type ShortcutLocation = "desktop" | "startMenu";

/** The template that fits what the project builds. */
export function templateOfAppKind(kind: AppKind): TemplateId {
  switch (kind) {
    case "service":
    case "worker":
      return "service";
    case "aspnet":
      return "aspnet";
    case "console":
      return "console";
    default:
      return "wpf";
  }
}

/** Shortcut places that are checked by default for a kind of app. */
export function defaultShortcutLocations(template: TemplateId): ShortcutLocation[] {
  if (template === "wpf") return ["desktop", "startMenu"];
  if (template === "console") return ["startMenu"];
  return [];
}

/** `major.minor.build[.revision]` from whatever a project says (`1.2`, `2.0.1-beta`); 1.0.0 when there is nothing usable. */
export function normalizeVersion(v: string | null | undefined): string {
  const m = /^\s*v?(\d{1,3})(?:\.(\d{1,3}))?(?:\.(\d{1,5}))?(?:\.(\d{1,5}))?/.exec(v ?? "");
  if (!m) return "1.0.0";
  const parts = [m[1], m[2] ?? "0", m[3] ?? "0", m[4]].filter((x): x is string => x !== undefined);
  return parts.join(".");
}

export const isValidVersion = (v: string): boolean => /^(from-assembly|\d{1,3}\.\d{1,3}\.\d{1,5}(\.\d{1,5})?)$/.test(v.trim());

/** First answers taken from an inspected project; the caller adds what the folder scan finds later. */
export function answersFromProject(p: InspectedProject, base: WizardAnswers): WizardAnswers {
  const template = templateOfAppKind(p.appKind);
  const name = (p.product ?? p.assemblyName ?? p.name ?? "").trim() || base.name;
  const exe = p.exeName ?? (p.assemblyName ? p.assemblyName + ".exe" : base.exe);
  return {
    ...base,
    template,
    folder: p.publishDir ?? base.folder,
    name,
    manufacturer: p.company?.trim() || base.manufacturer,
    version: normalizeVersion(p.version),
    description: p.description?.trim() || undefined,
    icon: p.icon ?? undefined,
    exe,
    shortcutName: "",
    shortcutLocations: defaultShortcutLocations(template),
    launchAfterInstall: template === "wpf",
  };
}

/** Folder text with a single trailing slash, forward slashes. */
export function folderSource(folder: string): string {
  const f = folder.trim().replace(/\\/g, "/").replace(/\/+$/, "");
  return f === "" ? "publish/" : f + "/";
}

/** A first guess of the product name from a folder such as `bin/Release/AcmeAgent/publish`. */
export function guessName(folder: string): string {
  const parts = folder.replace(/\\/g, "/").split("/").filter((p) => p && p !== "." && p !== ".." && !/^(publish|bin|release|debug|out|net\d.*)$/i.test(p));
  const last = parts[parts.length - 1] ?? "";
  return last.replace(/[-_.]+/g, " ").replace(/([a-z])([A-Z])/g, "$1 $2").trim();
}

export const toExeName = (name: string): string => (name.replace(/[^A-Za-z0-9]+/g, "") || "App") + ".exe";
const toId = (name: string): string => name.replace(/[^A-Za-z0-9]+/g, "") || "App";

/** Fills what the user left empty with defaults, so "Skip" and "Skip wizard" always produce a valid project. */
export function withDefaults(a: WizardAnswers): WizardAnswers {
  const folder = folderSource(a.folder);
  const name = a.name.trim() || guessName(folder) || "My App";
  const version = a.version?.trim() ?? "";
  return {
    ...a,
    folder,
    name,
    manufacturer: a.manufacturer.trim() || "My Company",
    version: isValidVersion(version) ? version : normalizeVersion(version),
    exe: a.exe.trim() || toExeName(name),
    shortcutLocations: a.shortcutLocations ?? defaultShortcutLocations(a.template),
  };
}

/**
 * The edits that turn an empty (or comments-only) file into a real project. Every step is a normal edit
 * of the document, so comments and anything already in the file stay.
 */
export function buildProjectEdits(text: string, a: WizardAnswers): TextEdit[] {
  const add = (key: string, value: unknown) => (d: YamlDoc): TextEdit[] => (d.has([key]) ? [] : d.insertKey([], key, value));
  const steps = [
    add("schemaVersion", 1),
    add("product", {
      name: a.name,
      manufacturer: a.manufacturer,
      version: a.version?.trim() || "1.0.0",
      upgradeCode: newGuid(),
      ...(a.description?.trim() ? { description: a.description.trim() } : {}),
      ...(a.icon?.trim() ? { icon: a.icon.trim() } : {}),
      ...(a.license?.trim() ? { license: a.license.trim() } : {}),
    }),
    add("platform", "x64"),
    add("scope", a.scope),
    add("files", [{ source: folderSource(a.folder), exclude: a.exclude ?? ["*.pdb"] }]),
  ];
  if (a.template === "service" || a.template === "aspnet") {
    steps.push(add("services", [{ name: toId(a.name), displayName: a.name, executable: a.exe, account: "LocalService", start: "auto" }]));
  }
  if (a.template === "aspnet") {
    steps.push(add("firewall", [{ name: a.name, program: a.exe, port: "5000", protocol: "tcp", direction: "in" }]));
  }
  if (a.template === "console") {
    steps.push(add("environment", [{ name: "PATH", value: "[INSTALLDIR]", action: "append" }]));
  }
  const locations: ShortcutLocation[] = a.shortcutLocations ?? (a.shortcut && (a.template === "wpf" || a.template === "console") ? ["startMenu"] : []);
  if (locations.length > 0 && a.exe.trim() !== "") {
    const icon = a.icon?.trim() ? { icon: a.icon.trim() } : {};
    const shortcuts = (["desktop", "startMenu"] as const).filter((l) => locations.includes(l)).map((location) => ({ name: a.shortcutName?.trim() || a.name, target: a.exe.trim(), location, ...icon }));
    steps.push(add("shortcuts", shortcuts));
  }
  if (a.launchAfterInstall && a.exe.trim() !== "") {
    // The ordinary form (a check box with a translatable caption and a finish rule), the same a person would write: nothing about it is special.
    const launch = newProjectLaunch(a.exe.trim());
    steps.push(add("texts", launch.texts));
    steps.push(add("ui", { screens: { finish: launch.finish } }));
  }
  return composeEdits(text, steps);
}
