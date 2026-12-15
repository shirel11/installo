import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it } from "vitest";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { axeViolations } from "./helpers";
import { PROJECT, renderWithStub, type RpcHandler } from "./rpcStub";

const docOf = (text: string) => new YamlDoc(text);

beforeEach(() => window.localStorage.clear());

const SERVER: Record<string, RpcHandler> = { "installo/version": () => ({ protocolVersion: "1.1" }) };

async function withServer(text: string, handlers: Record<string, RpcHandler> = {}, picks: string[] = []) {
  const h = await renderWithStub(text, { ...SERVER, ...handlers }, picks);
  await waitFor(() => expect(h.store.getState().languageServer).toBe(true));
  return h;
}

describe("Overview: checklist, suggestions and the last build", () => {
  it("lists every step with friendly text instead of raw terms, and the next step", async () => {
    const h = await renderWithStub(PROJECT("scope: perMachine\nplatform: x64\nfiles: [a/]\nservices:\n  - name: Svc\n    executable: svc.exe\noutputs:\n  intune: true\n"));
    await act(async () => h.store.navigatePage("overview"));
    const list = screen.getByRole("list", { name: "Checklist" });
    for (const name of ["Product details", "Files to install", "Shortcuts", "Prerequisites", "Installer screens", "System changes", "Signing", "Output formats"]) {
      expect(within(list).getByRole("button", { name: `Open ${name}` })).toBeInTheDocument();
    }
    expect(screen.getByText(/For all users on 64-bit/)).toBeInTheDocument();
    expect(screen.queryByText(/perMachine/)).not.toBeInTheDocument();
    expect(within(list).getByText(/Also writes: Intune package/)).toBeInTheDocument();
    expect(screen.getByText(/Next: Shortcuts|Everything required is set/)).toBeInTheDocument();
  });

  it("adds a suggestion into the right section and remembers a dismissal", async () => {
    const h = await withServer(PROJECT("files:\n  - source: publish/\n"), {
      "installo/suggest": (p) => ({
        suggestions: [
          { kind: "prerequisite", title: ".NET 8 Desktop Runtime", reason: "The runtime config asks for 8.0.", yaml: `prerequisites:\n  - dotnet-desktop-8\n  # ${String(p.publishDir)}\n`, confidence: "high", section: "prerequisites" },
          { kind: "signing", title: "Sign the program files", reason: "No signature found.", yaml: "signing:\n  provider: certificateStore\n", confidence: "low", section: "signing" },
        ],
      }),
    });
    await act(async () => h.store.navigatePage("overview"));
    expect(await screen.findByText(".NET 8 Desktop Runtime")).toBeInTheDocument();
    expect(h.host.calls.find((c) => c.method === "installo/suggest")?.params.publishDir).toBe("publish/");
    expect(screen.getByText(/A guess/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Add: .NET 8 Desktop Runtime" }));
    await waitFor(() => expect(docOf(h.text()).get(["prerequisites"])).toEqual(["dotnet-desktop-8"]));
    expect(screen.queryByText(".NET 8 Desktop Runtime")).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Dismiss: Sign the program files" }));
    expect(screen.queryByText("Sign the program files")).not.toBeInTheDocument();
    expect(h.store.getState().dismissedSuggestions).toContain("signing:Sign the program files");
    expect(docOf(h.text()).has(["signing"])).toBe(false);
  });

  it("merges a snippet into a list that already exists without repeating its items", async () => {
    const h = await withServer(PROJECT("files: [publish/]\nprerequisites:\n  - dotnet-desktop-8\n"), {
      "installo/suggest": () => ({ suggestions: [{ kind: "prerequisite", title: "More runtimes", reason: "r", yaml: "prerequisites:\n  - dotnet-desktop-8\n  - vcredist-x64\n", confidence: "high", section: "prerequisites" }] }),
    });
    await act(async () => h.store.navigatePage("overview"));
    await userEvent.click(await screen.findByRole("button", { name: "Add: More runtimes" }));
    await waitFor(() => expect(docOf(h.text()).get(["prerequisites"])).toEqual(["dotnet-desktop-8", "vcredist-x64"]));
  });

  it("shows the last build with its files and a way to the results", async () => {
    const h = await withServer(PROJECT("files: [a/]\n"), { "installo/build": () => ({ success: true, msiPath: "C:\\out\\Acme.msi", outputs: ["C:\\out\\guide.md"], diagnostics: [] }) });
    await act(async () => h.store.navigatePage("overview"));
    expect(screen.getByText(/Not built yet/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Build MSI" }));
    await waitFor(() => expect(h.store.getState().lastBuild?.success).toBe(true));
    const files = screen.getByRole("list", { name: "Output files" });
    expect(within(files).getByText("C:\\out\\Acme.msi")).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Open Acme.msi" }));
    await userEvent.click(screen.getByRole("button", { name: "See the full results" }));
    expect(h.store.getState().page).toBe("results");
  });
});

describe("Build results", () => {
  const FIX = {
    code: "INS1002",
    title: "Rename to files",
    diagnostic: { code: "INS1002", range: { start: { line: 5, character: 0 }, end: { line: 5, character: 5 } } },
    edits: [{ range: { start: { line: 5, character: 0 }, end: { line: 5, character: 5 } }, newText: "files" }],
  };

  it("lists failed diagnostics by severity, explains a code inline and applies a quick fix", async () => {
    const h = await withServer(PROJECT("filez: [a/]\n"), {
      "installo/build": () => ({
        success: false,
        outputs: [],
        diagnostics: [
          { code: "INS1002", severity: "error", message: "Unknown key filez.", range: { start: { line: 5, character: 0 }, end: { line: 5, character: 5 } } },
          { code: "INS5101", severity: "warning", message: "App.exe is not signed." },
        ],
      }),
      "installo/explain": (p) => ({ kind: "code", found: true, code: p.code, meaning: "The key is not part of the schema." }),
      "installo/quickFixes": () => ({ fixes: [FIX] }),
    });
    await act(async () => h.store.navigatePage("results"));
    expect(screen.getByText(/Nothing has been built yet/)).toBeInTheDocument();
    await waitFor(() => expect(h.store.getState().problems.length).toBeGreaterThan(0));
    await userEvent.click(screen.getByRole("button", { name: "Build MSI" }));
    await userEvent.click(await screen.findByRole("button", { name: "Build anyway", hidden: true })); // the project has an unknown key
    await waitFor(() => expect(h.store.getState().lastBuild?.success).toBe(false));
    expect(screen.getByText("The build failed")).toBeInTheDocument();
    const errors = await screen.findByRole("group", { name: "Errors (1)" });
    expect(screen.getByRole("group", { name: "Warnings (1)" })).toBeInTheDocument();
    expect(within(errors).getByText("Unknown key filez.")).toBeInTheDocument();
    expect(within(errors).getByRole("button", { name: "Go to field" })).toBeInTheDocument();

    await userEvent.click(within(errors).getByRole("button", { name: "Why INS1002" }));
    expect(await within(errors).findByText("The key is not part of the schema.")).toBeInTheDocument();
    expect(h.host.calls.some((c) => c.method === "installo/explain" && c.params.code === "INS1002")).toBe(true);

    await userEvent.click(await within(errors).findByRole("button", { name: "Fix: Rename to files" }));
    await waitFor(() => expect(h.text()).toContain("files: [a/]"));
    expect(h.text()).not.toContain("filez");
    // A warning without a quick fix has no Fix button.
    expect(within(screen.getByRole("group", { name: "Warnings (1)" })).queryByRole("button", { name: /^Fix/ })).not.toBeInTheDocument();
  });

  it("shows the steps while building and the output files after", async () => {
    let finish: (v: unknown) => void = () => undefined;
    const h = await withServer(PROJECT("files: [a/]\n"), { "installo/build": () => new Promise((r) => (finish = r)) as never });
    await act(async () => h.store.navigatePage("results"));
    await userEvent.click(screen.getByRole("button", { name: "Build MSI" }));
    await act(async () => {
      const listeners = (h.host as unknown as { listeners: Set<(m: unknown) => void> }).listeners;
      for (const l of listeners) l({ type: "notification", method: "installo/progress", params: { operation: "build", step: 2, total: 8, message: "Resolving files" } });
    });
    expect(await screen.findByText("Step 2 of 8")).toBeInTheDocument();
    expect(screen.getByText("Resolving files")).toBeInTheDocument();
    await act(async () => finish({ success: true, msiPath: "C:\\out\\A.msi", outputs: [], diagnostics: [] }));
    expect(await screen.findByText("The build succeeded")).toBeInTheDocument();
    expect(within(screen.getByRole("list", { name: "Output files" })).getByText("C:\\out\\A.msi")).toBeInTheDocument();
  });

  it("runs Validate and the Windows Sandbox test, and says what the test does", async () => {
    const h = await withServer(PROJECT("files: [a/]\n"), {
      "installo/model": () => ({ ok: true, diagnostics: [] }),
      "installo/test": () => ({ started: true, success: false, steps: [{ name: "install", exitCode: 0, succeeded: true }, { name: "uninstall", exitCode: 3, succeeded: false }], leftovers: ["C:\\Program Files\\Acme"], diagnostics: [{ code: "INS7003", severity: "error", message: "Left over after uninstall." }] }),
    });
    await act(async () => h.store.navigatePage("results"));
    expect(screen.getByText(/throwaway copy of Windows/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Validate" }));
    await waitFor(() => expect(h.host.calls.some((c) => c.method === "installo/model")).toBe(true));
    await userEvent.click(screen.getByRole("button", { name: "Test in Windows Sandbox" }));
    expect(await screen.findByText("The test found problems")).toBeInTheDocument();
    expect(screen.getByText("C:\\Program Files\\Acme")).toBeInTheDocument();
    expect(screen.getByText("Left over after uninstall.")).toBeInTheDocument();
    expect(h.host.calls.find((c) => c.method === "installo/test")?.params.uri).toBe(h.store.getState().uri);
  });

  it("disables the sandbox test with an explanation when there is no server", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await act(async () => h.store.navigatePage("results"));
    const b = screen.getByRole("button", { name: "Test in Windows Sandbox" });
    expect(b).toHaveAttribute("aria-disabled", "true");
    expect(await axeViolations()).toEqual([]);
  });

  it("puts Why and Fix on the rows of the Problems panel", async () => {
    const h = await withServer(PROJECT("filez: [a/]\n"), {
      "installo/explain": () => ({ found: true, meaning: "Not a key of the schema." }),
      "installo/quickFixes": () => ({ fixes: [FIX] }),
    });
    await act(async () =>
      (h.store as unknown as { setHostDiagnostics: (d: unknown) => void }).setHostDiagnostics([
        { code: "INS1002", severity: 1, message: "Unknown key filez.", range: { start: { line: 5, character: 0 }, end: { line: 5, character: 5 } } },
      ]),
    );
    const panel = screen.getByRole("region", { name: "Problems" });
    await userEvent.click(await within(panel).findByRole("button", { name: "Why INS1002" }));
    expect(await within(panel).findByText("Not a key of the schema.")).toBeInTheDocument();
    await userEvent.click(await within(panel).findByRole("button", { name: "Fix: Rename to files" }));
    await waitFor(() => expect(h.text()).toContain("files: [a/]"));
  });
});

describe("Distribute sub-pages reach every key", () => {
  it("signing: methods as radio rows with a line each, only the chosen method's fields", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await act(async () => h.store.navigatePage("signing"));
    expect(screen.getByText(/The MSI is not signed/)).toBeInTheDocument();
    for (const n of ["Do not sign", "A certificate in the Windows store", "A PFX file", "Azure Artifact Signing", "A custom command"]) expect(screen.getByRole("radio", { name: n })).toBeInTheDocument();
    expect(screen.getByText(/Microsoft's cloud signing service/)).toBeInTheDocument();
    expect(screen.queryByRole("textbox", { name: /^PFX file/ })).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole("radio", { name: "A PFX file" }));
    await waitFor(() => expect(docOf(h.text()).get(["signing"])).toEqual({ provider: "pfxFile" }));
    expect(await screen.findByRole("textbox", { name: /^PFX file/ })).toBeInTheDocument();
    expect(screen.queryByRole("textbox", { name: /^Certificate thumbprint/ })).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole("radio", { name: "Do not sign" }));
    await waitFor(() => expect(docOf(h.text()).has(["signing"])).toBe(false));
  });

  it("outputs: a row with a switch and a line for each of the eight outputs, options only while on", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await act(async () => h.store.navigatePage("outputs"));
    for (const n of [/IT deployment guide/, /Intune package/, /winget manifests/, /MSIX package/, /bill of materials/, /PSAppDeployToolkit/, /Answer file/]) expect(screen.getByRole("switch", { name: n })).toBeInTheDocument();
    expect(screen.getByText(/For companies that deploy with Microsoft Intune/)).toBeInTheDocument();
    expect(screen.queryByRole("textbox", { name: /^winget package id/ })).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole("switch", { name: /winget manifests/ }));
    await waitFor(() => expect(docOf(h.text()).get(["outputs", "winget"])).toBe(true));
    expect(await screen.findByRole("textbox", { name: /^winget package id/ })).toBeInTheDocument();
    await userEvent.click(screen.getByRole("switch", { name: /bill of materials/ }));
    expect(await screen.findByRole("combobox", { name: /^SBOM format/ })).toBeInTheDocument();
    await userEvent.click(screen.getByRole("switch", { name: /MSIX package/ }));
    await waitFor(() => expect(docOf(h.text()).get(["outputs", "msix"])).toBe(true));
    await userEvent.click(screen.getByRole("switch", { name: /IT deployment guide/ }));
    await waitFor(() => expect(docOf(h.text()).get(["outputs", "guide"])).toBe(false));
    expect(await axeViolations()).toEqual([]);
  });

  it("updates: feed, channel, public key and check on start", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"), {}, ["keys/update-public.pem"]);
    await act(async () => h.store.navigatePage("updates"));
    expect(screen.getByText(/Updates are off/)).toBeInTheDocument();
    const feed = screen.getByRole("textbox", { name: /^Feed address/ });
    await userEvent.type(feed, "https://example.com/acme/feed.json");
    await userEvent.tab();
    await waitFor(() => expect(docOf(h.text()).get(["updates", "feed"])).toBe("https://example.com/acme/feed.json"));
    await userEvent.type(screen.getByRole("textbox", { name: /^Release channel/ }), "beta");
    await userEvent.tab();
    await waitFor(() => expect(docOf(h.text()).get(["updates", "channel"])).toBe("beta"));
    await userEvent.click(screen.getByRole("button", { name: "Browse for Public key file" }));
    await waitFor(() => expect(docOf(h.text()).get(["updates", "publicKey"])).toBe("keys/update-public.pem"));
    const sw = screen.getByRole("switch", { name: /look for updates when it starts/ });
    expect(sw).toBeChecked();
    await userEvent.click(sw);
    await waitFor(() => expect(docOf(h.text()).get(["updates", "checkOnStart"])).toBe(false));
    await userEvent.click(screen.getByRole("switch", { name: /look for updates when it starts/ }));
    await waitFor(() => expect(docOf(h.text()).has(["updates", "checkOnStart"])).toBe(false));
  });

  it("the group lists Build results, the config pages and Tools; test expectations are advanced", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await act(async () => h.store.navigatePage("signing"));
    const nav = within(screen.getByRole("navigation", { name: "Project sections" }));
    for (const n of ["Build results", "Signing", "Output formats", "Updates", "Profiles", "Tools"]) expect(nav.getByRole("button", { name: n })).toBeInTheDocument();
    expect(nav.queryByRole("button", { name: "Test expectations" })).not.toBeInTheDocument();
    await act(async () => h.store.setAdvanced(true));
    expect(nav.getByRole("button", { name: "Test expectations" })).toBeInTheDocument();
  });
});

describe("Tools call the right rpc", () => {
  const typeInto = async (region: HTMLElement, label: RegExp, value: string) => userEvent.type(within(region).getByRole("textbox", { name: label }), value);
  const region = (name: string) => screen.getByRole("region", { name });

  it("analyzes an install log and shows the findings", async () => {
    const h = await withServer(PROJECT("files: [a/]\n"), {
      "installo/analyzeLog": () => ({ outcome: "failed", primaryError: { code: 1920, message: "Service failed to start.", line: 40 }, explanation: { code: 1920, title: "A service did not start", explanation: "Windows could not start it.", fix: "Check the account." }, filesInUse: [] }),
    }, ["C:\\logs\\install.log"]);
    await act(async () => h.store.navigatePage("tools"));
    const r = region("Analyze an install log");
    await userEvent.click(within(r).getByRole("button", { name: "Browse for Log file" }));
    await waitFor(() => expect(within(r).getByRole("textbox", { name: /^Log file/ })).toHaveValue("C:\\logs\\install.log"));
    await userEvent.click(within(r).getByRole("button", { name: "Run" }));
    expect(await within(r).findByText("The install failed")).toBeInTheDocument();
    expect(within(r).getByText("A service did not start")).toBeInTheDocument();
    expect(within(r).getByText(/Check the account/)).toBeInTheDocument();
    expect(h.host.calls.find((c) => c.method === "installo/analyzeLog")?.params).toEqual({ path: "C:\\logs\\install.log" });
  });

  it("runs the environment check", async () => {
    const h = await withServer(PROJECT("files: [a/]\n"), {
      "installo/doctor": () => ({ kind: "environment", healthy: false, checks: [{ id: "sandbox", title: "Windows Sandbox", status: "warning", detail: "Not turned on.", needed: "test", fix: "Turn it on." }] }),
    });
    await act(async () => h.store.navigatePage("tools"));
    await userEvent.click(within(region("Environment check")).getByRole("button", { name: "Run" }));
    expect(await screen.findByText("Windows Sandbox")).toBeInTheDocument();
    expect(screen.getByText(/Turn it on/)).toBeInTheDocument();
    expect(h.host.calls.some((c) => c.method === "installo/doctor")).toBe(true);
  });

  it("patch, transform and feed are advanced and send their parameters", async () => {
    const h = await withServer(PROJECT("files: [a/]\n"), {
      "installo/patch": () => ({ success: true, outputPath: "out/a.msp", diagnostics: [] }),
      "installo/transform": () => ({ success: true, outputPath: "out/a.mst", diagnostics: [] }),
      "installo/feed": () => ({ success: true, feedPath: "feed.json", signaturePath: "feed.json.sig", version: "1.0.1", sha256: "abc", size: 10 }),
    });
    await act(async () => h.store.navigatePage("tools"));
    expect(screen.queryByRole("region", { name: "Create a patch" })).not.toBeInTheDocument();
    await act(async () => h.store.setAdvanced(true));

    let r = region("Create a patch");
    expect(within(r).getByRole("button", { name: "Run" })).toHaveAttribute("aria-disabled", "true");
    await typeInto(r, /^Old MSI/, "old.msi");
    await typeInto(r, /^New MSI/, "new.msi");
    await typeInto(r, /^Patch file to write/, "out/a.msp");
    await userEvent.click(within(r).getByRole("button", { name: "Run" }));
    expect(await within(r).findByText("The patch was created")).toBeInTheDocument();
    expect(h.host.calls.find((c) => c.method === "installo/patch")?.params).toEqual({ baseline: "old.msi", target: "new.msi", output: "out/a.msp" });

    r = region("Create a transform");
    await typeInto(r, /^MSI file/, "app.msi");
    await typeInto(r, /^Transform file to write/, "out/a.mst");
    await typeInto(r, /^Properties to set/, "SERVER=db1");
    await userEvent.click(within(r).getByRole("button", { name: "Run" }));
    expect(await within(r).findByText("The transform was created")).toBeInTheDocument();
    expect(h.host.calls.find((c) => c.method === "installo/transform")?.params).toEqual({ msi: "app.msi", output: "out/a.mst", set: { SERVER: "db1" } });

    r = region("Publish an update feed");
    await typeInto(r, /^MSI file/, "app.msi");
    await typeInto(r, /^Where the MSI will be downloaded from/, "https://example.com/app.msi");
    await typeInto(r, /^Environment variable name/, "FEED_KEY");
    await userEvent.click(within(r).getByRole("button", { name: "Run" }));
    expect(await within(r).findByText("The feed was written")).toBeInTheDocument();
    expect(h.host.calls.find((c) => c.method === "installo/feed")?.params).toEqual({ msi: "app.msi", url: "https://example.com/app.msi", keyEnv: "FEED_KEY" });
    expect(within(r).getByText("abc")).toBeInTheDocument();
  });

  it("without a server the run buttons are disabled with an explanation", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await act(async () => h.store.navigatePage("tools"));
    expect(within(region("Environment check")).getByRole("button", { name: "Run" })).toHaveAttribute("aria-disabled", "true");
    expect(await axeViolations()).toEqual([]);
  });
});

describe("Start: import an existing installer and server templates", () => {
  it("imports, shows the findings and opens the YAML as the project", async () => {
    const YAML = "schemaVersion: 1\nproduct:\n  name: Imported\n  manufacturer: Acme\n  version: 2.0.0\n  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93\nfiles:\n  - source: bin/\n";
    const h = await withServer("", {
      "installo/import": () => ({ success: true, yaml: YAML, report: "# Report", diagnostics: [{ code: "INS9001", severity: "warning", message: "A custom action was not imported." }] }),
    }, ["Setup.vdproj"]);
    expect(h.store.getState().screen).toBe("start");
    await userEvent.selectOptions(screen.getByRole("combobox", { name: "It is a" }), "vdproj");
    await userEvent.click(screen.getByRole("button", { name: "Choose a file..." }));
    expect(await screen.findByText("The installer was imported.")).toBeInTheDocument();
    expect(screen.getByText("A custom action was not imported.")).toBeInTheDocument();
    expect(screen.getByText("0 errors, 1 warning, 0 notes.")).toBeInTheDocument();
    expect(h.host.calls.find((c) => c.method === "installo/import")?.params).toMatchObject({ kind: "vdproj", path: "Setup.vdproj" });
    await userEvent.click(screen.getByRole("button", { name: "Open as the project" }));
    await waitFor(() => expect(h.text()).toBe(YAML));
    await waitFor(() => expect(h.store.getState().page).toBe("overview"));
  });

  it("a failed import can be left without touching the document", async () => {
    const h = await withServer("", { "installo/import": () => ({ success: false, yaml: "", diagnostics: [{ code: "INS9900", severity: "error", message: "Not an MSI." }] }) }, ["x.msi"]);
    await userEvent.click(screen.getByRole("button", { name: "Choose a file..." }));
    expect(await screen.findByText("The installer could not be imported completely.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Open as the project" })).toBeDisabled();
    await userEvent.click(screen.getByRole("button", { name: "Back" }));
    expect(screen.getByRole("button", { name: "Choose a file..." })).toBeInTheDocument();
    expect(h.text()).toBe("");
  });

  it("the import button is disabled without a server", async () => {
    await renderWithStub("");
    expect(screen.getByRole("button", { name: "Choose a file..." })).toHaveAttribute("aria-disabled", "true");
  });

  it("offers the templates of the server that the wizard does not cover, and creates a project from one", async () => {
    const h = await withServer("", {
      "installo/templates": () => ({ templates: [{ id: "blank", title: "Blank project", description: "A minimal starter" }, { id: "wpf", title: "WPF", description: "covered" }] }),
      "installo/init": (p) => ({ yaml: `product:\n  name: ${String(p.name)}\n  manufacturer: ${String(p.manufacturer)}\n  version: 1.0.0\nfiles: []\n`, upgradeCode: "x" }),
    });
    expect(await screen.findByText("Blank project")).toBeInTheDocument();
    expect(screen.queryByText("covered")).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Use the template Blank project" }));
    await userEvent.type(screen.getByRole("textbox", { name: /^Product name/ }), "Hello");
    await userEvent.type(screen.getByRole("textbox", { name: /^Company/ }), "Acme");
    await userEvent.click(screen.getByRole("button", { name: "Create project" }));
    await waitFor(() => expect(docOf(h.text()).get(["product", "name"])).toBe("Hello"));
    expect(h.host.calls.find((c) => c.method === "installo/init")?.params).toEqual({ template: "blank", name: "Hello", manufacturer: "Acme" });
  });
});
