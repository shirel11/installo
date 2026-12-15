import { useEffect, useState } from "react";
import type { FileRule } from "../../doc/model";
import { RpcFailure } from "../../host/client";
import { useStore } from "../../state/context";
import type { ResolveResult } from "../autoDetect";
import { installEntries, type Entry } from "./tree";

export type ResolvedState =
  | { state: "idle" }
  | { state: "loading" }
  | { state: "unavailable" }
  | { state: "error"; message: string }
  | { state: "ok"; entries: Entry[]; total: number; perRule: number[]; truncated: boolean };

/** What the rules resolve to (through `installo/resolveFiles`), refreshed shortly after a rule changes. */
export function useResolved(rules: readonly FileRule[]): ResolvedState {
  const store = useStore();
  const [r, setR] = useState<ResolvedState>({ state: "idle" });
  const key = JSON.stringify(rules.map((x) => [x.source, x.target, x.exclude]));
  useEffect(() => {
    const active = rules.filter((x) => x.source !== "");
    if (active.length === 0) return setR({ state: "idle" });
    let cancelled = false;
    setR((p) => (p.state === "ok" ? p : { state: "loading" }));
    const id = setTimeout(() => {
      const uri = store.getState().uri;
      Promise.all(active.map((x) => store.client.rpc<ResolveResult>("installo/resolveFiles", { ...(uri ? { uri } : {}), source: x.source, exclude: x.exclude }))).then(
        (results) => {
          if (cancelled) return;
          const entries: Entry[] = [];
          let total = 0;
          let truncated = false;
          const perRule = rules.map(() => 0);
          results.forEach((res, n) => {
            const files = (res?.files ?? []).map((f) => (typeof f === "string" ? { path: f as string, size: 0 } : f));
            const count = typeof res?.total === "number" ? res.total : files.length;
            if (count > files.length) truncated = true;
            total += count;
            perRule[rules.indexOf(active[n]!)] = count;
            entries.push(...installEntries(active[n]!, files));
          });
          setR({ state: "ok", entries, total, perRule, truncated });
        },
        (e: unknown) => {
          if (cancelled) return;
          setR(e instanceof RpcFailure && e.unavailable ? { state: "unavailable" } : { state: "error", message: e instanceof Error ? e.message : String(e) });
        },
      );
    }, 250);
    return () => {
      cancelled = true;
      clearTimeout(id);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key, store]);
  return r;
}
