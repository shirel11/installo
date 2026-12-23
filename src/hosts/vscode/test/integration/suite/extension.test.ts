import * as assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import * as fs from "node:fs";
import * as path from "node:path";
import * as vscode from "vscode";
import type { ExtensionApi } from "../../../src/extension";
import type { HostMessage } from "../../../src/studioEditor";
import { repoDllRelative } from "../../../src/serverPath";

// out/test/integration/suite -> package root is four levels up; the repository root three more.
const packageRoot = path.resolve(__dirname, "..", "..", "..", "..");
const repoRoot = path.resolve(packageRoot, "..", "..", "..");
const fixture = path.join(packageRoot, "test", "fixtures", "workspace", "installo.yaml");

let api: ExtensionApi;
let serverAvailable = false;

const sleep = (ms: number) => new Promise((r) => setTimeout(r, ms));

async function waitFor<T>(what: string, probe: () => T | undefined, timeoutMs = 30_000): Promise<T> {
  const end = Date.now() + timeoutMs;
  for (;;) {
    const v = probe();
    if (v !== undefined) {
      return v;
    }
    if (Date.now() > end) {
      throw new Error(`Timed out waiting for ${what}`);
    }
    await sleep(100);
  }
}

suite("Installo extension", function () {
  suiteSetup(async function () {
    this.timeout(400_000);
    const ext = vscode.extensions.getExtension("installo.installo-vscode");
    assert.ok(ext, "extension is installed in the test host");
    try {
      execFileSync("dotnet", ["--version"], { stdio: "ignore" });
      const dll = path.join(repoRoot, repoDllRelative);
      if (!fs.existsSync(dll)) {
        execFileSync("dotnet", ["build", path.join(repoRoot, "src", "Installo.Cli"), "-v", "q"], { stdio: "inherit" });
      }
      serverAvailable = fs.existsSync(dll);
    } catch {
      console.log("SKIP: dotnet is not available, server-backed tests are skipped.");
    }
    api = (await ext.activate()) as ExtensionApi;
  });

  test("activates and exposes the Installo commands", async () => {
    const cmds = await vscode.commands.getCommands(true);
    for (const c of ["installo.build", "installo.validate", "installo.diff", "installo.test", "installo.preview", "installo.newProject", "installo.restartServer"]) {
      assert.ok(cmds.includes(c), `${c} is registered`);
    }
  });

  test("finds the server in the repository build and delivers diagnostics", async function () {
    if (!serverAvailable) {
      return this.skip();
    }
    const doc = await vscode.workspace.openTextDocument(fixture);
    await vscode.window.showTextDocument(doc);
    const found = api.hub.resolve();
    assert.ok(found, "server resolved");
    const diag = await waitFor("INS1009 diagnostic", () => vscode.languages.getDiagnostics(doc.uri).find((d) => String(typeof d.code === "object" ? d.code.value : d.code) === "INS1009"));
    assert.equal(diag.source, "installo");
    assert.equal(diag.range.start.line, 4);
    assert.ok(api.hub.running, "client is running");
  });

  test("custom editor opens, receives init, and applyEdits is one undo step", async function () {
    const doc = await vscode.workspace.openTextDocument(fixture);
    const original = doc.getText();
    const sent: HostMessage[] = [];
    const sub = api.studio.onDidSend((m) => sent.push(m));
    try {
      await vscode.commands.executeCommand("vscode.openWith", doc.uri, "installo.studio", vscode.ViewColumn.One);
      const init = await waitFor("init message", () => sent.find((m) => m.message.type === "init"));
      assert.equal(init.message.text, original);
      assert.equal(init.message.version, doc.version);
      assert.equal(init.message.uri, doc.uri.toString());
      assert.equal(init.message.locale, "en");
      const theme = init.message.theme as { kind: string; vars: Record<string, string> };
      assert.ok(["light", "dark", "highContrast"].includes(theme.kind));
      assert.ok(theme.vars["--installo-bg"]);

      // Put a text editor beside it so the standard undo command can be exercised.
      const editor = await vscode.window.showTextDocument(doc, { viewColumn: vscode.ViewColumn.Two });
      sent.length = 0;
      const nameOffset = original.indexOf("Fixture App");
      const mfrOffset = original.indexOf("Fixture Ltd");
      await api.studio.simulateWebMessage(doc.uri.toString(), {
        type: "applyEdits",
        version: doc.version,
        edits: [
          { offset: nameOffset, length: "Fixture App".length, text: "Renamed" },
          { offset: mfrOffset, length: "Fixture Ltd".length, text: "Other Ltd" },
        ],
      });
      assert.ok(doc.getText().includes("name: Renamed") && doc.getText().includes("manufacturer: Other Ltd"));
      await waitFor("textChanged after edit", () => sent.find((m) => m.message.type === "textChanged"));
      const accepted = await waitFor("editsResult after edit", () => sent.find((m) => m.message.type === "editsResult"));
      assert.deepEqual(accepted.message, { type: "editsResult", version: doc.version - 1, applied: true });

      // Stale version is ignored and answered with the current text.
      sent.length = 0;
      await api.studio.simulateWebMessage(doc.uri.toString(), { type: "applyEdits", version: doc.version - 1, edits: [{ offset: 0, length: 0, text: "XX" }] });
      assert.ok(!doc.getText().startsWith("XX"), "stale edit not applied");
      const reply = await waitFor("textChanged for stale edit", () => sent.find((m) => m.message.type === "textChanged"));
      assert.equal(reply.message.text, doc.getText());
      const refused = await waitFor("editsResult for stale edit", () => sent.find((m) => m.message.type === "editsResult"));
      assert.deepEqual(refused.message, { type: "editsResult", version: doc.version - 1, applied: false });

      await vscode.window.showTextDocument(editor.document, { viewColumn: vscode.ViewColumn.Two });
      await vscode.commands.executeCommand("undo");
      assert.equal(doc.getText(), original, "one undo reverts both edits");
    } finally {
      sub.dispose();
      await vscode.commands.executeCommand("workbench.action.closeAllEditors");
    }
  });

  test("rpc is forwarded to the real server", async function () {
    if (!serverAvailable) {
      return this.skip();
    }
    const doc = await vscode.workspace.openTextDocument(fixture);
    const sent: HostMessage[] = [];
    const sub = api.studio.onDidSend((m) => sent.push(m));
    try {
      await vscode.commands.executeCommand("vscode.openWith", doc.uri, "installo.studio");
      await waitFor("init", () => sent.find((m) => m.message.type === "init"));
      await api.studio.simulateWebMessage(doc.uri.toString(), { type: "rpc", id: 7, method: "installo/model", params: {} });
      const r = await waitFor("rpcResult", () => sent.find((m) => m.message.type === "rpcResult" && m.message.id === 7));
      const result = r.message.result as { ok: boolean; diagnostics: { code: string }[] };
      assert.equal(result.ok, false);
      assert.ok(result.diagnostics.some((d) => d.code === "INS1009"));
    } finally {
      sub.dispose();
      await vscode.commands.executeCommand("workbench.action.closeAllEditors");
    }
  });
});
