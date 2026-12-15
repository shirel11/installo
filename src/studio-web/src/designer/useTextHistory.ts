import { useCallback, useEffect, useRef, useState } from "react";
import { diffToEdit } from "../doc/yamlDoc";
import { useStore, useStudio } from "../state/context";
import { invalidate, sessionOf, type HistoryState } from "./session";

/** Changes closer together than this (typing in a field) are one undo step. */
const BURST_MS = 700;

export interface TextHistory {
  canUndo: boolean;
  canRedo: boolean;
  undo(): void;
  redo(): void;
  /** The next change starts a new undo step, however soon it follows the last. */
  boundary(): void;
}

/**
 * Undo and redo of the document, kept by the designer: the host has no undo message (its own undo works on the editor side and
 * arrives as `textChanged`). Every text change while the designer is open is a step; changes in quick succession are one step.
 * Undo writes the earlier text back as one minimal edit, so the host still sees it as one change it can undo itself.
 */
export function useTextHistory(): TextHistory {
  const store = useStore();
  const { text } = useStudio();
  const session = sessionOf(store);
  const kept = useRef<HistoryState | null>(null);
  if (kept.current === null) {
    // A history is only good for the text it ends at: when the text changed while the designer was away (the YAML view), it starts over.
    if (session.history && session.history.current !== text) invalidate(session);
    kept.current = session.history ?? { past: [], future: [], current: text, at: 0, expect: null };
    session.history = kept.current;
  }
  const h = kept as { current: HistoryState };
  const [, bump] = useState(0);

  useEffect(() => {
    const st = h.current;
    if (text === st.current) return;
    if (st.expect !== null && text === st.expect) {
      st.expect = null;
    } else {
      const now = Date.now();
      if (st.past.length === 0 || now - st.at > BURST_MS) st.past.push(st.current);
      st.future = [];
      st.at = now;
    }
    st.current = text;
    bump((n) => n + 1);
  }, [text]);

  const go = useCallback(
    (from: string[], to: string[]) => {
      const st = h.current;
      const target = from.pop();
      if (target === undefined) return;
      to.push(st.current);
      st.expect = target;
      st.at = 0;
      store.edit((doc) => diffToEdit(doc.text, target));
      bump((n) => n + 1);
    },
    [store],
  );
  const st = h.current;
  return {
    canUndo: st.past.length > 0,
    canRedo: st.future.length > 0,
    undo: () => go(st.past, st.future),
    redo: () => go(st.future, st.past),
    boundary: () => {
      st.at = 0;
    },
  };
}
