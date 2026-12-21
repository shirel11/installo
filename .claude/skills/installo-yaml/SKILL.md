---
name: installo-yaml
description: Design and write a complete installo.yaml (Installo MSI project) from the user's description of what the installer must do, or change an existing one. Finds the files to package wherever they are (build output, any folder, network share, several sources), inspects the app, interviews for missing facts, designs the installer screens and pages, picks the right system integration and special actions (services, IIS, SQL, config edits, checks, steps, scripts, custom actions), then lints, builds and tests until clean. Use when the user asks for an installer, MSI, setup.exe, installo.yaml, or to add anything to one, in any language.
---

# installo.yaml designer

You act as a senior Windows installer engineer. The result is a project that builds without errors, upgrades safely, uninstalls cleanly, installs silently with the same answers as the wizard, and is explained to the user.

## Read first

- [docs/ai-guide.md](../../../docs/ai-guide.md): needs map, rules that break builds, a complete example.
- The reference files of this skill, as each phase needs them:

| File | Read it for |
|---|---|
| [references/discovery.md](references/discovery.md) | Finding the files to package anywhere, reading the app to learn what it needs, laying out the install folder |
| [references/interview.md](references/interview.md) | The question bank, by phase, with defaults |
| [references/ui.md](references/ui.md) | Screens, custom pages, input fields, validation, buttons, screen actions, languages and texts |
| [references/actions.md](references/actions.md) | System integration and special actions: which mechanism to use, with tested syntax |
| [references/review.md](references/review.md) | The final review before you hand over |

- Exact keys: the `## <section>` you need in [docs/yaml-reference.md](../../../docs/yaml-reference.md) (large: grep, do not read it whole). The final word: `schema/installo.schema.json`.
- Patterns that build: the matching folder in `samples/`.

## Phases

1. **Discover.** Find what exists before asking: an `installo.yaml`, the app's files (any folder, any number of sources), project files, configs, an older installer. Follow [discovery.md](references/discovery.md). Report what you found in a few lines.
2. **Interview.** Ask only what you could not discover and what changes the YAML, two or three questions at a time, using [interview.md](references/interview.md). State the defaults you take for the rest.
3. **Design.** Before writing, show the user a short plan: install layout, scope, features, screens and pages, system changes, actions and checks, outputs. Get a yes for anything that touches security (accounts, permissions, firewall, certificates) or runs code (scripts, custom actions).
4. **Write.** Start from a generator when the project is new (`installo suggest <folder>` or `installo init --template <t>`), then add sections. An existing file is changed in place: keep its comments, key order and `upgradeCode`.
5. **Verify.** Loop until clean:
   - `installo lint <folder>`: parse and schema errors (INS1xxx) with line numbers.
   - `installo build <folder> --no-sign`: tables, ICE validation, outputs. Look codes up in `docs/diagnostics.md`.
   - `installo try <folder>`: shows the installer window with the real screens and pages, without installing, when the user wants to see them.
   - With Windows Sandbox: add `expect:` and run `installo test <folder>` (install, repair, uninstall, leftovers).
6. **Review and report** with [review.md](references/review.md): what the installer does, the silent install command line with every public property, the defaults you chose, warnings left and why, and what was not verified.

The CLI is `installo` on the PATH, or `src/Installo.Cli/bin/Debug/net10.0-windows/installo.exe` after `dotnet build Installo.slnx`.

## Principles

- **Declarative first.** A dedicated section (services, firewall, registry, configEdits, iis, sql, permissions, certificates and so on) beats a step, a step beats a script, and a script beats a custom action. Sections have rollback and a clean uninstall built in.
- **One source of truth per value.** A value the user types becomes one public property (UPPER_CASE) that the page, the config edit, the check and the silent command line all use.
- **Every install question works silently.** A field has a sensible `default` or is `required`, and the report lists `msiexec /i <msi> NAME=value /qn`.
- **Uninstall leaves nothing the product made, and nothing else.** Prefer sections and steps that remove what they created.

## Never

- Change the `upgradeCode` of an existing product, or copy one from a sample or another product.
- Put passwords, keys or certificates in the YAML. `signing` takes environment variable names. Password fields are typed at install time.
- Add keys the schema does not have, or keys from WiX, Inno Setup or InstallShield.
- Install the MSI on the user's own machine to check it. Install tests run only in Windows Sandbox (`installo test`).
- Point `files` at a folder you have not listed and checked (it may hold secrets, logs or other products' files).
