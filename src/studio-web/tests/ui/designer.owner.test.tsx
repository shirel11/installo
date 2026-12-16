// Owner feedback on the screen designer: every element of every screen is editable, the Hebrew canvas is isolated, the logo shows on the canvas,
// and the "launch the program" check box lives on the Finished screen.
import { act, configure, fireEvent, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { renderStudio } from "./helpers";

const HEAD = `product:
  name: Acme Agent
  manufacturer: Acme
  version: 1.0.0
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
  license: LICENSE.md
files:
  - publish/
`;
configure({ asyncUtilTimeout: 15000 });
const wait = { timeout: 15000 };
const strip = () => screen.getByRole("toolbar", { name: /Screens of the installer/ });
const props = () => document.querySelector("[data-designer-props]") as HTMLElement;
const partEl = (part: string) => document.querySelector(`[data-block-part="${part}"]`) as HTMLElement;

async function open(text: string, step: string) {
  const h = await renderStudio({ text });
  await act(async () => h.store.navigate("experience"));
  await act(async () => h.store.setAdvanced(false));
  await userEvent.click(within(strip()).getByRole("button", { name: step }));
  await waitFor(() => expect(within(strip()).getByRole("button", { name: step })).toHaveAttribute("aria-current", "step"), wait);
  return h;
}

describe("every screen: the built-in parts can be selected and their texts edited", () => {
  it("Ready: a summary caption is edited on the canvas and saved as a ui.strings override", async () => {
    const h = await open(HEAD, "Ready to install");
    await userEvent.click(partEl("summary"));
    expect(within(props()).getByText("Texts of this element")).toBeInTheDocument();
    await userEvent.dblClick(document.querySelector("[data-edit='str:Eui.ReadyProduct']") as HTMLElement);
    const box = await screen.findByRole("textbox", { name: "Edit text: Built-in text" });
    await userEvent.clear(box);
    await userEvent.type(box, "Program{Enter}");
    await waitFor(() => expect(new YamlDoc(h.text()).get(["ui", "strings", "en", "Eui.ReadyProduct"])).toBe("Program"), wait);
    await waitFor(() => expect(document.querySelector("[data-edit='str:Eui.ReadyProduct']")!.textContent).toBe("Program"), wait);
    // An emptied text takes the override away again.
    await userEvent.dblClick(document.querySelector("[data-edit='str:Eui.ReadyProduct']") as HTMLElement);
    const again = await screen.findByRole("textbox", { name: "Edit text: Built-in text" });
    await userEvent.clear(again);
    await userEvent.type(again, "{Enter}");
    await waitFor(() => expect(new YamlDoc(h.text()).get(["ui", "strings", "en", "Eui.ReadyProduct"])).toBeUndefined(), wait);
  });

  it("Ready: the properties pane edits the same texts", async () => {
    const h = await open(HEAD, "Ready to install");
    await userEvent.click(partEl("summary"));
    const field = within(props()).getByRole("textbox", { name: /Caption: install location/ });
    await userEvent.type(field, "Where{Enter}");
    await waitFor(() => expect(new YamlDoc(h.text()).get(["ui", "strings", "en", "Eui.ReadyFolder"])).toBe("Where"), wait);
  });

  it("Progress: the required bar has properties and says why it cannot be deleted", async () => {
    await open(HEAD, "Progress");
    await userEvent.click(partEl("progressBar"));
    expect(within(props()).getByText(/required on this screen, so it cannot be deleted/)).toBeInTheDocument();
    expect(within(props()).getByText(/You can still edit its texts and move it/)).toBeInTheDocument();
    expect(within(props()).getByRole("button", { name: "Delete" })).toHaveAttribute("aria-disabled", "true");
    await userEvent.click(partEl("progressStatus"));
    expect(within(props()).getByRole("textbox", { name: /Status text/ })).toBeInTheDocument();
  });

  it("License: the license box edits the license file, the accept check box its text", async () => {
    const h = await open(HEAD, "License");
    await userEvent.click(partEl("licenseText"));
    expect(within(props()).getByRole("textbox", { name: /License file/ })).toHaveValue("LICENSE.md");
    await userEvent.click(partEl("licenseAccept"));
    await userEvent.type(within(props()).getByRole("textbox", { name: /Accept check box/ }), "I agree{Enter}");
    await waitFor(() => expect(new YamlDoc(h.text()).get(["ui", "strings", "en", "Eui.LicenseAccept"])).toBe("I agree"), wait);
  });

  it.each([["Modify, repair or remove", "maintenanceOptions", /Repair: title/], ["Setup failed", "errorDetails", /Error code line/]])("%s: the part has editable texts", async (step, part, label) => {
    await open(HEAD, step as string);
    await userEvent.click(partEl(part as string));
    expect(within(props()).getByRole("textbox", { name: label as RegExp })).toBeInTheDocument();
  });

  it("the lock on a screen of the flow says it cannot be removed but can be edited", async () => {
    await open(HEAD, "Progress");
    // The screen's own properties say it in the same words as the tooltip of the lock.
    expect(within(props()).getByText(/cannot be removed from the flow. Everything on it can still be edited and moved/)).toBeInTheDocument();
  });
});

describe("Hebrew canvas", () => {
  it("the selection bar follows the direction of the canvas", async () => {
    await open(`${HEAD}ui:\n  languages: [he, en]\n`, "Ready to install");
    await userEvent.click(partEl("summary"));
    const bar = await screen.findByRole("toolbar", { name: /Summary/ });
    expect(bar).toHaveAttribute("dir", "rtl");
    expect(document.querySelector("[data-replica-root]")).toHaveAttribute("dir", "rtl");
  });

  it("isolates the product name and version", async () => {
    await open(`${HEAD.replace("Acme Agent", "3-Axis Mill Controller")}ui:\n  languages: [he, en]\n`, "Ready to install");
    const text = document.querySelector("[data-part-look='summary']")!.textContent ?? "";
    expect(text).toContain("\u20683-Axis Mill Controller\u2069 \u20661.0.0\u2069");
  });
});

describe("logo on the canvas", () => {
  it("draws the chosen logo on the Welcome screen", async () => {
    await open(`${HEAD}ui:\n  logo: assets/logo.png\n`, "Welcome");
    await waitFor(() => expect(document.querySelector("[data-fixed='logo']")?.tagName).toBe("IMG"), wait);
  });
});

describe("launch the program is a check box on the Finished screen", () => {
  it("shows a placeholder when no program is set, and the check box with its properties when one is", async () => {
    const h = await open(HEAD, "Finished");
    expect(partEl("launchApp").querySelector("[data-part-ghost]")).not.toBeNull();
    await userEvent.click(partEl("launchApp"));
    expect(within(props()).getByText(/No program is chosen/)).toBeInTheDocument();
    await userEvent.type(within(props()).getByRole("textbox", { name: /Program to start/ }), "App.exe{Enter}");
    await waitFor(() => expect(new YamlDoc(h.text()).get(["ui", "launchAfterInstall"])).toBe("App.exe"), wait);
    await waitFor(() => expect(partEl("launchApp").querySelector("[data-edit='str:Eui.Launch']")).not.toBeNull(), wait);
    await userEvent.type(within(props()).getByRole("textbox", { name: /Check box text/ }), "Start it now{Enter}");
    await waitFor(() => expect(new YamlDoc(h.text()).get(["ui", "strings", "en", "Eui.Launch"])).toBe("Start it now"), wait);
    expect(within(props()).getByText(/ticked by default/)).toBeInTheDocument();
  });

  it("offers to add the check box when the screen does not have it", async () => {
    const h = await open(`${HEAD}ui:\n  screens:\n    finish:\n      blocks:\n        - text: Thanks\n`, "Finished");
    expect(partEl("launchApp")).toBeNull();
    await userEvent.click(within(screen.getByRole("region", { name: "Toolbox" })).getByRole("button", { name: "Add \"launch the program\" check box" }));
    await waitFor(() => expect(h.text()).toMatch(/- part: launchApp/), wait);
    fireEvent.click(partEl("launchApp"));
    expect(within(props()).getByRole("textbox", { name: /Program to start/ })).toBeInTheDocument();
  });
});
