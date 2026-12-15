# Installo Studio web UI

The visual editor of Installo (screens S1 and S2 of `docs/STUDIO.md`). It runs inside a host (VS Code webview, Visual Studio WebView2 tool window, standalone shell) and talks to it only through `docs/studio-host-protocol.md`. In a plain browser a `DevHost` stands in for the IDE.

```
npm ci
npm run dev        # http://localhost:5173 (?locale=he&theme=dark&demo=1&empty=1)
npm run build      # tsc --noEmit, then dist/index.html + studio.js + studio.css
npm test           # Vitest: golden YAML edits, fuzz, host, screens, axe
npm run screenshots   # needs: npx playwright install chromium
```

## Layout

| Path | What |
|---|---|
| `src/host/` | Typed protocol client, VS Code and WebView2 transports, `DevHost` |
| `src/doc/` | `YamlDoc` (comment-preserving minimal edits), read model |
| `src/schema/` | Bundled `schema/installo.schema.json`, small validator, field info |
| `src/state/` | Store (document mirror, edit queue, problems, navigation) |
| `src/shell/` | Header, navigation, context panel, Problems, status bar, command palette, search |
| `src/screens/` | Start and the setup wizard, Overview, Product, Files (`content/`: rules, result tree, optional parts), Shortcuts, Prerequisites (`prerequisites/`), Build and Publish screens |
| `src/screens/system/`, `src/screens/look/` | One file per page of System changes (`index.tsx` picks the page: services, registry with a key tree and .reg import, firewall, tasks, permissions, scripts, drivers, upgrades, plus the advanced pages IIS, SQL, COM, misc, instances, test expectations) and the Look and languages page (style, logo, accent, languages, `ui.strings` overrides). Pure helpers: `regImport.ts`, `permissionsModel.ts`, `look/languages.ts` |
| `src/screens/experience/`, `src/designer/` | Installer screens. `experience/` holds the flow and the block read model and edits (`flow.ts`, `blocks.ts`, `blockEdits.ts`, `PreviewPane.tsx`). `designer/` is the drag and drop screen designer (canvas, collapsible toolbox and properties, flow strip, footer buttons, real preview) with `replica/`, the in-browser replica of the installer screens. Every standard screen is drawn from its parts in one flowing host, so the built-in look and an edited layout are identical. Contract (blocks, buttons, native parity) in `docs/ui-blocks.md` |
| `src/screens/publish/`, `src/screens/build/`, `src/screens/overview/` | Build results and Tools pages; Signing, Output formats and Updates sections; the Overview suggestions and last build blocks. Server helpers (explain, quick fixes, suggestions, snippet merge) are in `src/state/serverTools.ts` |
| `src/i18n/` | `en/` and `he/`: one file per area, merged into one dictionary (see Strings) |
| `src/components/` | Shared building blocks (see Components) |
| `src/doc/nav.ts` | Navigation by task: groups, pages, keys per page |
| `src/theme/` | Host theme to Fluent tokens, CSP nonce renderer |

## Strings (i18n)

Each area has its own file: `i18n/en/<area>.ts` and `i18n/he/<area>.ts` (shell, nav, ui, overview, start, product, files, prerequisites, screens, look, system, distribute, publish, designer). `en/index.ts` and `he/index.ts` merge them. To add strings, edit only your area's two files, or create `<area>.ts` in both folders and list it in both `index.ts`. A key must exist in both languages and in exactly one file (tests check this).

### Hebrew and code

- `makeT("he")` wraps code in Unicode isolates (U+2066 to U+2069) so punctuation stays put: runs of Latin words with a path, flag or symbol in a Hebrew template, `${...}`, `#RRGGBB`, `[PROPERTY]`, `.ext`, dotted names and versions, and every code-like parameter value (see `needsIsolation`). English output is unchanged. Where JSX is rendered use `<bdi dir="ltr">`.
- Server diagnostics are localized on the client: `i18n/he/diagnostics.ts` (data, split by code area in `he/diag/`) has one Hebrew sentence per `INS` code and `i18n/en/diagnostics.ts` is generated from `docs/diagnostics.md` (`node scripts/gen-diagnostics-en.mjs`). A test reads the docs, so a new code needs its Hebrew entry. `DiagnosticText` shows the sentence, the quoted values of the English message as left-to-right details, and the original message on a second line; the English UI shows the message as it is. YAML syntax errors use `yaml.*` strings by parser code, Overview suggestions use `sug.kind.*` by kind (`i18n/diagnostics.ts`).

## Components (`src/components`, tokens in `src/theme/tokens.ts`)

- `Screen` page frame: title, one-line intro, `actions`, content up to 1040px (`wide` for the designer).
- `Section` h3 + optional description. Sections are separated by space, never boxes.
- `ItemList` + `ItemCard`: the only bordered container, for list items (title, summary, actions, body). `moveActions` adds reorder. A card never sits in a card (`nested`).
- `EmptyState`: one sentence that teaches, plus the next step.
- `FieldRow` (`FieldShell`, `TextField`, `SelectField`): label, "?" help, inline validation.
- `AdvancedSection` (`Advanced`): without a title, "More options" at the end of a section, open state remembered per section. With a title, a whole advanced section. The global Advanced switch decides if they exist.
- `IconButton`: icon only, with a required tooltip and aria-label.
- `ValueInput` (`TextField` uses it when the field has a reference type, inferred from the key by `inferRefType` or set with `refType`): a text input with an insert button (and Ctrl+Space) that lists variables, assets, text keys, installer values, answers, features, services and accounts, filtered by `type` (`text`, `path`, `file`, `icon`, `image`, `property`, `account`, `feature`, `service`, `condition`, `any`). Props: `value`, `onChange(value)`, `type`, `placeholder`, `label` (aria-label when no `Field` wraps it), `ltr`, `multiline`, `contentAfter`, `plain`, optional `choices`/`choicesOnly`/`replace` for screen specific choices. The list comes from `installo/references` (`state/references.ts`, with a local fallback from the document); `${...}` references in the value show as chips, an unknown one gets a warning with a suggestion, and a text field can move its text into `texts` ("Create a text key").
- `Only keys` / `PageScope`: narrow a shared screen to the YAML keys of the current nav page.
- Spacing `space` (4px scale) and `typeScale` (12/13/16/20/28). Use Fluent color tokens only.

## Navigation

`doc/nav.ts` lists the groups and pages and the top-level YAML keys each page owns. The groups:

- Overview and Product: one page each.
- What gets installed: Files, Optional parts, Shortcuts, File types and protocols.
- Required software: one page.
- Installer screens: Screens (the designer), Look and languages, and Translations (`texts`: a key per row, a column per language, CSV import and export).
- System changes: Services, Registry and environment, Firewall and network, Scheduled tasks, Permissions, Config files and scripts, Drivers, Upgrades and properties, plus the advanced pages IIS, SQL, COM, Fonts/certificates/INI/event logs and Instances.
- Variables and assets (right under Product): named values (`variables`) and named files (`assets`) with where they are used.
- Build and distribute: Build results, Signing, Output formats, Updates, Profiles, Tools, plus the advanced Test expectations.

Start is outside the groups. `store.navigatePage(id)` opens a page, `store.navigate(topic, path)` still works and picks the page from the path. Problem badges roll up to the group, and the command palette lists every page of `nav.ts`.

## View

The status bar has a View menu: density (compact is the default, comfortable brings the older spacing back) and UI scale (90, 100, 110 percent). Both are saved in localStorage and applied as classes on `<html>` (`ui-comfortable`, `ui-scale-90`, `ui-scale-110`), so no inline style is needed. Spacing and type sizes are CSS variables (`--ins-*` in `studio.css`, read through `theme/tokens.ts`).

## Minimal edits

`YamlDoc` parses with `yaml` (concrete syntax kept) and returns `{offset, length, text}` edits against the current text. Only the node that changes is touched: quoting style, comments, key order, indentation, flow or block style, anchors and line endings stay. Several steps can be composed into one edit (`composeEdits`).

## Theme variables

The host sends these 24 `--installo-*` variables (and injects them as a static `:root` style). Missing ones fall back to Fluent defaults for the theme kind. No other names are needed.

`--installo-accent --installo-accent-fg --installo-accent-hover --installo-bg --installo-bg-raised --installo-bg-subtle --installo-border --installo-danger --installo-fg --installo-focus --installo-font-family --installo-font-mono --installo-font-size --installo-hover --installo-info --installo-input-bg --installo-input-border --installo-input-fg --installo-link --installo-muted --installo-selection --installo-selection-fg --installo-success --installo-warning`

The list and the mapping to Fluent tokens are in `src/theme/theme.ts`.

## CSP

The bundle needs no inline script and no eval. Fluent (Griffel) adds `<style>` elements at runtime; they get the nonce from `<meta property="csp-nonce" content="...">` (see `createNonceRenderer`). Theme variables are written through CSSOM (`style.setProperty`), which a strict CSP allows.
