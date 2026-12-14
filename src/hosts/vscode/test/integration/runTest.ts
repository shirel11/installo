import { execFileSync } from "node:child_process";
import * as path from "node:path";
import { runTests } from "@vscode/test-electron";

/**
 * VS Code's launcher splits the path arguments at spaces on Windows (this repository can live in a path
 * such as "Open MSI"). The 8.3 short name has no spaces, so use it when the path contains one.
 */
function noSpaces(p: string, isDir = false): string {
  if (process.platform !== "win32" || !p.includes(" ")) {
    return p;
  }
  try {
    const dir = (isDir ? p : path.dirname(p)).replace(/'/g, "''");
    const short = execFileSync(
      "powershell.exe",
      ["-NoProfile", "-NonInteractive", "-Command", `(New-Object -ComObject Scripting.FileSystemObject).GetFolder('${dir}').ShortPath`],
      { encoding: "utf8" },
    ).trim();
    return short ? (isDir ? short : path.join(short, path.basename(p))) : p;
  } catch {
    return p;
  }
}

async function main(): Promise<void> {
  const root = path.resolve(__dirname, "..", "..", "..");
  const workspace = path.join(root, "test", "fixtures", "workspace");
  try {
    await runTests({
      extensionDevelopmentPath: noSpaces(root, true),
      extensionTestsPath: noSpaces(path.join(__dirname, "suite", "index")),
      launchArgs: [noSpaces(workspace, true), "--disable-extensions", "--disable-workspace-trust"],
    });
  } catch (e) {
    console.error("Integration tests failed", e);
    process.exit(1);
  }
}

void main();
