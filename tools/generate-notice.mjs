// Writes NOTICE: the fixed part plus the production npm dependencies found in the package-lock.json files.
// Usage: node tools/generate-notice.mjs [--check]
import { readFileSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const root = join(dirname(fileURLToPath(import.meta.url)), "..");

const header = `Installo, Copyright 2026 Shirel Shitrit and contributors

This product includes software developed by third parties:
- YamlDotNet (MIT License), https://github.com/aaubry/YamlDotNet

The editor hosts also use these NuGet packages, under their own license terms:
- Microsoft.Web.WebView2 (desktop app and Visual Studio extension), https://www.nuget.org/packages/Microsoft.Web.WebView2
- Newtonsoft.Json (MIT License, Visual Studio extension), https://github.com/JamesNK/Newtonsoft.Json
`;

const sections = [
  ["Installo Studio web UI (also shipped inside the editor hosts)", "src/studio-web"],
  ["VS Code extension", "src/hosts/vscode"],
];

let text = header;
for (const [title, folder] of sections) {
  const lock = JSON.parse(readFileSync(join(root, folder, "package-lock.json"), "utf8"));
  const lines = new Set();
  for (const [path, info] of Object.entries(lock.packages)) {
    if (path === "" || info.dev || info.devOptional) continue;
    const name = info.name ?? path.slice(path.lastIndexOf("node_modules/") + "node_modules/".length);
    if (!info.license) throw new Error(`${folder}: ${name}@${info.version} has no license in package-lock.json`);
    lines.add(`- ${name} ${info.version} (${info.license}), https://www.npmjs.com/package/${name}`);
  }
  text += `\nnpm packages of the ${title}:\n${[...lines].sort().join("\n")}\n`;
}

const notice = join(root, "NOTICE");
if (process.argv.includes("--check")) {
  if (readFileSync(notice, "utf8").replaceAll("\r\n", "\n") !== text) {
    console.error("NOTICE is out of date. Run: node tools/generate-notice.mjs");
    process.exit(1);
  }
  console.log("NOTICE is up to date.");
} else {
  writeFileSync(notice, text);
}
