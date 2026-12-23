import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it } from "vitest";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { installPaths, projectRegistryKeys } from "../../src/screens/system/permissionTargets";
import { PROJECT, renderWithStub } from "./rpcStub";

const docOf = (text: string) => new YamlDoc(text);
beforeEach(() => window.localStorage.clear());

const YAML = PROJECT(`files:
  - publish/
registry:
  - root: HKLM
    key: Software\\Acme\\Agent
    name: Path
    value: x
services:
  - name: AcmeAgent
    executable: AcmeAgent.exe
    account:
      user: CONTOSO\\svc-acme
permissions:
  - path: logs
    grant:
      Users: read
`);
const handlers = { "installo/resolveFiles": () => ({ files: [{ path: "AcmeAgent.exe", size: 1 }, { path: "config/app.json", size: 1 }, { path: "config/extra/x.json", size: 1 }], total: 3 }) };

describe("permission target and account pickers", () => {
  it("derives folders and registry keys", () => {
    expect(installPaths(["a/b/c.txt", "x.exe"])).toEqual({ folders: ["a", "a/b"], files: ["a/b/c.txt", "x.exe"] });
    expect(projectRegistryKeys([{ root: "HKLM", key: "Software\\Acme\\" }, { root: "HKLM", key: "Software\\Acme" }, { root: "HKCU" }])).toEqual(["HKLM\\Software\\Acme"]);
  });

  it("the target picker lists the install folder, the resolved files and folders, and common places", async () => {
    const h = await renderWithStub(YAML, handlers);
    await act(async () => h.store.navigatePage("permissions"));
    const row = (await screen.findAllByRole("row", { name: "logs: Users" }))[0]!;
    const target = within(row).getByRole("textbox", { name: "Folder or file" });
    await userEvent.click(within(row).getAllByRole("button", { name: "Insert a reference" })[0]!);
    const list = await screen.findByRole("listbox");
    await waitFor(() => expect(within(list).getByText("config/extra")).toBeInTheDocument());
    expect(within(list).getByText("[INSTALLDIR]")).toBeInTheDocument();
    expect(within(list).getByText("config/app.json")).toBeInTheDocument();
    expect(within(list).getByText("[CommonAppDataFolder]")).toBeInTheDocument();
    await userEvent.click(within(list).getByText("config/extra"));
    expect(target).toHaveValue("config/extra");
    await userEvent.tab();
    await waitFor(() => expect(docOf(h.text()).get(["permissions", 0, "path"])).toBe("config/extra"));
    // Free typing still works.
    await userEvent.clear(target);
    await userEvent.type(target, "D:\\data");
    await userEvent.tab();
    await waitFor(() => expect(docOf(h.text()).get(["permissions", 0, "path"])).toBe("D:\\data"));
  });

  it("the account picker offers well known accounts and the accounts of the services", async () => {
    const h = await renderWithStub(YAML, handlers);
    await act(async () => h.store.navigatePage("permissions"));
    const row = (await screen.findAllByRole("row", { name: "logs: Users" }))[0]!;
    await userEvent.click(within(row).getAllByRole("button", { name: "Insert a reference" })[1]!);
    const list = await screen.findByRole("listbox");
    await waitFor(() => expect(within(list).getByText("Authenticated Users")).toBeInTheDocument());
    expect(within(list).getByText("CONTOSO\\svc-acme")).toBeInTheDocument();
    expect(within(list).getByText("NT SERVICE\\AcmeAgent")).toBeInTheDocument();
    await userEvent.click(within(list).getByText("NT SERVICE\\AcmeAgent"));
    await userEvent.tab();
    await waitFor(() => expect(Object.keys(docOf(h.text()).get(["permissions", 0, "grant"]) as object)).toEqual(["NT SERVICE\\AcmeAgent"]));
  });

  it("the registry target offers the keys of the project and a service target its services", async () => {
    const h = await renderWithStub(PROJECT(YAML.slice(YAML.indexOf("files:")).replace(/permissions:[\s\S]*/, "permissions:\n  - registry: ''\n    grant:\n      Users: read\n  - service: ''\n    grant:\n      Users: start-stop\n")), handlers);
    await act(async () => h.store.navigatePage("permissions"));
    // The rows arrive one by one: wait for the row that holds the field, not for the first row of any kind.
    const rowWith = (name: string) =>
      waitFor(() => {
        const row = screen.getAllByRole("row").find((r) => within(r).queryByRole("textbox", { name }));
        expect(row).toBeDefined();
        return row!;
      });
    const reg = await rowWith("Registry key");
    await userEvent.click(within(reg).getAllByRole("button", { name: "Insert a reference" })[0]!);
    expect(await screen.findByText("HKLM\\Software\\Acme\\Agent")).toBeInTheDocument();
    await userEvent.keyboard("{Escape}");
    const svc = await rowWith("Service name");
    await userEvent.click(within(svc).getAllByRole("button", { name: "Insert a reference" })[0]!);
    expect(await screen.findByText("AcmeAgent")).toBeInTheDocument();
  });

  it("detailed rights live under More options", async () => {
    const h = await renderWithStub(YAML, handlers);
    await act(async () => {
      h.store.navigatePage("permissions");
      h.store.setAdvanced(true);
    });
    await userEvent.click(await screen.findByRole("button", { name: /More options/ }));
    const box = await screen.findByRole("textbox", { name: "Detailed rights of logs: Users" });
    await userEvent.clear(box);
    await userEvent.type(box, "readData, writeData{Enter}");
    await waitFor(() => expect(docOf(h.text()).get(["permissions", 0, "grant", "Users"])).toEqual(["readData", "writeData"]));
  });
});
