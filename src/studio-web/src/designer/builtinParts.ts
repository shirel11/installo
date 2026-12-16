// The built-in parts of a screen that are not blocks: the title and the subtitle of every screen but welcome, the manufacturer line, the status icon.
// They are drawn by the installer itself, always above (or, for the manufacturer, below) the blocks, so they can be selected and their texts edited, but not moved.
// The four lines of the welcome hero (logo, title, subtitle, hint) are parts of the flow, so on welcome they are blocks (docs/ui-blocks.md, "The layout rule").
import type { BuiltIn } from "../screens/experience/flow";

export type BuiltinId = "logo" | "title" | "subtitle" | "hint" | "manufacturer" | "status";

export const BUILTIN_PREFIX = "builtin:";
export const builtinKey = (id: BuiltinId): string => BUILTIN_PREFIX + id;
const IDS: readonly BuiltinId[] = ["logo", "title", "subtitle", "hint", "manufacturer", "status"];

/** The part a selection key stands for, if it is one. */
export function builtinOf(key: string | null | undefined): BuiltinId | undefined {
  if (!key?.startsWith(BUILTIN_PREFIX)) return undefined;
  const id = key.slice(BUILTIN_PREFIX.length);
  return IDS.find((x) => x === id);
}

/** The built-in parts above the blocks of a screen, top to bottom. */
export function headParts(screen: BuiltIn | "custom"): BuiltinId[] {
  if (screen === "welcome") return [];
  if (screen === "finish" || screen === "fail" || screen === "cancel") return ["status", "title", "subtitle"];
  return ["title", "subtitle"];
}

/** True for a part that is a text of the installer window with a translation key. */
export const isTextPart = (id: BuiltinId): boolean => id === "title" || id === "subtitle" || id === "hint";
