import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it } from "vitest";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { inferRefType } from "../../src/components/fields";
import { PROJECT, renderWithStub } from "./rpcStub";

const docOf = (t: string) => new YamlDoc(t);
beforeEach(() => window.localStorage.clear());

describe("field types are inferred from the key", () => {
  it("maps keys to reference types", () => {
    expect(inferRefType(["drivers", 0, "feature"])).toBe("feature");
    expect(inferRefType(["urlReservations", 0, "account"])).toBe("account");
    expect(inferRefType(["ui", "logo"])).toBe("icon");
    expect(inferRefType(["scripts", 0, "condition"])).toBe("condition");
    expect(inferRefType(["services", 0, "executable"])).toBe("file");
    expect(inferRefType(["installDir"])).toBe("installDir");
    expect(inferRefType(["product", "name"])).toBe("text");
    expect(inferRefType(["firewall", 0, "port"])).toBeUndefined();
    expect(inferRefType(["configEdits", 0, "path"])).toBeUndefined();
    expect(inferRefType(["signing", "account"])).toBeUndefined();
  });
});

describe("pickers on other screens", () => {
  it("firewall port: ports the product uses, then usual ports, free typing stays", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\nurlReservations:\n  - url: http://+:9100/\n    account: Users\nfirewall:\n  - name: Agent\n    port: ''\n"));
    await act(async () => h.store.navigatePage("firewall"));
    const group = await screen.findByRole("group", { name: /Agent|Rule 1/ }).catch(() => undefined);
    void group;
    await userEvent.click((await screen.findAllByRole("button", { name: "Insert a reference" }))[0]!);
    const list = await screen.findByRole("listbox");
    expect(within(list).getByText("9100")).toBeInTheDocument();
    expect(within(list).getByText("443")).toBeInTheDocument();
    await userEvent.click(within(list).getByText("9100"));
    await userEvent.tab();
    await waitFor(() => expect(String(docOf(h.text()).get(["firewall", 0, "port"]))).toBe("9100"));
  });

  it("scheduled task definition: the XML files of the product", async () => {
    const h = await renderWithStub(PROJECT("files:\n  - source: tasks/updater.xml\nscheduledTasks:\n  - path: \\Acme\\U\n    definition: ''\n"));
    await act(async () => h.store.navigatePage("tasks"));
    const buttons = await screen.findAllByRole("button", { name: "Insert a reference" });
    await userEvent.click(buttons[buttons.length - 1]!);
    await userEvent.click(await screen.findByText("updater.xml"));
    await userEvent.tab();
    await waitFor(() => expect(docOf(h.text()).get(["scheduledTasks", 0, "definition"])).toBe("updater.xml"));
  });

  it("a feature field offers the features of the project", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\nfeatures:\n  - id: Core\n    title: Core\n  - id: Docs\n    title: Docs\ndrivers:\n  - inf: d.inf\n    feature: ''\n"));
    await act(async () => { h.store.navigatePage("drivers"); h.store.setAdvanced(true); });
    await userEvent.click(await screen.findByRole("button", { name: /More options/ }));
    const buttons = await screen.findAllByRole("button", { name: "Insert a reference" });
    await userEvent.click(buttons[buttons.length - 1]!);
    const list = await screen.findByRole("listbox");
    await waitFor(() => expect(within(list).getAllByText("Docs").length).toBeGreaterThan(0));
    expect(within(list).queryByText("[INSTALLDIR]")).toBeNull();
    await userEvent.click(within(list).getAllByText("Docs")[0]!);
    await userEvent.tab();
    await waitFor(() => expect(docOf(h.text()).get(["drivers", 0, "feature"])).toBe("Docs"));
  });
});
