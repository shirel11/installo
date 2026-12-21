// What the designer keeps for the document session, so it survives a switch to the YAML view and back (the designer unmounts there):
// the undo history, the screen that was open and the selection on each screen. It is dropped when the text changed outside the designer.
import type { StudioStore } from "../state/store";

export interface HistoryState {
  past: string[];
  future: string[];
  /** The text the history ends at. */
  current: string;
  at: number;
  expect: string | null;
}

export interface Session {
  history: HistoryState | undefined;
  /** The flow step that was open (`welcome`, `custom:1`...). */
  step: string;
  /** The selected element per screen. */
  selection: Map<string, string | null>;
  /** The language the canvas shows, kept from one screen to the next. */
  lang?: "en" | "he";
  /** The flow the strip and the canvas preview: a new install or an upgrade. */
  flowView?: "install" | "upgrade";
  /** How the Experience screen shows the flow: the strip with the designer, or the flow board. */
  boardMode?: "strip" | "board";
  /** The flow the board draws (the board can also draw both). */
  boardView?: "install" | "upgrade" | "both";
}

const sessions = new WeakMap<object, Session>();

/** The session of a store (one per document). */
export function sessionOf(store: StudioStore): Session {
  let s = sessions.get(store);
  if (!s) {
    s = { history: undefined, step: "welcome", selection: new Map() };
    sessions.set(store, s);
  }
  return s;
}

/** Forgets the history and the selections: the text was changed by something other than the designer. */
export function invalidate(session: Session): void {
  session.history = undefined;
  session.selection.clear();
}
