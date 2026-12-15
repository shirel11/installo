import { describe, expect, it } from "vitest";
import { phasesOf } from "../../src/screens/system/ScriptsPage";
import { accountChoice } from "../../src/screens/system/ServicesPage";
import { kindOf, levelOf, levelsFor, permissionRows } from "../../src/screens/system/permissionsModel";
import { languageOf, placeholdersDiffer, searchTexts, KNOWN_KEYS, LANGUAGES } from "../../src/screens/look/languages";
import { rootSchema } from "../../src/schema";

describe("service account choices", () => {
  it("maps account values to the friendly choices", () => {
    expect(accountChoice("")).toBe("LocalService");
    expect(accountChoice("LocalSystem")).toBe("LocalSystem");
    expect(accountChoice("networkservice")).toBe("NetworkService");
    expect(accountChoice("NT SERVICE\\Acme")).toBe("virtual");
    expect(accountChoice("CONTOSO\\svc")).toBe("custom");
  });
});

describe("permissions table model", () => {
  it("flattens items into one row per account, the target on the first row only", () => {
    const rows = permissionRows([{ path: "data", grant: { Users: "modify", Administrators: ["full"] } }, { service: "Svc", grant: { Users: "start-stop" } }, { path: "x", sddl: "D:" }]);
    expect(rows.map((r) => [r.item, r.kind, r.target, r.account, r.first])).toEqual([
      [0, "path", "data", "Users", true],
      [0, "path", "data", "Administrators", false],
      [1, "service", "Svc", "Users", true],
    ]);
  });
  it("knows the simple levels and calls the rest custom", () => {
    expect(levelOf("Modify")).toBe("modify");
    expect(levelOf(["read"])).toBe("read");
    expect(levelOf(["read", "execute"])).toBeUndefined();
    expect(levelOf("genericAll")).toBeUndefined();
    expect(levelsFor("service")).toEqual(["start-stop", "full"]);
    expect(kindOf({ registry: "HKLM\\x" })).toBe("registry");
  });
  it("every level it offers is a right the schema knows", () => {
    const rights = new Set(rootSchema.$defs.permissionRight?.enum as string[]);
    for (const kind of ["path", "registry", "service"] as const) for (const l of levelsFor(kind)) expect(rights.has(l)).toBe(true);
  });
});

describe("script phases", () => {
  it("defaults to install and keeps the others in a fixed order", () => {
    expect(phasesOf(undefined)).toEqual(["install"]);
    expect(phasesOf("repair")).toEqual(["repair"]);
    expect(phasesOf(["uninstall", "upgrade"])).toEqual(["uninstall", "upgrade"]);
  });
});

describe("languages", () => {
  it("lists exactly the languages of the schema", () => {
    const schemaLanguages = (rootSchema.$defs.ui?.properties?.languages?.items?.enum ?? []) as string[];
    expect(LANGUAGES.map((l) => l.culture).sort()).toEqual([...schemaLanguages].sort());
  });
  it("finds a language by LCID or culture", () => {
    expect(languageOf(1037)?.culture).toBe("he");
    expect(languageOf("de-AT")?.culture).toBe("de");
    expect(languageOf("pt-BR")?.culture).toBe("pt-BR");
    expect(languageOf(undefined)).toBeUndefined();
  });
  it("searches the known texts by key or wording and compares placeholders", () => {
    expect(KNOWN_KEYS.length).toBeGreaterThan(100);
    expect(searchTexts("welcome").length).toBeGreaterThan(0);
    expect(searchTexts("")).toEqual([]);
    expect(placeholdersDiffer("Welcome to [ProductName] %PRODUCT%", "Hallo [ProductName] %PRODUCT%")).toBe(false);
    expect(placeholdersDiffer("Welcome to [ProductName]", "Hallo")).toBe(true);
  });
});
