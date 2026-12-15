// Zero axe violations on every System changes page and on Look and languages, empty and populated, English and Hebrew.
import { act, screen } from "@testing-library/react";
import { beforeEach, describe, expect, it } from "vitest";
import type { PageId } from "../../src/doc/nav";
import { autoExpandMore, axeViolations } from "./helpers";
import { PROJECT, renderWithStub } from "./rpcStub";

const PAGES: PageId[] = ["services", "registry", "firewall", "tasks", "permissions", "scripts", "drivers", "upgrades", "iis", "sql", "com", "misc", "instances", "look"];

const FULL = PROJECT(`files:
  - source: bin/App.exe
  - source: drv/device.inf
  - source: scripts/setup.ps1
services:
  - name: Svc
    displayName: Acme service
    executable: App.exe
    account: CONTOSO\\svc
    password: "[SVC_PASSWORD]"
    start: delayedAuto
    dependencies: [Tcpip]
registry:
  - root: HKLM
    key: Software\\Acme\\Agent
    name: Channel
    value: stable
  - root: HKLM
    key: Software\\Acme\\Agent\\Sub
    name: Count
    value: 3
    type: dword
environment:
  - name: PATH
    value: "[INSTALLDIR]"
    action: append
firewall:
  - name: Acme web
    port: 8080
    protocol: tcp
    direction: in
    profiles: domain,private
urlReservations:
  - url: http://+:8080/
scheduledTasks:
  - path: \\Acme\\Updater
    definition: tasks/updater.xml
permissions:
  - path: data
    grant:
      Users: modify
      Administrators: [read, execute]
  - service: Svc
    grant:
      Users: start-stop
  - path: raw
    sddl: D:(A;;FA;;;BA)
configEdits:
  - file: appsettings.json
    path: /Logging/Level
    value: Debug
scripts:
  - run: scripts/setup.ps1
    when: [install, upgrade]
    rollback: scripts/undo.ps1
drivers:
  - inf: drv/device.inf
upgrade:
  allowDowngrade: true
properties:
  SERVER: db1
iis:
  sites:
    - name: Acme
      path: web
      bindings:
        - protocol: http
          port: 80
sql:
  connections:
    - id: main
      server: s
instances:
  names: [A]
fonts:
  - file: fonts/Acme.ttf
eventLogs:
  - source: Acme
    messageFile: dotnet
ui:
  languages: [en, he]
  logo: assets/logo.png
  launchAfterInstall: App.exe
  strings:
    en:
      Next: Go
bundle:
  accent: "#0F6CBD"
`);

beforeEach(() => window.localStorage.clear());

describe("axe: System changes and Look and languages", () => {
  it("every page, populated, English, light, Advanced on", async () => {
    const h = await renderWithStub(FULL);
    for (const page of PAGES) {
      await act(async () => {
        h.store.navigatePage(page);
        h.store.setAdvanced(true);
      });
      autoExpandMore();
      await screen.findAllByRole("heading", { level: 2 }, { timeout: 20000 });
      await act(async () => new Promise((r) => setTimeout(r, 30)));
      expect({ page, violations: await axeViolations() }).toEqual({ page, violations: [] });
    }
  }, 240000);

  it("every page, populated, Hebrew, right to left", async () => {
    const h = await renderWithStub(FULL);
    await act(async () => {
      h.store.setLocale("he");
      h.store.setAdvanced(true);
    });
    for (const page of PAGES) {
      await act(async () => h.store.navigatePage(page));
      autoExpandMore();
      await screen.findAllByRole("heading", { level: 2 }, { timeout: 20000 });
      await act(async () => new Promise((r) => setTimeout(r, 30)));
      expect(document.documentElement.dir).toBe("rtl");
      expect({ page, violations: await axeViolations() }).toEqual({ page, violations: [] });
    }
  }, 240000);

  it("every page, empty project, Advanced off", async () => {
    const h = await renderWithStub(PROJECT("files: [a/]\n"));
    for (const page of PAGES) {
      await act(async () => h.store.navigatePage(page));
      await screen.findAllByRole("heading", { level: 2 }, { timeout: 20000 });
      expect({ page, violations: await axeViolations() }).toEqual({ page, violations: [] });
    }
  }, 240000);
});
