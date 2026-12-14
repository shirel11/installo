import * as esbuild from "esbuild";
import { globSync } from "node:fs";

const production = process.argv.includes("--production");
const watch = process.argv.includes("--watch");

const common = { bundle: true, platform: "node", target: "node20", format: "cjs", sourcemap: !production, minify: production, logLevel: "info" };

const configs = [
  { ...common, entryPoints: ["src/extension.ts"], outfile: "dist/extension.js", external: ["vscode"] },
];

// Tests are compiled next to each other under out/test (never packaged).
if (!production) {
  const tests = globSync("test/**/*.ts");
  configs.push({ ...common, entryPoints: tests, outdir: "out", outbase: ".", external: ["vscode", "mocha"], bundle: true, minify: false });
}

for (const c of configs) {
  if (watch) {
    await (await esbuild.context(c)).watch();
  } else {
    await esbuild.build(c);
  }
}
