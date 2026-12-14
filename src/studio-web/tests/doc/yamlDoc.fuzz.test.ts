import { readdirSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";
import { EditError, YamlDoc, applyEdits, composeEdits, diffToEdit, type Path } from "../../src/doc/yamlDoc";
import { loadFixture, type Eol } from "./harness";

const here = dirname(fileURLToPath(import.meta.url));
const fixtures = readdirSync(join(here, "..", "fixtures")).filter((f) => f.endsWith(".yaml") && !f.startsWith("05-") && !f.startsWith("18-"));

/** Small deterministic PRNG (mulberry32). */
function rng(seed: number) {
  let a = seed;
  return () => {
    a |= 0;
    a = (a + 0x6d2b79f5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

const STRINGS = ["plain", "with space", "a: b", "#hash", "true", "123", " lead", "trail ", "quote\"inside", "it's", "C:\\Program Files\\X", "שלום עולם", "line\nbreak", "[bracket]", "*star", "- dash", "😀 emoji", "null", "~"];

type J = any;
const isCont = (v: unknown): v is object => v !== null && typeof v === "object";

function paths(v: J, base: (string | number)[] = []): { path: Path; value: J; parent: J }[] {
  const out: { path: Path; value: J; parent: J }[] = [];
  if (Array.isArray(v)) v.forEach((x, i) => { out.push({ path: [...base, i], value: x, parent: v }); out.push(...paths(x, [...base, i])); });
  else if (isCont(v)) for (const [k, x] of Object.entries(v)) { out.push({ path: [...base, k], value: x, parent: v }); out.push(...paths(x, [...base, k])); }
  return out;
}

const getIn = (root: J, path: Path): J => path.reduce((c, s) => c[s], root);

describe("YamlDoc random edit sequences keep the document equal to a mirrored JS model", () => {
  for (const f of fixtures) {
    for (const eol of ["lf", "crlf"] as Eol[]) {
      it(`${f} (${eol})`, () => {
        const rand = rng([...f].reduce((n, c) => n * 31 + c.charCodeAt(0), 7) + (eol === "crlf" ? 1 : 0));
        let text = loadFixture(f, eol);
        let model: J = new YamlDoc(text).toJS();
        expect(model).toBeTruthy();
        let applied = 0;
        for (let step = 0; step < 40; step++) {
          const doc = new YamlDoc(text);
          const all = paths(model);
          const pick = <T,>(xs: T[]): T | undefined => xs[Math.floor(rand() * xs.length)];
          const op = Math.floor(rand() * 5);
          try {
            if (op === 0) {
              // set a string leaf
              const leaf = pick(all.filter((p) => typeof p.value === "string" || typeof p.value === "number"));
              if (!leaf) continue;
              const v = pick(STRINGS)!;
              const edits = doc.set(leaf.path, v);
              text = applyEdits(text, edits);
              getIn(model, leaf.path.slice(0, -1))[leaf.path[leaf.path.length - 1]!] = v;
            } else if (op === 1) {
              // insert into a non-empty list
              const lst = pick(all.filter((p) => Array.isArray(p.value) && p.value.length > 0 && p.value.every((x: J) => typeof x === "string")));
              if (!lst) continue;
              const v = pick(STRINGS.filter((s) => !s.includes("\n")))!;
              const idx = Math.floor(rand() * (lst.value.length + 1));
              text = applyEdits(text, doc.insertItem(lst.path, v, idx));
              getIn(model, lst.path).splice(idx, 0, v);
            } else if (op === 2) {
              // remove an item from a list with at least two items, or a key from a map with at least two keys
              const c = pick(all.filter((p) => (Array.isArray(p.value) && p.value.length > 1) || (isCont(p.value) && !Array.isArray(p.value) && Object.keys(p.value).length > 1)));
              if (!c) continue;
              if (Array.isArray(c.value)) {
                const i = Math.floor(rand() * c.value.length);
                text = applyEdits(text, doc.removeItem(c.path, i));
                getIn(model, c.path).splice(i, 1);
              } else {
                const k = pick(Object.keys(c.value))!;
                text = applyEdits(text, doc.remove([...c.path, k]));
                delete getIn(model, c.path)[k];
              }
            } else if (op === 3) {
              // move within a list
              const lst = pick(all.filter((p) => Array.isArray(p.value) && p.value.length > 1));
              if (!lst) continue;
              const n = lst.value.length;
              const from = Math.floor(rand() * n);
              const to = Math.floor(rand() * n);
              text = applyEdits(text, doc.moveItem(lst.path, from, to));
              const arr = getIn(model, lst.path);
              const [m] = arr.splice(from, 1);
              arr.splice(to, 0, m);
            } else {
              // add a new key to a map
              const m = pick(all.filter((p) => isCont(p.value) && !Array.isArray(p.value) && Object.keys(p.value).length > 0));
              if (!m) continue;
              const key = "k" + step;
              const v = pick(STRINGS.filter((s) => !s.includes("\n")))!;
              text = applyEdits(text, doc.insertKey(m.path, key, v));
              getIn(model, m.path)[key] = v;
            }
          } catch (e) {
            if (e instanceof EditError && e.reason === "unsupported") continue;
            throw e;
          }
          applied++;
          const after = new YamlDoc(text);
          expect(after.errors, `step ${step} op ${op}\n${text}`).toEqual([]);
          expect(after.toJS(), `step ${step} op ${op}\n${text}`).toEqual(model);
          if (eol === "lf") expect(text).not.toContain("\r");
          else expect(text.replace(/\r\n/g, "")).not.toMatch(/[\r\n]/);
        }
        expect(applied).toBeGreaterThan(10);
      });
    }
  }
});

describe("YamlDoc errors and helpers", () => {
  it("refuses to edit text with syntax errors", () => {
    const doc = new YamlDoc("product: [unclosed\n  name: x\n");
    expect(doc.errors.length).toBeGreaterThan(0);
    expect(() => doc.set(["product", "name"], "x")).toThrow(EditError);
  });
  it("refuses a duplicate key", () => {
    const doc = new YamlDoc("a: 1\n");
    expect(() => doc.insertKey([], "a", 2)).toThrow(/already exists/);
  });
  it("diffToEdit is the smallest single edit", () => {
    expect(diffToEdit("abcdef", "abXdef")).toEqual([{ offset: 2, length: 1, text: "X" }]);
    expect(diffToEdit("same", "same")).toEqual([]);
    expect(diffToEdit("", "new")).toEqual([{ offset: 0, length: 0, text: "new" }]);
  });
  it("composeEdits turns several steps into one edit against the original", () => {
    const text = "a: 1\nb: 2\n";
    const edits = composeEdits(text, [(d) => d.set(["a"], 5), (d) => d.insertKey([], "c", 3)]);
    expect(edits).toHaveLength(1);
    expect(applyEdits(text, edits)).toBe("a: 5\nb: 2\nc: 3\n");
  });
  it("locate and pathAt agree", () => {
    const text = "product:\n  name: A\n  list:\n    - x\n    - y\n";
    const doc = new YamlDoc(text);
    const loc = doc.locate(["product", "list", 1])!;
    expect(text.slice(loc.offset, loc.end)).toBe("y");
    expect(doc.pathAt(text.indexOf("y"))).toEqual(["product", "list", 1]);
    expect(doc.pathAt(text.indexOf("name"))).toEqual(["product", "name"]);
    const missing = doc.locate(["product", "nope"])!;
    expect(missing.exact).toBe(false);
  });
  it("styleOf and isFlow describe the source", () => {
    const doc = new YamlDoc("a: 'x'\nb: [1]\nc: \"y\"\nd: z\n");
    expect(doc.styleOf(["a"])).toBe("QUOTE_SINGLE");
    expect(doc.styleOf(["c"])).toBe("QUOTE_DOUBLE");
    expect(doc.styleOf(["d"])).toBe("PLAIN");
    expect(doc.isFlow(["b"])).toBe(true);
  });
});
