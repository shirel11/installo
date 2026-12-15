// Zero axe violations on Variables and assets, Translations, the exclusion picker and an open insert list, English and Hebrew.
import { act, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import type { PageId } from "../../src/doc/nav";
import { axeViolations } from "./helpers";
import { PROJECT, renderWithStub } from "./rpcStub";

const FULL = PROJECT(`files:
  - publish/
variables:
  company: Acme
assets:
  logo: res/logo.png
  guide:
    path: docs/guide.pdf
    description: The guide
ui:
  languages: [en, he]
texts:
  greeting:
    en: Welcome
    he: ברוכים הבאים
  bye:
    en: Goodbye
`);
const handlers = { "installo/resolveFiles": () => ({ files: [{ path: "a.dll", size: 1 }, { path: "a.pdb", size: 1 }], total: 2 }), "installo/readImage": () => ({ mimeType: "image/png", data: "AAAA" }) };

describe("axe: new pages", () => {
  for (const locale of ["en", "he"] as const) {
    for (const page of ["values", "texts"] as PageId[]) {
      it(`${page} (${locale})`, async () => {
        const h = await renderWithStub(FULL, handlers);
        await act(async () => {
          h.store.setLocale(locale);
          h.store.navigatePage(page);
        });
        expect(await axeViolations()).toEqual([]);
      });
    }
  }

  it("the empty pages", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    for (const page of ["values", "texts"] as PageId[]) {
      await act(async () => h.store.navigatePage(page));
      expect(await axeViolations()).toEqual([]);
    }
  });

  it("the exclusion picker and an open insert list", async () => {
    const h = await renderWithStub(FULL, handlers);
    await act(async () => h.store.navigate("files"));
    await userEvent.click(screen.getByRole("button", { name: "Choose from the files" }));
    await screen.findByRole("checkbox", { name: "Leave out a.dll" });
    expect(await axeViolations()).toEqual([]);
    await act(async () => h.store.navigatePage("values"));
    await userEvent.click(screen.getAllByRole("button", { name: "Insert a reference" })[0]!);
    await screen.findByRole("listbox");
    expect(await axeViolations()).toEqual([]);
  });
});
