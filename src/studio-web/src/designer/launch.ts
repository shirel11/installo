// `ui.launchAfterInstall`: a path (the short form, the check box "Launch <product>" ticked) or an object { path, checked, text, when } (docs/ui-blocks.md,
// "Launch after install"). Both forms are read; the object form is written only when something differs from the default.
import { str } from "../doc/model";
import { composeEdits, type TextEdit, type YamlDoc } from "../doc/yamlDoc";
import type { Path } from "../screens/experience/blocks";

export const LAUNCH_PATH: Path = ["ui", "launchAfterInstall"];

export interface LaunchState {
  /** The installed file to start, relative to the install folder. */
  path: string;
  /** The check box starts ticked (default true). */
  checked: boolean;
  /** Own caption (may be a `${text:key}` reference); empty means the built-in "Launch <product>". */
  text: string;
  /** Condition (MSI syntax) under which the box is offered; empty means always. */
  when: string;
  /** True when the document holds the object form. */
  object: boolean;
}

const isObj = (v: unknown): v is Record<string, unknown> => v !== null && typeof v === "object" && !Array.isArray(v);

/** Reads either form. A missing or unreadable value is "no launch": an empty path. */
export function readLaunch(v: unknown): LaunchState {
  if (isObj(v)) return { path: str(v.path), checked: v.checked !== false, text: str(v.text), when: str(v.when), object: true };
  return { path: str(v), checked: true, text: "", when: "", object: false };
}

/** The path of the program in the document, for whichever form it is written in. */
export function launchPathOf(v: unknown): Path {
  return isObj(v) ? [...LAUNCH_PATH, "path"] : LAUNCH_PATH;
}

/** What to write: nothing (`undefined`), the short string while everything but the path is the default, the object otherwise. */
export function launchValue(s: Omit<LaunchState, "object">): string | Record<string, unknown> | undefined {
  const plain = s.checked && s.text === "" && s.when === "";
  if (plain) return s.path === "" ? undefined : s.path;
  const o: Record<string, unknown> = { path: s.path };
  if (!s.checked) o.checked = false;
  if (s.text !== "") o.text = s.text;
  if (s.when !== "") o.when = s.when;
  return o;
}

/** The document edit that makes `ui.launchAfterInstall` say `next` (one edit, so one undo). */
export function setLaunch(current: LaunchState, patch: Partial<Omit<LaunchState, "object">>): (d: YamlDoc) => TextEdit[] {
  const value = launchValue({ path: current.path, checked: current.checked, text: current.text, when: current.when, ...patch });
  return (d) => {
    const has = d.has(LAUNCH_PATH);
    if (value === undefined) return has ? d.remove(LAUNCH_PATH) : [];
    if (!has) return d.set(LAUNCH_PATH, value);
    if (typeof value === "string" && !current.object) return d.set(LAUNCH_PATH, value);
    // A change of form is written as a block: the old value goes, the new one comes back under `ui`.
    return composeEdits(d.text, [(x) => x.remove(LAUNCH_PATH, false), (x) => x.insertKey(["ui"], "launchAfterInstall", value)]);
  };
}
