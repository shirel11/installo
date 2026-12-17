import { describe, expect, it } from "vitest";
import { applyEdits, YamlDoc } from "../../src/doc/yamlDoc";
import { addRule, duplicateRule, moveRule, removeBlockWithRules, removeRule, renameTargets, replaceRule, setBlockWhen } from "../../src/screens/experience/actionEdits";
import { actionBody, elementOf, newRule, nextBlockId, readRules, rulesOfElement, ruleCounts, targetIdsOf, thenKindOf, triggersOf, whyThenNot, withAction, withTrigger } from "../../src/screens/experience/actions";
import { removeBlock } from "../../src/screens/experience/blockEdits";
import { flatten, readPageModel, readScreenModel } from "../../src/screens/experience/blocks";
import { readPages } from "../../src/screens/experience/flow";

const HEAD = `product:
  name: A
  manufacturer: M
  version: 1.0.0
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
files: [a/]
`;
const FINISH = `${HEAD}ui:
  screens:
    finish:
      blocks:
        - field: { id: SHOW_NOTES, label: Show notes, type: checkbox }
        - link: Support
          url: https://example.com
        - text: Done
`;

const apply = (text: string, build: (d: YamlDoc) => ReturnType<YamlDoc["set"]>) => applyEdits(text, build(new YamlDoc(text)));
const js = (text: string) => new YamlDoc(text).toJS() as Record<string, any>;
const finish = (text: string) => readScreenModel(js(text), "finish");
const page = (text: string) => readPageModel(readPages(js(text))[0]!);

describe("actions model", () => {
  it("reads rules in order and names the kind a person sees", () => {
    const text = `${FINISH}      actions:\n        - { on: next, open: https://a.io }\n        - { on: next, open: docs/Notes.html }\n        - { on: enter, run: app.exe }\n`;
    const rules = readRules(finish(text), js(text));
    expect(rules.map((r) => r.on)).toEqual(["next", "next", "enter"]);
    expect(rules.map((r) => thenKindOf(r, "finish"))).toEqual(["link", "file", "run"]);
  });

  it("knows what each screen allows", () => {
    expect(triggersOf("maint")).toEqual(["enter"]);
    expect(triggersOf("finish")).toEqual(["enter", "next"]);
    expect(whyThenNot("finish", "goto")).toBe("goto");
    expect(whyThenNot("maint", "goto")).toBe("goto");
    expect(whyThenNot("welcome", "goto")).toBeUndefined();
    expect(whyThenNot("welcome", "file")).toBe("openFile");
    expect(whyThenNot("finish", "file")).toBeUndefined();
  });

  it("builds the default rule of a quick button for a field, a link and the screen", () => {
    const m = finish(FINISH);
    const raw = js(FINISH);
    const nodes = flatten(m);
    expect(newRule(m, raw, "file", nodes[0]).rule).toEqual({ on: "next", when: 'SHOW_NOTES = "1"', open: "" });
    const link = newRule(m, raw, "link", nodes[1]);
    expect(link.rule).toEqual({ on: "click", target: "link-1", open: "https://example.com" });
    expect(link.idFor?.id).toBe("link-1");
    expect(newRule(m, raw, "copy").rule).toEqual({ on: "next", copy: "" });
    const welcome = readScreenModel(raw, "welcome");
    const field = flatten(finish(FINISH))[0]!;
    expect(newRule(welcome, raw, "run", field).rule).toEqual({ on: "change", target: "SHOW_NOTES", when: 'SHOW_NOTES = "1"', run: "" });
    expect(newRule(readScreenModel(raw, "maint"), raw, "message").rule).toEqual({ on: "enter", message: "" });
  });

  it("counts the rules that involve an element, by target and by condition", () => {
    const text = `${FINISH}      actions:\n        - { on: next, when: 'SHOW_NOTES = "1"', open: a.html }\n        - { on: change, target: SHOW_NOTES, copy: x }\n        - { on: click, target: sup, open: https://a.io }\n`;
    const m = finish(text.replace("- link: Support\n", "- id: sup\n          link: Support\n"));
    const rules = readRules(m, js(text));
    const [field, link] = flatten(m);
    expect(rulesOfElement(rules, elementOf(field!)!)).toHaveLength(2);
    expect(rulesOfElement(rules, elementOf(link!)!)).toHaveLength(1);
    expect(ruleCounts(m, rules).map((c) => c.count)).toEqual([2, 1]);
  });

  it("generates block ids that nothing on the screen uses", () => {
    const m = finish(FINISH.replace("- link: Support", "- id: link-1\n          link: Support"));
    expect(nextBlockId(m, "link")).toBe("link-2");
  });

  it("rewrites a rule's trigger or action without touching the rest", () => {
    const raw = { on: "next", when: "A", open: "x" };
    expect(withTrigger(raw, "change", "F")).toEqual({ on: "change", target: "F", when: "A", open: "x" });
    expect(withTrigger({ on: "change", target: "F", copy: "x" }, "enter", "")).toEqual({ on: "enter", copy: "x" });
    expect(withAction({ on: "click", target: "t", when: "A", run: "a", args: "b", wait: true }, actionBody("copy"))).toEqual({ on: "click", target: "t", when: "A", copy: "" });
  });
});

describe("actions edits", () => {
  it("adds the first rule, and removes the key with the last one", () => {
    const m = finish(FINISH);
    const added = apply(FINISH, addRule(m, { on: "next", open: "" }));
    expect(js(added).ui.screens.finish.actions).toEqual([{ on: "next", open: "" }]);
    const again = finish(added);
    expect(js(apply(added, removeRule(again, 0))).ui.screens.finish.actions).toBeUndefined();
    expect(js(apply(added, removeRule(again, 0))).ui.screens.finish.blocks).toHaveLength(3);
  });

  it("writes the id of a link in the same edit as its first rule", () => {
    const m = finish(FINISH);
    const made = newRule(m, js(FINISH), "link", flatten(m)[1]);
    const text = apply(FINISH, addRule(m, made.rule, { idFor: made.idFor }));
    const o = js(text).ui.screens.finish;
    expect(o.blocks[1].id).toBe("link-1");
    expect(o.actions).toEqual([{ on: "click", target: "link-1", open: "https://example.com" }]);
  });

  it("moves, duplicates and replaces rules", () => {
    let text = `${FINISH}      actions:\n        - { on: enter, copy: a }\n        - { on: next, copy: b }\n        - { on: next, copy: c }\n`;
    const copies = () => (js(text).ui.screens.finish.actions as { copy: string }[]).map((r) => r.copy);
    text = apply(text, moveRule(finish(text), 2, 0));
    expect(copies()).toEqual(["c", "a", "b"]);
    text = apply(text, duplicateRule(finish(text), 1));
    expect(copies()).toEqual(["c", "a", "a", "b"]);
    text = apply(text, replaceRule(finish(text), 3, { on: "next", when: 'X = "1"', run: "app.exe" }));
    expect(js(text).ui.screens.finish.actions[3]).toEqual({ on: "next", when: 'X = "1"', run: "app.exe" });
  });

  it("converts a page that still has fields and test buttons before adding a rule", () => {
    const text = `${HEAD}pages:\n  - id: db\n    title: Db\n    fields:\n      - { id: HOST }\n    actions:\n      - { label: Test, run: test-port }\n`;
    const m = page(text);
    expect(readRules(m, js(text))).toEqual([]);
    const out = js(apply(text, addRule(m, { on: "enter", copy: "x" })));
    expect(out.pages[0].fields).toBeUndefined();
    expect(out.pages[0].blocks).toHaveLength(2);
    expect(out.pages[0].actions).toEqual([{ on: "enter", copy: "x" }]);
  });

  it("deletes a block together with the rules that name it", () => {
    const text = `${FINISH.replace("- link: Support", "- id: sup\n          link: Support")}      actions:\n        - { on: click, target: sup, open: https://a.io }\n        - { on: next, copy: keep }\n        - { on: change, target: SHOW_NOTES, copy: z }\n`;
    const m = finish(text);
    const rules = readRules(m, js(text));
    const link = flatten(m)[1]!;
    const done = removeBlockWithRules(m, rules, targetIdsOf(link), removeBlock(m, link));
    expect(done.removed).toBe(1);
    const o = js(apply(text, done.builder)).ui.screens.finish;
    expect(o.blocks).toHaveLength(2);
    expect(o.actions.map((r: { on: string }) => r.on)).toEqual(["next", "change"]);
    // The last rules go and so does the key.
    const field = flatten(m)[0]!;
    const all = removeBlockWithRules(m, rules, targetIdsOf(field), removeBlock(m, field));
    expect(all.removed).toBe(1);
  });

  it("follows a renamed field in the targets of change rules, on every screen", () => {
    const text = `${HEAD}pages:\n  - id: a\n    title: A\n    blocks:\n      - field: { id: OLD }\n    actions:\n      - { on: change, target: OLD, copy: x }\n      - { on: next, copy: y }\nui:\n  screens:\n    finish:\n      actions:\n        - { on: change, target: OLD, copy: z }\n        - { on: change, target: OTHER, copy: z }\n`;
    const out = js(apply(text, (d) => renameTargets(js(text), "OLD", "NEW")(d)));
    expect(out.pages[0].actions[0].target).toBe("NEW");
    expect(out.ui.screens.finish.actions.map((r: { target?: string }) => r.target)).toEqual(["NEW", "OTHER"]);
  });

  it("writes and clears the `when` of a block", () => {
    const m = finish(FINISH);
    const text = apply(FINISH, setBlockWhen(flatten(m)[2]!, 'SHOW_NOTES = "1"'));
    expect(js(text).ui.screens.finish.blocks[2].when).toBe('SHOW_NOTES = "1"');
    expect(js(apply(text, setBlockWhen(flatten(finish(text))[2]!, ""))).ui.screens.finish.blocks[2].when).toBeUndefined();
    const field = flatten(m)[0]!;
    expect(js(apply(FINISH, setBlockWhen(field, "A"))).ui.screens.finish.blocks[0].field.when).toBe("A");
  });
});
