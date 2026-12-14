import { describe, expect, it } from "vitest";
import { YamlDoc, applyEdits, commentsOf, loadFixture, occurrences, toEol, type Eol } from "./harness";
import { scenarios } from "./scenarios";

describe("YamlDoc golden edits", () => {
  const fixtures = new Set(scenarios.map((s) => s.fixture));
  it("covers at least 20 realistic fixtures", () => {
    expect(fixtures.size).toBeGreaterThanOrEqual(20);
  });

  for (const eol of ["lf", "crlf"] as Eol[]) {
    describe(`line endings: ${eol}`, () => {
      for (const s of scenarios) {
        it(`${s.fixture}: ${s.name}`, () => {
          const text = loadFixture(s.fixture, eol);
          const [from, to] = [toEol(s.expected[0], eol), toEol(s.expected[1], eol)];
          const doc = new YamlDoc(text);
          expect(doc.errors, "fixture must parse").toEqual([]);
          const edits = s.run(doc);
          const result = applyEdits(text, edits);

          // 1. The result is the original with exactly the intended literal replacement.
          expect(occurrences(text, from), `expected anchor must be unique: ${JSON.stringify(from)}`).toBe(1);
          expect(result).toBe(text.replace(from, () => to));

          // 2. Edits are few, inside the text, and never delete more than the replaced span.
          if (from !== to) expect(edits.length).toBeGreaterThan(0);
          expect(edits.length).toBeLessThanOrEqual(2);
          for (const e of edits) {
            expect(e.offset).toBeGreaterThanOrEqual(0);
            expect(e.offset + e.length).toBeLessThanOrEqual(text.length);
          }
          expect(edits.reduce((n, e) => n + e.length, 0)).toBeLessThanOrEqual(from.length);

          // 3. Comments survive (unless the scenario removes some on purpose).
          expect(commentsOf(result).length).toBeGreaterThanOrEqual(commentsOf(text).length - (s.removesComments ?? 0));

          // 4. Line endings stay consistent.
          if (eol === "lf") expect(result).not.toContain("\r");
          else expect(result.replace(/\r\n/g, "")).not.toMatch(/[\r\n]/);

          // 5. The result parses and has the intended value.
          const after = new YamlDoc(result);
          expect(after.errors).toEqual([]);
          s.check?.(after.toJS());
        });
      }
    });
  }
});
