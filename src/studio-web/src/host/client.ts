import { METHOD_NOT_FOUND, REQUEST_CANCELLED, type HostCommandName, type HostToWeb, type HostTransport, type RpcError, type TextEdit, type WebToHost } from "./protocol";

/** Error thrown when the host answers an rpc with an error. */
export class RpcFailure extends Error {
  constructor(
    readonly code: number,
    message: string,
    readonly data?: unknown,
  ) {
    super(message);
    this.name = "RpcFailure";
  }
  /** True when the host has no language server at all. */
  get unavailable(): boolean {
    return this.code === METHOD_NOT_FOUND;
  }
  /** True when the request was cancelled. */
  get cancelled(): boolean {
    return this.code === REQUEST_CANCELLED;
  }
}

type Listener<T> = (value: T) => void;

/** Typed client of the Studio host protocol. */
export class HostClient {
  private nextId = 1;
  private readonly pending = new Map<number | string, { resolve: (v: unknown) => void; reject: (e: unknown) => void }>();
  private readonly listeners = new Set<Listener<HostToWeb>>();
  private readonly unsubscribe: () => void;

  constructor(private readonly transport: HostTransport) {
    this.unsubscribe = transport.subscribe((m) => this.handle(m));
  }

  /** Listens to every host message that is not an rpc answer. */
  onMessage(listener: Listener<HostToWeb>): () => void {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  }

  /** Tells the host the UI loaded; the host answers with `init`. */
  ready(): void {
    this.send({ type: "ready" });
  }

  applyEdits(version: number, edits: TextEdit[]): void {
    this.send({ type: "applyEdits", version, edits });
  }

  /**
   * Calls an LSP or `installo/*` method. Rejects with {@link RpcFailure}. Aborting `signal` asks the host to cancel the request;
   * the promise still settles with its answer (a failure with `cancelled`, or the result when it was already done).
   */
  rpc<T = unknown>(method: string, params?: unknown, signal?: AbortSignal): Promise<T> {
    const id = this.nextId++;
    const answer = this.request<T>(id, { type: "rpc", id, method, params });
    signal?.addEventListener("abort", () => this.pending.has(id) && this.send({ type: "cancelRpc", id }), { once: true });
    return answer;
  }

  /** Answers a `flush` of the host: everything the user typed is in the document. */
  flushed(id: number | string): void {
    this.send({ type: "flushed", id });
  }

  /**
   * Native picker. Resolves with paths relative to the YAML folder (empty when cancelled).
   * `accept` limits a file picker to these extensions (without the dot, for example IMAGE_EXTENSIONS); a host that cannot filter offers all files.
   */
  pickFiles(kind: "file" | "folder", multiple: boolean, accept?: readonly string[]): Promise<string[]> {
    const id = this.nextId++;
    return this.request<string[] | null>(id, { type: "pickFiles", id, kind, multiple, ...(accept && kind === "file" ? { accept: [...accept] } : {}) }).then((r) => r ?? []);
  }

  openFile(path: string): void {
    this.send({ type: "openFile", path });
  }

  /** Asks the host to run one of its own commands (save as, open recent, diff...). It answers by changing the document or its own windows. */
  hostCommand(action: HostCommandName, extra: { path?: string; value?: boolean } = {}): void {
    this.send({ type: "hostCommand", action, ...extra });
  }

  revealText(offset: number): void {
    this.send({ type: "revealText", offset });
  }

  log(level: "debug" | "info" | "warn" | "error", message: string): void {
    this.send({ type: "log", level, message });
  }

  dispose(): void {
    this.unsubscribe();
    this.listeners.clear();
    for (const p of this.pending.values()) p.reject(new RpcFailure(REQUEST_CANCELLED, "Disposed"));
    this.pending.clear();
  }

  private send(message: WebToHost): void {
    this.transport.send(message);
  }

  private request<T>(id: number | string, message: WebToHost): Promise<T> {
    return new Promise<T>((resolve, reject) => {
      this.pending.set(id, { resolve: resolve as (v: unknown) => void, reject });
      this.send(message);
    });
  }

  private handle(message: HostToWeb): void {
    if (message.type === "rpcResult") {
      const p = this.pending.get(message.id);
      if (!p) return;
      this.pending.delete(message.id);
      if (message.error) {
        const e: RpcError = message.error;
        p.reject(new RpcFailure(e.code, e.message, e.data));
      } else {
        p.resolve(message.result);
      }
      return;
    }
    for (const l of [...this.listeners]) l(message);
  }
}

/** The image types a build accepts for a logo or banner (file extensions, no dot). Use it as the `accept` of every image picker. */
export const IMAGE_EXTENSIONS: readonly string[] = ["png", "ico", "jpg", "jpeg", "bmp"];
