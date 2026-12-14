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
| `src/screens/` | Start (wizard), Product, Files, Shortcuts, summary screens |
| `src/i18n/` | `en.ts` and `he.ts` (same keys, checked by a test) |
| `src/theme/` | Host theme to Fluent tokens, CSP nonce renderer |

## Minimal edits

`YamlDoc` parses with `yaml` (concrete syntax kept) and returns `{offset, length, text}` edits against the current text. Only the node that changes is touched: quoting style, comments, key order, indentation, flow or block style, anchors and line endings stay. Several steps can be composed into one edit (`composeEdits`).

## Theme variables

The host sends these 24 `--installo-*` variables (and injects them as a static `:root` style). Missing ones fall back to Fluent defaults for the theme kind. No other names are needed.

`--installo-accent --installo-accent-fg --installo-accent-hover --installo-bg --installo-bg-raised --installo-bg-subtle --installo-border --installo-danger --installo-fg --installo-focus --installo-font-family --installo-font-mono --installo-font-size --installo-hover --installo-info --installo-input-bg --installo-input-border --installo-input-fg --installo-link --installo-muted --installo-selection --installo-selection-fg --installo-success --installo-warning`

The list and the mapping to Fluent tokens are in `src/theme/theme.ts`.

## CSP

The bundle needs no inline script and no eval. Fluent (Griffel) adds `<style>` elements at runtime; they get the nonce from `<meta property="csp-nonce" content="...">` (see `createNonceRenderer`). Theme variables are written through CSSOM (`style.setProperty`), which a strict CSP allows.
