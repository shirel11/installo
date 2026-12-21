---
name: installo-yaml
description: Create or change an installo.yaml (Installo MSI project) from the user's description of what the installer must do. Interviews for the missing facts, picks the right sections, writes the YAML, then lints, builds and (when possible) tests it. Use when the user asks for an installer, an MSI, a setup, an installo.yaml, or to add something to one (a service, shortcut, firewall rule, IIS site, prerequisite, custom action and so on), in any language.
---

# Writing installo.yaml

Read [docs/ai-guide.md](../../../docs/ai-guide.md) first: it has the interview checklist, the map from needs to sections, the rules that break builds and a complete example. Then read only the sections of [docs/yaml-reference.md](../../../docs/yaml-reference.md) that you use (it is large; grep for `## <section>`). The schema `schema/installo.schema.json` is the final word on keys and values.

## Steps

1. **Find what exists.** An `installo.yaml` already there is changed in place: keep its comments, order and `upgradeCode`. Look for a publish folder (`bin/Release/**/publish`) and the app's project file.
2. **Interview.** Ask only what changes the YAML (checklist in the guide), two or three questions at a time. Use the defaults from the guide for the rest and list them in your answer.
3. **Start from a generator** for a new project:
   - `installo suggest <publish folder>` when there is a publish folder.
   - `installo init --template <t> --name "<Name>" --manufacturer "<Company>" --dir <folder>` for a known kind of app. It also makes the `upgradeCode`.
4. **Write the sections** with the needs map. Copy patterns from the matching folder in `samples/`. Prefer declarative sections over `steps`, `scripts` and `customActions`.
5. **Check, in this order, and fix until clean:**
   - `installo lint <folder>`: parse and schema errors (INS1xxx) with line numbers.
   - `installo build <folder> --no-sign`: tables, ICE validation, outputs. Look up any code in `docs/diagnostics.md`.
   - With Windows Sandbox: add `expect:` entries and run `installo test <folder>`.
   The CLI is `installo` on the PATH, or `src/Installo.Cli/bin/Debug/net10.0-windows/installo.exe` after `dotnet build Installo.slnx`.
6. **Report:** what the installer does, the defaults you chose, the warnings left and why, and what was not verified (for example: built but not installed).

## Never

- Change the `upgradeCode` of an existing product, or copy one from a sample or another product.
- Put passwords, keys or certificates in the YAML. `signing` takes environment variable names.
- Add keys that the schema does not have. They are errors.
- Run `installo test` or install the MSI on the user's own machine to "check" it. Install testing runs only in Windows Sandbox.
