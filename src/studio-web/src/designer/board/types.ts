// The contract between the parts of the flow board: the canvas (FlowBoard.tsx), the screen card (ScreenCard.tsx) and the install-time lane (WorkLane.tsx).
// The board is a second view of the Experience flow; everything it changes goes through `edit` (one user action, one undo) and the model in screens/experience/board.ts.
import { Position } from "@xyflow/react";
import { createContext, useContext } from "react";
import type { Step } from "../FlowStrip";
import type { Rule } from "../../screens/experience/actions";
import type { BoardBranch, BoardCheck, BoardView, WorkItem, WorkStage } from "../../screens/experience/board";
import type { Builder } from "../../screens/experience/boardEdits";

/** Fixed size of a screen card in pixels: the canvas lays the grid out with it, the card must fit inside it. */
export const CARD_W = 224;
export const CARD_H = 196;
/** Space between two columns (room for an arrow and its label) and between two rows. */
export const COL_GAP = 96;
export const ROW_GAP = 64;

/** What a screen card shows. */
export interface ScreenCardData extends Record<string, unknown> {
  /** The same item the flow strip shows: label, tooltip, hidden, locked, off (not in this view), external (features), page index. */
  step: Step;
  /** One side of a branch (two pages with opposite conditions). */
  branch?: BoardBranch;
  /** The checks that run when Next is clicked on this screen. */
  checks: BoardCheck[];
  /** The action rules of the screen. */
  actions: Rule[];
  /** Which setup the board shows. */
  view: BoardView;
  /** The selected card (the one the designer would open). */
  selected: boolean;
}

/** What the install-time lane shows (one node under the Progress card). */
export interface WorkLaneData extends Record<string, unknown> {
  work: Record<WorkStage, WorkItem[]>;
  view: BoardView;
}

/** What the parts of the board may do. The canvas provides it. */
export interface BoardApi {
  /** The document as plain data (the same `raw` the model reads). */
  raw: Record<string, unknown>;
  /** Right to left: the flow runs from right to left, so the arrows enter a card on its right and leave on its left. */
  rtl: boolean;
  /** Marks a card as selected (the designer opens it when the person switches back to the strip). */
  select(key: string): void;
  /** Opens the screen in the designer (leaves the board). */
  open(key: string): void;
  /** Applies one edit to the document (one undo step). */
  edit(builder: Builder): void;
  /** A short message to the person, with an optional undo. */
  notify(message: string, onUndo?: () => void): void;
}

export const BoardContext = createContext<BoardApi | null>(null);

/** The board API; throws outside the board (a card is never drawn anywhere else). */
export function useBoard(): BoardApi {
  const api = useContext(BoardContext);
  if (!api) throw new Error("useBoard outside the flow board");
  return api;
}

/**
 * The handles of a card: every card has a target handle "in" on the side the flow comes from and a source handle "out" on the side it goes to.
 * The canvas draws every arrow from "out" to "in".
 */
export const inSide = (rtl: boolean): Position => (rtl ? Position.Right : Position.Left);
export const outSide = (rtl: boolean): Position => (rtl ? Position.Left : Position.Right);
