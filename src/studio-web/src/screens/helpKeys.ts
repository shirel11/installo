import type { PathSegment } from "../doc/yamlDoc";
import { en, type StringKey } from "../i18n/en";

/** Key of the plain-language help text for a path (list indexes are ignored), when one exists. */
export function helpKeyFor(path: readonly PathSegment[]): StringKey | undefined {
  const key = "help." + path.filter((s) => typeof s === "string").join(".");
  return key in en ? (key as StringKey) : undefined;
}
