import { TOP_LEVEL_ORDER } from "../../src/schema";
import type { Scenario } from "./harness";

const order = { order: TOP_LEVEL_ORDER };

/** Golden scenarios: each edit must change exactly the stated span and nothing else. */
export const scenarios: Scenario[] = [
  // ---- 01 sample (blank-line sections, flow value, quoted path)
  { fixture: "01-sample-basic.yaml", name: "set scalar keeps the rest", run: (d) => d.set(["product", "name"], "Acme Agent Pro"), expected: ["product:\n  name: Acme Agent\n", "product:\n  name: Acme Agent Pro\n"], check: (j) => expect(j.product.name).toBe("Acme Agent Pro") },
  { fixture: "01-sample-basic.yaml", name: "set version", run: (d) => d.set(["product", "version"], "1.5.0"), expected: ["version: 1.4.0", "version: 1.5.0"], check: (j) => expect(j.product.version).toBe("1.5.0") },
  { fixture: "01-sample-basic.yaml", name: "double-quoted path with backslashes stays double-quoted", run: (d) => d.set(["installDir"], "[ProgramFiles64Folder]\\Acme\\Agent2"), expected: ['"[ProgramFiles64Folder]\\\\Acme\\\\Agent"', '"[ProgramFiles64Folder]\\\\Acme\\\\Agent2"'], check: (j) => expect(j.installDir).toBe("[ProgramFiles64Folder]\\Acme\\Agent2") },
  { fixture: "01-sample-basic.yaml", name: "append a list item", run: (d) => d.insertItem(["shortcuts"], { name: "Acme Console (desktop)", target: "AcmeAgent.Console.exe", location: "desktop" }), expected: ["    description: Open the Acme Agent console\n", "    description: Open the Acme Agent console\n  - name: Acme Console (desktop)\n    target: AcmeAgent.Console.exe\n    location: desktop\n"], check: (j) => expect(j.shortcuts).toHaveLength(2) },
  { fixture: "01-sample-basic.yaml", name: "removing the only item removes the section and one blank line", run: (d) => d.removeItem(["shortcuts"], 0), expected: ["shortcuts:\n  - name: Acme Agent Console\n    target: AcmeAgent.Console.exe\n    location: startMenu\n    description: Open the Acme Agent console\n\n", ""], check: (j) => expect(j.shortcuts).toBeUndefined() },
  { fixture: "01-sample-basic.yaml", name: "add a key to an existing section at its end", run: (d) => d.set(["upgrade", "baseline"], "prev.msi"), expected: ["  allowDowngrade: false\n", "  allowDowngrade: false\n  baseline: prev.msi\n"], check: (j) => expect(j.upgrade.baseline).toBe("prev.msi") },
  { fixture: "01-sample-basic.yaml", name: "new top-level key goes in schema order, with a blank line", run: (d) => d.set(["signing", "provider"], "pfxFile", order), expected: ["  allowDowngrade: false\n", "  allowDowngrade: false\n\nsigning:\n  provider: pfxFile\n"], check: (j) => expect(j.signing.provider).toBe("pfxFile") },
  { fixture: "01-sample-basic.yaml", name: "rename a key inside a list item", run: (d) => d.renameKey(["registry", 0, "name"], "valueName"), expected: ["    name: InstallChannel\n", "    valueName: InstallChannel\n"], check: (j) => expect(j.registry[0].valueName).toBe("InstallChannel") },
  { fixture: "01-sample-basic.yaml", name: "move a list item down swaps only the two items", run: (d) => d.moveItem(["files"], 0, 1), expected: ['  - source: publish/\n    exclude: ["*.pdb"]\n  - source: config/appsettings.default.json\n    target: config\n', '  - source: config/appsettings.default.json\n    target: config\n  - source: publish/\n    exclude: ["*.pdb"]\n'], check: (j) => expect(j.files[0].source).toBe("config/appsettings.default.json") },
  { fixture: "01-sample-basic.yaml", name: "removing the only firewall rule removes the section", run: (d) => d.removeItem(["firewall"], 0), expected: ['firewall:\n  - name: Acme Agent\n    program: AcmeAgent.Service.exe\n    port: "8080"\n    protocol: tcp\n    direction: in\n    profiles: "domain,private"\n    remoteAddresses: LocalSubnet\n\n', ""], check: (j) => expect(j.firewall).toBeUndefined() },
  { fixture: "01-sample-basic.yaml", name: "add a map key", run: (d) => d.insertKey(["product"], "icon", "app.ico"), expected: ["  helpUrl: https://example.com/acme-agent/help\n", "  helpUrl: https://example.com/acme-agent/help\n  icon: app.ico\n"], check: (j) => expect(j.product.icon).toBe("app.ico") },
  { fixture: "01-sample-basic.yaml", name: "add an account to a grant map", run: (d) => d.insertKey(["permissions", 0, "grant"], "Admins", "full"), expected: ["      NT SERVICE\\AcmeAgent: full\n  - service", "      NT SERVICE\\AcmeAgent: full\n      Admins: full\n  - service"], check: (j) => expect(j.permissions[0].grant.Admins).toBe("full") },
  { fixture: "01-sample-basic.yaml", name: "append to a flow list inside a block map", run: (d) => d.insertItem(["files", 0, "exclude"], "*.tmp"), expected: ['exclude: ["*.pdb"]', 'exclude: ["*.pdb", "*.tmp"]'], check: (j) => expect(j.files[0].exclude).toEqual(["*.pdb", "*.tmp"]) },
  { fixture: "01-sample-basic.yaml", name: "remove the only flow item keeps an empty flow list", run: (d) => d.remove(["files", 0, "exclude", 0]), expected: ['exclude: ["*.pdb"]', "exclude: []"], check: (j) => expect(j.files[0].exclude).toEqual([]) },

  // ---- 02 comments everywhere
  { fixture: "02-comments-everywhere.yaml", name: "set scalar keeps the trailing comment", run: (d) => d.set(["product", "name"], "Acme Agent 2"), expected: ["name: Acme Agent # display name", "name: Acme Agent 2 # display name"], check: (j) => expect(j.product.name).toBe("Acme Agent 2") },
  { fixture: "02-comments-everywhere.yaml", name: "set another scalar with trailing comment", run: (d) => d.set(["platform"], "arm64"), expected: ["platform: x64 # 64-bit only", "platform: arm64 # 64-bit only"] },
  { fixture: "02-comments-everywhere.yaml", name: "append item keeps end-of-file comments in place", run: (d) => d.insertItem(["shortcuts"], { name: "Third", target: "Three.exe" }), expected: ["    location: desktop\n", "    location: desktop\n  - name: Third\n    target: Three.exe\n"], check: (j) => expect(j.shortcuts).toHaveLength(3) },
  { fixture: "02-comments-everywhere.yaml", name: "removing the first item keeps the comment that heads the list", run: (d) => d.removeItem(["shortcuts"], 0), expected: ["  - name: Acme Console\n    target: AcmeAgent.Console.exe\n    location: startMenu # default anyway\n", ""], check: (j) => expect(j.shortcuts).toHaveLength(1), removesComments: 1 },
  { fixture: "02-comments-everywhere.yaml", name: "removing a later item removes the comment above it", run: (d) => d.removeItem(["shortcuts"], 1), expected: ["  # desktop, optional\n  - name: Acme Console (desktop)\n    target: AcmeAgent.Console.exe\n    location: desktop\n", ""], removesComments: 1 },
  { fixture: "02-comments-everywhere.yaml", name: "set a value inside the second item", run: (d) => d.set(["shortcuts", 1, "location"], "startup"), expected: ["location: desktop\n", "location: startup\n"] },
  { fixture: "02-comments-everywhere.yaml", name: "new key goes between blank lines", run: (d) => d.set(["scope"], "perUser", order), expected: ["platform: x64 # 64-bit only\n\n", "platform: x64 # 64-bit only\n\nscope: perUser\n\n"], check: (j) => expect(j.scope).toBe("perUser") },
  { fixture: "02-comments-everywhere.yaml", name: "add a key after a line that has a comment", run: (d) => d.insertKey(["product"], "icon", "a.ico"), expected: ["# family id\n", "# family id\n  icon: a.ico\n"] },
  { fixture: "02-comments-everywhere.yaml", name: "astral characters (surrogate pairs) keep offsets right", run: (d) => d.set(["product", "name"], "🚀 Rocket"), expected: ["name: Acme Agent # display name", "name: 🚀 Rocket # display name"], check: (j) => expect(j.product.name).toBe("🚀 Rocket") },
  { fixture: "02-comments-everywhere.yaml", name: "move item keeps each item's attached comment", run: (d) => d.moveItem(["shortcuts"], 1, 0), expected: ["  # start menu\n  - name: Acme Console\n    target: AcmeAgent.Console.exe\n    location: startMenu # default anyway\n  # desktop, optional\n  - name: Acme Console (desktop)\n    target: AcmeAgent.Console.exe\n    location: desktop\n", "  # start menu\n  # desktop, optional\n  - name: Acme Console (desktop)\n    target: AcmeAgent.Console.exe\n    location: desktop\n  - name: Acme Console\n    target: AcmeAgent.Console.exe\n    location: startMenu # default anyway\n"] },

  // ---- 03 flow style everywhere
  { fixture: "03-flow-style.yaml", name: "set scalar inside a flow map", run: (d) => d.set(["product", "name"], "Acme Agent 2"), expected: ["name: Acme Agent,", "name: Acme Agent 2,"] },
  { fixture: "03-flow-style.yaml", name: "add a key to a flow map", run: (d) => d.insertKey(["product"], "description", "Hello"), expected: ["F7B93}", "F7B93, description: Hello}"], check: (j) => expect(j.product.description).toBe("Hello") },
  { fixture: "03-flow-style.yaml", name: "append a flow map to a flow list", run: (d) => d.insertItem(["files"], { source: "x/" }), expected: ["{source: config/}]", "{source: config/}, {source: x/}]"] },
  { fixture: "03-flow-style.yaml", name: "remove the first item of a flow list", run: (d) => d.removeItem(["files"], 0), expected: ["{source: publish/, target: bin}, ", ""], check: (j) => expect(j.files).toEqual([{ source: "config/" }]) },
  { fixture: "03-flow-style.yaml", name: "remove the only item of a flow list leaves []", run: (d) => d.removeItem(["shortcuts"], 0), expected: ["[{name: Console, target: Console.exe}]", "[]"], check: (j) => expect(j.shortcuts).toEqual([]) },
  { fixture: "03-flow-style.yaml", name: "set inside a flow map at the end", run: (d) => d.set(["ui", "style"], "classic"), expected: ["style: modern}", "style: classic}"] },
  { fixture: "03-flow-style.yaml", name: "swap two flow items", run: (d) => d.moveItem(["files"], 0, 1), expected: ["[{source: publish/, target: bin}, {source: config/}]", "[{source: config/}, {source: publish/, target: bin}]"] },
  { fixture: "03-flow-style.yaml", name: "add a key to a small flow map", run: (d) => d.insertKey(["ui"], "logo", "logo.png"), expected: ["{style: modern}", "{style: modern, logo: logo.png}"] },
  { fixture: "03-flow-style.yaml", name: "create a missing section by schema order", run: (d) => d.set(["upgrade", "allowDowngrade"], true, order), expected: ["ui: {style: modern}\n", "upgrade:\n  allowDowngrade: true\nui: {style: modern}\n"] },

  // ---- 04 quoting styles
  { fixture: "04-quoted-strings.yaml", name: "double-quoted value stays double-quoted", run: (d) => d.set(["product", "name"], "Acme Pro 2"), expected: ['name: "Acme \\"Pro\\" Agent"', 'name: "Acme Pro 2"'] },
  { fixture: "04-quoted-strings.yaml", name: "double quotes are escaped", run: (d) => d.set(["product", "name"], 'Say "hi"'), expected: ['name: "Acme \\"Pro\\" Agent"', 'name: "Say \\"hi\\""'], check: (j) => expect(j.product.name).toBe('Say "hi"') },
  { fixture: "04-quoted-strings.yaml", name: "single-quoted value stays single-quoted", run: (d) => d.set(["product", "manufacturer"], "Acme & Co"), expected: ["manufacturer: 'Acme, Ltd.'", "manufacturer: 'Acme & Co'"] },
  { fixture: "04-quoted-strings.yaml", name: "apostrophe is doubled in single quotes", run: (d) => d.set(["product", "manufacturer"], "O'Neil"), expected: ["manufacturer: 'Acme, Ltd.'", "manufacturer: 'O''Neil'"], check: (j) => expect(j.product.manufacturer).toBe("O'Neil") },
  { fixture: "04-quoted-strings.yaml", name: "a quoted version stays a string", run: (d) => d.set(["product", "version"], "1.5.0"), expected: ['version: "1.4.0"', 'version: "1.5.0"'] },
  { fixture: "04-quoted-strings.yaml", name: "doubled apostrophes are replaced as a whole", run: (d) => d.set(["product", "description"], "plain text"), expected: ["description: 'It''s a background agent: syncs data'", "description: 'plain text'"] },
  { fixture: "04-quoted-strings.yaml", name: "set a shorthand string item", run: (d) => d.set(["files", 1], "docs/other.txt"), expected: ['- "docs/readme.txt"', '- "docs/other.txt"'] },
  { fixture: "04-quoted-strings.yaml", name: "turn a shorthand item into a mapping", run: (d) => d.replace(["files", 1], { source: "docs/readme.txt", target: "docs" }), expected: ['  - "docs/readme.txt"\n', "  - source: docs/readme.txt\n    target: docs\n"], check: (j) => expect(j.files[1]).toEqual({ source: "docs/readme.txt", target: "docs" }) },
  { fixture: "04-quoted-strings.yaml", name: "a number-looking string gets quotes", run: (d) => d.set(["product", "name"], "1234"), expected: ['name: "Acme \\"Pro\\" Agent"', 'name: "1234"'], check: (j) => expect(j.product.name).toBe("1234") },

  // ---- 05 anchors, aliases, merge keys
  { fixture: "05-anchors.yaml", name: "edit inside a merged item", run: (d) => d.set(["shortcuts", 0, "name"], "Main App"), expected: ["    name: Main\n", "    name: Main App\n"] },
  { fixture: "05-anchors.yaml", name: "edit the anchored definition", run: (d) => d.set(["defaults", "location"], "desktop"), expected: ["  location: startMenu\n", "  location: desktop\n"], check: (j) => expect(j.shortcuts[1].location).toBe("desktop") },
  { fixture: "05-anchors.yaml", name: "replace an alias with text", run: (d) => d.set(["shortcuts", 1, "description"], "Custom text"), expected: ["description: *maker", "description: Custom text"], check: (j) => expect(j.shortcuts[1].description).toBe("Custom text") },
  { fixture: "05-anchors.yaml", name: "anchor stays when the value changes", run: (d) => d.set(["product", "manufacturer"], "Acme Inc"), expected: ["manufacturer: &maker Acme Ltd", "manufacturer: &maker Acme Inc"] },
  { fixture: "05-anchors.yaml", name: "override a merged key by adding it to the item", run: (d) => d.set(["shortcuts", 0, "location"], "startup"), expected: ["    target: Main.exe\n", "    target: Main.exe\n    location: startup\n"], check: (j) => { expect(j.shortcuts[0].location).toBe("startup"); expect(j.shortcuts[1].location).toBe("startMenu"); } },
  { fixture: "05-anchors.yaml", name: "remove an item that starts with a merge key", run: (d) => d.removeItem(["shortcuts"], 0), expected: ["  - <<: *defaults\n    name: Main\n    target: Main.exe\n", ""] },

  // ---- 06 Hebrew
  { fixture: "06-hebrew.yaml", name: "Hebrew value replaced in place", run: (d) => d.set(["product", "name"], "מערכת חדשה"), expected: ["name: מערכת ניהול משרד", "name: מערכת חדשה"] },
  { fixture: "06-hebrew.yaml", name: "plain value with a double quote inside", run: (d) => d.set(["product", "manufacturer"], 'חברת בדיקה בע"מ'), expected: ['manufacturer: חברת אקמה בע"מ', 'manufacturer: חברת בדיקה בע"מ'], check: (j) => expect(j.product.manufacturer).toBe('חברת בדיקה בע"מ') },
  { fixture: "06-hebrew.yaml", name: "double-quoted Hebrew with a colon stays quoted", run: (d) => d.set(["product", "description"], "טקסט חדש: עם נקודתיים"), removesComments: 1, expected: ['description: "סוכן רקע שמסנכרן נתונים מול הענן # לא הערה"', 'description: "טקסט חדש: עם נקודתיים"'], check: (j) => expect(j.product.description).toBe("טקסט חדש: עם נקודתיים") },
  { fixture: "06-hebrew.yaml", name: "number with a Hebrew comment", run: (d) => d.set(["product", "language"], 1255), expected: ["language: 1037 # עברית", "language: 1255 # עברית"] },
  { fixture: "06-hebrew.yaml", name: "append to a block list uses the sibling quoting", run: (d) => d.insertItem(["files", 0, "exclude"], "*.log"), expected: ['      - "*.xml"\n', '      - "*.xml"\n      - "*.log"\n'] },
  { fixture: "06-hebrew.yaml", name: "add a Hebrew item", run: (d) => d.insertItem(["shortcuts"], { name: "מדריך", target: "Guide.pdf" }), expected: ["    description: מפעיל את המערכת\n", "    description: מפעיל את המערכת\n  - name: מדריך\n    target: Guide.pdf\n"] },
  { fixture: "06-hebrew.yaml", name: "add a key after a Hebrew comment", run: (d) => d.set(["product", "helpUrl"], "https://example.com"), expected: ["  language: 1037 # עברית\n", "  language: 1037 # עברית\n  helpUrl: https://example.com\n"] },

  // ---- 07 minimal
  { fixture: "07-minimal.yaml", name: "shorthand item to mapping", run: (d) => d.replace(["files", 0], { source: "publish/", target: "bin" }), expected: ["  - publish/\n", "  - source: publish/\n    target: bin\n"], check: (j) => expect(j.files[0]).toEqual({ source: "publish/", target: "bin" }) },
  { fixture: "07-minimal.yaml", name: "append a shorthand item", run: (d) => d.insertItem(["files"], "docs/"), expected: ["  - publish/\n", "  - publish/\n  - docs/\n"] },
  { fixture: "07-minimal.yaml", name: "insert an item first", run: (d) => d.insertItem(["files"], "first/", 0), expected: ["  - publish/\n", "  - first/\n  - publish/\n"], check: (j) => expect(j.files).toEqual(["first/", "publish/"]) },
  { fixture: "07-minimal.yaml", name: "removing the last item removes the key", run: (d) => d.removeItem(["files"], 0), expected: ["files:\n  - publish/\n", ""] },
  { fixture: "07-minimal.yaml", name: "add a key to the end of a block map", run: (d) => d.insertKey(["product"], "description", "Tiny app"), expected: ["upgradeCode: 22222222-2222-2222-2222-222222222222\n", "upgradeCode: 22222222-2222-2222-2222-222222222222\n  description: Tiny app\n"] },
  { fixture: "07-minimal.yaml", name: "create a nested section at the end", run: (d) => d.set(["ui", "style"], "classic", order), expected: ["  - publish/\n", "  - publish/\nui:\n  style: classic\n"] },
  { fixture: "07-minimal.yaml", name: "create a list at the end", run: (d) => d.insertItem(["shortcuts"], { name: "Run", target: "tiny.exe" }), expected: ["  - publish/\n", "  - publish/\nshortcuts:\n  - name: Run\n    target: tiny.exe\n"], check: (j) => expect(j.shortcuts[0].name).toBe("Run") },

  // ---- 08 empty values
  { fixture: "08-empty-values.yaml", name: "fill an empty value", run: (d) => d.set(["product", "description"], "Hi"), expected: ["  description:\n", "  description: Hi\n"], check: (j) => expect(j.product.description).toBe("Hi") },
  { fixture: "08-empty-values.yaml", name: "fill an empty list", run: (d) => d.insertItem(["shortcuts"], { name: "a", target: "b" }), expected: ["shortcuts:\n", "shortcuts:\n  - name: a\n    target: b\n"], check: (j) => expect(j.shortcuts).toEqual([{ name: "a", target: "b" }]) },
  { fixture: "08-empty-values.yaml", name: "add to an empty flow list", run: (d) => d.insertItem(["registry"], { root: "HKLM", key: "Software\\A", value: "x" }), expected: ["registry: []", "registry: [{root: HKLM, key: Software\\A, value: x}]"], check: (j) => expect(j.registry[0].key).toBe("Software\\A") },
  { fixture: "08-empty-values.yaml", name: "fill an empty section by setting a key", run: (d) => d.set(["ui", "style"], "classic"), expected: ["ui:\n", "ui:\n  style: classic\n"], check: (j) => expect(j.ui.style).toBe("classic") },
  { fixture: "08-empty-values.yaml", name: "fill the last empty value of a map", run: (d) => d.set(["product", "icon"], "app.ico"), expected: ["  icon:\n", "  icon: app.ico\n"] },
  { fixture: "08-empty-values.yaml", name: "remove an empty-valued key", run: (d) => d.remove(["product", "description"]), expected: ["  description:\n", ""] },

  // ---- 09 block scalars
  { fixture: "09-block-scalars.yaml", name: "replace a literal block scalar with one line", run: (d) => d.set(["product", "description"], "One line"), expected: ["description: |\n    First line of the description.\n    Second line.\n", 'description: "One line"\n'], check: (j) => expect(j.product.description).toBe("One line") },
  { fixture: "09-block-scalars.yaml", name: "multi-line text is written with escapes", run: (d) => d.set(["product", "description"], "a\nb"), expected: ["description: |\n    First line of the description.\n    Second line.\n", 'description: "a\\nb"\n'], check: (j) => expect(j.product.description).toBe("a\nb") },
  { fixture: "09-block-scalars.yaml", name: "replace a folded block scalar", run: (d) => d.set(["product", "helpUrl"], "https://x.example"), expected: ["helpUrl: >-\n    https://example.com/help\n    /page\n", 'helpUrl: "https://x.example"\n'] },
  { fixture: "09-block-scalars.yaml", name: "add a key after a block scalar", run: (d) => d.insertKey(["product"], "icon", "i.ico"), expected: ["    /page\n", "    /page\n  icon: i.ico\n"] },
  { fixture: "09-block-scalars.yaml", name: "remove a block scalar pair", run: (d) => d.remove(["product", "description"]), expected: ["  description: |\n    First line of the description.\n    Second line.\n", ""] },

  // ---- 10 sequences not indented
  { fixture: "10-unindented-seq.yaml", name: "append an item without extra indentation", run: (d) => d.insertItem(["files"], { source: "new/" }), expected: ["  target: more\n", "  target: more\n- source: new/\n"] },
  { fixture: "10-unindented-seq.yaml", name: "append to a nested list", run: (d) => d.insertItem(["files", 0, "exclude"], "*.tmp"), expected: ['  - "*.pdb"\n', '  - "*.pdb"\n  - "*.tmp"\n'] },
  { fixture: "10-unindented-seq.yaml", name: "add a key after a nested list", run: (d) => d.insertKey(["files", 0], "feature", "Main"), expected: ['  - "*.pdb"\n- source: extra/', '  - "*.pdb"\n  feature: Main\n- source: extra/'] },
  { fixture: "10-unindented-seq.yaml", name: "create a new list in the same style", run: (d) => d.insertItem(["registry"], { root: "HKLM", key: "K", value: "v" }), expected: ["  target: app.exe\n", "  target: app.exe\nregistry:\n- root: HKLM\n  key: K\n  value: v\n"] },
  { fixture: "10-unindented-seq.yaml", name: "remove an item", run: (d) => d.removeItem(["files"], 1), expected: ["- source: extra/\n  target: more\n", ""] },
  { fixture: "10-unindented-seq.yaml", name: "move the second item first", run: (d) => d.moveItem(["files"], 1, 0), expected: ['- source: app/\n  exclude:\n  - "*.pdb"\n- source: extra/\n  target: more\n', '- source: extra/\n  target: more\n- source: app/\n  exclude:\n  - "*.pdb"\n'] },

  // ---- 11 four-space indentation
  { fixture: "11-four-space-indent.yaml", name: "set in a wide-indent file", run: (d) => d.set(["product", "name"], "Wider"), expected: ["name: Wide Indent", "name: Wider"] },
  { fixture: "11-four-space-indent.yaml", name: "add a key with the file's indent", run: (d) => d.insertKey(["product"], "icon", "a.ico"), expected: ["upgradeCode: 66666666-6666-6666-6666-666666666666\n", "upgradeCode: 66666666-6666-6666-6666-666666666666\n    icon: a.ico\n"] },
  { fixture: "11-four-space-indent.yaml", name: "append an item in the file's list style", run: (d) => d.insertItem(["files"], { source: "new/", target: "x" }), expected: ["    -   source: docs/\n", "    -   source: docs/\n    -   source: new/\n        target: x\n"] },
  { fixture: "11-four-space-indent.yaml", name: "add a key inside a list item", run: (d) => d.insertKey(["files", 0], "feature", "Main"), expected: ["        target: bin\n", "        target: bin\n        feature: Main\n"] },
  { fixture: "11-four-space-indent.yaml", name: "remove a list item", run: (d) => d.removeItem(["files"], 0), expected: ["    -   source: app/\n        target: bin\n", ""] },

  // ---- 12 no newline at end of file
  { fixture: "12-no-trailing-newline.yaml", name: "insert a key before the last section", run: (d) => d.set(["scope"], "perUser", order), expected: ["files:", "scope: perUser\nfiles:"] },
  { fixture: "12-no-trailing-newline.yaml", name: "append at the end without a final newline", run: (d) => d.insertItem(["files"], { source: "more/" }), expected: ["  - source: docs/", "  - source: docs/\n  - source: more/"] },
  { fixture: "12-no-trailing-newline.yaml", name: "remove the last line", run: (d) => d.removeItem(["files"], 1), expected: ["\n  - source: docs/", ""] },
  { fixture: "12-no-trailing-newline.yaml", name: "set the last value", run: (d) => d.set(["files", 1, "source"], "docs2/"), expected: ["docs/", "docs2/"] },
  { fixture: "12-no-trailing-newline.yaml", name: "create a section at the end", run: (d) => d.set(["ui", "style"], "classic", order), expected: ["  - source: docs/", "  - source: docs/\nui:\n  style: classic"] },

  // ---- 13 services and permissions
  { fixture: "13-services-permissions.yaml", name: "change the service account", run: (d) => d.set(["services", 0, "account"], "LocalSystem"), expected: ["account: LocalService", "account: LocalSystem"] },
  { fixture: "13-services-permissions.yaml", name: "key with a backslash and a space", run: (d) => d.set(["permissions", 0, "grant", "NT SERVICE\\DemoSvc"], "modify"), expected: ["NT SERVICE\\DemoSvc: full", "NT SERVICE\\DemoSvc: modify"] },
  { fixture: "13-services-permissions.yaml", name: "add a right to a flow list", run: (d) => d.insertItem(["permissions", 2, "grant", "Users"], "execute"), expected: ["[readData, writeData]", "[readData, writeData, execute]"] },
  { fixture: "13-services-permissions.yaml", name: "turn a scalar into a flow list", run: (d) => d.set(["permissions", 0, "grant", "Users"], ["modify", "delete"]), expected: ["Users: modify\n", "Users: [modify, delete]\n"], check: (j) => expect(j.permissions[0].grant.Users).toEqual(["modify", "delete"]) },
  { fixture: "13-services-permissions.yaml", name: "remove a key from a map", run: (d) => d.remove(["permissions", 0, "grant", "Users"]), expected: ["      Users: modify\n", ""] },
  { fixture: "13-services-permissions.yaml", name: "remove a middle list item", run: (d) => d.removeItem(["permissions"], 1), expected: ["  - service: DemoSvc\n    grant:\n      Users: start-stop\n", ""] },
  { fixture: "13-services-permissions.yaml", name: "move the last item to the front", run: (d) => d.moveItem(["permissions"], 2, 0), expected: ["  - path: logs\n    grant:\n      Users: modify\n      NT SERVICE\\DemoSvc: full\n  - service: DemoSvc\n    grant:\n      Users: start-stop\n  - path: data\n    grant:\n      Users: [readData, writeData]\n", "  - path: data\n    grant:\n      Users: [readData, writeData]\n  - path: logs\n    grant:\n      Users: modify\n      NT SERVICE\\DemoSvc: full\n  - service: DemoSvc\n    grant:\n      Users: start-stop\n"] },

  // ---- 14 document markers
  { fixture: "14-document-markers.yaml", name: "edit after a document start marker", run: (d) => d.set(["product", "name"], "Markers 2"), expected: ["name: Markers\n", "name: Markers 2\n"] },
  { fixture: "14-document-markers.yaml", name: "append before the document end marker", run: (d) => d.insertItem(["files"], { source: "more/" }), expected: ["  - source: app/\n...", "  - source: app/\n  - source: more/\n..."] },
  { fixture: "14-document-markers.yaml", name: "add a root key before the end marker", run: (d) => d.set(["platform"], "x64", order), expected: ["files:\n", "platform: x64\nfiles:\n"], check: (j) => expect(j.platform).toBe("x64") },

  // ---- 15 multi-line flow
  { fixture: "15-multiline-flow.yaml", name: "append to a multi-line flow list", run: (d) => d.insertItem(["files", 0, "exclude"], "*.log"), expected: ['      "*.xml"\n    ]', '      "*.xml", "*.log"\n    ]'] },
  { fixture: "15-multiline-flow.yaml", name: "remove the first of a multi-line flow list", run: (d) => d.remove(["files", 0, "exclude", 0]), expected: ['      "*.pdb",\n      "*.xml"', '      "*.xml"'] },
  { fixture: "15-multiline-flow.yaml", name: "set a value in a flow map", run: (d) => d.set(["properties", "LOG_LEVEL"], "Debug"), expected: ["LOG_LEVEL: Information", "LOG_LEVEL: Debug"] },
  { fixture: "15-multiline-flow.yaml", name: "add a key to a flow map", run: (d) => d.insertKey(["properties"], "NEW", "x"), expected: ["MODE: fast}", "MODE: fast, NEW: x}"] },
  { fixture: "15-multiline-flow.yaml", name: "swap items of a multi-line flow list", run: (d) => d.moveItem(["files", 0, "exclude"], 0, 1), expected: ['"*.pdb",\n      "*.xml"', '"*.xml",\n      "*.pdb"'] },

  // ---- 16 quoted keys
  { fixture: "16-quoted-keys.yaml", name: "set through a quoted key", run: (d) => d.set(["product", "name"], "New"), expected: ['"name": Quoted Keys', '"name": New'] },
  { fixture: "16-quoted-keys.yaml", name: "rename a single-quoted key", run: (d) => d.renameKey(["product", "manufacturer"], "maker"), expected: ["'manufacturer':", "'maker':"] },
  { fixture: "16-quoted-keys.yaml", name: "rename a plain key", run: (d) => d.renameKey(["product", "version"], "ver"), expected: ["  version: 1.0.0", "  ver: 1.0.0"] },
  { fixture: "16-quoted-keys.yaml", name: "rename a double-quoted key", run: (d) => d.renameKey(["files"], "folders"), expected: ['"files":', '"folders":'] },
  { fixture: "16-quoted-keys.yaml", name: "add a plain key to a map with quoted keys", run: (d) => d.insertKey(["product"], "icon", "a.ico"), expected: ["upgradeCode: BBBBBBBB-BBBB-BBBB-BBBB-BBBBBBBBBBBB\n", "upgradeCode: BBBBBBBB-BBBB-BBBB-BBBB-BBBBBBBBBBBB\n  icon: a.ico\n"] },

  // ---- 17 sections separated by blank lines
  { fixture: "17-sections-blank-lines.yaml", name: "new section lands between blank lines", run: (d) => d.set(["scope"], "perMachine", order), expected: ["platform: x64\n\n", "platform: x64\n\nscope: perMachine\n\n"] },
  { fixture: "17-sections-blank-lines.yaml", name: "unknown key is appended with a blank line", run: (d) => d.insertKey([], "x-custom", 1), expected: ["  guide: true\n", "  guide: true\n\nx-custom: 1\n"] },
  { fixture: "17-sections-blank-lines.yaml", name: "removing a section removes one blank line", run: (d) => d.remove(["platform"]), expected: ["platform: x64\n\n", ""] },
  { fixture: "17-sections-blank-lines.yaml", name: "removing the last section removes the blank line before it", run: (d) => d.remove(["outputs"]), expected: ["\noutputs:\n  guide: true\n", ""] },

  // ---- 18 comments only
  { fixture: "18-comments-only.yaml", name: "first key goes after the comments", run: (d) => d.set(["product", "name"], "New"), expected: ["# Fill in the product section.\n", "# Fill in the product section.\nproduct:\n  name: New\n"] },
  { fixture: "18-comments-only.yaml", name: "first list goes after the comments", run: (d) => d.insertItem(["files"], "app/"), expected: ["# Fill in the product section.\n", "# Fill in the product section.\nfiles:\n  - app/\n"] },

  // ---- 19 numbers and booleans
  { fixture: "19-numbers-bools.yaml", name: "boolean", run: (d) => d.set(["upgrade", "allowDowngrade"], true), expected: ["allowDowngrade: false", "allowDowngrade: true"], check: (j) => expect(j.upgrade.allowDowngrade).toBe(true) },
  { fixture: "19-numbers-bools.yaml", name: "number stays a number", run: (d) => d.set(["firewall", 0, "port"], 9090), expected: ["port: 8080", "port: 9090"], check: (j) => expect(j.firewall[0].port).toBe(9090) },
  { fixture: "19-numbers-bools.yaml", name: "digits typed as text are quoted", run: (d) => d.set(["firewall", 0, "port"], "9090"), expected: ["port: 8080", 'port: "9090"'], check: (j) => expect(j.firewall[0].port).toBe("9090") },
  { fixture: "19-numbers-bools.yaml", name: "a range is a plain string", run: (d) => d.set(["firewall", 0, "port"], "8080-8090"), expected: ["port: 8080", "port: 8080-8090"], check: (j) => expect(j.firewall[0].port).toBe("8080-8090") },
  { fixture: "19-numbers-bools.yaml", name: "change language number", run: (d) => d.set(["product", "language"], 1031), expected: ["language: 1033", "language: 1031"] },
  { fixture: "19-numbers-bools.yaml", name: "add a key to a map of booleans", run: (d) => d.insertKey(["upgrade"], "baseline", "prev.msi"), expected: ["  allowSameVersionUpgrade: true\n", "  allowSameVersionUpgrade: true\n  baseline: prev.msi\n"] },
  { fixture: "19-numbers-bools.yaml", name: "remove a key", run: (d) => d.remove(["product", "language"]), expected: ["  language: 1033\n", ""] },

  // ---- 20 Windows paths
  { fixture: "20-windows-paths.yaml", name: "plain value with backslashes", run: (d) => d.set(["files", 0, "target"], "bin\\tools2"), expected: ["target: bin\\tools\n", "target: bin\\tools2\n"], check: (j) => expect(j.files[0].target).toBe("bin\\tools2") },
  { fixture: "20-windows-paths.yaml", name: "double-quoted installDir", run: (d) => d.set(["installDir"], "[ProgramFiles64Folder]\\Other"), expected: ['"[ProgramFiles64Folder]\\\\Acme\\\\Typed"', '"[ProgramFiles64Folder]\\\\Other"'] },
  { fixture: "20-windows-paths.yaml", name: "registry key path", run: (d) => d.set(["registry", 0, "key"], "Software\\Acme\\Other"), expected: ["key: Software\\Acme\\Typed", "key: Software\\Acme\\Other"] },
  { fixture: "20-windows-paths.yaml", name: "add a key to a registry item", run: (d) => d.insertKey(["registry", 0], "type", "string"), expected: ["    value: stable\n", "    value: stable\n    type: string\n"] },
  { fixture: "20-windows-paths.yaml", name: "add a registry item", run: (d) => d.insertItem(["registry"], { root: "HKCU", key: "Software\\Acme\\Typed", value: "1", type: "dword" }), expected: ["    value: stable\n", '    value: stable\n  - root: HKCU\n    key: Software\\Acme\\Typed\n    value: "1"\n    type: dword\n'] },

  // ---- 21 comments after the last item
  { fixture: "21-trailing-comments-last.yaml", name: "set a value that has a trailing comment", run: (d) => d.set(["files", 1, "source"], "docs2/"), expected: ["source: docs/ # last item", "source: docs2/ # last item"] },
  { fixture: "21-trailing-comments-last.yaml", name: "append after a last item that has comments", run: (d) => d.insertItem(["files"], "extra/"), expected: ["    # an indented comment after the last item\n", "    # an indented comment after the last item\n  - extra/\n"] },
  { fixture: "21-trailing-comments-last.yaml", name: "remove the last item", run: (d) => d.removeItem(["files"], 1), expected: ["  - source: docs/ # last item has a comment\n    # an indented comment after the last item\n", ""], removesComments: 2 },

  // ---- 22 deep and mixed flow/block
  { fixture: "22-deep-and-mixed.yaml", name: "flow map root value", run: (d) => d.set(["product", "name"], "Mixed 2"), expected: ["name: Mixed,", "name: Mixed 2,"] },
  { fixture: "22-deep-and-mixed.yaml", name: "append to a flow list with mixed quotes", run: (d) => d.insertItem(["files", 0, "exclude"], "*.log"), expected: ["'*.tmp']", "'*.tmp', \"*.log\"]"] },
  { fixture: "22-deep-and-mixed.yaml", name: "flow map inside a block list", run: (d) => d.set(["files", 1, "target"], "documents"), expected: ["target: docs}", "target: documents}"] },
  { fixture: "22-deep-and-mixed.yaml", name: "double-quoted property reference", run: (d) => d.set(["configEdits", 0, "value"], "[LOG]"), expected: ['"[LOG_LEVEL]"', '"[LOG]"'] },
  { fixture: "22-deep-and-mixed.yaml", name: "add a key to a flow map inside a block list", run: (d) => d.insertKey(["files", 1], "feature", "Main"), expected: ["target: docs}", "target: docs, feature: Main}"] },
  { fixture: "22-deep-and-mixed.yaml", name: "remove the last key of a flow map", run: (d) => d.remove(["files", 1, "target"]), expected: ["{source: docs/, target: docs}", "{source: docs/}"] },
  { fixture: "22-deep-and-mixed.yaml", name: "rename a key in a flow map", run: (d) => d.renameKey(["files", 1, "target"], "dest"), expected: ["target: docs}", "dest: docs}"] },
];
