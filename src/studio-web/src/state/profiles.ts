import type { YamlDoc } from "../doc/yamlDoc";
import type { StudioState } from "./store";

/** The names of the build profiles the project defines, in file order. */
export function profileNames(doc: YamlDoc): string[] {
  const raw = doc.get(["profiles"]);
  return raw !== null && typeof raw === "object" && !Array.isArray(raw) ? Object.keys(raw) : [];
}

/** The profile chosen for the open project, or undefined (the default values) when none is chosen or the chosen one no longer exists. */
export function chosenProfile(s: Pick<StudioState, "doc" | "uri" | "profileChoice">): string | undefined {
  const name = s.profileChoice[s.uri];
  return name !== undefined && profileNames(s.doc).includes(name) ? name : undefined;
}
