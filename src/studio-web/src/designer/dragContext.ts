import { createContext, useContext, type MutableRefObject } from "react";
import type { DropTarget } from "./geometry";
import type { DragSource } from "./types";

export interface DragState {
  source: DragSource;
  /** Where the block would land right now; `null` while the pointer is over nothing that takes it. */
  target: DropTarget | null;
}

type Listeners = Record<string, ((e: never) => void) | undefined>;

export interface DragContextValue {
  drag: DragState | null;
  /** The drag listeners of every block on the canvas, so a handle outside the block (the selection chip) can start its drag. */
  listeners: MutableRefObject<Map<string, Listeners>>;
  /** Id of the text that explains the keyboard drag to a screen reader. */
  instructionsId: string;
}

export const DragContext = createContext<DragContextValue | null>(null);

export function useDrag(): DragContextValue {
  const c = useContext(DragContext);
  if (!c) throw new Error("DragContext is missing");
  return c;
}
