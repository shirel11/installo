import { act, render, waitFor } from "@testing-library/react";
import axe from "axe-core";
import { expect } from "vitest";
import { App } from "../../src/App";
import { HostClient } from "../../src/host/client";
import { DevHost, devTheme } from "../../src/host/devHost";
import type { Locale, ThemeKind } from "../../src/host/protocol";
import { StudioStore } from "../../src/state/store";
import sample from "../../../../samples/basic/installo.yaml?raw";

export { sample };

export interface Harness {
  store: StudioStore;
  host: DevHost;
  /** The document text as the host holds it. */
  text: () => string;
}

/** Renders the whole app on a DevHost and waits for the host's `init`. */
export async function renderStudio(opts: { text?: string; locale?: Locale; theme?: ThemeKind; /** Stay on the landing page (Overview) instead of opening Product. */ landing?: boolean } = {}): Promise<Harness & ReturnType<typeof render>> {
  const host = new DevHost({ text: opts.text ?? sample, locale: opts.locale ?? "en", theme: opts.theme ?? "light" });
  const client = new HostClient(host);
  const store = new StudioStore(client);
  // Keep track of the text the host holds.
  let current = opts.text ?? sample;
  client.onMessage((m) => {
    if (m.type === "init" || m.type === "textChanged") current = m.text;
  });
  const utils = render(<App store={store} />);
  await act(async () => {
    store.start();
  });
  await waitFor(() => expect(store.getState().ready).toBe(true));
  // Most screen tests start on Product, as the app did before Overview existed.
  if (!opts.landing && store.getState().screen === "overview") await act(async () => store.navigate("product"));
  return Object.assign(utils, { store, host, text: () => current });
}

/** Runs axe on the whole document (portals included). Color contrast cannot be computed in jsdom. */
export async function axeViolations(root: Element = document.body): Promise<string[]> {
  const results = await axe.run(root, {
    rules: { "color-contrast": { enabled: false }, "scrollable-region-focusable": { enabled: false } },
    resultTypes: ["violations"],
  });
  return results.violations.map((v) => `${v.id}: ${v.help} -> ${v.nodes.map((n) => n.html.slice(0, 120)).join(" | ")}`);
}

export const themeOf = devTheme;

export { autoExpandMore, expandMore, stopAutoExpandMore } from "./expand";
