import { act, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { it } from "vitest";
import { PROJECT, renderWithStub } from "./rpcStub";

it("debug build confirm", async () => {
  const h = await renderWithStub(PROJECT(""), {
    "installo/version": () => ({ version: "1" }),
    "installo/build": () => ({ success: true, msiPath: "C:\\out\\Acme.msi", diagnostics: [] }),
  });
  await waitFor(() => expect(h.store.getState().languageServer).toBe(true));
  await waitFor(() => expect(h.store.getState().problems.some((p) => p.severity === "error")).toBe(true));
  const b = screen.getByRole("button", { name: "Build MSI" });
  require("node:fs").appendFileSync("C:/Users/ShirelShitrit/AppData/Local/Temp/claude/s/907049425853/scratchpad/dbg.txt", "\n" + "DBG before", b.getAttribute("aria-disabled"), h.store.getState().problems.map((p) => p.severity + p.code).join(","));
  await userEvent.click(b);
  await new Promise((r) => setTimeout(r, 1500));
  require("node:fs").appendFileSync("C:/Users/ShirelShitrit/AppData/Local/Temp/claude/s/907049425853/scratchpad/dbg.txt", "\n" + "DBG after", !!screen.queryByRole("dialog"), h.host.calls.map((c) => c.method).join(","), h.store.getState().build.status, h.store.getState().problems.length);
});
