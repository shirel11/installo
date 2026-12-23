import * as path from "node:path";
import * as vscode from "vscode";
import { ProgressParams, ServerHub } from "./server";
import { StudioEditorProvider } from "./studioEditor";
import { renderTemplate } from "./template";
import { randomUUID } from "node:crypto";
import * as fsp from "node:fs/promises";

/** Diagnostic object of the `installo/*` methods (PROTOCOL.md). */
interface InstalloDiagnostic {
  code: string;
  severity: "error" | "warning" | "info";
  message: string;
  file?: string;
  line?: number;
  column?: number;
  range?: { start: { line: number; character: number }; end: { line: number; character: number } };
  href?: string;
}

interface BuildResult { success: boolean; msiPath?: string; diagnostics: InstalloDiagnostic[] }
interface ValidateResult { success: boolean; diagnostics: InstalloDiagnostic[] }
interface DiffResult { success: boolean; diagnostics: InstalloDiagnostic[]; report?: string }
interface TestResult {
  started: boolean;
  success: boolean;
  logsFolder?: string;
  steps?: { name: string; exitCode: number; succeeded: boolean }[];
  leftovers?: unknown[];
  error?: string;
  diagnostics: InstalloDiagnostic[];
}
interface PreviewResult { mimeType: string; png: string; width: number; height: number }

const previewPages = ["welcome", "license", "folder", "ready", "maint", "progress", "ok", "fail", "cancel"];

/** True for `installo.yaml` and `*.installo.yaml`. */
export const isInstalloFile = (p: string): boolean => {
  const b = path.basename(p).toLowerCase();
  return b === "installo.yaml" || b.endsWith(".installo.yaml");
};

/** Registers the Installo commands. */
export function registerCommands(context: vscode.ExtensionContext, hub: ServerHub, studio: StudioEditorProvider): void {
  const problems = vscode.languages.createDiagnosticCollection("installo-results");
  const lastMsi = new Map<string, string>();
  context.subscriptions.push(problems);

  const reg = (id: string, fn: (...args: any[]) => unknown): void => {
    context.subscriptions.push(vscode.commands.registerCommand(id, fn));
  };

  /** Finds the project the user means: argument, Studio editor, active text editor, or a pick. */
  async function pickProject(arg?: unknown): Promise<vscode.Uri | undefined> {
    if (arg instanceof vscode.Uri && isInstalloFile(arg.fsPath)) {
      return arg;
    }
    if (studio.activeDocument) {
      return studio.activeDocument.uri;
    }
    const active = vscode.window.activeTextEditor?.document.uri;
    if (active && isInstalloFile(active.fsPath)) {
      return active;
    }
    const files = await vscode.workspace.findFiles("**/{installo.yaml,*.installo.yaml}", "**/node_modules/**", 50);
    if (files.length === 0) {
      void vscode.window.showErrorMessage("Installo: no installo.yaml found in the workspace.");
      return undefined;
    }
    if (files.length === 1) {
      return files[0];
    }
    const picked = await vscode.window.showQuickPick(
      files.map((f) => ({ label: vscode.workspace.asRelativePath(f), uri: f })),
      { placeHolder: "Select the Installo project" },
    );
    return picked?.uri;
  }

  /** Runs a server request in a cancellable notification, showing `installo/progress` steps. */
  function withServerProgress<T>(title: string, operation: string, run: (token: vscode.CancellationToken) => Promise<T>): Thenable<T> {
    return vscode.window.withProgress({ location: vscode.ProgressLocation.Notification, title, cancellable: true }, async (progress, token) => {
      const sub = hub.onProgress((p: ProgressParams) => {
        if (p.operation === operation) {
          progress.report({ message: `${p.step}/${p.total} ${p.message}`, increment: 100 / Math.max(1, p.total) });
        }
      });
      try {
        return await run(token);
      } finally {
        sub.dispose();
      }
    });
  }

  /** Publishes the diagnostics of a result to the Problems panel. `fallback` receives diagnostics without a file. */
  function showProblems(diags: InstalloDiagnostic[], fallback: vscode.Uri): void {
    problems.clear();
    const byFile = new Map<string, { uri: vscode.Uri; list: vscode.Diagnostic[] }>();
    for (const d of diags) {
      const uri = d.file ? vscode.Uri.file(d.file) : fallback;
      const range = d.range
        ? new vscode.Range(d.range.start.line, d.range.start.character, d.range.end.line, d.range.end.character)
        : d.line
          ? new vscode.Range(d.line - 1, Math.max(0, (d.column ?? 1) - 1), d.line - 1, Math.max(0, (d.column ?? 1) - 1) + 1)
          : new vscode.Range(0, 0, 0, 0);
      const severity =
        d.severity === "error" ? vscode.DiagnosticSeverity.Error : d.severity === "warning" ? vscode.DiagnosticSeverity.Warning : vscode.DiagnosticSeverity.Information;
      const vd = new vscode.Diagnostic(range, d.message, severity);
      vd.source = "installo";
      vd.code = d.href ? { value: d.code, target: vscode.Uri.parse(d.href) } : d.code;
      const key = uri.toString();
      const entry = byFile.get(key) ?? { uri, list: [] };
      entry.list.push(vd);
      byFile.set(key, entry);
    }
    for (const { uri, list } of byFile.values()) {
      problems.set(uri, list);
    }
  }

  const errorMessage = (e: unknown): string => (e as { message?: string }).message ?? String(e);
  const isCancelled = (e: unknown): boolean => (e as { code?: number }).code === -32800;

  async function showProblemsAction(): Promise<void> {
    await vscode.commands.executeCommand("workbench.actions.view.problems");
  }

  reg("installo.build", async (arg?: unknown) => {
    const project = await pickProject(arg);
    if (!project) {
      return;
    }
    try {
      const r = await withServerProgress("Installo: building", "build", (t) => hub.request<BuildResult>("installo/build", { uri: project.toString() }, t));
      showProblems(r.diagnostics, project);
      if (r.success && r.msiPath) {
        lastMsi.set(project.toString(), r.msiPath);
        const c = await vscode.window.showInformationMessage(`Installo: built ${path.basename(r.msiPath)}`, "Reveal in Explorer");
        if (c) {
          await vscode.commands.executeCommand("revealFileInOS", vscode.Uri.file(r.msiPath));
        }
      } else {
        const errors = r.diagnostics.filter((d) => d.severity === "error").length;
        const c = await vscode.window.showErrorMessage(`Installo: build failed (${errors} error${errors === 1 ? "" : "s"}).`, "Show Problems");
        if (c) {
          await showProblemsAction();
        }
      }
    } catch (e) {
      if (!isCancelled(e)) {
        void vscode.window.showErrorMessage(`Installo: build failed. ${errorMessage(e)}`);
      }
    }
  });

  async function pickMsi(title: string, defaultUri?: vscode.Uri): Promise<string | undefined> {
    const r = await vscode.window.showOpenDialog({ canSelectMany: false, filters: { "MSI packages": ["msi"] }, title, defaultUri });
    return r?.[0]?.fsPath;
  }

  reg("installo.validate", async (arg?: unknown) => {
    const defaultUri = lastMsiFor(arg);
    const msi = await pickMsi("Select the MSI to validate", defaultUri);
    if (!msi) {
      return;
    }
    try {
      const r = await withServerProgress("Installo: validating", "validate", (t) => hub.request<ValidateResult>("installo/validate", { msi }, t));
      showProblems(r.diagnostics, vscode.Uri.file(msi));
      if (r.success) {
        void vscode.window.showInformationMessage(`Installo: ${path.basename(msi)} passed validation (${r.diagnostics.length} finding(s)).`);
      } else {
        const c = await vscode.window.showErrorMessage("Installo: validation found errors.", "Show Problems");
        if (c) {
          await showProblemsAction();
        }
      }
    } catch (e) {
      void vscode.window.showErrorMessage(`Installo: validation failed. ${errorMessage(e)}`);
    }
  });

  function lastMsiFor(arg?: unknown): vscode.Uri | undefined {
    const key = arg instanceof vscode.Uri ? arg.toString() : studio.activeDocument?.uri.toString() ?? vscode.window.activeTextEditor?.document.uri.toString();
    const msi = key ? lastMsi.get(key) : undefined;
    return msi ? vscode.Uri.file(msi) : undefined;
  }

  reg("installo.diff", async (arg?: unknown) => {
    const previous = await pickMsi("Select the baseline (previous) MSI");
    if (!previous) {
      return;
    }
    const current = lastMsiFor(arg)?.fsPath ?? (await pickMsi("Select the new MSI", undefined));
    if (!current) {
      return;
    }
    try {
      const r = await withServerProgress("Installo: comparing", "diff", (t) => hub.request<DiffResult>("installo/diff", { previous, current }, t));
      showProblems(r.diagnostics, vscode.Uri.file(current));
      if (r.report) {
        const doc = await vscode.workspace.openTextDocument({ language: "markdown", content: r.report });
        await vscode.window.showTextDocument(doc, { preview: true });
      }
      if (!r.success) {
        void vscode.window.showWarningMessage("Installo: the upgrade report has errors. See the Problems panel.");
      }
    } catch (e) {
      void vscode.window.showErrorMessage(`Installo: diff failed. ${errorMessage(e)}`);
    }
  });

  reg("installo.test", async (arg?: unknown) => {
    const project = await pickProject(arg);
    if (!project) {
      return;
    }
    const ok = await vscode.window.showWarningMessage(
      "Test in Windows Sandbox?",
      {
        modal: true,
        detail:
          "Installo opens Windows Sandbox, a disposable Windows desktop, and runs install, repair and uninstall of the built MSI inside it. " +
          "Nothing is installed on this computer. Windows Sandbox must be enabled (Windows Pro or Enterprise) and can take several minutes.",
      },
      "Run test",
    );
    if (ok !== "Run test") {
      return;
    }
    try {
      const r = await withServerProgress("Installo: testing in Sandbox", "test", (t) => hub.request<TestResult>("installo/test", { uri: project.toString() }, t));
      showProblems(r.diagnostics, project);
      const logs = r.logsFolder;
      const act = logs ? ["Open logs folder"] : [];
      if (r.success) {
        const c = await vscode.window.showInformationMessage("Installo: install, repair and uninstall passed in Sandbox.", ...act);
        if (c && logs) {
          await vscode.commands.executeCommand("revealFileInOS", vscode.Uri.file(logs));
        }
      } else {
        const c = await vscode.window.showErrorMessage(`Installo: Sandbox test failed. ${r.error ?? ""}`.trim(), "Show Problems", ...act);
        if (c === "Show Problems") {
          await showProblemsAction();
        } else if (c && logs) {
          await vscode.commands.executeCommand("revealFileInOS", vscode.Uri.file(logs));
        }
      }
    } catch (e) {
      if (!isCancelled(e)) {
        void vscode.window.showErrorMessage(`Installo: Sandbox test could not run. ${errorMessage(e)}`);
      }
    }
  });

  reg("installo.preview", async () => {
    const page = await vscode.window.showQuickPick(previewPages, { placeHolder: "Installer page to preview" });
    if (!page) {
      return;
    }
    const lang = vscode.env.language.toLowerCase().startsWith("he") ? "he" : "en";
    const dark = vscode.window.activeColorTheme.kind !== vscode.ColorThemeKind.Light && vscode.window.activeColorTheme.kind !== vscode.ColorThemeKind.HighContrastLight;
    try {
      const r = await hub.request<PreviewResult>("installo/preview", { page, lang, dark });
      const panel = vscode.window.createWebviewPanel("installo.preview", `Installo preview: ${page}`, vscode.ViewColumn.Beside, { enableScripts: false });
      panel.webview.html =
        `<!DOCTYPE html><html><head><meta charset="utf-8"><meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; style-src 'unsafe-inline';">` +
        `<style>body{margin:0;padding:1rem;background:var(--vscode-editor-background)}img{max-width:100%;border:1px solid var(--vscode-panel-border)}</style></head>` +
        `<body><img alt="Installer page ${page}" width="${r.width}" height="${r.height}" src="data:${r.mimeType};base64,${r.png}"></body></html>`;
    } catch (e) {
      void vscode.window.showErrorMessage(`Installo: preview failed. ${errorMessage(e)}`);
    }
  });

  reg("installo.newProject", async () => {
    const folder = await pickFolder();
    if (!folder) {
      return;
    }
    const name = await vscode.window.showInputBox({ prompt: "Product name", value: path.basename(folder.fsPath), validateInput: (v) => (v.trim() ? undefined : "Enter a name") });
    if (!name) {
      return;
    }
    const manufacturer = await vscode.window.showInputBox({ prompt: "Manufacturer", validateInput: (v) => (v.trim() ? undefined : "Enter a manufacturer") });
    if (!manufacturer) {
      return;
    }
    const target = vscode.Uri.joinPath(folder, "installo.yaml");
    const exists = await fsp.access(target.fsPath).then(() => true, () => false);
    if (exists) {
      const c = await vscode.window.showWarningMessage("installo.yaml already exists in this folder. Overwrite it?", { modal: true }, "Overwrite");
      if (c !== "Overwrite") {
        return;
      }
    }
    await vscode.workspace.fs.writeFile(target, Buffer.from(renderTemplate(name.trim(), manufacturer.trim(), randomUUID().toUpperCase()), "utf8"));
    await vscode.commands.executeCommand("vscode.open", target);
  });

  async function pickFolder(): Promise<vscode.Uri | undefined> {
    const folders = vscode.workspace.workspaceFolders;
    if (folders?.length === 1) {
      return folders[0].uri;
    }
    const r = await vscode.window.showOpenDialog({ canSelectFiles: false, canSelectFolders: true, canSelectMany: false, openLabel: "Create project here" });
    return r?.[0];
  }

  reg("installo.restartServer", async () => {
    await hub.restart();
    void vscode.window.showInformationMessage(hub.running ? "Installo: language server restarted." : "Installo: the language server is not running.");
  });
  // Ctrl+S in the Studio editor: a plain save would miss the last keystrokes, which the page writes after a short pause.
  reg("installo.save", async () => {
    await studio.flushActive();
    await vscode.commands.executeCommand("workbench.action.files.save");
  });

  reg("installo.showOutput", () => hub.output.show());

  reg("installo.openStudio", async (arg?: unknown) => {
    const uri = arg instanceof vscode.Uri ? arg : vscode.window.activeTextEditor?.document.uri ?? (await pickProject());
    if (uri) {
      await vscode.commands.executeCommand("vscode.openWith", uri, StudioEditorProvider.viewType);
    }
  });
  reg("installo.openAsText", async (arg?: unknown) => {
    const uri = arg instanceof vscode.Uri ? arg : studio.activeDocument?.uri;
    if (uri) {
      await vscode.commands.executeCommand("vscode.openWith", uri, "default");
    }
  });
}
