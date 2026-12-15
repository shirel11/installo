// Generates src/i18n/en/diagnostics.ts from docs/diagnostics.md: one English meaning per code, the base of the Hebrew catalog.
// Run: node scripts/gen-diagnostics-en.mjs   (after docs/diagnostics.md gains a code, then add the Hebrew entry in src/i18n/he/diag/)
import { readFileSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const md = readFileSync(join(here, "..", "..", "..", "docs", "diagnostics.md"), "utf8");
const rows = new Map();
for (const line of md.split(/\r?\n/)) {
  const m = /^\|\s*(?:<a id="[^"]*"><\/a>)?`(INS\d{4})`\s*\|\s*([^|]*?)\s*\|\s*(.*?)\s*\|?\s*$/.exec(line);
  if (m) rows.set(m[1], m[3].replace(/\s*\|$/, ""));
}
const codes = [...rows.keys()].sort();
const body = codes.map((c) => `  ${c}: ${JSON.stringify(rows.get(c))},`).join("\n");
writeFileSync(
  join(here, "..", "src", "i18n", "en", "diagnostics.ts"),
  `// English meaning of every diagnostic code, generated from docs/diagnostics.md by scripts/gen-diagnostics-en.mjs. Do not edit by hand.\nexport const enDiagnostics: Record<string, string> = {\n${body}\n};\n`,
);
console.log(codes.length + " codes");
