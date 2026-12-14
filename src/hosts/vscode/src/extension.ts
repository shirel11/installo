import * as vscode from "vscode";
import { isInstalloFile, registerCommands } from "./commands";
import { ServerHub } from "./server";
import { StudioEditorProvider } from "./studioEditor";
import { InstalloTaskProvider } from "./tasks";

/** Test hooks returned from `activate`. Not a public API. */
export interface ExtensionApi {
  hub: ServerHub;
  studio: StudioEditorProvider;
}

/** Extension entry point. */
export async function activate(context: vscode.ExtensionContext): Promise<ExtensionApi> {
  const hub = new ServerHub(context.extensionPath);
  const studio = new StudioEditorProvider(context, hub);
  context.subscriptions.push(
    hub,
    vscode.window.registerCustomEditorProvider(StudioEditorProvider.viewType, studio, {
      webviewOptions: { retainContextWhenHidden: true },
      supportsMultipleEditorsPerDocument: false,
    }),
    vscode.tasks.registerTaskProvider("installo", new InstalloTaskProvider(hub)),
    vscode.workspace.onDidOpenTextDocument((d) => {
      if (isInstalloFile(d.uri.fsPath)) {
        void hub.ensureStarted();
      }
    }),
    vscode.workspace.onDidChangeConfiguration((e) => {
      if (e.affectsConfiguration("installo.serverPath")) {
        void hub.restart();
      }
    }),
  );
  registerCommands(context, hub, studio);

  const hasOpen = vscode.workspace.textDocuments.some((d) => isInstalloFile(d.uri.fsPath));
  if (hasOpen) {
    void hub.ensureStarted();
  } else {
    void vscode.workspace.findFiles("**/{installo.yaml,*.installo.yaml}", "**/node_modules/**", 1).then((f) => {
      if (f.length > 0) {
        void hub.ensureStarted();
      }
    });
  }
  return { hub, studio };
}

/** Called by VS Code on shutdown; subscriptions are disposed automatically. */
export function deactivate(): void {}
