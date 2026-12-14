import { composeEdits, type TextEdit, type YamlDoc } from "../doc/yamlDoc";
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

/**
 * The edits that turn an empty (or comments-only) file into a real project. Every step is a normal edit
 * of the document, so comments and anything already in the file stay.
 */
export function buildProjectEdits(text: string, a: WizardAnswers): TextEdit[] {
  const add = (key: string, value: unknown) => (d: YamlDoc): TextEdit[] => (d.has([key]) ? [] : d.insertKey([], key, value));
  const steps = [
    add("schemaVersion", 1),
    add("product", { name: a.name, manufacturer: a.manufacturer, version: "1.0.0", upgradeCode: newGuid() }),
    add("platform", "x64"),
    add("scope", a.scope),
    add("files", [{ source: folderSource(a.folder), exclude: ["*.pdb"] }]),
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
  if (a.shortcut && (a.template === "wpf" || a.template === "console")) {
    steps.push(add("shortcuts", [{ name: a.name, target: a.exe, location: "startMenu" }]));
  }
  return composeEdits(text, steps);
}
