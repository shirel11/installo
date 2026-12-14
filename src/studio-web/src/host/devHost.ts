import { METHOD_NOT_FOUND, type HostTheme, type HostToWeb, type HostTransport, type Locale, type TextEdit, type ThemeKind, type WebToHost } from "./protocol";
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
}

/**
 * Stand-in for the IDE when the UI runs in a plain browser (`npm run dev`).
 * It keeps the text in memory, applies edits, and has no language server: every rpc answers -32601.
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
        this.emit({ type: "rpcResult", id: m.id, error: { code: METHOD_NOT_FOUND, message: "Dev host: no language server" } });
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
