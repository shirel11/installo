import * as assert from "node:assert/strict";
import { describe, it } from "node:test";
import { dialogFilters, parseWebMessage } from "../../src/protocol";
import { repoSearchRoots } from "../../src/serverPath";

describe("cancel, flush and the file picker", () => {
  it("parses cancelRpc and flushed only with an id", () => {
    assert.deepEqual(parseWebMessage({ type: "cancelRpc", id: 3 }), { type: "cancelRpc", id: 3 });
    assert.deepEqual(parseWebMessage({ type: "flushed", id: 1 }), { type: "flushed", id: 1 });
    assert.equal(parseWebMessage({ type: "cancelRpc" }), undefined);
  });

  it("limits the picker to the clean extensions of accept", () => {
    const m = parseWebMessage({ type: "pickFiles", id: 1, kind: "file", accept: ["PNG", "ico", "*.exe", "a|b", 3] });
    const accept = m?.type === "pickFiles" ? m.accept : undefined;
    assert.deepEqual(accept, ["png", "ico"]);
    assert.deepEqual(dialogFilters(accept), { "*.png, *.ico": ["png", "ico"], "All files": ["*"] });
    assert.equal(dialogFilters([]), undefined);
  });
});

describe("repoSearchRoots", () => {
  it("never looks in the workspace unless a developer opted in", () => {
    for (const off of [undefined, "", "0"]) assert.deepEqual(repoSearchRoots("/ext", ["/ws"], off), ["/ext"]);
    assert.deepEqual(repoSearchRoots("/ext", ["/ws"], "1"), ["/ws", "/ext"]);
  });
});
