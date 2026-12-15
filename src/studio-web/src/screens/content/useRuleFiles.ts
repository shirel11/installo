import { useEffect, useState } from "react";
import { useStore } from "../../state/context";
import type { ResolveResult } from "../autoDetect";

export type RuleFiles = { state: "loading" } | { state: "unavailable" } | { state: "ok"; paths: string[]; total: number };

/** The files a source finds with no exclusion at all (path relative to the source), for the exclusion picker. Loads only while `enabled`. */
export function useRuleFiles(source: string, enabled: boolean): RuleFiles {
  const store = useStore();
  const [r, setR] = useState<RuleFiles>({ state: "loading" });
  useEffect(() => {
    if (!enabled || source === "") return;
    let live = true;
    setR({ state: "loading" });
    const uri = store.getState().uri;
    store.client.rpc<ResolveResult>("installo/resolveFiles", { ...(uri ? { uri } : {}), source, exclude: [] }).then(
      (res) => live && setR({ state: "ok", paths: (res?.files ?? []).map((f) => (typeof f === "string" ? (f as string) : f.path).replace(/\\/g, "/")), total: res?.total ?? res?.files?.length ?? 0 }),
      () => live && setR({ state: "unavailable" }),
    );
    return () => {
      live = false;
    };
  }, [source, enabled, store]);
  return r;
}
