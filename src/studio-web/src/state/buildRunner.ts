import { RpcFailure } from "../host/client";
import type { StudioStore } from "./store";

import type { BuildResult } from "./buildTypes";
import { chosenProfile } from "./profiles";

/** True when the host has a server that can build. Until the first answer the answer is no. */
export const canBuild = (store: StudioStore): boolean => store.getState().languageServer === true;

const running = new WeakMap<StudioStore, AbortController>();

/** Asks the server to stop the running build. The build ends when the step it is in is over. */
export function cancelBuild(store: StudioStore): void {
  const { build } = store.getState();
  if (build.status !== "running" || build.cancelling) return;
  store.setBuild({ ...build, cancelling: true });
  running.get(store)?.abort();
}

/** Runs `installo/build` on the open document and keeps progress and result in the store (see Installo.Server/PROTOCOL.md). */
export async function runBuild(store: StudioStore): Promise<void> {
  const s = store.getState();
  if (s.build.status === "running" || !canBuild(store)) return;
  const started = Date.now();
  // The diagnostics of this build describe the text it starts with and the profile chosen now.
  const text = s.text;
  const profile = chosenProfile(s);
  store.setBuild({ status: "running", step: 0, total: 8, message: store.translate("build.starting"), log: [] });
  const abort = new AbortController();
  running.set(store, abort);
  const steps = () => (store.getState().build.log ?? []).slice().sort((a, b) => a.step - b.step).map((x) => x.message);
  try {
    const r = await store.client.rpc<BuildResult>("installo/build", { ...(s.uri ? { uri: s.uri } : {}), ...(profile ? { profile } : {}) }, abort.signal);
    const diagnostics = Array.isArray(r.diagnostics) ? r.diagnostics : [];
    store.setLastBuild({
      finishedAt: Date.now(),
      durationMs: Date.now() - started,
      success: r.success === true,
      msiPath: r.msiPath ?? undefined,
      bundlePath: r.bundlePath ?? undefined,
      upgradeReportPath: r.upgradeReportPath ?? undefined,
      outputs: Array.isArray(r.outputs) ? r.outputs : [],
      diagnostics,
      steps: steps(),
      text,
      profile,
    });
    if (r.success) {
      store.setBuild({ status: "done", msiPath: r.msiPath ?? undefined });
    } else {
      store.setBuild({ status: "failed", diagnostics: diagnostics.length });
      store.setProblemsOpen(true);
    }
  } catch (e) {
    if (e instanceof RpcFailure && e.cancelled) {
      // Not a result: the last finished build stays the last build.
      store.setBuild({ status: "idle" });
      store.notify("info", store.translate("build.cancelled"));
      return;
    }
    const message = e instanceof RpcFailure || e instanceof Error ? e.message : String(e);
    store.setLastBuild({ finishedAt: Date.now(), durationMs: Date.now() - started, success: false, outputs: [], diagnostics: [], steps: steps(), error: message, text, profile });
    store.setBuild({ status: "failed", diagnostics: 0, message });
    store.setProblemsOpen(true);
  }
}

/** Checks the project with `installo/model` (parse and lint, nothing is written) and reports the number of findings. */
export async function runValidate(store: StudioStore): Promise<void> {
  const s = store.getState();
  if (!canBuild(store)) {
    store.notify("info", store.translate("build.noServer"));
    return;
  }
  try {
    const r = await store.client.rpc<{ ok?: boolean; diagnostics?: unknown[] }>("installo/model", s.uri ? { uri: s.uri } : {});
    const n = r.diagnostics?.length ?? 0;
    if (n === 0 && r.ok !== false) store.notify("info", store.translate("build.validOk"));
    else {
      store.notify("error", store.translate("build.validProblems", { count: n }));
      store.setProblemsOpen(true);
    }
  } catch (e) {
    store.notify("error", e instanceof Error ? e.message : String(e));
  }
}
