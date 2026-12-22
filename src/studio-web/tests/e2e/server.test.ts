/// <reference types="node" />
import { spawn, type ChildProcessWithoutNullStreams } from "node:child_process";
import { existsSync, mkdirSync, mkdtempSync, realpathSync, rmSync, statSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { pathToFileURL } from "node:url";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { applyEdits } from "../../src/doc/yamlDoc";
import { HostClient } from "../../src/host/client";
import type { HostToWeb, HostTransport, WebToHost } from "../../src/host/protocol";
import { scanFolder } from "../../src/screens/autoDetect";
import { cancelBuild, runBuild } from "../../src/state/buildRunner";
import { StudioStore } from "../../src/state/store";

/** The newest local build of the CLI. The CI job of the web UI has none, so the test is skipped there (build src/Installo.Cli first). */
const server = ["Debug", "Release"]
  .map((c) => resolve(process.cwd(), `../Installo.Cli/bin/${c}/net10.0-windows/installo.dll`))
  .filter((f) => existsSync(f))
  .sort((a, b) => statSync(b).mtimeMs - statSync(a).mtimeMs)[0];

type Json = Record<string, unknown>;

/** The smallest real host: it owns the text and forwards rpc messages to `installo serve --stdio`, as the desktop and IDE hosts do. */
class ServerHost implements HostTransport {
  private readonly process: ChildProcessWithoutNullStreams;
  private listener: (m: HostToWeb) => void = () => {};
  private buffer = Buffer.alloc(0);
  private version = 1;
  private initialized: () => void = () => {};
  readonly ready = new Promise<void>((done) => (this.initialized = done));
  readonly exited: Promise<unknown>;

  constructor(
    dll: string,
    readonly uri: string,
    public text: string,
  ) {
    this.process = spawn("dotnet", [dll, "serve", "--stdio"], { cwd: tmpdir() });
    this.exited = new Promise((done) => this.process.on("exit", done));
    this.process.stdout.on("data", (chunk: Buffer) => this.read(chunk));
    this.write({ id: "init", method: "initialize", params: { processId: null, rootUri: null, capabilities: {} } });
  }

  /** The server takes messages only after its answer to `initialize`; the page starts (`ready`) after that. */
  private opened(): void {
    this.write({ method: "initialized", params: {} });
    this.write({ method: "textDocument/didOpen", params: { textDocument: { uri: this.uri, languageId: "yaml", version: this.version, text: this.text } } });
    this.initialized();
  }

  subscribe(listener: (m: HostToWeb) => void): () => void {
    this.listener = listener;
    return () => {};
  }

  send(m: WebToHost): void {
    if (m.type === "ready") {
      this.listener({ type: "init", text: this.text, version: this.version, uri: this.uri, theme: { kind: "light", vars: {} }, locale: "en", readOnly: false });
    } else if (m.type === "applyEdits") {
      const applied = m.version === this.version;
      if (applied) {
        this.text = applyEdits(this.text, m.edits);
        this.version++;
        this.write({ method: "textDocument/didChange", params: { textDocument: { uri: this.uri, version: this.version }, contentChanges: [{ text: this.text }] } });
      }
      this.listener({ type: "textChanged", text: this.text, version: this.version });
      this.listener({ type: "editsResult", version: m.version, applied });
    } else if (m.type === "rpc") {
      this.write({ id: m.id, method: m.method, params: { uri: this.uri, ...(m.params as Json | undefined) } });
    } else if (m.type === "cancelRpc") {
      this.write({ method: "$/cancelRequest", params: { id: m.id } });
    }
  }

  stop(): Promise<unknown> {
    this.process.kill();
    return this.exited;
  }

  private write(message: Json): void {
    const body = Buffer.from(JSON.stringify({ jsonrpc: "2.0", ...message }));
    this.process.stdin.write(`Content-Length: ${body.length}\r\n\r\n`);
    this.process.stdin.write(body);
  }

  private read(chunk: Buffer): void {
    this.buffer = Buffer.concat([this.buffer, chunk]);
    for (;;) {
      const head = this.buffer.indexOf("\r\n\r\n");
      if (head < 0) return;
      const length = Number(/Content-Length: (\d+)/i.exec(this.buffer.toString("ascii", 0, head))![1]);
      if (this.buffer.length < head + 4 + length) return;
      const message = JSON.parse(this.buffer.toString("utf8", head + 4, head + 4 + length)) as Json;
      this.buffer = this.buffer.subarray(head + 4 + length);
      if (message.method) this.listener({ type: "notification", method: message.method as string, params: message.params });
      else if (message.id === "init") this.opened();
      else this.listener({ type: "rpcResult", id: message.id as number, result: message.result, error: message.error } as HostToWeb);
    }
  }
}

const YAML = `product:
  name: E2E App
  manufacturer: Tests
  version: 1.0.0
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
files:
  - source: publish/
`;
const WAIT = { timeout: 60_000, interval: 50 };

describe.skipIf(!server)("the web client against a real Installo.Server", () => {
  let dir: string;
  let host: ServerHost;
  let store: StudioStore;

  beforeEach(async () => {
    dir = realpathSync.native(mkdtempSync(join(tmpdir(), "installo-e2e-"))); // the long path: TEMP can be a short 8.3 name
    mkdirSync(join(dir, "publish"));
    writeFileSync(join(dir, "publish", "App.exe"), "not a real program");
    writeFileSync(join(dir, "installo.yaml"), YAML);
    host = new ServerHost(server!, pathToFileURL(join(dir, "installo.yaml")).href, YAML);
    await host.ready;
    store = new StudioStore(new HostClient(host));
    store.start();
    await vi.waitFor(() => expect(store.getState().languageServer).toBe(true), WAIT);
  });

  afterEach(async () => {
    await host.stop();
    rmSync(dir, { recursive: true, force: true, maxRetries: 10, retryDelay: 100 });
  });

  it("opens, edits, scans a relative folder and builds the unsaved text", async () => {
    store.edit((d) => d.set(["product", "version"], "2.3.4"));
    expect(host.text).toContain("version: 2.3.4");

    // Relative to the folder of the document, not to the working folder of the server.
    const scan = await scanFolder(store, "publish/");
    expect(scan).toMatchObject({ exists: true, fileCount: 1, executables: [{ path: "App.exe" }] });

    await runBuild(store);
    const build = store.getState().lastBuild!;
    expect(build.error).toBeUndefined();
    expect(build.diagnostics.filter((d) => d.severity === "error")).toEqual([]);
    expect(build.success).toBe(true);
    expect(build.msiPath).toMatch(/2\.3\.4.*\.msi$/);
    expect(build.msiPath!.toLowerCase().startsWith(dir.toLowerCase())).toBe(true);
    expect(statSync(build.msiPath!).size).toBeGreaterThan(0);
    expect(build.steps.length).toBeGreaterThan(0);
  });

  it("reports the server's diagnostics for a broken edit", async () => {
    store.edit((d) => [{ offset: d.text.indexOf("files:"), length: 6, text: "filez:" }]);
    await vi.waitFor(() => expect(store.getState().problems.some((p) => p.code === "INS1002")).toBe(true), WAIT);
  });

  it("cancels a build", async () => {
    const build = runBuild(store);
    cancelBuild(store);
    await build;
    expect(store.getState().build.status).toBe("idle");
    expect(store.getState().lastBuild).toBeUndefined();
  });
});
