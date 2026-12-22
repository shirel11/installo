// Second designer round: open-file sources, flow evaluation, group look, previous version, Hebrew strings.
import { describe, expect, it } from "vitest";
import { assetRef, openFileProblem } from "../../src/screens/experience/openFile";
import { evalWhen, hiddenIn } from "../../src/designer/whenEval";
import { flowOf, inFlow } from "../../src/screens/experience/flow";
import { previousVersion } from "../../src/designer/Canvas";
import { newProjectLaunch } from "../../src/designer/ordinary";
import { startTrial } from "../../src/designer/TryIt";
import { RpcFailure } from "../../src/host/client";
import { METHOD_NOT_FOUND } from "../../src/host/protocol";

describe("open a file sources", () => {
  const assets = ["Guide"];
  it("accepts an installed path and a known asset, warns on the rest", () => {
    expect(openFileProblem("docs/ReleaseNotes.html", assets)).toBeUndefined();
    expect(openFileProblem(assetRef("Guide"), assets)).toBeUndefined();
    expect(openFileProblem(assetRef("Nope"), assets)).toBe("unknownAsset");
    expect(openFileProblem(`x${assetRef("Guide")}`, assets)).toBe("mixedAsset");
    expect(openFileProblem("C:/Windows/notepad.exe", assets)).toBe("notRelative");
  });
});

describe("flows", () => {
  it("reads and applies flow", () => {
    expect(flowOf({ flow: "upgrade" })).toBe("upgrade");
    expect(flowOf({})).toBe("both");
    expect(inFlow("upgrade", "install")).toBe(false);
    expect(inFlow("both", "upgrade")).toBe(true);
    expect(inFlow("install", "upgrade")).toBe(false);
  });
  it("evaluates the setup mode condition for each view", () => {
    expect(evalWhen("INSTALLO_OLDER_FOUND", { INSTALLO_OLDER_FOUND: "" })).toBe(false);
    expect(hiddenIn("INSTALLO_OLDER_FOUND", "install")).toBe(true);
    expect(hiddenIn("INSTALLO_OLDER_FOUND", "upgrade")).toBe(false);
    expect(hiddenIn("NOT INSTALLO_OLDER_FOUND", "upgrade")).toBe(true);
    expect(hiddenIn("", "install")).toBe(false);
    expect(hiddenIn('SOME_FIELD = "1"', "install")).toBe(false);
  });
  it("draws an older version for the upgrade preview", () => {
    expect(previousVersion("1.2.3")).toBe("1.2.2");
    expect(previousVersion("1.2.0")).toBe("1.1.0");
    expect(previousVersion("1.0.0")).toBe("0.9.0");
  });
});

describe("ordinary launch for a new project", () => {
  it("writes a check box, a text with every language and a rule", () => {
    const l = newProjectLaunch("App.exe", ["en", "he"]);
    expect(Object.keys(l.texts.launch_app!)).toEqual(["en", "he"]);
    expect(l.finish.actions).toEqual([{ on: "next", when: 'LAUNCH_APP = "1"', run: "App.exe" }]);
  });
});

describe("Try it request", () => {
  const fail = (e: unknown) => ({ rpc: () => Promise.reject(e) });
  const params = { mode: "upgrade", language: "he", theme: "dark" } as const;
  it("sends installo/tryUi with mode, language and theme", async () => {
    const calls: unknown[] = [];
    const r = await startTrial({ rpc: (m: string, p?: unknown) => (calls.push([m, p]), Promise.resolve({})) } as never, params);
    expect(r.kind).toBe("started");
    expect(calls).toEqual([["installo/tryUi", params]]);
  });
  it("shows the error of a trial that did not start", async () => {
    const r = await startTrial({ rpc: () => Promise.resolve({ started: false, error: "preview DLL missing" }) } as never, params);
    expect(r).toEqual({ kind: "failed", message: "preview DLL missing" });
  });
  it("tells an unsupported host from a failure", async () => {
    expect((await startTrial(fail(new RpcFailure(METHOD_NOT_FOUND, "no")) as never, params)).kind).toBe("noHost");
    expect(await startTrial(fail(new Error("boom")) as never, params)).toEqual({ kind: "failed", message: "boom" });
  });
});
