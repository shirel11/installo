import * as fs from "node:fs";
import * as path from "node:path";
import * as vscode from "vscode";
import { LanguageClient, ResponseError, State, type Diagnostic as LspDiagnostic, type ServerOptions } from "vscode-languageclient/node";
import { methodNotFound, serverProtocolVersion } from "./protocol";
import { developerVariable, repoSearchRoots, resolveServer, type ServerCommand } from "./serverPath";

/** Payload of the `installo/progress` notification. */
export interface ProgressParams {
  requestId?: number;
  operation: string;
  step: number;
  total: number;
  message: string;
}

/** Diagnostics of one document in LSP shape, as the web UI expects them. */
export interface PublishedDiagnostics {
  uri: string;
  diagnostics: LspDiagnostic[];
}

const installUrl = "https://github.com/shirel11/installo/blob/main/docs/getting-started.md";

/** Owns the shared language client (one `installo serve` process for the whole window). */
export class ServerHub implements vscode.Disposable {
  /** Output channel with the server stderr and the host log. */
  readonly output = vscode.window.createOutputChannel("Installo", { log: true });
  private client: LanguageClient | undefined;
  private starting: Promise<LanguageClient | undefined> | undefined;
  private readonly progressEmitter = new vscode.EventEmitter<ProgressParams>();
  private readonly diagnosticsEmitter = new vscode.EventEmitter<PublishedDiagnostics>();
  private readonly lastDiagnostics = new Map<string, LspDiagnostic[]>();

  /** Fires for every `installo/progress` notification. */
  readonly onProgress = this.progressEmitter.event;
  /** Fires for every `textDocument/publishDiagnostics` notification. */
  readonly onDiagnostics = this.diagnosticsEmitter.event;

  constructor(private readonly extensionPath: string) {}

  /** The running client, if any. */
  get running(): LanguageClient | undefined {
    return this.client?.state === State.Running ? this.client : undefined;
  }

  /** The last diagnostics published for a document URI. */
  diagnosticsFor(uri: string): LspDiagnostic[] {
    return this.lastDiagnostics.get(uri) ?? [];
  }

  /** Resolves the server command from the setting, PATH or a repository build (above the workspace only with INSTALLO_DEV_SERVER=1). */
  resolve(): ServerCommand | undefined {
    const setting = vscode.workspace.getConfiguration("installo").get<string>("serverPath", "");
    const roots = repoSearchRoots(this.extensionPath, (vscode.workspace.workspaceFolders ?? []).map((f) => f.uri.fsPath), process.env[developerVariable]);
    return resolveServer({
      setting,
      pathVar: process.env.PATH ?? process.env.Path ?? "",
      platform: process.platform,
      searchRoots: roots,
      exists: (f) => fs.existsSync(f),
    });
  }

  /** Starts the client once (later calls share the same start). Returns undefined when the server cannot start. */
  ensureStarted(): Promise<LanguageClient | undefined> {
    this.starting ??= this.start();
    return this.starting;
  }

  /** Stops the server and starts it again. */
  async restart(): Promise<void> {
    await this.stop();
    this.starting = undefined;
    await this.ensureStarted();
  }

  /** Sends a request. Rejects with a `ResponseError` (-32601 when there is no server). */
  async request<T>(method: string, params: unknown, token?: vscode.CancellationToken): Promise<T> {
    const client = await this.ensureStarted();
    if (!client || client.state !== State.Running) {
      throw new ResponseError(methodNotFound, "The Installo language server is not running.");
    }
    return token ? client.sendRequest<T>(method, params, token) : client.sendRequest<T>(method, params);
  }

  private async start(): Promise<LanguageClient | undefined> {
    const cmd = this.resolve();
    if (!cmd) {
      void this.reportNotFound();
      return undefined;
    }
    const args = [...cmd.prefixArgs, "serve", "--stdio"];
    this.output.appendLine(`Starting: ${cmd.command} ${args.join(" ")} (${cmd.source})`);
    const serverOptions: ServerOptions = { command: cmd.command, args };
    const client = new LanguageClient(
      "installo",
      "Installo",
      serverOptions,
      {
        documentSelector: [
          { scheme: "file", pattern: "**/installo.yaml" },
          { scheme: "file", pattern: "**/*.installo.yaml" },
        ],
        outputChannel: this.output,
        initializationOptions: { protocolVersion: serverProtocolVersion },
        middleware: {
          handleDiagnostics: (uri, diagnostics, next) => {
            const converted = diagnostics.map((d) => client.code2ProtocolConverter.asDiagnostic(d));
            this.lastDiagnostics.set(uri.toString(), converted);
            this.diagnosticsEmitter.fire({ uri: uri.toString(), diagnostics: converted });
            next(uri, diagnostics);
          },
        },
      },
    );
    client.onNotification("installo/progress", (p: ProgressParams) => this.progressEmitter.fire(p));
    try {
      await client.start();
    } catch (e) {
      this.output.appendLine(`Server failed to start: ${String(e)}`);
      void vscode.window.showErrorMessage(`Installo: the language server failed to start. ${String(e)}`, "Show output").then((c) => {
        if (c) {
          this.output.show();
        }
      });
      this.starting = undefined;
      return undefined;
    }
    this.client = client;
    this.checkVersion(client);
    return client;
  }

  private checkVersion(client: LanguageClient): void {
    const info = client.initializeResult as { installo?: { protocolVersion?: string } } | undefined;
    const server = info?.installo?.protocolVersion;
    this.output.appendLine(`Server protocol version: ${server ?? "unknown"} (client ${serverProtocolVersion})`);
    if (server && server.split(".")[0] !== serverProtocolVersion.split(".")[0]) {
      void vscode.window.showWarningMessage(
        `Installo: server protocol ${server} differs from the extension's ${serverProtocolVersion}. Update the extension or the installo tool.`,
      );
    }
  }

  private async reportNotFound(): Promise<void> {
    const setting = vscode.workspace.getConfiguration("installo").get<string>("serverPath", "");
    const why = setting.trim()
      ? `The file in the "installo.serverPath" setting does not exist: ${setting}`
      : "Could not find the `installo` tool on PATH.";
    this.output.appendLine(why);
    this.starting = undefined;
    const choice = await vscode.window.showErrorMessage(
      `Installo: ${why} Diagnostics, hover and completion are off until it is installed.`,
      "How to install",
      "Open settings",
    );
    if (choice === "How to install") {
      await vscode.env.openExternal(vscode.Uri.parse(installUrl));
    } else if (choice === "Open settings") {
      await vscode.commands.executeCommand("workbench.action.openSettings", "installo.serverPath");
    }
  }

  private async stop(): Promise<void> {
    const c = this.client;
    this.client = undefined;
    if (c) {
      try {
        await c.stop();
      } catch {
        // the process may already be gone
      }
    }
    this.lastDiagnostics.clear();
  }

  dispose(): void {
    void this.stop();
    this.output.dispose();
    this.progressEmitter.dispose();
    this.diagnosticsEmitter.dispose();
  }
}

/** Path of the folder that holds a document. */
export const folderOf = (uri: vscode.Uri): string => path.dirname(uri.fsPath);
