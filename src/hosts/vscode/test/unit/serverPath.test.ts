import * as assert from "node:assert/strict";
import * as path from "node:path";
import { describe, it } from "node:test";
import { findOnPath, repoDllRelative, resolveServer } from "../../src/serverPath";

const files = (...list: string[]) => (f: string) => list.includes(f);
const base = { pathVar: "", platform: "win32", searchRoots: [] as string[] };

describe("resolveServer", () => {
  it("prefers the setting over PATH and the repository", () => {
    const setting = path.join("C:", "tools", "installo.exe");
    const r = resolveServer({ ...base, setting, pathVar: "C:\\bin", exists: files(setting, path.join("C:\\bin", "installo.exe")) });
    assert.deepEqual(r, { command: setting, prefixArgs: [], source: "setting" });
  });

  it("runs a dll setting through dotnet", () => {
    const r = resolveServer({ ...base, setting: "C:\\x\\installo.dll", exists: files("C:\\x\\installo.dll") });
    assert.deepEqual(r, { command: "dotnet", prefixArgs: ["C:\\x\\installo.dll"], source: "setting" });
  });

  it("does not fall back silently when the setting points to a missing file", () => {
    const r = resolveServer({ ...base, setting: "C:\\missing\\installo.exe", pathVar: "C:\\bin", exists: files(path.join("C:\\bin", "installo.exe")) });
    assert.equal(r, undefined);
  });

  it("finds installo.exe on PATH", () => {
    const exe = path.join("C:\\bin", "installo.exe");
    const r = resolveServer({ ...base, setting: "", pathVar: "C:\\other;C:\\bin", exists: files(exe) });
    assert.deepEqual(r, { command: exe, prefixArgs: [], source: "path" });
  });

  it("uses the extensionless name on non-Windows platforms", () => {
    const exe = path.join("/usr/bin", "installo");
    assert.equal(findOnPath({ pathVar: "/opt:/usr/bin", platform: "linux", exists: files(exe) }), exe);
  });

  it("falls back to the repository Debug build, searching upward from the workspace", () => {
    const repo = path.resolve("repo-root");
    const dll = path.join(repo, repoDllRelative);
    const r = resolveServer({ ...base, setting: "  ", searchRoots: [path.join(repo, "src", "hosts", "vscode", "test")], exists: files(dll) });
    assert.deepEqual(r, { command: "dotnet", prefixArgs: [dll], source: "repo" });
  });

  it("returns undefined when nothing is found", () => {
    assert.equal(resolveServer({ ...base, setting: "", searchRoots: [path.resolve("x")], exists: () => false }), undefined);
  });
});
