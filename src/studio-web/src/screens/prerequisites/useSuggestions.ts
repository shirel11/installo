import { useEffect, useState } from "react";
import { parse } from "yaml";
import { RpcFailure } from "../../host/client";
import { useStore } from "../../state/context";

export interface Suggestion {
  kind: string;
  title: string;
  reason: string;
  yaml: string;
  confidence: string;
  section: string;
}

export type SuggestState = { state: "idle" | "loading" | "unavailable" } | { state: "ok"; items: Suggestion[] };

/** The entries (catalog ids or objects) a prerequisite suggestion would add. The snippet holds `prerequisites:` with a list, or the list itself. */
export function suggestedEntries(yaml: string): unknown[] {
  try {
    const v = parse(yaml) as unknown;
    const list = Array.isArray(v) ? v : v && typeof v === "object" ? (v as Record<string, unknown>).prerequisites : undefined;
    return Array.isArray(list) ? list : [];
  } catch {
    return [];
  }
}

/** Asks the server what the publish folder needs (`installo/suggest`), keeping the prerequisite findings. */
export function useSuggestions(publishDir: string | undefined): SuggestState {
  const store = useStore();
  const [r, setR] = useState<SuggestState>({ state: "idle" });
  useEffect(() => {
    if (!publishDir) return setR({ state: "idle" });
    let live = true;
    setR({ state: "loading" });
    const uri = store.getState().uri;
    store.client.rpc<{ suggestions?: Suggestion[] }>("installo/suggest", { ...(uri ? { uri } : {}), publishDir }).then(
      (res) => live && setR({ state: "ok", items: (res?.suggestions ?? []).filter((s) => /^prerequisite/.test(s.kind) && suggestedEntries(s.yaml).length > 0) }),
      (e: unknown) => live && setR(e instanceof RpcFailure && e.unavailable ? { state: "unavailable" } : { state: "ok", items: [] }),
    );
    return () => {
      live = false;
    };
  }, [publishDir, store]);
  return r;
}
