import { act, fireEvent, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { YamlDoc } from "../../src/doc/yamlDoc";
import { countRefs, renameWithRefs } from "../../src/state/refEdits";
import { addKeyEdits, isRtlCulture, parseCsv, readCsv, readTexts, setCellEdits, toCsv } from "../../src/screens/texts/textsModel";
import { PROJECT, renderWithStub } from "./rpcStub";

const BASE = `variables:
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
  brand: Acme
  bye:
    en: Goodbye
product:
  name: \${text:greeting}
`;
const docOf = (t: string) => new YamlDoc(t);

describe("text model", () => {
  const doc = docOf(PROJECT(BASE.replace(/^product:[\s\S]*$/m, "")));
  const rows = readTexts(doc.get(["texts"]), ["en", "he"]);
  it("reads rows, plain strings and missing translations", () => {
    expect(rows.map((r) => r.key)).toEqual(["greeting", "brand", "bye"]);
    expect(rows[1]).toMatchObject({ plain: true, missing: [] });
    expect(rows[2]!.missing).toEqual(["he"]);
  });
  it("knows right to left languages", () => {
    expect(isRtlCulture("he")).toBe(true);
    expect(isRtlCulture("ar")).toBe(true);
    expect(isRtlCulture("pt-BR")).toBe(false);
  });
  it("edits a cell: set, convert a plain string, remove", () => {
    const apply = (d: YamlDoc, edits: ReturnType<typeof setCellEdits>) => {
      let t = d.text;
      for (const e of [...edits].sort((a, b) => b.offset - a.offset)) t = t.slice(0, e.offset) + e.text + t.slice(e.offset + e.length);
      return docOf(t);
    };
    let d = apply(doc, setCellEdits(doc, "bye", "he", "להתראות", ["en", "he"]));
    expect(d.get(["texts", "bye"])).toEqual({ en: "Goodbye", he: "להתראות" });
    d = apply(d, setCellEdits(d, "brand", "he", "אקמה", ["en", "he"]));
    expect(d.get(["texts", "brand"])).toEqual({ en: "Acme", he: "אקמה" });
    d = apply(d, setCellEdits(d, "brand", "he", "", ["en", "he"]));
    expect(d.get(["texts", "brand"])).toEqual({ en: "Acme" });
    d = apply(d, addKeyEdits(d, "fresh"));
    expect(d.get(["texts", "fresh"])).toBe("");
  });
  it("round trips CSV with quotes, commas and Hebrew", () => {
    const csv = toCsv([{ key: "a", plain: false, values: { en: 'Say "hi", ok', he: "שלום" }, missing: [] }], ["en", "he"]);
    expect(csv.startsWith("\uFEFF")).toBe(true);
    expect(parseCsv(csv)).toEqual([["key", "en", "he"], ["a", 'Say "hi", ok', "שלום"]]);
    const r = readCsv("key;en;fr\r\nx;Hello;Salut\r\n", ["en", "he"]);
    expect(r.cells).toEqual([{ key: "x", culture: "en", value: "Hello" }]);
    expect(r.ignored).toEqual(["fr"]);
  });
});

describe("rename with references", () => {
  it("renames the key and every reference but not escaped ones", () => {
    const t = `texts:\n  old: A\nui:\n  x: "\${text:old} and \${ text:old } and $\${text:old}"\n  y: \${text:older}\n`;
    const d = docOf(t);
    let out = t;
    for (const e of [...renameWithRefs(d, "texts", "old", "new")].sort((a, b) => b.offset - a.offset)) out = out.slice(0, e.offset) + e.text + out.slice(e.offset + e.length);
    expect(out).toContain("  new: A");
    expect(out).toContain("${text:new} and ${text:new} and $${text:old}");
    expect(out).toContain("${text:older}");
    expect(countRefs(t, "texts", "old")).toBe(2);
  });
});

describe("Variables and assets page", () => {
  const withUse = PROJECT(`variables:\n  company: Acme\nassets:\n  logo: res/logo.png\n  guide:\n    path: docs/guide.pdf\n    description: The guide\nui:\n  logo: \${asset:logo}\nproduct2: x\n`.replace("product2: x\n", ""));

  it("lists variables and assets with type, description and where they are used", async () => {
    const h = await renderWithStub(withUse, { "installo/readImage": () => ({ mimeType: "image/png", data: "AAAA" }) });
    await act(async () => h.store.navigatePage("values"));
    expect(screen.getByRole("heading", { level: 2, name: "Variables and assets" })).toBeInTheDocument();
    const logo = screen.getByRole("group", { name: "Asset logo" });
    expect(within(logo).getByText(/Image - Used once/)).toBeInTheDocument();
    expect(within(logo).getByRole("img", { name: "Preview of logo" })).toBeInTheDocument();
    const guide = screen.getByRole("group", { name: "Asset guide" });
    expect(within(guide).getByText(/File - Not used yet/)).toBeInTheDocument();
    expect(within(guide).getByRole("textbox", { name: "What it is for (optional): guide" })).toHaveValue("The guide");
    expect(screen.getByRole("group", { name: "Variable company" })).toBeInTheDocument();
  });

  it("adds an asset from a picked file and edits its description", async () => {
    const h = await renderWithStub(PROJECT(""), {}, ["assets\\app icon.ico"]);
    await act(async () => h.store.navigatePage("values"));
    await userEvent.click(screen.getByRole("button", { name: "Add an asset" }));
    await waitFor(() => expect(docOf(h.text()).get(["assets"])).toEqual({ app_icon: "assets/app icon.ico" }));
    const row = await screen.findByRole("group", { name: "Asset app_icon" });
    await userEvent.type(within(row).getByRole("textbox", { name: "What it is for (optional): app_icon" }), "Main icon");
    fireEvent.blur(within(row).getByRole("textbox", { name: "What it is for (optional): app_icon" }));
    await waitFor(() => expect(docOf(h.text()).get(["assets", "app_icon"])).toEqual({ path: "assets/app icon.ico", description: "Main icon" }));
  });

  it("deleting an asset that is in use asks first and can clear the references", async () => {
    const h = await renderWithStub(withUse);
    await act(async () => h.store.navigatePage("values"));
    await userEvent.click(screen.getByRole("button", { name: "Remove logo" }));
    const dialog = await screen.findByRole("dialog", { hidden: true }, { timeout: 5000 });
    expect(dialog).toHaveTextContent(/used 1 time/);
    expect(h.text()).toContain("logo: res/logo.png");
    await userEvent.click(within(dialog).getByRole("button", { name: "Cancel", hidden: true }));
    await waitFor(() => expect(screen.queryByRole("dialog", { hidden: true })).toBeNull(), { timeout: 5000 });
    expect(h.text()).toContain("logo: res/logo.png");
    await userEvent.click(screen.getByRole("button", { name: "Remove logo" }));
    await userEvent.click(await screen.findByRole("button", { name: "Delete and clear 1 reference", hidden: true }, { timeout: 5000 }));
    await waitFor(() => expect(h.text()).not.toContain("res/logo.png"));
    expect(h.text()).not.toContain("${asset:logo}");
  });

  it("renaming an asset rewrites its references", async () => {
    const h = await renderWithStub(withUse);
    await act(async () => h.store.navigatePage("values"));
    const box = within(screen.getByRole("group", { name: "Asset logo" })).getByRole("textbox", { name: "Asset name: logo" });
    await userEvent.clear(box);
    await userEvent.type(box, "brandlogo{Enter}");
    await waitFor(() => expect(h.text()).toContain("logo: ${asset:brandlogo}"));
    expect(h.text()).toContain("  brandlogo: res/logo.png");
  });

  it("rejects a name that is taken or invalid", async () => {
    const h = await renderWithStub(withUse);
    await act(async () => h.store.navigatePage("values"));
    const box = within(screen.getByRole("group", { name: "Asset logo" })).getByRole("textbox", { name: "Asset name: logo" });
    await userEvent.clear(box);
    await userEvent.type(box, "guide{Enter}");
    expect(await screen.findByText("Another entry already has this name.")).toBeInTheDocument();
    expect(h.text()).toContain("  logo: res/logo.png");
  });

  it("adds, edits and removes a variable, and the value input offers references", async () => {
    const h = await renderWithStub(PROJECT("variables:\n  server: a.example.com\n"));
    await act(async () => h.store.navigatePage("values"));
    await userEvent.click(screen.getByRole("button", { name: "Add a variable" }));
    await waitFor(() => expect(Object.keys(docOf(h.text()).get(["variables"]) as object)).toEqual(["server", "NAME"]));
    const value = screen.getByRole("textbox", { name: "Default value: NAME" });
    await userEvent.click(within(screen.getByRole("group", { name: "Variable NAME" })).getByRole("button", { name: "Insert a reference" }));
    await userEvent.click(await screen.findByText("${git.tag}"));
    expect(value).toHaveValue("${git.tag}");
    await waitFor(() => expect(docOf(h.text()).get(["variables", "NAME"])).toBe("${git.tag}"));
    await userEvent.click(screen.getByRole("button", { name: "Remove NAME" }));
    await waitFor(() => expect(docOf(h.text()).has(["variables", "NAME"])).toBe(false));
  });

  it("no longer shows variables on the build page, only profiles", async () => {
    const h = await renderWithStub(PROJECT("variables:\n  a: b\n"));
    await act(async () => h.store.navigatePage("variables"));
    expect(screen.getByRole("heading", { level: 2, name: "Profiles" })).toBeInTheDocument();
    expect(screen.queryByRole("group", { name: "Variable a" })).toBeNull();
  });
});

describe("Translations page", () => {
  const P = () => PROJECT(`ui:\n  languages: [en, he]\ntexts:\n  greeting:\n    en: Welcome\n    he: ברוכים הבאים\n  bye:\n    en: Goodbye\n  brand: Acme\npages:\n  - id: p1\n    title: \${text:greeting}\n    blocks:\n      - text: \${text:greeting}\n`);

  it("shows keys as rows and languages as columns, with Hebrew cells right to left", async () => {
    const h = await renderWithStub(P());
    await act(async () => h.store.navigatePage("texts"));
    const table = screen.getByRole("table", { name: "Translations" });
    expect(within(table).getAllByRole("columnheader").map((c) => c.textContent)).toEqual(expect.arrayContaining([expect.stringContaining("English"), expect.stringContaining("עברית")]));
    expect(screen.getByRole("textbox", { name: /^greeting: .*עברית/ })).toHaveAttribute("dir", "rtl");
    expect(screen.getByRole("textbox", { name: /^greeting: English/ })).toHaveAttribute("dir", "ltr");
    expect(screen.getByRole("textbox", { name: /^greeting: English/ })).toHaveValue("Welcome");
    expect(screen.getByText("Used 2 times")).toBeInTheDocument();
  });

  it("edits a cell inline and writes it to texts", async () => {
    const h = await renderWithStub(P());
    await act(async () => h.store.navigatePage("texts"));
    const cell = screen.getByRole("textbox", { name: /^bye: .*עברית/ });
    await userEvent.type(cell, "להתראות{Enter}");
    await waitFor(() => expect(docOf(h.text()).get(["texts", "bye"])).toEqual({ en: "Goodbye", he: "להתראות" }));
  });

  it("filters to missing translations", async () => {
    await renderWithStub(P());
    const h = await renderWithStub(P());
    await act(async () => h.store.navigatePage("texts"));
    await userEvent.click(screen.getByRole("switch", { name: /Only missing translations \(1\)/ }));
    expect(screen.getAllByRole("textbox", { name: /^bye:/ }).length).toBe(2);
    expect(screen.queryByRole("textbox", { name: /^greeting:/ })).toBeNull();
  });

  it("adds a key, renames a key (references follow) and deletes a key", async () => {
    const h = await renderWithStub(P());
    await act(async () => h.store.navigatePage("texts"));
    await userEvent.click(screen.getByRole("button", { name: "Add a text key" }));
    await waitFor(() => expect(docOf(h.text()).has(["texts", "text1"])).toBe(true));
    const key = screen.getByRole("textbox", { name: "Text key: greeting" });
    await userEvent.clear(key);
    await userEvent.type(key, "hello{Enter}");
    await waitFor(() => expect(docOf(h.text()).has(["texts", "hello"])).toBe(true));
    expect(docOf(h.text()).has(["texts", "greeting"])).toBe(false);
    expect(h.text()).toContain("title: ${text:hello}");
    expect(h.text()).toContain("- text: ${text:hello}");
    expect(h.text()).not.toContain("text:greeting");
    await userEvent.click(screen.getByRole("button", { name: "Delete the key text1" }));
    await waitFor(() => expect(docOf(h.text()).has(["texts", "text1"])).toBe(false));
  });

  it("imports a CSV, adding keys and translations for the project languages", async () => {
    const h = await renderWithStub(P());
    await act(async () => h.store.navigatePage("texts"));
    const csv = "key,en,he,fr\r\nbye,Goodbye,להתראות,Au revoir\r\nnewkey,New,חדש,Nouveau\r\n";
    const input = screen.getByLabelText("CSV file to import") as HTMLInputElement;
    await userEvent.upload(input, new File([csv], "texts.csv", { type: "text/csv" }));
    await waitFor(() => expect(docOf(h.text()).get(["texts", "newkey"])).toEqual({ en: "New", he: "חדש" }));
    expect(docOf(h.text()).get(["texts", "bye"])).toEqual({ en: "Goodbye", he: "להתראות" });
    expect(await screen.findByText(/Imported 2 keys/)).toBeInTheDocument();
  });

  it("is right to left in Hebrew", async () => {
    const h = await renderWithStub(P());
    await act(async () => h.store.setLocale("he"));
    await act(async () => h.store.navigatePage("texts"));
    expect(screen.getByRole("heading", { level: 2, name: "תרגומים" })).toBeInTheDocument();
    expect(screen.getByRole("textbox", { name: /^greeting: English/ })).toHaveAttribute("dir", "ltr");
  });
});
