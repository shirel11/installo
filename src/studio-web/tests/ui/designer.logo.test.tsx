// The logo and the window icon on the designer canvas: shown from the project files (also through ${asset:Name}), with a fallback.
import { act, configure, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { imagePath } from "../../src/designer/useImages";
import { renderWithStub } from "./rpcStub";

const HEAD = `product:
  name: 3-Axis Mill Controller
  manufacturer: Contoso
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
const IMAGES = (p: Record<string, unknown>) => (p.path === "assets/App.ico" ? { mimeType: "image/x-icon", data: "AAAA" } : p.path === "assets/icon.png" ? { mimeType: "image/png", data: "BBBB" } : null);

async function open(text: string) {
  const h = await renderWithStub(text, { "installo/readImage": IMAGES });
  await act(async () => h.store.navigate("experience"));
  await act(async () => h.store.setAdvanced(false));
  await userEvent.click(within(strip()).getByRole("button", { name: "Welcome" }));
  await waitFor(() => expect(within(strip()).getByRole("button", { name: "Welcome" })).toHaveAttribute("aria-current", "step"), wait);
  return h;
}

describe("imagePath", () => {
  it("resolves an asset reference and drops the icon index", () => {
    expect(imagePath("${asset:Logo}", { Logo: "assets/App.ico" })).toBe("assets/App.ico");
    expect(imagePath("${asset:Logo}", { Logo: { path: "a/b.png" } })).toBe("a/b.png");
    expect(imagePath("app.ico,0", undefined)).toBe("app.ico");
  });
});

describe("logo on the canvas", () => {
  it("shows the image of an asset reference on the canvas and as a thumbnail in the properties", async () => {
    await open(`${HEAD}assets:\n  Brand: assets/App.ico\nui:\n  logo: \${asset:Brand}\n`);
    await waitFor(() => expect(document.querySelector("[data-fixed='logo']")?.getAttribute("src")).toBe("data:image/x-icon;base64,AAAA"), wait);
    await userEvent.click(document.querySelector("[data-fixed='logo']") as HTMLElement);
    await waitFor(() => expect(props().querySelector("[data-logo-thumb='ok'] img")?.getAttribute("src")).toBe("data:image/x-icon;base64,AAAA"), wait);
    expect(props().querySelector("[data-logo-missing]")).toBeNull();
  });

  it("keeps the letter and says so when the file cannot be read", async () => {
    await open(`${HEAD}ui:\n  logo: assets/missing.png\n`);
    await waitFor(() => expect(document.querySelector("[data-fixed='logo']")?.tagName).not.toBe("IMG"), wait);
    expect(document.querySelector("[data-fixed='logo']")?.textContent).toBe("3");
    await userEvent.click(document.querySelector("[data-fixed='logo']") as HTMLElement);
    expect(await within(props()).findByText("The file was not found or cannot be shown.")).toBeInTheDocument();
  });
});

describe("window icon in the title bar", () => {
  it("shows the default installer icon without product.icon", async () => {
    await open(HEAD);
    const icon = document.querySelector("[data-replica-titlebar] [data-window-icon]");
    expect(icon?.getAttribute("data-window-icon")).toBe("default");
    expect(icon?.querySelector("rect")?.getAttribute("fill")).toBe("#0078D4");
  });

  it("shows product.icon when the file can be read", async () => {
    await open(HEAD.replace("license: LICENSE.md", "license: LICENSE.md\n  icon: assets/icon.png"));
    await waitFor(() => expect(document.querySelector("[data-replica-titlebar] img[data-window-icon='product']")?.getAttribute("src")).toBe("data:image/png;base64,BBBB"), wait);
  });
});
