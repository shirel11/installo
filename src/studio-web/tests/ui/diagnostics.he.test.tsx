import { act, render, screen, waitFor } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { DiagnosticText } from "../../src/components/DiagnosticText";
import { StudioProvider } from "../../src/state/context";
import { PROJECT, renderWithStub } from "./rpcStub";

describe("diagnostics in the UI language", () => {
  it("Hebrew UI: the Problems panel shows the YAML syntax error in Hebrew and keeps the original message", async () => {
    const h = await renderWithStub(PROJECT("files:\n\t- a/\n"));
    await act(async () => {
      h.store.setLocale("he");
      h.store.setProblemsOpen(true);
    });
    await waitFor(() => expect(screen.getAllByText(/אסור להשתמש בטאב להזחה/).length).toBeGreaterThan(0));
    expect(screen.getAllByText(/Tabs are not allowed as indentation/).length).toBeGreaterThan(0);
  });
  it("English UI: the message is shown exactly as it is", async () => {
    const h = await renderWithStub(PROJECT("files:\n\t- a/\n"));
    await act(async () => h.store.setProblemsOpen(true));
    await waitFor(() => expect(screen.getAllByText(/Tabs are not allowed as indentation/).length).toBeGreaterThan(0));
    expect(screen.queryByText(/אסור להשתמש בטאב להזחה/)).toBeNull();
    expect(h.store.getState().locale).toBe("en");
  });
  it("a server diagnostic in Hebrew: sentence, left-to-right details and the original line", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    await act(async () => h.store.setLocale("he"));
    const { container } = render(
      <StudioProvider store={h.store}>
        <DiagnosticText code="INS1002" message="Unknown key 'shortcut'. Did you mean 'shortcuts'?" />
      </StudioProvider>,
    );
    expect(container.textContent).toContain("מפתח אינו חלק מהפורמט");
    const details = [...container.querySelectorAll('bdi[dir="ltr"]')].map((e) => e.textContent);
    expect(details).toEqual(["shortcut", "shortcuts"]);
    expect(container.textContent).toContain("Unknown key 'shortcut'. Did you mean 'shortcuts'?");
  });
});
