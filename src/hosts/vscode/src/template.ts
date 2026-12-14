import { randomUUID } from "node:crypto";

const quote = (v: string): string => '"' + v.replace(/\\/g, "\\\\").replace(/"/g, '\\"') + '"';

/** The commented starter file, the same content as `installo init`. */
export function renderTemplate(name: string, manufacturer: string, upgradeCode: string = randomUUID().toUpperCase()): string {
  return `# yaml-language-server: $schema=https://raw.githubusercontent.com/installo/installo/main/schema/installo.schema.json
# Installo project file. Build with: installo build
schemaVersion: 1

product:
  name: ${quote(name)}
  manufacturer: ${quote(manufacturer)}
  version: 1.0.0
  # Identifies this product family across versions. Never change it.
  upgradeCode: ${upgradeCode}

platform: x64
scope: perMachine

# Folders or files to install. Paths are relative to this file.
files:
  - source: ./bin/Release/publish

# Uncomment to add a Start menu shortcut.
# shortcuts:
#   - name: ${name}
#     target: App.exe
#     location: startMenu
`;
}
