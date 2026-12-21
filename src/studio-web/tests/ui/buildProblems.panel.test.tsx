import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it } from "vitest";
import { PROJECT, renderWithStub, type RpcHandler } from "./rpcStub";

beforeEach(() => window.localStorage.clear());

const SERVER: Record<string, RpcHandler> = { "installo/version": () => ({ protocolVersion: "1.1" }) };
const LIST = "13 files are not Authenticode signed: 'C:\\p\\bin\\a.dll', 'C:\\p\\bin\\b.dll', 'C:\\p\\bin\\c.dll' and 10 more. Sign them before packaging.";
const FAILED = {
  success: false,
  outputs: [],
  diagnostics: [
    { code: "INS3029", severity: "error", message: "ui.logo must be an existing .png file." },
    { code: "INS5101", severity: "warning", message: LIST },
    { code: "INS3070", severity: "info", message: "The layout is used only by the modern UI." },
  ],
};

async function failedBuild(handlers: Record<string, RpcHandler> = {}, text = PROJECT("files: [a/]\n")) {
  const h = await renderWithStub(text, { ...SERVER, "installo/build": () => FAILED, ...handlers });
  await waitFor(() => expect(h.store.getState().languageServer).toBe(true));
  await userEvent.click(screen.getByRole("button", { name: "Build MSI" }));
  await waitFor(() => expect(h.store.getState().build.status).toBe("failed"));
  return h;
}

describe("Problems after a build", () => {
  it("lists the build's diagnostics in the panel and the header badge, not 'Valid'", async () => {
    await failedBuild();
    const panel = screen.getByRole("region", { name: "Problems" });
    expect(within(panel).getByText("INS3029")).toBeInTheDocument();
    expect(within(panel).getByText("INS5101")).toBeInTheDocument();
    expect(within(panel).queryByText(/Nothing to fix/)).not.toBeInTheDocument();
    expect(within(panel).getAllByText("Build").length).toBeGreaterThan(0);
    expect(screen.queryByText("Valid")).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Project status" })).toHaveTextContent(/1 error, 1 warning/);
  });

  it("shows the long file list collapsed with a count, and relative paths on 'Show all'", async () => {
    await failedBuild();
    const panel = screen.getByRole("region", { name: "Problems" });
    expect(within(panel).queryByText(/a\.dll/)).not.toBeInTheDocument();
    await userEvent.click(within(panel).getByRole("button", { name: "Show all 13 files" }));
    expect(within(panel).getByText(/a\.dll/)).toBeInTheDocument();
    expect(within(panel).getByText("and 10 more, not listed")).toBeInTheDocument();
    await userEvent.click(within(panel).getByRole("button", { name: "Hide the files" }));
    expect(within(panel).queryByText(/a\.dll/)).not.toBeInTheDocument();
  });

  it("in Hebrew the file list is left to right and the labels are Hebrew", async () => {
    const h = await failedBuild();
    await act(async () => h.store.setLocale("he"));
    const panel = screen.getByRole("region", { name: "בעיות" });
    await userEvent.click(within(panel).getByRole("button", { name: "הצגת כל 13 הקבצים" }));
    const file = within(panel).getByText(/a\.dll/);
    expect(file.closest("bdi")?.getAttribute("dir")).toBe("ltr");
    expect(within(panel).getAllByText("בנייה").length).toBeGreaterThan(0);
  });

  it("'Show problems' in the banner opens the panel", async () => {
    const h = await failedBuild();
    await act(async () => h.store.setProblemsOpen(false));
    await userEvent.click(within(screen.getByText(/The build failed with 3 problems/).parentElement!).getByRole("button", { name: "Show problems" }));
    expect(h.store.getState().problemsOpen).toBe(true);
    expect(within(screen.getByRole("region", { name: "Problems" })).getByText("INS3029")).toBeInTheDocument();
  });

  it("a signing diagnostic of the build goes to the Signing page", async () => {
    const h = await failedBuild();
    await userEvent.click(within(screen.getByRole("region", { name: "Problems" })).getByRole("button", { name: /^Warning: INS5101/ }));
    expect(h.store.getState().page).toBe("signing");
  });

  it("drops the build's problems when the document changes and says so", async () => {
    const h = await failedBuild();
    await act(async () => h.store.setField(["product", "description"], "changed"));
    await waitFor(() => expect(h.store.getState().problems.some((p) => p.source === "build")).toBe(false));
    expect(screen.getByText(/changed after the last build/)).toBeInTheDocument();
    expect(h.store.getState().lastBuild?.diagnostics).toHaveLength(3);
  });

  it("removes them while a new build runs and brings them back with its result", async () => {
    let finish: (v: unknown) => void = () => undefined;
    let calls = 0;
    const h = await failedBuild({ "installo/build": () => (++calls === 1 ? FAILED : (new Promise((r) => (finish = r)) as never)) });
    await userEvent.click(screen.getByRole("button", { name: "Build MSI" }));
    await waitFor(() => expect(h.store.getState().build.status).toBe("running"));
    expect(h.store.getState().problems.some((p) => p.source === "build")).toBe(false);
    await act(async () => finish({ success: true, msiPath: "C:\\out\\A.msi", outputs: [], diagnostics: [{ code: "INS5101", severity: "warning", message: "x" }] }));
    await waitFor(() => expect(h.store.getState().build.status).toBe("done"));
    expect(h.store.getState().problems.filter((p) => p.source === "build").map((p) => p.code)).toEqual(["INS5101"]);
  });

  it("the status bar says the build failed, not a leftover progress line", async () => {
    await failedBuild();
    const bar = screen.getByRole("contentinfo", { name: "Status" });
    expect(within(bar).getByText(/Build failed: 1 error, 1 warning, 1 note/)).toBeInTheDocument();
    expect(within(bar).queryByText(/Building/)).not.toBeInTheDocument();
    expect(within(bar).getByText("YAML: valid")).toBeInTheDocument();
  });

  it("does not ask 'build with problems?' because of the last build's own errors", async () => {
    const h = await failedBuild();
    await userEvent.click(screen.getByRole("button", { name: "Build MSI" }));
    expect(screen.queryByText("Build with problems?")).not.toBeInTheDocument();
    await waitFor(() => expect(h.host.calls.filter((c) => c.method === "installo/build")).toHaveLength(2));
  });
});

describe("Build profile", () => {
  const WITH = PROJECT("files: [a/]\nvariables:\n  server: dev\nprofiles:\n  prod:\n    server: prod.example.com\n  staging:\n    server: stg.example.com\n");

  it("has no profile menu when the project has no profiles", async () => {
    await failedBuild();
    expect(screen.queryByRole("button", { name: "Choose the build profile" })).not.toBeInTheDocument();
  });

  it("passes the chosen profile to the build and shows it in the results", async () => {
    const h = await renderWithStub(WITH, { ...SERVER, "installo/build": () => ({ success: true, msiPath: "C:\\o\\A.msi", outputs: [], diagnostics: [] }) });
    await waitFor(() => expect(h.store.getState().languageServer).toBe(true));
    const menu = screen.getByRole("button", { name: "Choose the build profile" });
    expect(menu).toHaveTextContent("Profile: default");
    await userEvent.click(menu);
    await userEvent.click(await screen.findByRole("menuitemradio", { name: "prod" }));
    expect(screen.getByRole("button", { name: "Choose the build profile" })).toHaveTextContent("Profile: prod");
    await userEvent.click(screen.getByRole("button", { name: "Build MSI" }));
    await waitFor(() => expect(h.store.getState().lastBuild?.success).toBe(true));
    expect(h.host.calls.find((c) => c.method === "installo/build")?.params.profile).toBe("prod");
    expect(h.store.getState().lastBuild?.profile).toBe("prod");
    await act(async () => h.store.navigatePage("results"));
    expect(screen.getByText(/Profile:/, { selector: "p" })).toHaveTextContent("Profile: prod");
  });

  it("builds with the default values when none is chosen, and forgets a profile that was removed", async () => {
    const h = await renderWithStub(WITH, { ...SERVER, "installo/build": () => ({ success: true, outputs: [], diagnostics: [] }) });
    await waitFor(() => expect(h.store.getState().languageServer).toBe(true));
    await userEvent.click(screen.getByRole("button", { name: "Build MSI" }));
    await waitFor(() => expect(h.host.calls.some((c) => c.method === "installo/build")).toBe(true));
    expect(h.host.calls.find((c) => c.method === "installo/build")?.params).not.toHaveProperty("profile");
    await act(async () => h.store.setProfile("prod"));
    await act(async () => h.store.edit((d) => d.remove(["profiles", "prod"])));
    await waitFor(() => expect(screen.getByRole("button", { name: "Choose the build profile" })).toHaveTextContent("Profile: default"));
  });
});
