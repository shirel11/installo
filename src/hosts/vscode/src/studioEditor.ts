import * as fs from "node:fs";
import * as path from "node:path";
import * as vscode from "vscode";
import { dialogFilters, methodNotFound, parseWebMessage, type TextEditSpec, type WebMessage } from "./protocol";
import { folderOf, ServerHub } from "./server";
import { buildTheme } from "./theme";
import { buildStudioHtml, makeNonce } from "./webviewHtml";

/** A message the host sent to a Studio webview (kept for tests). */
export interface HostMessage {
  uri: string;
  message: { type: string; [key: string]: unknown };
}

/** Custom editor for `installo.yaml`: hosts the studio-web bundle in a webview. */
export class StudioEditorProvider implements vscode.CustomTextEditorProvider {
  static readonly viewType = "installo.studio";

  /** Document of the focused Studio editor, for commands that need "the current project". */
  activeDocument: vscode.TextDocument | undefined;

  private readonly sessions = new Set<Session>();
  private readonly sentEmitter = new vscode.EventEmitter<HostMessage>();
  /** Fires for every message posted to a webview (used by integration tests). */
  readonly onDidSend = this.sentEmitter.event;

  constructor(
    private readonly context: vscode.ExtensionContext,
    private readonly hub: ServerHub,
  ) {
    context.subscriptions.push(
      vscode.window.onDidChangeActiveColorTheme((t) => {
        const theme = buildTheme(t.kind);
        for (const s of this.sessions) {
          s.post({ type: "theme", theme });
        }
      }),
      hub.onDiagnostics((d) => {
        for (const s of this.sessions) {
          if (s.document.uri.toString() === d.uri) {
            s.post({ type: "notification", method: "textDocument/publishDiagnostics", params: d });
          }
        }
      }),
      hub.onProgress((p) => {
        for (const s of this.sessions) {
          s.post({ type: "notification", method: "installo/progress", params: p });
        }
      }),
    );
  }

  /** Delivers a web message to the host handler as if the webview sent it (integration tests). */
  async simulateWebMessage(uri: string, raw: unknown): Promise<void> {
    for (const s of this.sessions) {
      if (s.document.uri.toString() === uri) {
        await s.handle(raw);
      }
    }
  }

  /** Waits until the focused Studio editor wrote what the user typed in the last moment (its fields write after a short pause). */
  async flushActive(): Promise<void> {
    await Promise.all([...this.sessions].filter((s) => s.document === this.activeDocument).map((s) => s.flush()));
  }

  async resolveCustomTextEditor(document: vscode.TextDocument, panel: vscode.WebviewPanel): Promise<void> {
    void this.hub.ensureStarted();
    const bundle = vscode.Uri.joinPath(this.context.extensionUri, "generated", "studio");
    panel.webview.options = { enableScripts: true, localResourceRoots: [bundle] };
    const session = new Session(document, panel, this.hub, (m) => this.sentEmitter.fire({ uri: document.uri.toString(), message: m }));
    this.sessions.add(session);
    if (panel.active) {
      this.activeDocument = document;
    }
    panel.onDidChangeViewState((e) => {
      if (e.webviewPanel.active) {
        this.activeDocument = document;
      } else if (this.activeDocument === document) {
        this.activeDocument = undefined;
      }
    });
    panel.onDidDispose(() => {
      this.sessions.delete(session);
      if (this.activeDocument === document) {
        this.activeDocument = undefined;
      }
      session.dispose();
    });
    const indexFile = path.join(bundle.fsPath, "index.html");
    const indexHtml = fs.existsSync(indexFile) ? fs.readFileSync(indexFile, "utf8") : undefined;
    panel.webview.html = buildStudioHtml({
      indexHtml,
      nonce: makeNonce(),
      cspSource: panel.webview.cspSource,
      toUri: (rel) => panel.webview.asWebviewUri(vscode.Uri.joinPath(bundle, ...rel.split("/"))).toString(),
      theme: buildTheme(vscode.window.activeColorTheme.kind),
    });
  }
}

/** One open Studio editor: the host side of the message contract. */
class Session implements vscode.Disposable {
  private readonly subs: vscode.Disposable[] = [];
  /** Edits run one at a time, so each one sees the version the previous one left. */
  private edits: Promise<void> = Promise.resolve();
  /** The running requests of the webview, by rpc id. */
  private readonly requests = new Map<number | string, vscode.CancellationTokenSource>();
  private flushId = 0;
  private flushed: (() => void) | undefined;

  constructor(
    readonly document: vscode.TextDocument,
    private readonly panel: vscode.WebviewPanel,
    private readonly hub: ServerHub,
    private readonly onSent: (m: { type: string; [key: string]: unknown }) => void,
  ) {
    this.subs.push(
      panel.webview.onDidReceiveMessage((m: unknown) => void this.handle(m)),
      vscode.workspace.onDidChangeTextDocument((e) => {
        if (e.document === document && e.contentChanges.length > 0) {
          this.sendText();
        }
      }),
    );
  }

  /** Sends a message to the webview. */
  post(m: { type: string; [key: string]: unknown }): void {
    this.onSent(m);
    void this.panel.webview.postMessage(m);
  }

  /** Asks the webview to write what the user typed. Gives up after a second: a page that does not answer must not block a save. */
  async flush(): Promise<void> {
    const id = ++this.flushId;
    await new Promise<void>((done) => {
      const timer = setTimeout(done, 1000);
      this.flushed = () => {
        clearTimeout(timer);
        done();
      };
      this.post({ type: "flush", id });
    });
  }

  private sendText(): void {
    this.post({ type: "textChanged", text: this.document.getText(), version: this.document.version });
  }

  /** Handles one message from the webview. */
  async handle(raw: unknown): Promise<void> {
    const msg = parseWebMessage(raw);
    if (!msg) {
      this.hub.output.appendLine(`Studio: ignored an unknown webview message: ${JSON.stringify(raw)?.slice(0, 200)}`);
      return;
    }
    switch (msg.type) {
      case "ready":
        return this.onReady();
      case "applyEdits":
        this.edits = this.edits.then(() => this.applyEdits(msg.version, msg.edits));
        return this.edits;
      case "rpc":
        return this.onRpc(msg);
      case "cancelRpc":
        this.requests.get(msg.id)?.cancel();
        return;
      case "flushed":
        if (msg.id === this.flushId) {
          this.flushed?.();
        }
        return;
      case "openFile":
        return this.openFile(msg.path);
      case "pickFiles":
        return this.pickFiles(msg);
      case "revealText":
        return this.revealText(msg.offset);
      case "log":
        this.hub.output.appendLine(`[studio ${msg.level}] ${msg.message}`);
        return;
    }
  }

  private onReady(): void {
    this.post({
      type: "init",
      text: this.document.getText(),
      version: this.document.version,
      uri: this.document.uri.toString(),
      theme: buildTheme(vscode.window.activeColorTheme.kind),
      locale: vscode.env.language.toLowerCase().startsWith("he") ? "he" : "en",
      readOnly: !vscode.workspace.fs.isWritableFileSystem(this.document.uri.scheme),
    });
    const known = this.hub.diagnosticsFor(this.document.uri.toString());
    if (known.length > 0) {
      this.post({
        type: "notification",
        method: "textDocument/publishDiagnostics",
        params: { uri: this.document.uri.toString(), diagnostics: known },
      });
    }
  }

  private async applyEdits(version: number, edits: TextEditSpec[]): Promise<void> {
    const doc = this.document;
    const length = doc.getText().length;
    const valid = version === doc.version && edits.every((e) => e.offset >= 0 && e.length >= 0 && e.offset + e.length <= length);
    if (valid) {
      const we = new vscode.WorkspaceEdit();
      for (const e of edits) {
        we.replace(doc.uri, new vscode.Range(doc.positionAt(e.offset), doc.positionAt(e.offset + e.length)), e.text);
      }
      try {
        if (await vscode.workspace.applyEdit(we)) {
          // onDidChangeTextDocument already sent textChanged
          this.post({ type: "editsResult", version, applied: true });
          return;
        }
      } catch (err) {
        this.hub.output.appendLine(`Studio: applyEdits failed: ${String(err)}`);
      }
    }
    // Stale version, bad offsets or a refused edit: tell the web UI the truth.
    this.sendText();
    this.post({ type: "editsResult", version, applied: false });
  }

  private async onRpc(msg: Extract<WebMessage, { type: "rpc" }>): Promise<void> {
    let params = msg.params;
    if (params === undefined || params === null) {
      params = {};
    }
    if (typeof params === "object" && !Array.isArray(params) && (params as Record<string, unknown>).uri === undefined) {
      params = { ...(params as Record<string, unknown>), uri: this.document.uri.toString() };
    }
    const cancel = new vscode.CancellationTokenSource();
    this.requests.set(msg.id, cancel);
    try {
      const result = await this.hub.request<unknown>(msg.method, params, cancel.token);
      this.post({ type: "rpcResult", id: msg.id, result: result ?? null });
    } catch (e) {
      const err = e as { code?: number; message?: string; data?: unknown };
      this.post({ type: "rpcResult", id: msg.id, error: { code: err.code ?? methodNotFound, message: err.message ?? String(e), data: err.data } });
    } finally {
      // A reloaded page counts its ids from 1 again: remove only our own entry.
      if (this.requests.get(msg.id) === cancel) {
        this.requests.delete(msg.id);
      }
      cancel.dispose();
    }
  }

  private async openFile(relative: string): Promise<void> {
    const target = path.resolve(folderOf(this.document.uri), relative);
    const uri = vscode.Uri.file(target);
    try {
      const stat = await vscode.workspace.fs.stat(uri);
      if (stat.type & vscode.FileType.Directory) {
        await vscode.commands.executeCommand("revealInExplorer", uri);
      } else if (isBinaryOutput(target)) {
        // An .msi, .exe or .cab cannot be shown in an editor: show it in the OS file manager instead.
        await vscode.commands.executeCommand("revealFileInOS", uri);
      } else {
        await vscode.commands.executeCommand("vscode.open", uri);
      }
    } catch {
      void vscode.window.showWarningMessage(`Installo: file not found: ${relative}`);
    }
  }

  private async pickFiles(msg: Extract<WebMessage, { type: "pickFiles" }>): Promise<void> {
    const base = folderOf(this.document.uri);
    const picked = await vscode.window.showOpenDialog({
      canSelectFiles: msg.kind === "file",
      canSelectFolders: msg.kind === "folder",
      canSelectMany: msg.multiple === true,
      defaultUri: vscode.Uri.file(base),
      openLabel: "Select",
      filters: msg.kind === "file" ? dialogFilters(msg.accept) : undefined,
    });
    const result = (picked ?? []).map((u) => path.relative(base, u.fsPath).split(path.sep).join("/") || ".");
    this.post({ type: "rpcResult", id: msg.id, result });
  }

  private async revealText(offset: number): Promise<void> {
    const pos = this.document.positionAt(Math.max(0, offset));
    const editor = await vscode.window.showTextDocument(this.document, { viewColumn: vscode.ViewColumn.Beside, preserveFocus: false });
    editor.selection = new vscode.Selection(pos, pos);
    editor.revealRange(new vscode.Range(pos, pos), vscode.TextEditorRevealType.InCenter);
  }

  dispose(): void {
    this.subs.forEach((s) => s.dispose());
  }
}

/** True for files that vscode.open cannot show as text (installers, programs, cabinets). */
export function isBinaryOutput(file: string): boolean {
  return /\.(msi|msp|mst|exe|cab|dll|msix|appx)$/i.test(file);
}
