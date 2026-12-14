import { act, render, waitFor } from "@testing-library/react";
import { expect } from "vitest";
import { App } from "../../src/App";
import { HostClient } from "../../src/host/client";
import { DevHost } from "../../src/host/devHost";
import { METHOD_NOT_FOUND, type HostToWeb, type HostTransport, type WebToHost } from "../../src/host/protocol";
import { StudioStore } from "../../src/state/store";

export type RpcHandler = (params: Record<string, unknown>) => unknown;

/** A DevHost that also answers chosen rpc methods; every other rpc fails with "method not found" like a plain browser. */
export class StubHost implements HostTransport {
  private readonly inner: DevHost;
  private readonly listeners = new Set<(m: HostToWeb) => void>();
  readonly calls: Array<{ method: string; params: Record<string, unknown> }> = [];
  constructor(text: string, private readonly handlers: Record<string, RpcHandler>, private readonly picks: string[] = []) {
    this.inner = new DevHost({ text, locale: "en", theme: "light" });
  }
  subscribe(l: (m: HostToWeb) => void): () => void {
    this.listeners.add(l);
    const off = this.inner.subscribe(l);
    return () => {
      this.listeners.delete(l);
      off();
    };
  }
  send(m: WebToHost): void {
    if (m.type === "rpc") {
      const params = (m.params ?? {}) as Record<string, unknown>;
      this.calls.push({ method: m.method, params });
      const h = this.handlers[m.method];
      const reply: HostToWeb = h ? { type: "rpcResult", id: m.id, result: h(params) } : { type: "rpcResult", id: m.id, error: { code: METHOD_NOT_FOUND, message: "no server" } };
      queueMicrotask(() => this.listeners.forEach((l) => l(reply)));
      return;
    }
    if (m.type === "pickFiles" && this.picks.length > 0) {
      const reply: HostToWeb = { type: "rpcResult", id: m.id, result: this.picks };
      queueMicrotask(() => this.listeners.forEach((l) => l(reply)));
      return;
    }
    this.inner.send(m);
  }
}

export async function renderWithStub(text: string, handlers: Record<string, RpcHandler> = {}, picks: string[] = []) {
  const host = new StubHost(text, handlers, picks);
  const client = new HostClient(host);
  const store = new StudioStore(client);
  let current = text;
  client.onMessage((m) => {
    if (m.type === "init" || m.type === "textChanged") current = m.text;
  });
  const utils = render(<App store={store} />);
  await act(async () => {
    store.start();
  });
  await waitFor(() => expect(store.getState().ready).toBe(true));
  return Object.assign(utils, { store, host, text: () => current });
}

export const PROJECT = (extra: string) => `product:\n  name: Acme Tool\n  manufacturer: B\n  version: 1.0.0\n  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93\n${extra}`;
