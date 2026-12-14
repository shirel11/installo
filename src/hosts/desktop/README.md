# Installo Studio (standalone desktop app)

WPF shell with a WebView2 that hosts the `src/studio-web` UI. The host side of `docs/studio-host-protocol.md`.

## Build and package

```
dotnet build src/hosts/desktop
dotnet publish src/hosts/desktop -c Release -o src/hosts/desktop/out/publish
dotnet run --project src/Installo.Cli -- build src/hosts/desktop/installo.yaml --no-sign
```

`dotnet publish` also publishes the `installo` CLI into `cli\` next to the app (skip with `-p:BundleCli=false`).
If `src/studio-web/dist/index.html` exists at build time, the dist is copied to `studio-web\` next to the exe.
Without it the app shows a placeholder page that speaks the protocol.

## What the web UI sees

- The page is served from `https://studio.installo/` by the host (`WebResourceRequested`), with a CSP that needs a
  per-load nonce (`<meta property="csp-nonce">`), and the 24 `--installo-*` variables on `:root`.
- `window.installoHost.postMessage(obj)` sends a message to the host. Host messages arrive as `message` events on
  `window` (`event.data` is the object), the same as in a VS Code webview. `window.chrome.webview` works too.
- Ctrl+Z, Ctrl+Y, Ctrl+S, Ctrl+O and Ctrl+N are handled by the host even when the page has focus.
- `INSTALLO_STUDIO_LANG=he` (or `en`) overrides the UI language, for testing.
