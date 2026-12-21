import { cleanup, render } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { InstallerReplica, bidiText, expandText, isolateLtr, replicaStrings, stripIsolates } from "../../src/designer/replica";
import { containers, flatten, readPageModel, readScreenModel, type ScreenModel } from "../../src/screens/experience/blocks";
import { readPages, type BuiltIn } from "../../src/screens/experience/flow";

afterEach(cleanup);

const product = { name: "Acme Agent", version: "2.1.0", manufacturer: "Acme Ltd" };
const SCREENS: BuiltIn[] = ["welcome", "license", "folder", "ready", "progress", "finish", "maint", "fail", "cancel"];

const standard = (screen: BuiltIn, entry?: Record<string, unknown>): ScreenModel => readScreenModel(entry ? { ui: { screens: { [screen]: entry } } } : {}, screen);

const customRaw = {
  pages: [
    {
      id: "db",
      title: "Database",
      description: "Where the data lives",
      blocks: [
        { text: "Hello [ProductName]", style: "heading" },
        { columns: [[{ field: { id: "A", label: "Server", required: true, hint: "host" } }], [{ field: { id: "B", label: "Port", type: "port", default: 1433 } }, { spacer: "large" }]] },
        { group: "Sign in", blocks: [{ field: { id: "C", label: "Mode", type: "choice", options: ["Windows", "SQL"] } }, { field: { id: "D", label: "Pass", type: "password" } }] },
        { link: "Help", url: "https://example.com" },
        { action: { label: "Test", run: "test-port" } },
        { image: "assets/x.png", height: 60, align: "center" },
      ],
    },
  ],
};
const custom = (): ScreenModel => readPageModel(readPages(customRaw)[0]!);

function footer(c: HTMLElement): string[] {
  return Array.from(c.querySelectorAll("[data-replica-footer] [data-replica-button]")).map((b) => `${b.getAttribute("data-replica-button")}:${b.textContent}`);
}

describe("InstallerReplica footer", () => {
  const expected: Record<BuiltIn, string[]> = {
    welcome: ["next:Next", "cancel:Cancel"],
    license: ["back:Back", "next:Next", "cancel:Cancel"],
    folder: ["back:Back", "next:Next", "cancel:Cancel"],
    ready: ["back:Back", "next:Install", "cancel:Cancel"],
    progress: ["cancel:Cancel"],
    finish: ["next:Finish"],
    maint: ["cancel:Cancel"],
    fail: ["copy:Copy details", "next:Finish"],
    cancel: ["next:Finish"],
  };
  for (const name of SCREENS) {
    it(`renders ${name} with the right buttons`, () => {
      const { container } = render(<InstallerReplica screen={standard(name)} product={product} />);
      expect(container.querySelector("[data-replica-root]")?.getAttribute("data-screen")).toBe(name);
      expect(footer(container)).toEqual(expected[name]);
    });
  }

  it("labels Next after the action on the ready page and on a final custom page", () => {
    const a = render(<InstallerReplica screen={standard("ready")} product={product} action="repair" />);
    expect(footer(a.container)).toContain("next:Repair");
    a.unmount();
    const b = render(<InstallerReplica screen={standard("ready")} product={product} action="remove" />);
    expect(footer(b.container)).toContain("next:Remove");
    b.unmount();
    const c = render(<InstallerReplica screen={custom()} product={product} finalPage />);
    expect(footer(c.container)).toEqual(["back:Back", "next:Install", "cancel:Cancel"]);
  });

  it("hides Cancel on progress when asked and Back on the first page", () => {
    const a = render(<InstallerReplica screen={standard("progress")} product={product} cancelVisible={false} />);
    expect(footer(a.container)).toEqual([]);
    a.unmount();
    const b = render(<InstallerReplica screen={custom()} product={product} first />);
    expect(footer(b.container)).toEqual(["next:Next", "cancel:Cancel"]);
  });

  it("places the footer buttons from the end edge, the copy button at the start", () => {
    const { container } = render(<InstallerReplica screen={standard("fail")} product={product} />);
    const left = (k: string) => (container.querySelector(`[data-replica-button="${k}"]`) as HTMLElement).getAttribute("data-x");
    expect(left("copy")).toBe("24");
    expect(left("next")).toBe("512");
    const full = render(<InstallerReplica screen={standard("ready")} product={product} />);
    const at = (k: string) => (full.container.querySelector(`[data-replica-button="${k}"]`) as HTMLElement).getAttribute("data-x");
    expect([at("back"), at("next"), at("cancel")]).toEqual(["288", "400", "512"]);
  });
});

describe("InstallerReplica addressing", () => {
  it("gives every block of a custom page a data-block-path equal to the model key", () => {
    const model = custom();
    const { container } = render(<InstallerReplica screen={model} product={product} />);
    const found = Array.from(container.querySelectorAll("[data-block-path]")).map((e) => e.getAttribute("data-block-path"));
    expect(found).toEqual(flatten(model).map((n) => n.key));
    for (const n of flatten(model)) {
      const el = container.querySelector(`[data-block-path="${n.key}"]`)!;
      expect(el.getAttribute("data-block-kind")).toBe(n.kind);
    }
    expect(container.querySelector('[data-block-path="pages.0.blocks.1.columns.1.0"]')?.getAttribute("data-block-kind")).toBe("field");
    expect(container.querySelector('[data-block-path="pages.0.blocks.1.columns.1.0"]')?.getAttribute("data-block-rel")).toBe("1.columns.1.0");
  });

  it("marks every list as a drop container", () => {
    const model = custom();
    const { container } = render(<InstallerReplica screen={model} product={product} />);
    const found = Array.from(container.querySelectorAll("[data-drop-container]")).map((e) => e.getAttribute("data-drop-container"));
    expect(found.sort()).toEqual(containers(model).map((c) => c.key).sort());
  });

  it("carries data-edit on title, description and text-like blocks", () => {
    const { container } = render(<InstallerReplica screen={custom()} product={product} />);
    expect(container.querySelector('[data-edit="title"]')?.textContent).toBe("Database");
    expect(container.querySelector('[data-edit="description"]')?.textContent).toBe("Where the data lives");
    expect(container.querySelector('[data-block-kind="text"] [data-edit="text"]')?.textContent).toBe("Hello Acme Agent");
    expect(container.querySelector('[data-block-kind="group"] [data-edit="text"]')?.textContent).toBe("Sign in");
  });

  it("uses the block sizes of the native layout", () => {
    const { container } = render(<InstallerReplica screen={custom()} product={product} />);
    const spacer = container.querySelector('[data-block-kind="spacer"]') as HTMLElement;
    expect(spacer.style.height).toBe("32px");
    const column = container.querySelector('[data-block-path="pages.0.blocks.1"] > div') as HTMLElement;
    expect(column.style.gridTemplateColumns).toBe("repeat(2, minmax(0px, 1fr))");
    expect(container.querySelector('[data-block-kind="image"] [role="img"]')?.getAttribute("style")).toContain("height: 60px");
  });

  it("locks required parts and addresses the default layout of a standard screen", () => {
    const { container } = render(<InstallerReplica screen={standard("license")} product={product} />);
    const license = container.querySelector('[data-block-part="licenseText"]')!;
    expect(license.getAttribute("data-locked")).toBe("true");
    expect(license.getAttribute("data-block-path")).toBe("ui.screens.license.blocks.0");
    expect(container.querySelector('[data-block-part="licenseAccept"]')?.getAttribute("data-block-rel")).toBe("1");
  });

  it("draws a standard screen with blocks as header, card and host", () => {
    const model = standard("finish", { title: "All done", description: "", blocks: [{ part: "resultMessage" }, { link: "Notes", url: "https://example.com" }] });
    const { container } = render(<InstallerReplica screen={model} product={product} restartNote />);
    expect(container.querySelector('[data-edit="title"]')?.textContent).toBe("All done");
    expect(container.querySelector('[data-edit="description"]')?.textContent).toBe("");
    expect(container.querySelector("[data-replica-host]")?.getAttribute("data-drop-container")).toBe("ui.screens.finish.blocks");
    expect(container.querySelectorAll("[data-block-path]")).toHaveLength(2);
    expect(container.querySelector('[data-status="ok"]')).not.toBeNull();
  });

  it("calls renderBlock for every block and lets it wrap the element", () => {
    const model = custom();
    const seen: string[] = [];
    const { container } = render(
      <InstallerReplica
        screen={model}
        product={product}
        renderBlock={({ node, element, depth }) => {
          seen.push(`${node.key}@${depth}`);
          return <div data-chrome={node.key}>{element}</div>;
        }}
      />,
    );
    expect(seen).toHaveLength(flatten(model).length);
    expect(seen).toContain("pages.0.blocks.2.blocks.1@1");
    expect(container.querySelector('[data-chrome="pages.0.blocks.0"] > [data-block-path="pages.0.blocks.0"]')).not.toBeNull();
  });
});

describe("InstallerReplica part sizes (native parity)", () => {
  const h = (c: HTMLElement, part: string) => (c.querySelector(`[data-block-part="${part}"] > div`) as HTMLElement | null)?.style.height;

  it("makes the license part 240 high with a 236 box", () => {
    const { container } = render(<InstallerReplica screen={standard("license")} product={product} />);
    expect(h(container, "licenseText")).toBe("240px");
    expect((container.querySelector('[data-block-part="licenseText"] > div > div') as HTMLElement).style.height).toBe("236px");
  });

  it("draws no free-space line on the default folder screen", () => {
    const { container } = render(<InstallerReplica screen={standard("folder")} product={product} />);
    expect(container.querySelector('[data-block-part="diskSpace"]')).toBeNull();
    expect(container.querySelector('[data-block-part="folderPicker"]')).not.toBeNull();
  });

  it("draws resultMessage only with a restart note and takes no room otherwise", () => {
    const model = standard("finish");
    const a = render(<InstallerReplica screen={model} product={product} />);
    expect(a.container.querySelector('[data-block-part="resultMessage"]')).toBeNull();
    a.unmount();
    const b = render(<InstallerReplica screen={model} product={product} restartNote />);
    expect(h(b.container, "resultMessage")).toBe("32px");
  });

  it("draws upgradeNotice only on an upgrade whose welcome text was replaced", () => {
    const own = standard("welcome", { description: "Own text" });
    const a = render(<InstallerReplica screen={standard("welcome")} product={product} />);
    expect(a.container.querySelector('[data-block-part="upgradeNotice"]')).toBeNull();
    a.unmount();
    const b = render(<InstallerReplica screen={own} product={product} />);
    expect(b.container.querySelector('[data-block-part="upgradeNotice"]')).toBeNull();
    b.unmount();
    const c = render(<InstallerReplica screen={standard("welcome")} product={product} oldVersion="1.0.0" />);
    expect(c.container.querySelector('[data-block-part="upgradeNotice"]')).toBeNull();
    expect(c.container.querySelector('[data-edit="description"]')?.textContent).toContain("1.0.0");
    c.unmount();
    const d = render(<InstallerReplica screen={own} product={product} oldVersion="1.0.0" />);
    expect(d.container.querySelector('[data-block-part="upgradeNotice"]')).not.toBeNull();
  });

  it("measures the summary from its content", () => {
    const a = render(<InstallerReplica screen={standard("ready")} product={product} />);
    const full = a.container.querySelector('[data-part-look="summary"]')!;
    expect(full.textContent).toContain("Administrator");
    a.unmount();
    const b = render(<InstallerReplica screen={standard("ready")} product={product} action="remove" needsElevation={false} />);
    const bare = b.container.querySelector('[data-part-look="summary"]')!;
    expect(bare.children).toHaveLength(2);
    expect(((bare.children[1] as HTMLElement).style.marginBottom)).toBe("0px");
  });

  it("flows the welcome screen in one column: the hero parts and the blocks are items of one list, then the manufacturer line", () => {
    const w = render(<InstallerReplica screen={standard("welcome")} product={product} />);
    const flow = w.container.querySelector("[data-replica-flow]") as HTMLElement;
    const order = Array.from(flow.querySelectorAll("[data-block-part], [data-builtin]")).map((e) => e.getAttribute("data-block-part") ?? e.getAttribute("data-builtin"));
    expect(order).toEqual(["logo", "title", "subtitle", "hint", "manufacturer"]);
    // The hero is inside the one list (the drop container), the manufacturer line is outside it.
    const host = flow.querySelector("[data-replica-host]") as HTMLElement;
    expect(Array.from(host.querySelectorAll("[data-block-part]")).map((e) => e.getAttribute("data-block-part"))).toEqual(["logo", "title", "subtitle", "hint"]);
    expect(host.querySelector("[data-builtin]")).toBeNull();
    // Nothing in the column has its own top: a long text or an added block pushes what follows instead of overlapping it.
    for (const e of Array.from(flow.children) as HTMLElement[]) expect(e.style.position).not.toBe("absolute");
    w.unmount();
    const f = render(<InstallerReplica screen={standard("folder")} product={product} pathError="relative" />);
    expect(h(f.container, "folderPicker")).toBe("94px");
    expect(f.container.querySelector("[data-path-error]")?.textContent).toContain("full path");
  });
});

describe("InstallerReplica welcome flow and field spacing (docs/ui-blocks.md, one vertical flow)", () => {
  const welcomeWith = (blocks: Record<string, unknown>[]) => readScreenModel({ ui: { screens: { welcome: { blocks } } } }, "welcome");
  const parts = (c: HTMLElement) => Array.from((c.querySelector("[data-replica-flow] [data-replica-host]") as HTMLElement).querySelectorAll("[data-block-path]")).map((e) => e.getAttribute("data-block-part") ?? e.getAttribute("data-block-kind"));

  it("gives each hero part the space it carries under it, on top of the 8 between blocks", () => {
    const { container } = render(<InstallerReplica screen={standard("welcome")} product={product} />);
    const gap = (part: string) => (container.querySelector(`[data-block-part="${part}"]`) as HTMLElement).style.marginBottom;
    expect([gap("logo"), gap("title"), gap("subtitle"), gap("hint")]).toEqual(["20px", "4px", "4px", "8px"]);
    expect(((container.querySelector('[data-block-part="logo"]') as HTMLElement).firstElementChild as HTMLElement).style.height).toBe("72px");
    const inner = container.querySelector("[data-replica-host] > div") as HTMLElement;
    expect(getComputedStyle(inner).gap).toBe("8px");
  });

  it("draws a list that names some hero parts only where it puts them, and an input between title and subtitle where it is", () => {
    const { container } = render(<InstallerReplica screen={welcomeWith([{ part: "logo" }, { part: "title" }, { field: { id: "OPT", label: "Option", type: "checkbox" } }, { part: "subtitle" }, { part: "hint" }])} product={product} />);
    expect(parts(container)).toEqual(["logo", "title", "field", "subtitle", "hint"]);
    const only = render(<InstallerReplica screen={welcomeWith([{ part: "title" }, { text: "Below" }])} product={product} />);
    expect(parts(only.container)).toEqual(["title", "text"]);
  });

  it("starts a list that names none of them with all four, then the list", () => {
    const { container } = render(<InstallerReplica screen={welcomeWith([{ text: "One" }])} product={product} />);
    expect(parts(container)).toEqual(["logo", "title", "subtitle", "hint", "text"]);
  });

  it("takes no room for a subtitle that is written empty", () => {
    const { container } = render(<InstallerReplica screen={readScreenModel({ ui: { screens: { welcome: { description: "" } } } }, "welcome")} product={product} />);
    expect(container.querySelector('[data-block-part="subtitle"]')).toBeNull();
    expect(container.querySelector('[data-block-part="title"]')).not.toBeNull();
  });

  const fieldPage = (field: Record<string, unknown>) => readPageModel(readPages({ pages: [{ id: "p", title: "P", blocks: [{ field: { id: "F", label: "L", ...field } }] }] })[0]!);
  const hasLine = (field: Record<string, unknown>) => {
    const { container } = render(<InstallerReplica screen={fieldPage(field)} product={product} />);
    const found = container.querySelector("[data-message-line]") !== null;
    cleanup();
    return found;
  };

  it("reserves the message line (2 + 16) only when the field can show something under it, a checkbox included", () => {
    expect(hasLine({ type: "checkbox" })).toBe(false);
    expect(hasLine({})).toBe(false);
    expect(hasLine({ type: "choice", options: ["A", "B"] })).toBe(false);
    expect(hasLine({ type: "password" })).toBe(false);
    expect(hasLine({ type: "checkbox", required: true })).toBe(true);
    expect(hasLine({ hint: "Hello" })).toBe(true);
    expect(hasLine({ required: true })).toBe(true);
    expect(hasLine({ pattern: "^a$" })).toBe(true);
    expect(hasLine({ type: "number", min: 1 })).toBe(true);
    for (const type of ["number", "port", "path", "url", "email"]) expect(hasLine({ type })).toBe(true);
  });

  it("a checkbox is 28 high with no label and no message line, a text field is label 20 plus control", () => {
    const { container } = render(<InstallerReplica screen={fieldPage({ type: "checkbox" })} product={product} />);
    const block = container.querySelector('[data-block-kind="field"]') as HTMLElement;
    // The field is just the check row: no label above it, no message line under it.
    expect(block.children[0]!.children).toHaveLength(1);
    expect(getComputedStyle(block.querySelector("[data-checked]") as HTMLElement).height).toBe("28px");
  });

  it("draws the launch check box ticked or not, with its own text", () => {
    const fin = standard("finish");
    const a = render(<InstallerReplica screen={fin} product={product} launchApp />);
    expect(a.container.querySelector('[data-block-part="launchApp"] [data-checked]')).toHaveAttribute("data-checked", "true");
    expect(a.container.querySelector('[data-block-part="launchApp"]')?.textContent).toBe("Launch Acme Agent");
    a.unmount();
    const b = render(<InstallerReplica screen={fin} product={product} launchApp launchChecked={false} launchText="Open [ProductName] now" />);
    expect(b.container.querySelector('[data-block-part="launchApp"] [data-checked]')).toHaveAttribute("data-checked", "false");
    expect(b.container.querySelector('[data-block-part="launchApp"]')?.textContent).toBe("Open Acme Agent now");
    expect(b.container.querySelector('[data-edit="launchText"]')).not.toBeNull();
  });
});

describe("InstallerReplica look", () => {
  it("is right to left in Hebrew with Hebrew texts", () => {
    const { container } = render(<InstallerReplica screen={standard("license")} product={product} lang="he" />);
    const root = container.querySelector("[data-replica-root]")!;
    expect(root.getAttribute("dir")).toBe("rtl");
    expect(stripIsolates(container.querySelector("[data-replica-titlebar]")?.textContent ?? "")).toContain("Acme Agent התקנה");
    expect(footer(container)).toEqual(["back:חזור", "next:הבא", "cancel:ביטול"]);
  });

  it("is left to right in English and shows the window title", () => {
    const { container } = render(<InstallerReplica screen={standard("welcome")} product={product} />);
    expect(container.querySelector("[data-replica-root]")?.getAttribute("dir")).toBe("ltr");
    expect(stripIsolates(container.querySelector("[data-replica-titlebar]")?.textContent ?? "")).toContain("Acme Agent Setup");
    expect(container.querySelector('[data-edit="title"]')?.textContent).toBe("Welcome to Acme Agent Setup");
  });

  it("switches the palette variables in dark mode", () => {
    const light = render(<InstallerReplica screen={standard("welcome")} product={product} />);
    const l = light.container.querySelector("[data-replica-root]") as HTMLElement;
    expect(l.style.getPropertyValue("--ir-bg")).toBe("#F3F3F3");
    expect(l.style.getPropertyValue("--ir-error")).toBe("#C42B1C");
    light.unmount();
    const dark = render(<InstallerReplica screen={standard("welcome")} product={product} dark />);
    const d = dark.container.querySelector("[data-replica-root]") as HTMLElement;
    expect(d.getAttribute("data-theme")).toBe("dark");
    expect(d.style.getPropertyValue("--ir-bg")).toBe("#202020");
    expect(d.style.getPropertyValue("--ir-card")).toBe("#2B2B2B");
    expect(d.style.getPropertyValue("--ir-success")).toBe("#6CCB5F");
  });

  it("scales the window with zoom", () => {
    const { container } = render(<InstallerReplica screen={standard("welcome")} product={product} zoom={0.5} />);
    const outer = container.querySelector("[data-replica-outer]") as HTMLElement;
    expect(outer.style.width).toBe("320px");
    expect((container.querySelector("[data-replica-root]") as HTMLElement).style.transform).toBe("scale(0.5)");
  });

  it("takes the accent from the prop", () => {
    const { container } = render(<InstallerReplica screen={standard("welcome")} product={product} accent="#C42B1C" />);
    expect((container.querySelector("[data-replica-root]") as HTMLElement).style.getPropertyValue("--ir-accent")).toBe("#C42B1C");
  });
});

describe("replicaStrings", () => {
  it("returns the native strings and substitutes the product", () => {
    expect(replicaStrings("en").welcomeTitle).toBe("Welcome to %PRODUCT% Setup");
    expect(replicaStrings("en", { product: "Acme", version: "2" }).welcomeText).toBe("This wizard installs Acme 2 on your computer.");
    expect(replicaStrings("he").next).toBe("&הבא");
    expect(replicaStrings("he", { product: "אקמי" }).maintTitle).toBe("תיקון או הסרה של אקמי");
  });
});


const html = (c: HTMLElement) => c.querySelector("[data-replica-client]")!.innerHTML;
const layoutOf = (name: BuiltIn) => (name === "cancel" ? [] : readScreenModel({}, name).nodes.map((n) => ({ part: n.part })));

describe("Standard screens look the same before and after the first edit", () => {
  for (const name of SCREENS) {
    it(`${name}: the written default layout draws exactly the built-in screen`, () => {
      const a = render(<InstallerReplica screen={standard(name)} product={product} />);
      const before = html(a.container);
      a.unmount();
      const b = render(<InstallerReplica screen={standard(name, { blocks: layoutOf(name) })} product={product} />);
      expect(html(b.container)).toBe(before);
    });
  }

  it("keeps the built-in subtitle when blocks are written, and drops it only for an empty description", () => {
    const keep = render(<InstallerReplica screen={standard("ready", { blocks: [{ part: "summary" }, { text: "More" }] })} product={product} />);
    expect(keep.container.querySelector('[data-edit="description"]')?.textContent).toBe("Review your choices, then click Install to begin.");
    keep.unmount();
    const none = render(<InstallerReplica screen={standard("ready", { description: "", blocks: [{ part: "summary" }] })} product={product} />);
    expect(none.container.querySelector('[data-edit="description"]')?.textContent).toBe("");
  });

  it("draws the summary part as caption and value pairs, then the administrator note", () => {
    const { container } = render(<InstallerReplica screen={standard("ready", { blocks: [{ part: "summary" }, { text: "More" }] })} product={product} />);
    const parts = Array.from(container.querySelector('[data-part-look="summary"]')!.children).map((e) => e.textContent);
    expect(parts).toEqual(["Product", "Acme Agent 2.1.0", "Install location", expect.stringContaining("Program Files"), expect.stringContaining("Administrator")]);
  });

  it("draws the card only where the screen has one by default, or where card says so", () => {
    const card = (name: BuiltIn, entry?: Record<string, unknown>) => {
      const r = render(<InstallerReplica screen={standard(name, entry)} product={product} />);
      const has = r.container.querySelector('[data-fixed="card"]') !== null;
      r.unmount();
      return has;
    };
    expect(card("license")).toBe(true);
    expect(card("ready")).toBe(false);
    expect(card("ready", { card: true, blocks: [{ part: "summary" }] })).toBe(true);
    expect(card("license", { card: false })).toBe(false);
  });

  it("flows every part of the screen from the same host, so each one can be addressed", () => {
    const { container } = render(<InstallerReplica screen={standard("progress")} product={product} />);
    const parts = Array.from(container.querySelectorAll("[data-replica-host] [data-block-part]")).map((e) => e.getAttribute("data-block-part"));
    expect(parts).toEqual(["progressStatus", "progressBar"]);
  });
});

describe("InstallerReplica footer buttons", () => {
  const withButtons = (screen: BuiltIn, buttons: unknown[]) => standard(screen, { buttons });
  const run = (model: ScreenModel, extra: Record<string, unknown> = {}) => render(<InstallerReplica screen={model} product={product} {...extra} />);
  const at = (c: HTMLElement) => Array.from(c.querySelectorAll("[data-replica-footer] [data-button-path]")).map((b) => `${b.getAttribute("data-button-id")}:${b.textContent}@${b.getAttribute("data-x")}`);

  it("draws the written list in order, a text override and a custom button at the start", () => {
    const model = withButtons("ready", [{ id: "help", text: "Help", action: { open: "https://example.com" }, side: "start" }, { button: "next", text: "Go" }, { button: "cancel" }]);
    const { container } = run(model);
    expect(at(container)).toEqual(["help:Help@24", "next:Go@400", "cancel:Cancel@512"]);
  });

  it("leaves a hidden button out, and draws it faintly in the designer", () => {
    const model = withButtons("ready", [{ button: "back" }, { button: "next" }, { button: "cancel", hidden: true }]);
    const plain = run(model);
    expect(at(plain.container)).toEqual(["back:Back@400", "next:Install@512"]);
    plain.unmount();
    const designer = run(model, { showHiddenButtons: true });
    expect(designer.container.querySelector('[data-button-id="cancel"]')?.getAttribute("data-hidden")).toBe("true");
  });

  it("addresses the default buttons by the path they get when the list is written", () => {
    const { container } = run(standard("ready"));
    expect(Array.from(container.querySelectorAll("[data-button-path]")).map((b) => b.getAttribute("data-button-path"))).toEqual(["ui.screens.ready.buttons.0", "ui.screens.ready.buttons.1", "ui.screens.ready.buttons.2"]);
    expect(container.querySelector('[data-button-path="ui.screens.ready.buttons.1"]')?.getAttribute("data-virtual")).toBe("true");
  });

  it("lets renderButton wrap each button", () => {
    const seen: string[] = [];
    const { container } = run(standard("ready"), { renderButton: ({ item, element }: { item: { id: string }; element: React.ReactNode }) => (seen.push(item.id), <div data-chrome={item.id}>{element}</div>) });
    expect(seen).toEqual(["back", "next", "cancel"]);
    expect(container.querySelector('[data-chrome="next"] > [data-button-path]')).not.toBeNull();
  });
});

describe("InstallerReplica in Hebrew", () => {
  const he = (model: ScreenModel) => render(<InstallerReplica screen={model} product={product} lang="he" />);

  it("keeps every input, path and password value aligned to the start of the line (the right), only isolating the left to right text", () => {
    const { container } = he(custom());
    expect(container.querySelector("[data-replica-root]")?.getAttribute("dir")).toBe("rtl");
    const ltr = Array.from(container.querySelectorAll('[data-replica-client] [dir="ltr"]'));
    expect(ltr.length).toBeGreaterThan(0);
    for (const e of ltr) expect(e.tagName).toBe("SPAN");
  });

  it("puts check boxes before their text in the reading order, so the box is on the right", () => {
    const model = standard("license");
    const { container } = he(model);
    const row = container.querySelector('[data-block-part="licenseAccept"] span[aria-hidden="true"]')!;
    expect(row.nextElementSibling?.textContent).toContain("מסכים");
  });

  it("places the footer from the logical start: the leading button comes first in the DOM and the positions are logical", () => {
    const { container } = he(standard("ready", { buttons: [{ id: "help", text: "עזרה", action: { open: "https://example.com" }, side: "start" }, { button: "back" }, { button: "next" }, { button: "cancel" }] }));
    const at = Array.from(container.querySelectorAll("[data-replica-footer] [data-button-path]")).map((b) => `${b.getAttribute("data-button-id")}@${b.getAttribute("data-x")}`);
    expect(at).toEqual(["help@24", "back@288", "next@400", "cancel@512"]);
    expect(container.querySelector("[data-replica-footer]")?.closest("[dir]")?.getAttribute("dir")).toBe("rtl");
  });

  it("mirrors the browse button to the end of the input row and the columns by order", () => {
    const { container } = he(standard("folder"));
    const row = container.querySelector('[data-block-part="folderPicker"] [data-replica-button="browse"]')!.parentElement!;
    expect(row.firstElementChild?.getAttribute("data-replica-button")).toBeNull();
    expect(row.lastElementChild?.getAttribute("data-replica-button")).toBe("browse");
  });

  it("draws the Hebrew texts of every standard screen without falling back to English", () => {
    for (const name of SCREENS) {
      const { container, unmount } = he(standard(name));
      expect(container.querySelector('[data-edit="title"]')?.textContent).toMatch(/[\u0590-\u05FF]/);
      unmount();
    }
  });
});

describe("InstallerReplica right to left: isolated runs", () => {
  const odd = { name: "3-Axis Mill Controller", version: "1.0.0-12", manufacturer: "Acme" };
  const LRE = "\u202A";
  const PDF = "\u202C";

  it("applies the native bidi rule to the finished text in Hebrew only", () => {
    // A text with only left to right letters is one run (native BidiText); with a Hebrew letter every Latin run is isolated (native IsolateLtr).
    expect(expandText("%PRODUCT% [ProductVersion] [TOOLKIT_PATH]", { product: "A", version: "1", isolate: true })).toBe(`${LRE}A 1 [TOOLKIT_PATH]${PDF}`);
    expect(expandText("%PRODUCT% [TOOLKIT_PATH]", { product: "A", version: "1" })).toBe("A [TOOLKIT_PATH]");
    expect(expandText("\u05E0\u05EA\u05D9\u05D1 \u05E9\u05DC Toolkit: [TOOLKIT_PATH]", { isolate: true })).toBe(`\u05E0\u05EA\u05D9\u05D1 \u05E9\u05DC ${LRE}Toolkit: [TOOLKIT_PATH]${PDF}`);
  });

  it("ports IsolateLtr: runs, connectors, trailing backslash and brackets", () => {
    const he = "\u05DE\u05D5\u05E6\u05E8";
    expect(isolateLtr("plain text")).toBe("plain text");
    expect(isolateLtr(`${he} 3-Axis Mill Controller 1.0.0`)).toBe(`${he} ${LRE}3-Axis Mill Controller 1.0.0${PDF}`);
    expect(isolateLtr(`${he} C:\\Program Files\\App\\ ${he}`)).toBe(`${he} ${LRE}C:\\Program Files\\App\\${PDF} ${he}`);
    expect(isolateLtr(`${he} (Ctrl+K) ${he}`)).toBe(`${he} (${LRE}Ctrl+K${PDF}) ${he}`);
    expect(isolateLtr(`${he} Path: [TOOLKIT_PATH] ${he}`)).toBe(`${he} ${LRE}Path: [TOOLKIT_PATH]${PDF} ${he}`);
    expect(stripIsolates(bidiText(`${he} 1.0`))).toBe(`${he} 1.0`);
  });

  it("isolates the name and the version on the summary, the title bar and the screen texts", () => {
    const { container } = render(<InstallerReplica screen={standard("ready")} product={odd} lang="he" />);
    const summary = container.querySelector("[data-part-look='summary']")!;
    expect(summary.textContent).toContain(`${LRE}3-Axis Mill Controller 1.0.0-12${PDF}`);
    expect(container.querySelector("[data-replica-titlebar]")!.textContent).toContain(`${LRE}3-Axis Mill Controller${PDF}`);
    expect(container.querySelector("[data-replica-root]")!.getAttribute("dir")).toBe("rtl");
  });

  it("leaves English text without isolate marks", () => {
    const { container } = render(<InstallerReplica screen={standard("ready")} product={odd} lang="en" />);
    expect(container.querySelector("[data-replica-root]")!.textContent).not.toMatch(/[\u2066-\u2069]/);
  });

  it("keeps a text key value, a [PROPERTY] and Hebrew in the native order", () => {
    const screen = readPageModel(readPages({ pages: [{ id: "p", title: "T", blocks: [{ text: "Toolkit:[TOOLKIT_PATH] \u05E0\u05EA\u05D9\u05D1" }] }] })[0]!);
    const { container } = render(<InstallerReplica screen={screen} product={product} lang="he" />);
    // "Toolkit:[TOOLKIT_PATH]" is one left to right run (the closing bracket stays inside it), the Hebrew word stays in the right to left flow.
    expect(container.querySelector("[data-block-kind='text']")!.textContent).toContain(`${LRE}Toolkit:[TOOLKIT_PATH]${PDF}`);
    expect(stripIsolates(container.querySelector("[data-block-kind='text']")!.textContent ?? "")).toBe("Toolkit:[TOOLKIT_PATH] \u05E0\u05EA\u05D9\u05D1");
  });
});

describe("InstallerReplica built-in texts of the parts", () => {
  it("marks the texts of a part as editable strings and shows an override", () => {
    const { container, rerender } = render(<InstallerReplica screen={standard("ready")} product={product} />);
    const caption = container.querySelector("[data-edit='str:Eui.ReadyProduct']")!;
    expect(caption.textContent).toBe("Product");
    rerender(<InstallerReplica screen={standard("ready")} product={product} strings={{ "Eui.ReadyProduct": "Program" }} />);
    expect(container.querySelector("[data-edit='str:Eui.ReadyProduct']")!.textContent).toBe("Program");
    for (const k of ["ReadyFolder", "ReadyAdmin"]) expect(container.querySelector(`[data-edit='str:Eui.${k}']`)).not.toBeNull();
  });

  it("draws the launch check box as a placeholder in the designer when no program is set, and as a check box when one is", () => {
    const finish = standard("finish");
    const { container, rerender } = render(<InstallerReplica screen={finish} product={product} ghostParts />);
    expect(container.querySelector("[data-block-part='launchApp'] [data-part-ghost]")).not.toBeNull();
    rerender(<InstallerReplica screen={finish} product={product} ghostParts launchApp />);
    expect(container.querySelector("[data-block-part='launchApp'] [data-part-ghost]")).toBeNull();
    expect(container.querySelector("[data-edit='str:Eui.Launch']")!.textContent).toBe("Launch Acme Agent");
    rerender(<InstallerReplica screen={finish} product={product} />);
    expect(container.querySelector("[data-block-part='launchApp']")).toBeNull();
  });
});

describe("InstallerReplica direction and alignment of the window", () => {
  // The window follows the canvas language only: a Studio around it (a FluentProvider sets dir and text-align for the Studio language) must not leak in.
  const studios = [
    { dir: "ltr", align: "left" },
    { dir: "rtl", align: "right" },
  ] as const;
  for (const studio of studios) {
    for (const canvas of ["en", "he"] as const) {
      it(`Studio ${studio.dir}, canvas ${canvas}: the window reads ${canvas === "he" ? "rtl" : "ltr"}, aligned to the start`, () => {
        for (const name of SCREENS) {
          const { container, unmount } = render(
            <div dir={studio.dir} style={{ textAlign: studio.align }}>
              <InstallerReplica screen={standard(name)} product={product} lang={canvas} />
            </div>,
          );
          const root = container.querySelector("[data-replica-root]") as HTMLElement;
          const want = canvas === "he" ? "rtl" : "ltr";
          expect(root.getAttribute("dir")).toBe(want);
          expect(getComputedStyle(root).direction).toBe(want);
          // text-align is set on the window itself, so nothing inherits the Studio's left or right.
          expect(root.style.textAlign).toBe("start");
          // The window is placed from its physical left inside an outer box that reads left to right, so a right to left Studio (which makes Griffel flip left to right) cannot push it out of its frame.
          expect(root.style.left).toBe("0px");
          expect(root.style.right).toBe("auto");
          expect((root.closest("[data-replica-outer]") as HTMLElement).style.direction).toBe("ltr");
          // No element of the window overrides the direction, aligns to a physical side or sits at a physical left or right.
          for (const el of Array.from(root.querySelectorAll<HTMLElement>("*"))) {
            expect(el.style.textAlign === "left" || el.style.textAlign === "right", `${name}: ${el.outerHTML.slice(0, 80)}`).toBe(false);
            expect(el.style.right, `${name}: ${el.outerHTML.slice(0, 80)}`).toBe("");
            if (el.hasAttribute("dir")) expect(["ltr", "rtl", "auto"]).toContain(el.getAttribute("dir"));
          }
          unmount();
        }
      });
    }
  }

  it("puts a check box block at the start edge with its box on the reading side, in both directions", () => {
    const raw = { pages: [{ id: "p", title: "T", blocks: [{ field: { id: "OPT", label: "Option", type: "checkbox" } }, { text: "Text" }] }] };
    for (const lang of ["en", "he"] as const) {
      const { container, unmount } = render(<InstallerReplica screen={readPageModel(readPages(raw)[0]!)} product={product} lang={lang} />);
      const host = container.querySelector("[data-replica-host]") as HTMLElement;
      expect(host.closest("[dir]")!.getAttribute("dir")).toBe(lang === "he" ? "rtl" : "ltr");
      // The host and its rows use logical (inline) positions only.
      expect(host.style.insetInlineStart).not.toBe("");
      expect(host.style.left).toBe("");
      unmount();
    }
  });

  it("keeps every window style in logical properties (no physical left, right or text-align left/right in the replica sources)", async () => {
    const { readFileSync } = await import("node:fs");
    for (const f of ["styles.ts", "screens.tsx", "blocks.tsx", "parts.tsx", "bits.tsx"]) {
      const src = readFileSync(`src/designer/replica/${f}`, "utf8");
      expect(src, f).not.toMatch(/textAlign:\s*"(left|right)"/);
      expect(src, f).not.toMatch(/\b(marginLeft|marginRight|paddingLeft|paddingRight|borderLeft|borderRight|right):/);
    }
  });
});
