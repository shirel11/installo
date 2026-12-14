import { METHOD_NOT_FOUND, type HostTheme, type HostToWeb, type HostTransport, type Locale, type TextEdit, type ThemeKind, type WebToHost } from "./protocol";
import type { InspectProjectResult, ResolveFilesResult, ScanFolderResult } from "./rpcTypes";
import sampleYaml from "../../../../samples/basic/installo.yaml?raw";

/** Applies edits (all against the same text) from the last to the first. */
export function applyTextEdits(text: string, edits: TextEdit[]): string {
  const sorted = [...edits].sort((a, b) => b.offset - a.offset);
  let out = text;
  for (const e of sorted) out = out.slice(0, e.offset) + e.text + out.slice(e.offset + e.length);
  return out;
}

/** Theme that a dev host sends when it plays the IDE. Values follow the Fluent 2 palettes. */
export function devTheme(kind: ThemeKind): HostTheme {
  if (kind === "dark") {
    return { kind, vars: { "--installo-bg": "#1f1f1f", "--installo-bg-raised": "#2b2b2b", "--installo-fg": "#ffffff", "--installo-muted": "#d6d6d6", "--installo-border": "#666666", "--installo-accent": "#479ef5" } };
  }
  if (kind === "highContrast") {
    return { kind, vars: { "--installo-bg": "#000000", "--installo-bg-raised": "#000000", "--installo-fg": "#ffffff", "--installo-muted": "#ffffff", "--installo-border": "#ffffff", "--installo-accent": "#ffff00" } };
  }
  return { kind, vars: {} };
}

export interface DevHostOptions {
  text?: string;
  locale?: Locale;
  theme?: ThemeKind;
  /** Send two sample diagnostics so the Problems panel has something to show. */
  demo?: boolean;
  /** Answer the project inspection rpcs (`installo/inspectProject`, `scanFolder`, `resolveFiles`) with fake data. Default true. */
  fakeProject?: boolean;
}

const FAKE_FILES = ["AcmeNotes.exe", "AcmeNotes.dll", "AcmeNotes.deps.json", "AcmeNotes.runtimeconfig.json", "Acme.Core.dll", "Newtonsoft.Json.dll", "app.ico"];

/** Fake answer of `installo/inspectProject`: a WPF app "Acme Notes" by "Acme", plus its class library. */
export function fakeInspectProject(path: string): InspectProjectResult {
  const notes = {
    path: "AcmeNotes/AcmeNotes.csproj", name: "AcmeNotes", assemblyName: "AcmeNotes", outputType: "winexe" as const, appKind: "desktop" as const,
    product: "Acme Notes", company: "Acme", version: "1.2.0", description: "Quick notes for busy people", icon: "AcmeNotes/app.ico",
    targetFramework: "net8.0-windows", runtimeIdentifier: "win-x64", selfContained: false, publishDir: "publish/", publishDirExists: true, exeName: "AcmeNotes.exe",
  };
  if (!/\.slnx?$/i.test(path)) return { kind: "project", main: 0, projects: [{ ...notes, path }] };
  const core = { ...notes, path: "Acme.Core/Acme.Core.csproj", name: "Acme.Core", assemblyName: "Acme.Core", outputType: "library" as const, appKind: "library" as const, product: null, version: null, icon: null, publishDir: null, publishDirExists: false, exeName: null };
  return { kind: "solution", main: 1, projects: [core, notes] };
}

/** Fake answer of `installo/scanFolder`: only `publish/` exists. */
export function fakeScanFolder(folder: string): ScanFolderResult {
  if (folder.replace(/\\/g, "/").replace(/\/+$/, "") !== "publish") return { exists: false, fileCount: 0, totalBytes: 0, executables: [], icons: [] };
  return {
    exists: true, fileCount: FAKE_FILES.length, totalBytes: 4_200_000,
    executables: [{ path: "AcmeNotes.exe", productName: "Acme Notes", companyName: "Acme", fileDescription: "Acme Notes", fileVersion: "1.2.0.0", hasIcon: true }],
    icons: ["app.ico"],
  };
}

function fakeResolveFiles(): ResolveFilesResult {
  const files = FAKE_FILES.map((path, i) => ({ path, size: 1000 * (i + 1) }));
  return { files, total: files.length };
}

/**
 * Stand-in for the IDE when the UI runs in a plain browser (`npm run dev`).
 * It keeps the text in memory, applies edits, and has no language server: only the three project inspection rpcs are faked, every other rpc answers -32601.
 */
export class DevHost implements HostTransport {
  private readonly listeners = new Set<(m: HostToWeb) => void>();
  private text: string;
  private version = 1;

  constructor(private readonly options: DevHostOptions = {}) {
    this.text = options.text ?? sampleYaml;
  }

  subscribe(listener: (message: HostToWeb) => void): () => void {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  }

  send(m: WebToHost): void {
    switch (m.type) {
      case "ready":
        this.emit({ type: "init", text: this.text, version: this.version, uri: "file:///dev/installo.yaml", theme: devTheme(this.options.theme ?? "light"), locale: this.options.locale ?? "en", readOnly: false });
        if (this.options.demo) this.emitDemoDiagnostics();
        break;
      case "applyEdits":
        if (m.version === this.version) {
          this.text = applyTextEdits(this.text, m.edits);
          this.version++;
        }
        this.emit({ type: "textChanged", text: this.text, version: this.version });
        break;
      case "rpc":
        if (m.method === "installo/preview") {
          // Same answer the server gives when the preview DLL is not built (PROTOCOL.md), so the UI shows its fallback.
          this.emit({ type: "rpcResult", id: m.id, error: { code: -32010, message: "The embedded UI preview DLL (x64) was not found. Build it with: src\\Native\\EmbeddedUi\\build-native.ps1 -Preview", data: { reason: "previewDllMissing" } } });
          break;
        }
        this.emit(this.answerRpc(m.id, m.method, m.params));
        break;
      case "pickFiles":
        this.emit({ type: "rpcResult", id: m.id, result: m.kind === "folder" ? ["publish/", "assets/"] : ["publish/AcmeAgent.exe", "docs/readme.txt"] });
        break;
      case "log":
        console.debug(`[studio:${m.level}]`, m.message);
        break;
      case "openFile":
      case "revealText":
        console.debug("[studio] host action", m);
        break;
    }
  }

  private answerRpc(id: number | string, method: string, params: unknown): HostToWeb {
    const p = (params ?? {}) as { path?: string; folder?: string };
    if (this.options.fakeProject !== false) {
      if (method === "installo/inspectProject") return { type: "rpcResult", id, result: fakeInspectProject(p.path ?? "") };
      if (method === "installo/scanFolder") return { type: "rpcResult", id, result: fakeScanFolder(p.folder ?? "") };
      if (method === "installo/resolveFiles") return { type: "rpcResult", id, result: fakeResolveFiles() };
    }
    return { type: "rpcResult", id, error: { code: METHOD_NOT_FOUND, message: "Dev host: no language server" } };
  }

  private emit(message: HostToWeb): void {
    // Asynchronous like a real postMessage channel.
    queueMicrotask(() => {
      for (const l of [...this.listeners]) l(message);
    });
  }

  private emitDemoDiagnostics(): void {
    this.emit({
      type: "notification",
      method: "textDocument/publishDiagnostics",
      params: {
        uri: "file:///dev/installo.yaml",
        diagnostics: [
          { range: { start: { line: 10, character: 2 }, end: { line: 10, character: 10 } }, severity: 2, code: "INS5101", source: "installo", message: "AcmeAgent.Console.exe is not signed." },
          { range: { start: { line: 2, character: 2 }, end: { line: 2, character: 12 } }, severity: 3, code: "INS4010", source: "installo", message: "The folder publish/ has no files yet." },
        ],
      },
    });
  }
}
