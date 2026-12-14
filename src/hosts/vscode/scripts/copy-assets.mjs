// Copies the studio-web build and the JSON schema into generated/ so they ship inside the extension.
import { cpSync, existsSync, mkdirSync, rmSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const root = resolve(dirname(fileURLToPath(import.meta.url)), "..");
const repo = resolve(root, "..", "..", "..");
const out = join(root, "generated");

rmSync(out, { recursive: true, force: true });
mkdirSync(join(out, "schema"), { recursive: true });

const schema = join(repo, "schema", "installo.schema.json");
if (existsSync(schema)) {
  cpSync(schema, join(out, "schema", "installo.schema.json"));
}

const web = join(repo, "src", "studio-web", "dist");
if (existsSync(join(web, "index.html"))) {
  cpSync(web, join(out, "studio"), { recursive: true });
  console.log("copy-assets: studio-web bundle copied");
} else {
  mkdirSync(join(out, "studio"), { recursive: true });
  console.log("copy-assets: src/studio-web/dist not found, the extension will show a placeholder page");
}
