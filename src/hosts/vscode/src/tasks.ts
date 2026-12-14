import * as path from "node:path";
import * as vscode from "vscode";
import { ServerHub } from "./server";

interface InstalloTaskDefinition extends vscode.TaskDefinition {
  task: "build";
  project?: string;
  args?: string[];
}

const strong = (value: string): vscode.ShellQuotedString => ({ value, quoting: vscode.ShellQuoting.Strong });

/** Provides `installo` build tasks, so `tasks.json` and "Run Build Task" can build the MSI. */
export class InstalloTaskProvider implements vscode.TaskProvider {
  constructor(private readonly hub: ServerHub) {}

  async provideTasks(): Promise<vscode.Task[]> {
    const files = await vscode.workspace.findFiles("**/{installo.yaml,*.installo.yaml}", "**/node_modules/**", 20);
    const tasks: vscode.Task[] = [];
    for (const f of files) {
      const folder = vscode.workspace.getWorkspaceFolder(f);
      if (!folder) {
        continue;
      }
      const project = path.relative(folder.uri.fsPath, f.fsPath).split(path.sep).join("/");
      const task = this.create({ type: "installo", task: "build", project }, folder);
      if (task) {
        tasks.push(task);
      }
    }
    return tasks;
  }

  resolveTask(task: vscode.Task): vscode.Task | undefined {
    const def = task.definition as InstalloTaskDefinition;
    if (def.task !== "build") {
      return undefined;
    }
    const scope = task.scope;
    const folder = typeof scope === "object" ? scope : vscode.workspace.workspaceFolders?.[0];
    return folder ? this.create(def, folder) : undefined;
  }

  private create(def: InstalloTaskDefinition, folder: vscode.WorkspaceFolder): vscode.Task | undefined {
    const cmd = this.hub.resolve();
    if (!cmd) {
      void vscode.window.showErrorMessage("Installo: could not find the installo tool for the build task. See the 'installo.serverPath' setting.");
      return undefined;
    }
    const args = [...cmd.prefixArgs, "build", ...(def.project ? [def.project] : []), ...(def.args ?? []), "--no-color"];
    const exec = new vscode.ShellExecution(strong(cmd.command), args.map(strong), { cwd: folder.uri.fsPath });
    const label = def.project ? `build ${def.project}` : "build";
    const t = new vscode.Task(def, folder, label, "installo", exec, "$installo");
    t.group = vscode.TaskGroup.Build;
    return t;
  }
}
