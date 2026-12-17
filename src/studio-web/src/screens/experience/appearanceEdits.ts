// Document edits of the Appearance section. A key that returns to its default is removed, and so is the `appearance:` map once it is empty.
import type { YamlDoc, TextEdit } from "../../doc/yamlDoc";
import { appearancePath, type AppearanceKey } from "./appearance";
import type { BlockNode } from "./blocks";

export type Builder = (doc: YamlDoc) => TextEdit[];

/** Writes one key; `undefined` (or an empty text) takes it out, and the map with it when it was the last key. */
export function setAppearance(node: BlockNode, key: AppearanceKey, value: string | number | boolean | undefined): Builder {
  const map = appearancePath(node);
  return (d) => {
    if (map === undefined) return [];
    const path = [...map, key];
    if (value === undefined || value === "") {
      if (!d.has(path)) return [];
      // The last key takes the map with it (also a map written on one line, which `remove` leaves behind as `{}`).
      const keys = Object.keys((d.get(map) as Record<string, unknown> | undefined) ?? {});
      return keys.length === 1 ? d.remove(map) : d.remove(path);
    }
    if (d.get(path) === value) return [];
    return d.set(path, value);
  };
}

/** Takes the whole `appearance:` map out. */
export function resetAppearance(node: BlockNode): Builder {
  const map = appearancePath(node);
  return (d) => (map !== undefined && d.has(map) ? d.remove(map) : []);
}
