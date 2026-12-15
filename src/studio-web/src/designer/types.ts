import type { BlockNode, PaletteItem } from "../screens/experience/blocks";
import type { BuiltIn, CustomPage } from "../screens/experience/flow";

/** What the designer edits: a custom page of `pages:` or a standard screen of `ui.screens`. */
export type EditorTarget = { kind: "page"; page: CustomPage } | { kind: "standard"; name: BuiltIn };

/** What is being dragged: a new block from the toolbox, or a block of the screen. */
export type DragSource = { type: "palette"; item: PaletteItem } | { type: "move"; node: BlockNode };

export const PALETTE_ID = "palette:";
export const BLOCK_ID = "block:";
