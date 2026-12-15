// Every schema key of the System changes sections and of Look and languages has a field on its page.
import { act, screen } from "@testing-library/react";
import { beforeEach, describe, expect, it } from "vitest";
import { stringify } from "yaml";
import type { PageId } from "../../src/doc/nav";
import { autoExpandMore } from "./helpers";
import { PROJECT, renderWithStub } from "./rpcStub";
import schema from "../../../../schema/installo.schema.json";

type Schema = Record<string, any>; // eslint-disable-line @typescript-eslint/no-explicit-any

const root = schema as unknown as Schema;
const resolve = (s: Schema): Schema => (s.$ref ? resolve(root.$defs[String(s.$ref).replace("#/$defs/", "")]) : s);

/** A value for a schema node that sets every key the node knows. The first branch of a choice. */
function sample(node: Schema): unknown {
  const s = resolve(node);
  if (s.oneOf) return sample(s.oneOf[0]);
  if (s.anyOf) return sample(s.anyOf[0]);
  if (s.enum) return s.enum[0];
  if (s.const !== undefined) return s.const;
  const type = Array.isArray(s.type) ? s.type[0] : s.type;
  if (type === "object" || s.properties) {
    if (s.properties) return Object.fromEntries(Object.entries(s.properties as Schema).map(([k, v]) => [k, sample(v as Schema)]));
    return s.additionalProperties && typeof s.additionalProperties === "object" ? { A: sample(s.additionalProperties) } : { A: "x" };
  }
  if (type === "array") return [sample(s.items ?? { type: "string" })];
  if (type === "boolean") return true;
  if (type === "integer" || type === "number") return 1;
  return "x";
}

/** The data paths a field must have: every scalar, and every map or list of scalars, below the node. */
function expected(node: Schema, path: string, out: string[] = []): string[] {
  const s = resolve(node);
  const pick = s.oneOf ? resolve(s.oneOf[0]) : s;
  if (pick.properties) {
    for (const [k, v] of Object.entries(pick.properties as Schema)) expected(v as Schema, `${path}.${k}`, out);
    return out;
  }
  if (pick.type === "array" && pick.items && resolve(pick.items).properties) return expected(pick.items, `${path}.0`, out);
  out.push(path);
  return out;
}

/** Keys that a choice shows one at a time: each has its own test (kind switch, SDDL, source). */
const ALTERNATES = new Set([
  "permissions.0.registry",
  "permissions.0.service",
  "sql.scripts.0.installedFile",
  // Shown only for a user account, an https binding, SQL authentication, or a script file: tested below.
  "iis.appPools.0.password",
  "iis.sites.0.bindings.0.certificate",
  "iis.sites.0.bindings.0.certificateStore",
  "iis.sites.0.bindings.0.requireSni",
  "sql.connections.0.userProperty",
  "sql.connections.0.passwordProperty",
  "sql.scripts.0.file",
]);

const SECTIONS: ReadonlyArray<{ page: PageId; keys: readonly string[] }> = [
  { page: "services", keys: ["services"] },
  { page: "registry", keys: ["registry", "environment"] },
  { page: "firewall", keys: ["firewall", "urlReservations"] },
  { page: "tasks", keys: ["scheduledTasks"] },
  { page: "permissions", keys: ["permissions"] },
  { page: "scripts", keys: ["configEdits", "scripts"] },
  { page: "drivers", keys: ["drivers"] },
  { page: "upgrades", keys: ["upgrade", "properties"] },
  { page: "iis", keys: ["iis"] },
  { page: "sql", keys: ["sql"] },
  { page: "com", keys: ["com"] },
  { page: "misc", keys: ["fonts", "certificates", "iniFiles", "eventLogs", "instrumentation"] },
  { page: "instances", keys: ["instances"] },
];

beforeEach(() => window.localStorage.clear());

const anchors = () => [...document.querySelectorAll("[data-path]")].map((e) => e.getAttribute("data-path")!);
const has = (all: string[], exp: string) => all.some((p) => p === exp || p.startsWith(`${exp}.`));

describe("every schema key of the system pages has a field", () => {
  for (const { page, keys } of SECTIONS) {
    it(`${page}: ${keys.join(", ")}`, async () => {
      const doc: Record<string, unknown> = {};
      for (const k of keys) doc[k] = sample(root.properties[k]);
      // The schema defines these as one object or a list; the pages use the same shape.
      const h = await renderWithStub(PROJECT(`files: [a/]\n${stringify(doc)}`));
      await act(async () => {
        h.store.navigatePage(page);
        h.store.setAdvanced(true);
      });
      autoExpandMore();
      await screen.findAllByRole("heading", { level: 2 }, { timeout: 20000 });
      // Let the "More options" open and the lists render.
      await act(async () => new Promise((r) => setTimeout(r, 50)));
      autoExpandMore();
      const all = anchors();
      const missing = keys.flatMap((k) => expected(root.properties[k], k)).filter((p) => !has(all, p) && !ALTERNATES.has(p));
      expect(missing).toEqual([]);
    }, 60000);
  }

  it("the alternates are reachable too: a registry or service permission, an installed SQL script", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\npermissions:\n  - registry: HKLM\\Software\\Acme\n    grant:\n      Users: read\n  - service: Svc\n    grant:\n      Users: full\nsql:\n  connections:\n    - id: main\n      server: s\n  scripts:\n    - connection: main\n      installedFile: a.sql\n"));
    await act(async () => h.store.navigatePage("permissions"));
    await screen.findAllByRole("heading", { level: 2 });
    expect(anchors()).toEqual(expect.arrayContaining(["permissions.0.registry", "permissions.1.service"]));
    await act(async () => h.store.navigatePage("sql"));
    await act(async () => h.store.setAdvanced(true));
    autoExpandMore();
    await screen.findAllByRole("heading", { level: 2 });
    expect(anchors()).toEqual(expect.arrayContaining(["sql.scripts.0.installedFile"]));
  });

  it("the conditional keys appear when their condition holds: a user account pool, an https binding, SQL authentication, a script file", async () => {
    const iis = sample(root.properties.iis) as Schema;
    iis.appPools[0].identity = "CONTOSO\\pool";
    iis.sites[0].bindings[0].protocol = "https";
    const sql = sample(root.properties.sql) as Schema;
    sql.connections[0].auth = "sql";
    sql.scripts[0] = { connection: sql.connections[0].id, file: "a.sql" };
    const h = await renderWithStub(PROJECT(`files: [a/]\n${stringify({ iis, sql })}`));
    await act(async () => {
      h.store.navigatePage("iis");
      h.store.setAdvanced(true);
    });
    autoExpandMore();
    await screen.findAllByRole("heading", { level: 2 });
    await act(async () => new Promise((r) => setTimeout(r, 50)));
    autoExpandMore();
    expect(anchors()).toEqual(expect.arrayContaining(["iis.appPools.0.password", "iis.sites.0.bindings.0.certificate", "iis.sites.0.bindings.0.certificateStore", "iis.sites.0.bindings.0.requireSni"]));
    await act(async () => h.store.navigatePage("sql"));
    autoExpandMore();
    await screen.findAllByRole("heading", { level: 2 });
    await act(async () => new Promise((r) => setTimeout(r, 50)));
    expect(anchors()).toEqual(expect.arrayContaining(["sql.connections.0.userProperty", "sql.connections.0.passwordProperty", "sql.scripts.0.file"]));
  }, 60000);

  it("look: style, logo, launch after install, languages and strings", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\nui:\n  style: classic\n  accent: '#0067C0'\n  logo: l.png\n  launchAfterInstall: App.exe\n  languages: [en, de]\n  strings:\n    en:\n      Next: Go\n"));
    await act(async () => {
      h.store.navigatePage("look");
      h.store.setAdvanced(true);
    });
    autoExpandMore();
    await screen.findAllByRole("heading", { level: 2 });
    await act(async () => new Promise((r) => setTimeout(r, 50)));
    const ui = root.$defs.ui.properties as Schema;
    // `screens` belongs to the screen designer.
    const keys = Object.keys(ui).filter((k) => k !== "screens");
    expect(keys.sort()).toEqual(["accent", "languages", "launchAfterInstall", "logo", "strings", "style"]);
    const all = anchors();
    for (const k of keys) expect(has(all, `ui.${k}`), k).toBe(true);
  });
});
