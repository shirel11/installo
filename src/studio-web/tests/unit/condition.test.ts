import { describe, expect, it } from "vitest";
import { formatCondition, formatRow, isComplete, parseCondition, rowError, type ConditionOp } from "../../src/designer/condition";
import { conditionFields } from "../../src/designer/conditionFields";

const row = (prop: string, op: ConditionOp, value = "") => ({ prop, op, value });

describe("condition text", () => {
  it.each([
    [row("ID", "eq", "1"), 'ID = "1"'],
    [row("ID", "ne", "1"), 'ID <> "1"'],
    [row("ID", "eq", "SQL"), 'ID = "SQL"'],
    [row("ID", "empty"), "NOT ID"],
    [row("ID", "notEmpty"), "ID"],
    [row("PORT", "gt", "10"), "PORT > 10"],
    [row("PORT", "lt", "10"), "PORT < 10"],
    [row("PORT", "gte", "-3"), "PORT >= -3"],
    [row("PORT", "lte", "10"), "PORT <= 10"],
    [row("PORT", "gt", "ten"), 'PORT > "ten"'],
  ])("writes %j as %s and reads it back", (r, text) => {
    expect(formatRow(r)).toBe(text);
    expect(parseCondition(text)).toEqual({ join: "and", rows: [r] });
  });

  it("joins rows with AND or OR, without parentheses, and round trips", () => {
    const rows = [row("A", "eq", "x"), row("B", "empty"), row("C", "gte", "5")];
    expect(formatCondition({ join: "and", rows })).toBe('A = "x" AND NOT B AND C >= 5');
    expect(formatCondition({ join: "or", rows })).toBe('A = "x" OR NOT B OR C >= 5');
    expect(parseCondition('A = "x" AND NOT B AND C >= 5')).toEqual({ join: "and", rows });
    expect(parseCondition('A = "x" OR NOT B OR C >= 5')).toEqual({ join: "or", rows });
  });

  it("clears the condition when there are no rows and reads a blank text as no rows", () => {
    expect(formatCondition({ join: "and", rows: [] })).toBeUndefined();
    expect(parseCondition("")).toEqual({ join: "and", rows: [] });
    expect(parseCondition("   ")).toEqual({ join: "and", rows: [] });
  });

  it("is tolerant about spaces and the case of the keywords, and keeps a value with keywords inside", () => {
    expect(parseCondition('  A="x"   and   not   B  ')).toEqual({ join: "and", rows: [row("A", "eq", "x"), row("B", "empty")] });
    expect(parseCondition('A = "x" Or B<>"y"')).toEqual({ join: "or", rows: [row("A", "eq", "x"), row("B", "ne", "y")] });
    expect(parseCondition('A = "this AND (that)"')).toEqual({ join: "and", rows: [row("A", "eq", "this AND (that)")] });
  });

  it.each([
    'A = "1" AND B = "2" OR C = "3"',
    '(A = "1")',
    'A = "1" AND (B OR C)',
    "A = 5",
    "5 = A",
    "A >< B",
    'A = "open',
    "NOT NOT A",
    "A AND",
    "AND A",
    'A = "1" XOR B',
    "A = B",
    "A ~= 1",
  ])("does not read %s (the raw text box shows it)", (text) => {
    expect(parseCondition(text)).toBeUndefined();
  });

  it("rejects a value with a double quote and a bad property name, and tells unfinished rows from errors", () => {
    expect(rowError(row("A", "eq", 'say "hi"'))).toBe("quote");
    expect(rowError(row("A", "empty", 'x"'))).toBeUndefined();
    expect(rowError(row("1A", "eq", "x"))).toBe("property");
    expect(rowError(row("A B", "eq", "x"))).toBe("property");
    expect(rowError(row("AND", "eq", "x"))).toBe("property");
    expect(rowError(row("A", "eq", "x"))).toBeUndefined();
    expect(isComplete(row("", "eq", "x"))).toBe(false);
    expect(isComplete(row("A", "eq", ""))).toBe(false);
    expect(isComplete(row("A", "empty"))).toBe(true);
  });
});

describe("conditionFields", () => {
  it("lists the fields of pages and standard screens, by screen, first id only", () => {
    const raw = {
      pages: [
        { id: "db", title: "Database", fields: [{ id: "OLD", label: "Old one" }], blocks: [{ field: { id: "DB_AUTH", label: "Login", type: "choice", options: ["SQL", "Windows"] } }, { group: "g", blocks: [{ field: { id: "SHOW", type: "checkbox", label: "${text:show}" } }] }] },
        { id: "two", fields: [{ id: "OLD" }] },
      ],
      ui: { screens: { finish: { blocks: [{ field: { id: "OPEN_NOW", type: "checkbox" } }] } } },
    };
    const list = conditionFields(raw, (n) => `Screen ${n}`);
    expect(list.map((f) => [f.id, f.screen, f.screenTitle])).toEqual([
      ["OLD", "db", "Database"],
      ["DB_AUTH", "db", "Database"],
      ["SHOW", "db", "Database"],
      ["OPEN_NOW", "finish", "Screen finish"],
    ]);
    expect(list[1]!.options).toEqual(["SQL", "Windows"]);
    expect(list[2]!.label).toBe("");
  });
});
