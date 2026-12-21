import { readdirSync, readFileSync, statSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";
import { en, enParts } from "../../src/i18n/en";
import { he, heParts } from "../../src/i18n/he";

const root = join(dirname(fileURLToPath(import.meta.url)), "..", "..");
const EM = String.fromCharCode(0x2014);

function walk(dir: string, out: string[] = []): string[] {
  for (const f of readdirSync(dir)) {
    if (f === "node_modules" || f === "dist" || f === "package-lock.json") continue;
    const p = join(dir, f);
    if (statSync(p).isDirectory()) walk(p, out);
    else if (/\.(ts|tsx|css|html|json|md|yaml|mjs)$/.test(f)) out.push(p);
  }
  return out;
}

describe("strings", () => {
  it("English and Hebrew have exactly the same keys", () => {
    expect(Object.keys(he).sort()).toEqual(Object.keys(en).sort());
  });
  it("no key is defined in two files of the same language", () => {
    for (const parts of [enParts as readonly object[], heParts as readonly object[]]) {
      const all = parts.flatMap((p) => Object.keys(p));
      expect(all.filter((k, i) => all.indexOf(k) !== i)).toEqual([]);
    }
  });
  it("placeholders match between languages", () => {
    const ph = (s: string) => (s.match(/\{\w+\}/g) ?? []).sort().join(",");
    for (const k of Object.keys(en) as (keyof typeof en)[]) expect(ph(he[k]), k).toBe(ph(en[k]));
  });
  it("Hebrew strings contain Hebrew letters (except pure technical ones)", () => {
    const missing = (Object.keys(he) as (keyof typeof he)[]).filter((k) => !/[֐-׿]/.test(he[k]) && /[A-Za-z]/.test(he[k].replace(/\{\w+\}/g, "")) && !/^(view\.yaml|issue\.pattern\.upgradeCode)$/.test(k));
    expect(missing).toEqual([]);
  });
  it("no em dash character anywhere in the web UI sources", () => {
    const bad = walk(root).filter((f) => readFileSync(f, "utf8").includes(EM));
    expect(bad).toEqual([]);
  });
});
