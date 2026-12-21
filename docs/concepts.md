# Concepts: how Installo works

This page explains what happens between your `installo.yaml` and the finished MSI, and what Installo decides for you. Read it once and the rest of the documentation will make more sense. For the code layout see [Architecture](architecture.md).

## The pipeline

You describe the product. Installo does the Windows Installer work.

```mermaid
flowchart LR
    Y["installo.yaml"] --> P["Parse and lint<br/>(INS1xxx)"]
    P --> M["Project model<br/>(immutable)"]
    M --> S1["Sign files<br/>inside the package"]
    S1 --> B["Plan and build<br/>MSI tables + cabinet<br/>(INS3xxx)"]
    B --> V["ICE validation<br/>+ Upgrade Guard<br/>(ICExx, INS4xxx)"]
    V --> S2["Sign the MSI"]
    S2 --> BU["setup.exe<br/>(only with prerequisites)"]
    S2 --> O["Outputs<br/>Intune, winget,<br/>IT guide (INS6xxx)"]
    BU --> O
    O --> T["installo test<br/>in Windows Sandbox<br/>(INS7xxx)"]
```

1. **Parse.** The YAML becomes an in-memory model. Every problem is reported with a file, a line and a stable `INSxxxx` code, and unknown keys come with a "did you mean" suggestion.
2. **Build.** Installo plans the MSI tables from the model and writes them directly through the Windows Installer API (`msi.dll`). The files go into a cabinet (`cabinet.dll`). There is no WiX and no XML in between.
3. **Check.** Microsoft's ICE rules (`darice.cub`) validate the MSI. If you give a baseline, the Upgrade Guard compares the new MSI with the previous release and reports changes that break upgrade, repair or uninstall.
4. **Sign and package.** Files are signed before they are packed, then the MSI, then hashes are computed. A `setup.exe` is built only when the project lists prerequisites.
5. **Outputs.** The Intune package, winget manifests and an IT deployment guide are written after signing, so their hashes are correct.
6. **Test.** `installo test` installs, repairs, upgrades and uninstalls in a disposable Windows Sandbox.

## What Installo generates for you

These are the parts of an MSI that are easy to get wrong by hand. You never write them.

| Generated | What it is | Why it matters |
|---|---|---|
| **Components** | The unit Windows uses to track and refcount installed files and settings. Each file gets one, with a key path | Wrong components cause files that are not removed, not repaired, or removed too early |
| **GUIDs** | Identifiers for every component, feature and instance transform | They are computed from stable inputs (UUIDv5), so the same project always gets the same GUIDs. Upgrades depend on this |
| **Identifiers** | Valid MSI names for files, directories and rows | MSI identifiers have strict rules and length limits |
| **Major upgrade logic** | The `Upgrade` table and `RemoveExistingProducts` in the right place in the sequence | New versions replace old ones and a downgrade is refused unless you allow it |
| **Directory table and short names** | The folder tree from your `files` rules | You write paths, not directory rows |
| **Per-user or per-machine plumbing** | Where files and registry values go, and whether administrator rights are needed | Set once with `scope` |

The two values you do choose are the **upgrade code** (created once and kept forever) and the **version**. Everything else follows.

## Determinism

The same input gives the same identifiers and the same table contents. That means:

- A rebuild of the same version does not change component GUIDs, so Windows keeps tracking the same components.
- You can compare two builds and any difference is a real change.
- Reviewing a change in git shows what changed in the installer, because the YAML is the only source.

## Modern UI and classic UI

The installer screens (welcome, license, install folder, ready, progress, finish and your own pages) come in three styles, set by `ui.style`:

| Style | What users get |
|---|---|
| `modern` (default) | A native interface drawn by a small C++ DLL stored inside the MSI (Direct2D and DirectWrite, no .NET). Light and dark, per-monitor DPI, your logo and accent color, every language you list, right-to-left layout. There is no wrapper EXE |
| `classic` | The standard Windows Installer dialogs. One language only, no logo, and fewer of the designer features |
| `none` | Only a progress bar, no questions. Good for installs started by a script or by software distribution |

If the modern UI cannot load on a computer, setup falls back to the classic dialogs. A silent install (`msiexec /qn`) behaves the same in every style: screens never appear, and values come from the command line or from defaults.

Everything a user can type on a screen is stored as a **public property** (an UPPER_CASE name). That is how silent installs pass the same answers: `msiexec /i App.msi DB_SERVER=sql01 /qn`.

## Variables, assets and text keys

Three kinds of named values share one syntax, `${...}`:

- `${name}` is a build variable.
- `${asset:name}` is a file you named once.
- `${text:key}` is a text with one translation per language.

They let you write a value once and use it everywhere. The details are in [Variables, assets and texts](variables-and-texts.md).

## Where Studio fits

Installo Studio is a visual editor for the same YAML file. It does not have its own project format. Every change you make in the forms becomes a small, minimal edit of `installo.yaml` that keeps your comments and key order. The text and the forms are two views of one file, and the language server (`installo serve`) provides diagnostics, the real installer preview and the build.

## What Installo does not do

Honest limits, so you can choose the right tool:

- It writes MSI files. It does not write other installer formats. MSIX output exists as an extra, with limits that are reported.
- C# custom actions run in a separate `dotnet` process, so the target machine needs the .NET runtime (a bundle can install it). See [custom actions](custom-actions.md).
- Patches (MSP) and transforms exist as commands for IT admins. See [For IT admins](it-admins.md). They are less proven than the core build.
- It is pre-1.0. Details can still change. See the [status](../README.md#status).
