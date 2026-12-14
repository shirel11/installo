# Installo for Visual Studio

VSIX for Visual Studio 2022 and 2026 (17.0 up to 18.x, amd64 and arm64). It is the Visual Studio host of the Installo Studio contract
(`docs/studio-host-protocol.md`); the VS Code host is `src/hosts/vscode`.

## Build

```powershell
.\build.ps1 -Test        # builds the VSIX with the Visual Studio MSBuild and runs the unit tests
```

Output: `Installo.VisualStudio\bin\Release\net472\Installo.VisualStudio.vsix`. The projects are not part of `Installo.slnx`
(the VSSDK build tools need MSBuild.exe). The script never installs the VSIX. If `src\studio-web\dist` exists it is packed under `Studio\`,
otherwise the visual editor shows a placeholder page.

## Layout

| Folder | Content |
|---|---|
| `Installo.VisualStudio.Core` | VS-free logic (net472): server discovery, theme mapping, message validation, edit application, session, HTML/CSP, key routing |
| `Installo.VisualStudio` | The VSIX: package, LSP client, editor factory, WebView2 control, commands, item template |
| `tests/Installo.VisualStudio.Tests` | xUnit (net472) tests of the Core library against fake buffers and hosts |

## Design decisions

- **One document.** The editor factory reuses the RDT document data (`IVsTextBuffer`) of the text editor, or creates one (with the
  installo content type) when the visual editor is opened first. Both editors show the same `ITextBuffer`: no copy, no sync, one dirty flag,
  one save, one undo history. `applyEdits` is one `ITextEdit` inside one undo transaction; `textChanged` is sent from `PostChanged`.
- **RPC.** Requests use the JSON-RPC connection of the VS LSP client (`ILanguageClientCustomMessage2.AttachForCustomMessageAsync`), so the text
  editor, the visual editor and the commands share one `installo serve` that knows the unsaved text. If the LSP client is not running (for example a
  command from Solution Explorer), a private `installo serve --stdio` process is started and requests carry the buffer text.
- **Language server discovery.** Option `Installo > General > Server path`, then `installo.exe` on PATH, then the repository Debug build through `dotnet`.
- **Keys.** WebView2 loses Tab, arrows and edit shortcuts to Visual Studio accelerators. The pane posts those keys straight to the focused window,
  and an injected script reports Ctrl+S, and Ctrl+Z / Ctrl+Y outside text inputs, as a private `hostKey` message (Save runs `File.SaveSelectedItems`,
  undo and redo use the shared undo history).
- **Page.** `https://installo-studio.local` maps to the `Studio` folder; `index.html` is served rewritten (CSP with nonce, theme variables). WebView2 user data
  lives in `%LOCALAPPDATA%\Installo\VS\WebView2`.
