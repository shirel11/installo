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

## Start from a solution

Right click the solution (or a C#, VB or F# project) in Solution Explorer:

- **Installo: Create installer (YAML)...** creates an empty `installo.yaml` next to it (added to Solution Items for a solution) and opens
  Installo Studio on the onboarding wizard, already reading that solution: product, version, main program, publish folder, shortcuts and screens
  are filled in from it. If the solution already has an installo yaml, it asks to open that one instead.
- **Installo: Open in Studio** opens the existing installo yaml of the solution, or does the same as Create when there is none.

## Design decisions

- **One document.** The editor factory reuses the RDT document data (`IVsTextBuffer`) of the text editor, or creates one (with the
  installo content type) when the visual editor is opened first. Both editors show the same `ITextBuffer`: no copy, no sync, one dirty flag,
  one save, one undo history. The Installo commands open the text editor first, so the file is loaded before Studio wraps the buffer;
  when Studio is opened first (Open With), the pane waits for `IVsTextBufferDataEvents.OnLoadCompleted`. `applyEdits` is one `ITextEdit` inside one undo transaction; `textChanged` is sent from `PostChanged`.
- **RPC.** Requests use the JSON-RPC connection of the VS LSP client (`ILanguageClientCustomMessage2.AttachForCustomMessageAsync`), so the text
  editor, the visual editor and the commands share one `installo serve` that knows the unsaved text. If the LSP client is not running (for example a
  command from Solution Explorer), a private `installo serve --stdio` process is started and requests carry the buffer text.
- **Language server discovery.** Option `Installo > General > Server path`, then `installo.exe` on PATH, then the known install folders
  (`%USERPROFILE%\.dotnet\tools`, which Visual Studio does not see on PATH until restarted, and the CLI bundled with Installo Studio under
  `%ProgramFiles%\Installo\Installo Studio\cli`), then nothing: a build inside
  the open solution is never run, because any repository could plant one. Developers of Installo allow it with the environment variable
  `INSTALLO_DEV_SERVER=1` (then the repository Debug build runs through `dotnet`). When nothing is found, a message shows
  `dotnet tool install -g Installo.Cli` and offers to copy it.
- **Keys.** WebView2 loses Tab, arrows and edit shortcuts to Visual Studio accelerators. The pane posts those keys straight to the focused window,
  and an injected script reports Ctrl+S, and Ctrl+Z / Ctrl+Y outside text inputs, as a private `hostKey` message (Save runs `File.SaveSelectedItems`,
  undo and redo use the shared undo history). Every save command first asks the page for the last keystrokes (`flush`), then runs again.
- **Crashes.** When the page's process fails the page is loaded again (a new WebView2 when the whole browser is gone); a second failure within
  10 seconds shows a message instead.
- **Page.** `https://installo-studio.local` maps to the `Studio` folder; `index.html` is served rewritten (CSP with nonce, theme variables). WebView2 user data
  lives in `%LOCALAPPDATA%\Installo\VS\WebView2`.
