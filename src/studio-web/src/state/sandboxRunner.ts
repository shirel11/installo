import { canBuild } from "./buildRunner";
import { RpcFailure } from "../host/client";
import { rpcMessage } from "./serverTools";
import type { SandboxResult, StudioStore } from "./store";

const running = new WeakMap<StudioStore, AbortController>();

/** Asks the server to stop waiting for the running Sandbox test. The Sandbox window stays: closing it is up to the user. */
export function cancelSandboxTest(store: StudioStore): void {
  const { sandbox } = store.getState();
  if (sandbox.status !== "running" || sandbox.cancelling) return;
  store.setSandbox({ ...sandbox, cancelling: true });
  running.get(store)?.abort();
}

/** Runs `installo/test` (install, repair and uninstall of the last built MSI in Windows Sandbox) and keeps progress and result in the store. */
export async function runSandboxTest(store: StudioStore): Promise<void> {
  const s = store.getState();
  if (s.sandbox.status === "running" || s.build.status === "running" || !canBuild(store)) return;
  const abort = new AbortController();
  running.set(store, abort);
  store.setSandbox({ status: "running" });
  try {
    const result = await store.client.rpc<SandboxResult>("installo/test", s.uri ? { uri: s.uri } : {}, abort.signal);
    store.setSandbox({ status: "done", result });
  } catch (e) {
    if (e instanceof RpcFailure && e.cancelled) {
      store.setSandbox({ status: "idle" });
      store.notify("info", store.translate("res.testCancelled"));
      return;
    }
    store.setSandbox({ status: "error", message: rpcMessage(e) });
  }
}

/** The log the install step of the last Sandbox test wrote (the first failing step, else the install step), or undefined when no test ran or it left none. */
export function lastTestLog(store: StudioStore): string | undefined {
  const sb = store.getState().sandbox;
  if (sb.status !== "done" || !sb.result.logsFolder) return undefined;
  const steps = sb.result.steps ?? [];
  const step = steps.find((x) => x.succeeded === false && x.log) ?? steps.find((x) => x.name === "install" && x.log) ?? steps.find((x) => x.log);
  if (!step?.log) return undefined;
  const folder = sb.result.logsFolder;
  return folder + (/[\\/]$/.test(folder) ? "" : "\\") + step.log;
}
