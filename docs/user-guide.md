# Installo user guide

This guide shows how to build a Windows installer with Installo, task by task: describe the product, choose the files, design the installer screens, add checks and install steps, change the system, plan upgrades, build, test and ship. Each section shows the Installo Studio page you use and the YAML it writes, so you can work in the visual editor, in a text editor, or both.

It is written for developers who have never built an MSI. No knowledge of Windows Installer is needed: the [Glossary](#glossary) explains the few terms you will meet. For the full list of keys, commands and diagnostic codes, follow the links to the reference pages instead of reading this guide end to end.

Labels below are the ones of the English interface. Studio also has a Hebrew interface, and this guide is available [in Hebrew](he/user-guide.md).

## Contents

1. [How Installo works](#how-installo-works)
2. [A tour of Studio](#a-tour-of-studio)
3. [Start a project](#start-a-project)
4. [Product](#product)
5. [What gets installed](#what-gets-installed)
6. [Variables, assets and text keys](#variables-assets-and-text-keys)
7. [Required software and system requirements](#required-software-and-system-requirements)
8. [Installer screens](#installer-screens)
9. [Checks and install steps](#checks-and-install-steps)
10. [System changes](#system-changes)
11. [Upgrades and versions](#upgrades-and-versions)
12. [Build and distribute](#build-and-distribute)
13. [Testing](#testing)
14. [The command line and CI](#the-command-line-and-ci)
15. [Conditions and properties](#conditions-and-properties)
16. [Troubleshooting](#troubleshooting)
17. [FAQ](#faq)
18. [Glossary](#glossary)

## How Installo works

You describe your product in one file, `installo.yaml`. Installo reads it and writes a Windows Installer package (`.msi`) directly through `msi.dll` and `cabinet.dll`, the libraries that ship with Windows. There is no WiX, no XML and no generated source code in between.

```
installo.yaml  ->  installo build  ->  out\Acme Agent-1.4.0-x64.msi  (+ setup.exe, Intune, winget, guide...)
     ^
     |  edited by hand, or in Installo Studio
```

On every build Installo:

- generates the parts of an MSI that are easy to get wrong (components, key paths, GUIDs, the major upgrade sequence), the same way for the same input;
- checks the package with Microsoft's ICE rules;
- compares it with your previous release, when you give it one, so upgrades keep working (the Upgrade Guard);
- signs it, and writes the files your IT team needs (Intune package, winget manifests, a deployment guide).

**Installo Studio** is the visual editor for the same file. It runs as a desktop app, inside VS Code and inside Visual Studio. Everything Studio does is written to `installo.yaml` with minimal edits that keep your comments and key order, so you can switch between Studio and a text editor at any time.

## A tour of Studio

![Installo Studio with the Overview page: the command bar at the top, the navigation on the left, the checklist in the middle and the Problems panel at the bottom](images/studio/overview-en.png)

### Layout

| Area | What it holds |
|---|---|
| **Command bar** (top) | New, Open and Save, **Build MSI** (the one primary button, with a **Profile** menu when the project has profiles), **Test in Sandbox**, **Test UI**, and **More commands** (`...`). Then the project name, its version (select it to change it), the problem count, the **Visual / YAML / Split** switch and **Search and commands** (Ctrl+K). |
| **Navigation** (left) | The pages, grouped by task: **Overview**, **Product**, **Variables and assets**, **What gets installed**, **Required software**, **Installer screens**, **System changes**, **Build and distribute**. A badge shows how many problems a page or group holds. |
| **Page** (middle) | Forms, lists, the screen designer or the flow board. |
| **About this field** (right, optional) | Opened with the help button at the end of the command bar. Shows what the selected field means, its type, allowed values and default. |
| **Problems panel** (bottom) | Errors, warnings and notes, with a link to the field that fixes each one. |
| **Status bar** | The language server status, whether the YAML is valid, the file name, the **View** menu and the interface language switch (עברית / EN). |

**Show advanced** at the bottom of the navigation shows the pages that few projects need (IIS, SQL, COM, Fonts and certificates, Instances, Test expectations). A page that already has content or problems is always shown. Inside a page, rarely used fields are under **More options**.

**More commands** (`...`) holds Save as, Open recent, Close project, Undo and Redo, **Diff MSI files**, **Preview installer page**, **Save automatically**, **Restart the Installo server** and Exit. In VS Code and Visual Studio the file commands are the editor's own.

### Visual, YAML and Split

![The Product page in Split view: the form on the left, the YAML it writes on the right](images/studio/split-en.png)

| View | What you see |
|---|---|
| **Visual** | The forms of the page. This is where you work. |
| **YAML** | The text of `installo.yaml`, read only. **Open in the text editor** opens it for editing. |
| **Split** | Forms and YAML side by side, so you see what every click writes. |

When the text has a syntax error, the forms stop editing until it is fixed in the text editor.

### Problems, help and search

- **Problems panel.** Every finding has a stable code such as `INS3016`. Select it to jump to the field, or choose **Why** for an explanation. Some problems offer a one-click fix. In the Hebrew interface each message is shown in Hebrew with the original English message under it.
- **Help.** Every field has a **?** with a plain-language explanation. Empty lists say what the item is for and offer the next step.
- **Search and commands** (Ctrl+K or Ctrl+Shift+P). Type a page name, a command such as "Files: add a source folder", or part of a value in your project.
- **Value picker.** Fields that accept references have an insert button (`{ }`), also on Ctrl+Space. See [Variables, assets and text keys](#variables-assets-and-text-keys).

### View, language and saving

- **View** menu (status bar): density (Compact or Comfortable) and size (90%, 100%, 110%). Remembered.
- **Interface language**: English or Hebrew (right to left). This is the language of the editor only. The languages of your installer are set on [Look and languages](#look-and-languages).
- **Saving.** In the desktop app, Ctrl+S saves and **Save automatically** writes changes shortly after you make them. Ctrl+Z and Ctrl+Y undo and redo. In VS Code and Visual Studio, saving, undo and the dirty state belong to the editor. The screen designer has its own Undo and Redo for layout changes.

### Where Studio runs

| Host | How to open it |
|---|---|
| Desktop app | Start `Installo Studio.exe` (WPF and WebView2). |
| VS Code | Right-click `installo.yaml`, then **Open with Installo Studio**. The text editor stays the default. See [`src/hosts/vscode/README.md`](../src/hosts/vscode/README.md). |
| Visual Studio 2022 and 2026 | The Installo VSIX. See [`src/hosts/visualstudio/README.md`](../src/hosts/visualstudio/README.md). |

Every host runs `installo serve`, the Installo language server, for diagnostics, builds, the real installer preview, the trial and the Sandbox test. The browser development build (`npm run dev` in `src/studio-web`) has no server, so those features say that the host does not provide them (add `?demo=1` to the address for a demo project with simulated answers). Building the hosts is covered in [Getting started](getting-started.md) and [CONTRIBUTING](../CONTRIBUTING.md).

## Start a project

**Start** (outside the navigation groups) is where an empty or new file begins:

- **Start from a template**: desktop app (WPF or WinForms, with a Start menu shortcut), Windows service, ASP.NET Core service (with a firewall rule for its port) or command-line tool (added to `PATH`).
- **Create from a Visual Studio project**: pick a `.sln`, `.slnx`, `.csproj`, `.vbproj` or `.fsproj`. The name, version, files and shortcuts are filled in.
- **Open installo.yaml** to edit the text directly.
- **Import an existing installer** (WiX, MSI, Inno Setup, Visual Studio setup project). See [Tools](#tools).

The **New installer** wizard has six steps, each skippable: **Source** (the project or the build output folder, usually `publish`), **Product**, **Files** (with the file count and size; `*.pdb` is left out), **Shortcuts**, **Installer screens** (license page and launch option) and **Summary**. It writes a complete starter file:

```yaml
schemaVersion: 1
product:
  name: Acme Agent
  manufacturer: Acme Ltd
  version: 1.0.0
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
files:
  - source: publish/
    exclude: ["*.pdb"]
shortcuts:
  - name: Acme Agent
    target: AcmeAgent.exe
    location: startMenu
```

From the command line, `installo init` writes a commented starter file with a fresh upgrade code, and `installo init --template <name>` starts from a template (`installo init --list-templates` lists them: `wpf`, `winforms`, `winui3`, `service`, `aspnetcore-iis`, `aspnetcore-kestrel`, `worker`, `console`, `vsto`, `cpp`). See [Templates](templates.md).

### Overview

The **Overview** page shows where the project stands: a **Checklist** (product details, files, shortcuts, prerequisites, installer screens, system changes, signing, output formats), the next thing to do, the problems to fix before you build, **Suggestions** found by looking inside your build output (a service, a required runtime, a license file) and the result of the last build.

## Product

The identity of your product: what Windows shows in **Apps and features**, and how the installer recognizes your product later.

| Field | Notes |
|---|---|
| **Product name**, **Manufacturer** | Shown to people. The manufacturer is the publisher and part of the default install folder. |
| **Version** | `major.minor.build`, for example `1.4.0`. **Take the version from the main program** (`from-assembly`) reads it from the program file at build time. Windows compares the first three fields for upgrades. |
| **Installer language** | The default language of the installer. More languages are on [Look and languages](#look-and-languages). |
| **Description**, **Help link**, **Support link** | Shown in Apps and features. |
| **Install for** | **For all users** (`perMachine`, needs administrator, installs under Program Files), **Only for the current user** (`perUser`, no administrator rights) or **Let the user choose** (`dual`). |
| **Platform** | `x64` for most apps; also `x86` and `arm64`. |
| **Install folder** | Square brackets name Windows folders: `[ProgramFiles64Folder]` is `C:\Program Files`. |
| **Icon**, **License file** | The license (`.rtf` or `.md`) adds a license screen. |
| **Upgrade code** | A GUID that identifies the product across all versions. Created for you; **Generate new** asks you to confirm, because changing it breaks upgrades. |

```yaml
product:
  name: Acme Agent
  manufacturer: Acme Ltd
  version: 1.4.0
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
  icon: assets/app.ico
  license: assets/license.rtf
platform: x64
scope: perMachine
installDir: "[ProgramFiles64Folder]\\Acme\\Agent"
```

> **Never change the upgrade code of a released product.** Users would end up with two copies side by side. Do not put secrets in any field: an MSI is a readable file.

## What gets installed

### Files

![The Files page: the file rules on the left, the install folder as the user gets it on the right](images/studio/files-en.png)

Choose the folder your build produces (usually `publish`). Everything in it is installed into the install folder, and new files are picked up on every build.

1. **Choose build folder...**, or **Auto-detect** to look in the usual places.
2. **Add single files...** or **Add another folder...** for more sources.
3. **Put some files in a subfolder** when some files must live in a subfolder such as `config`.
4. **Leave out** patterns skip files. **Choose from the files** lists what the rule finds, with quick patterns such as `*.pdb` and their counts.

The right side, **What the user gets**, shows the install folder as it will look on the computer, with counts, sizes and the main program.

```yaml
files:
  - source: publish/
    exclude: ["*.pdb"]
  - source: config/appsettings.default.json
    target: config
```

Paths are relative to the folder of `installo.yaml`. **Merge modules** (`.msm`) are added on the same page ([Merge modules](merge-modules.md)).

### Optional parts

Parts the user can choose to install or skip, such as documentation or samples. In MSI terms a part is a **feature**. Everything not assigned to a part is the main program and is always installed.

- **Add an optional part** with a title and a description shown to the user.
- Choose **Installed unless the user clears it**, **Always installed** or **Do not show it on the selection screen**.
- Parts nest: indent a part to make it a child of the one above.
- Assign a file rule, shortcut or other item to a part with its **Optional part** field.

When at least one optional part can be chosen, the installer adds the **Features** screen.

```yaml
features:
  - id: Docs
    title: Documentation
    description: The user guide as HTML.
    default: true
files:
  - source: publish/
  - source: docs/html
    target: docs
    feature: Docs
```

### Shortcuts

**Detect automatically** finds the program in your files and suggests a shortcut with its icon. Each shortcut has a **Name**, an **Installed file**, **Arguments**, **Icon**, **Start in** and **Tooltip**, and a place: **In the Start menu**, **On the desktop** or **At sign-in (startup)**.

```yaml
shortcuts:
  - name: Acme Agent
    target: AcmeAgent.exe
    location: startMenu
    description: Open the Acme Agent console
```

### File types and protocols

- **File types**: extensions (`.acme`), a description, the program that opens them, optional ProgId, MIME type and extra verbs. "Make it the default app" never overrides a choice the user already made.
- **URL protocols**: a scheme such as `acme`, so a link like `acme://open` starts your program. Windows and browser schemes are refused.
- **Right-click menu entries** on all files, folders, folder backgrounds or listed file types. On Windows 11 they appear under **Show more options**.

```yaml
fileAssociations:
  - extensions: [.acme]
    description: Acme document
    program: AcmeAgent.exe
protocols:
  - scheme: acme
    description: Acme link
    program: AcmeAgent.exe
```

Recipes: [Cookbook](cookbook.md#file-associations-url-protocols-and-context-menu).

### Install steps

The last page of this group, **Install steps**, holds the checks and the work that setup does while it installs. It has its own section: [Checks and install steps](#checks-and-install-steps).

## Variables, assets and text keys

Name a value or a file once and use it anywhere. The **Variables and assets** page lists them with their type, a preview and how many times each one is used.

| You write | What it is | Defined on | Replaced |
|---|---|---|---|
| `${name}` | A build variable | Variables and assets, Profiles, `--var` | When the project is read |
| `${asset:name}` | A file of the project | Variables and assets | When the project is read, by the file path. On a screen, `open: ${asset:name}` opens the file the installer carries |
| `${text:key}` | A text with a translation per language | Translations | Modern installer: at run time, in the user's language. Elsewhere: at build time, in the default language |

Built-in values: `${git.tag}`, `${git.version}`, `${git.commit}`, `${git.shortCommit}`, `${git.branch}` and `${env:NAME}`. Write `$${` for a literal `${`. MSI properties in square brackets, such as `[ProductName]` and `[INSTALLDIR]`, are a different thing and are replaced by Windows Installer at install time.

```yaml
variables:
  company: Acme
assets:
  logo: assets/logo.png
  appicon: assets/app.ico
  terms:
    path: assets/license.md
    description: The license agreement
product:
  name: ${company} Agent
  icon: ${asset:appicon}
  license: ${asset:terms}
ui:
  logo: ${asset:logo}
```

**The value picker** (the `{ }` button, or Ctrl+Space) lists, filtered to what fits the field: **Variables**, **Files (assets)**, **Texts (translatable)**, **Installer values**, **Answers from installer pages**, **Software found by requirements**, **Features**, **Services** and **Accounts**. An unknown reference gets a warning with a suggestion ("Did you mean..."), and a typed text can become a text key with **Create a text key from this text**. Deleting something that is in use asks whether to clear the references. In a YAML flow mapping, quote a value that starts with `${`.

An unknown asset or text key is an error (`INS1137`, `INS1138`); a text key without a translation for a project language is a warning (`INS3128`). Full rules: [Variables, assets and texts](variables-and-texts.md). Profiles change variables per build: [Profiles](#profiles).

## Required software and system requirements

![The Required software page: software detected for the app, the required list and the catalog of runtimes](images/studio/prerequisites-en.png)

The **Required software** page has two parts.

**Required software** (`prerequisites`, `bundle`): Installo installs these first and skips what is already there. When the list is not empty the build also produces a **setup.exe** next to the MSI: give your users the setup.exe.

- **Detected for your app** looks at your build output and proposes what it needs, for example the .NET Desktop Runtime.
- **Catalog**: .NET and ASP.NET Core runtimes, VC++ 2015-2022, WebView2 and the Windows App SDK. Installo knows how to download, install and detect them.
- **Add custom software**: your own installer from a file in the project, from a download link (with its SHA-256) or a driver `.inf`, with silent arguments, success and restart exit codes, and **How to tell it is already installed** (registry, file, installed product, service or driver, combined with "all" or "any").
- **setup.exe options**: include everything inside setup.exe so it works without internet, the file name and the accent color.

```yaml
prerequisites:
  - id: dotnet-desktop-10
bundle:
  offline: false
```

**System requirements** (`requirements`) stop the install early, with a clear message, when the computer does not fit: minimum Windows, processor, administrator, memory, software that must (or must not) be installed, and custom conditions. The page shows exactly what the user will read.

```yaml
requirements:
  windows: "10.0.17763"
  architecture: x64
  admin: true
  memoryMb: 2048
  installed:
    - name: "Contoso Runtime"
      registry: 'HKLM\Software\Contoso\Runtime@Version'
      minVersion: "2.0"
  custom:
    - condition: 'VersionNT64 AND NOT MsiNTProductType=1'
      message: "Windows Server only."
```

Downloads are pinned by SHA-256 or by signer, and setup.exe verifies afterwards that the software is really there. Details: [Requirements](requirements.md), [Drivers](drivers.md), [Security](security.md#setupexe-bootstrapper), [Cookbook: prerequisites](cookbook.md#prerequisites-net-and-vc).

To ship other MSIs, patches or installers together with yours in one setup.exe, with one Apps & Features entry, upgrades and rollback, list them in `bundle.chain` (YAML): see [Bundles](bundles.md).

## Installer screens

The pages people click through when they install. The **Installer screens** group has three pages: **Screens** (the designer and the flow board), **Look and languages** and **Translations**. The **Strip | Board** switch at the top of **Screens** chooses between two views of the same screens:

- **Strip**: one screen at a time, in the WYSIWYG designer. Best for the content and layout of a screen.
- **Board**: all screens at once, as cards with arrows. Best for the order, the paths and the conditions.

Both views edit the same YAML. The structure of a screen (blocks, buttons, rules) is specified in [Installer screens as blocks](ui-blocks.md).

### The screen strip

The strip above the canvas lists the screens in order, in two groups: **Install** and **Other situations**.

| Screen | Purpose |
|---|---|
| **Welcome** | Greets the user with the product name and version, and notices an upgrade. |
| **License** | The text the user must accept. Shown when a license file is set. |
| **Install folder** | Where the product is installed. The default comes from Product; on an upgrade it is the folder of the installed version. |
| **Features** | Appears when there are optional parts. |
| **Ready to install** | A summary before anything changes, with the administrator shield when needed. |
| **Progress** | Real progress, the status text of your steps, and a Cancel button. |
| **Finished** | Says setup is done, and can offer to start the app or open a document. |
| **Modify, repair or remove** | Appears when the product is already installed. |
| **Setup failed**, **Setup cancelled** | The result screens. Cancel rolls back every change. |

**+ Screen** adds a custom page. Your own pages can be renamed, moved and deleted (an Undo appears after a delete). Standard screens can be turned off with **Show this screen** where that is allowed; a skipped screen is dimmed and the installer uses its default values. The **New install | Upgrade** switch at the end of the strip shows the path of each kind of setup (see [Install and upgrade flows](#install-and-upgrade-flows)).

### The designer

![The screen designer: the screen strip at the top, the toolbox on the left, the installer window on the canvas and the properties of the screen on the right](images/studio/designer-en.png)

**Toolbox** (left). Drag a tool onto the screen, or press it to add after the selected element.

| Tool | What it adds |
|---|---|
| **Text**, **Heading** | A paragraph or a title. `[ProductName]`, `[ProductVersion]` and `[PROPERTY]` are replaced at run time. |
| **Input field**, **Checkbox**, **Choice** | A value the user enters. It is saved as a property you can use in conditions, steps and scripts. |
| **Image** | A `.png`, `.ico`, `.jpg`, `.jpeg` or `.bmp` file, 16 to 400 pixels high. |
| **Test button** | A built-in check: SQL connection, port, web address or path. |
| **Screen button** | A button in the content that runs a rule when clicked. |
| **Callout**, **List**, **Divider** | An info, success, warning or error box; a bullet, numbered or check list; a line. |
| **Group**, **Two columns**, **Space** | Layout: a framed group with a heading, side by side columns, empty space. |
| **Footer buttons: Button** | A button of your own in the footer (see below). |

With **Show advanced** the toolbox also offers path, password and multiline fields, three columns and links. **Built-in parts** lists the parts of a standard screen that are not on it yet (such as the license text, folder picker, disk space, summary, result message, launch option and log link), so a removed part can be put back.

**Canvas** (middle). Click to select, **double-click a text to edit it in place**, drag to move. With the keyboard, Space picks an element up, the arrows choose a place, Space drops it and Escape cancels; Alt with the arrows moves the selected element. The selection toolbar has Move up, Move down, Move to..., Duplicate and Delete. A refused drop says why. Required parts show a lock. Above the canvas: **Fit** and zoom, Undo and Redo, **Real preview**, **Try it**, the installer theme (light or dark) and the canvas language (texts that use a key edit the translation of that language).

**Properties** (right). **Structure** lists the elements of the screen. Below it, the properties of the screen (title, text under the title, frame, **Show this screen**, flow) or of the selected element: **Content**, **Layout** and **Behavior** with label, hint, required, pattern, default, **Show only when (condition)**, the property name (UPPER_CASE, unique; Studio suggests one from the label) and the **Checks** of a field (see [Checks and install steps](#checks-and-install-steps)).

**Footer buttons.** Back, the main button (Next, Install, Finish) and Cancel can be relabeled; built-in buttons can be hidden but not deleted, and the main button cannot be hidden. Add up to 11 buttons of your own with a text, a side, a look (Normal, Highlighted, Link), a **Show when** condition and an action: **Open a web page**, **Run a program** (optionally waiting until it ends), **Go to a screen** or **Copy text**. Only the modern installer shows custom buttons (`INS3142` in the classic one).

**Rules.** A screen can react to the user: on entering the screen, on Next, when a field changes, or when a screen button or link is clicked, optionally only when a condition holds. A rule does one thing: `open` (a web page, an installed file on the finish screen, or a document the installer carries with `${asset:Name}`), `run`, `goto`, `copy`, `set` or `message`.

```yaml
assets:
  UserGuide: docs/UserGuide.html
ui:
  screens:
    finish:
      blocks:
        - part: resultMessage
        - field: { id: LAUNCH_APP, type: checkbox, label: Start Acme now, default: "1" }
        - field: { id: SHOW_GUIDE, type: checkbox, label: Open the user guide }
      actions:
        - on: next
          when: LAUNCH_APP = "1"
          run: AcmeAgent.exe
        - on: next
          when: SHOW_GUIDE = "1"
          open: ${asset:UserGuide}
```

A bundled document is stored inside the MSI and opened as the signed-in user; programs and scripts are refused (`INS1213`). A relative `run` or `open` of an installed file is checked against the installed files (`INS3147`). The older `ui.launchAfterInstall` key still works. See [Actions](ui-blocks.md#actions).

**Custom pages** hold typed fields (text, multiline, password, number, port, folder or file path, choice, checkbox, web address, email). Every field is a public property, so a silent install can set it on the command line; password fields are hidden properties.

```yaml
pages:
  - id: database
    title: Database connection
    blocks:
      - columns:
          - - field: { id: DB_SERVER, label: Server, default: localhost, required: true }
          - - field: { id: DB_PORT, label: Port, type: port, default: 1433 }
      - field: { id: DB_AUTH, label: Authentication, type: choice, options: [Windows, SQL] }
      - field: { id: DB_USER, label: User, when: DB_AUTH = "SQL" }
      - action: { label: Test connection, run: test-sql, arguments: "Server=[DB_SERVER],[DB_PORT]" }
```

**Standard screens** are customized under `ui.screens` (title, texts, blocks, buttons, rules, flow):

```yaml
ui:
  screens:
    welcome:
      title: Welcome to Acme Agent
    ready:
      buttons:
        - { id: help, text: Help, action: { open: "https://example.com/help" }, side: start }
        - { button: next, text: Start now }
```

**Real preview** shows the screen as the native installer draws it, next to the in-browser canvas. It needs the language server and the preview build of the embedded UI (`./src/Native/EmbeddedUi/build-native.ps1`); Studio shows the command when it is missing.

### The flow board

![The flow board: every installer screen as a card, arrows for Next, skips and results, a custom page with two checks, and the install-time lane under the cards](images/studio/board-en.png)

Switch to **Board** to see the whole installer at once.

- **Cards.** Every screen is a card with a live picture of the screen. Badges show a lock (a required screen), a hidden screen, the condition of a page (**If ...**), the number of **checks** run on Next and the number of **actions** (rules). Select a badge to see the details and jump to where they are edited. Double-click a card (or press Enter) to open the screen in the designer.
- **Arrows.** Solid arrows are Next. Dashed arrows go around a screen that can be skipped ("Skipped when ..."). Jumps (`goto`) have their own arrows. From **Progress**, the result arrows lead to **Finished**, **Setup failed** and **Setup cancelled**, and **Modify, repair or remove** shows the path of a product that is already installed.
- **Add a page.** **Add a page** adds one at the end of your pages; the **+** between two cards adds one exactly there.
- **Reorder.** Drag one of your own pages sideways.
- **Jumps.** Drag from the dot on the side of a card to another card, or use **Add a jump** on a card ("When Next is clicked, go to"). This writes a rule `{ on: next, goto: <screen> }`. Select an arrow and press Delete to remove a jump. A screen cannot jump to itself, and the board refuses a jump that the installer cannot follow.
- **Conditions and branches.** Edit **Show this screen only when** on a card. **Add a branch** adds a pair of pages with opposite conditions: the first is shown when the condition holds, the new one right after it when it does not.
- **While setup installs.** The lane under the cards shows what happens after Install is clicked, in order: **Before the files are copied**, **Your files are copied**, **After the files are copied**, **At the end** and **When the product is removed**. Drag a step to another column to change when it runs, or use **Add** in a column. Scripts are shown too; their timing is set on the Scripts page.
- **New install, Upgrade, Both.** The switch at the top shows the path of a first install, of an upgrade, or both lanes together.

Zoom with the buttons or the mouse wheel; **Fit the whole board** shows everything. The board is right to left in the Hebrew interface and follows the light and dark themes.

### Install and upgrade flows

A setup that finds an older version of the product is an **upgrade**. A screen or page can be limited to one kind of setup with `flow`:

```yaml
pages:
  - id: toolkit
    title: Toolkit
    flow: install              # asked once, at the first install
    fields:
      - { id: TOOLKIT_PATH, label: Toolkit folder, type: path, required: true }
  - id: news
    title: What is new
    flow: upgrade
    blocks:
      - text: Your settings are kept.
ui:
  screens:
    license:
      flow: install            # accepted once
```

- `flow` is allowed on `welcome`, `license`, `folder`, `features`, `ready` and custom pages (`INS1214` elsewhere).
- `INSTALLO_OLDER_FOUND` is set during an upgrade, so any `when` can test it.
- The answers of an install-only page are remembered and restored for the upgrade (never passwords, `INS3153`).
- On an upgrade the installer proposes the folder of the installed version.

See [Flows](ui-blocks.md#flows-a-different-path-for-a-new-install-and-an-upgrade).

### Look and languages

| Setting | Notes |
|---|---|
| **Style** | **Modern** (recommended): the native installer UI inside the MSI, light and dark, per-monitor DPI, right to left, every language you add; falls back to Classic when it cannot start. **Classic**: the standard Windows dialogs, one language. **None**: a progress bar only. |
| **Logo**, **Accent color** | A logo image and a `#RRGGBB` color for buttons and the progress bar (empty follows the Windows accent). |
| **Offer to start the program when finished** | Shows a launch option on the finish screen. |
| **Default language** and **Also offer** | The installer picks the language of the user's Windows, and falls back to the default. |
| **Change single texts** | Replace a built-in text in one language. Search the known texts; keep placeholders such as `[ProductName]` and `%PRODUCT%`. |

```yaml
ui:
  style: modern
  logo: ${asset:logo}
  accent: "#0A6CFF"
  languages: [en, he, de]
  strings:
    he:
      Eui.WelcomeTitle: "ברוכים הבאים ל-%PRODUCT%"
```

Eleven built-in languages: English, Hebrew, German, French, Spanish, Italian, Portuguese (Brazil), Russian, Arabic, Japanese and Chinese (Simplified). At run time the modern installer uses the `INSTALLO_LANG` property (`msiexec /i app.msi INSTALLO_LANG=de`), then the user's Windows display languages, then the default. Hebrew and Arabic mirror the whole window. The classic style uses the default language only. See [Installer languages](languages.md).

### Translations

Texts of your own with one translation per installer language: a row per **text key**, a column per language. Use a key as `${text:key}` in any text of the screens.

- **Add a text key**, or turn a typed text into a key from the value picker.
- **Only missing translations** shows the keys that lack a language. A missing translation falls back to the default language.
- **Export CSV** and **Import CSV** let translators work in a spreadsheet.

```yaml
ui:
  languages: [en, he]
texts:
  greeting:
    en: Welcome
    he: ברוכים הבאים
  brand: Acme            # the same in every language
pages:
  - id: hello
    title: ${text:greeting}
    fields:
      - { id: HELLO_NAME, label: Your name }
```

## Checks and install steps

![The Install steps page: a folder question with two checks before setup starts, and a copy step before the files are copied](images/studio/steps-en.png)

**What gets installed > Install steps** shows, in the order it happens, what setup checks before it starts and what it does while it installs.

- **Checks** (`checks`) validate a value before anything changes: a folder that exists, a folder that holds given files, free space, a free port, an address that answers, a pattern, a value, or your own PowerShell script. They run when the user clicks Next, and again when the install starts (also in a silent install). An **error** blocks; a **warning** shows the message with "Continue anyway".
- **Steps** (`steps`) do work during the install: **Copy files and folders**, **Create a folder**, **Delete files**, **Write a text file**, **Run a program or script** (with an optional rollback) and **Close a running program**. A step runs before the files are copied, after them or at the end, for an install, an upgrade, a repair or an uninstall.

The page is a timeline: **Before setup starts** (checks), **Before the files are copied**, **Your files are copied** (built in), **After the files are copied**, **At the end** and **On uninstall**. **Add a check** and **Add a step** open a gallery of kinds. The **New install | Upgrade | Uninstall** switch shows which items run in each situation and what happens to what they made.

**Common tasks > Copy a folder the user chose** does the most common job in one go: it adds a folder question (on a new page or an existing one), its checks and the copy step. Checks of a field can also be edited in the designer, under the field's **Checks**.

```yaml
pages:
  - id: toolkit
    title: Choose the Toolkit
    fields:
      - id: TOOLKIT_PATH
        label: Toolkit folder
        type: path
        required: true
        checks:
          - folderExists: true
            message: Choose an existing folder.
          - contains: ["bin\\Toolkit.exe", "config\\*.json"]
            message: This is not a Contoso Toolkit folder.

steps:
  - id: toolkit
    copy: "[TOOLKIT_PATH]"
    to: "[INSTALLDIR]"
    on: [install, upgrade]
    status: Copying the Contoso Toolkit
```

What setup guarantees:

- Setup keeps a record of what each step created. **Uninstall removes only that**; a file the user added is never touched. An upgrade keeps it.
- Files and folders a step created are removed again when the install fails.
- Links are never followed. Drive roots, the Windows folder, Program Files roots and user profile roots are refused.
- `status` is shown on the progress screen of the modern installer.

**Try it** on this page opens the real installer window to try the checks (see [Testing](#testing)). `installo try` prints what each step would do, and `installo explain` and the deployment guide list the checks and steps. Full reference: [Checks and steps](steps.md).

## System changes

Everything the installer changes on the computer besides copying files. All of it is declarative and rolled back when the install fails. Most pages are a list: add an item, fill in its card, reorder or remove it.

| Page | What it is for | YAML keys |
|---|---|---|
| **Services** | Windows services. Virtual accounts (`NT SERVICE\Name`) by default; delayed start, dependencies, recovery actions. | `services` |
| **Registry and environment** | Registry values (with a key tree and `.reg` import) and environment variables. | `registry`, `environment` |
| **Firewall and network** | Firewall rules and URL reservations. | `firewall`, `urlReservations` |
| **Scheduled tasks** | Tasks from a Task Scheduler XML file. | `scheduledTasks` |
| **Permissions** | Who may read, write or run what: simple levels, detailed rights or SDDL, with warnings for dangerous grants. | `permissions` |
| **Config files and scripts** | Edits to installed JSON or XML files, and scripts run at install, uninstall or repair. | `configEdits`, `scripts` |
| **Custom actions** (advanced) | Your own code: a native DLL function, a stored program, a C# method, or a property or directory setter. See [Custom actions](custom-actions.md). | `customActions` |
| **Drivers** | Device drivers added to the Driver Store and installed on matching devices. | `drivers` |
| **Upgrades and properties** | How new versions replace old ones, and installer properties. | `upgrade`, `properties` |
| **IIS** (advanced) | Application pools and sites. | `iis` |
| **SQL** (advanced) | SQL Server scripts through ODBC. | `sql` |
| **COM** (advanced) | COM classes, type libraries and interfaces as registry rows. | `com` |
| **Fonts, certificates, INI and event logs** (advanced) | Fonts, certificates, INI files, event log sources, ETW and performance counters. | `fonts`, `certificates`, `iniFiles`, `eventLogs`, `instrumentation` |
| **Instances** (advanced) | Install the same product more than once on a computer. | `instances` |

```yaml
services:
  - name: AcmeSync
    displayName: Acme Sync
    executable: AcmeSync.Service.exe
    account: NT SERVICE\AcmeSync
    start: delayedAuto
firewall:
  - name: Acme Sync (inbound)
    program: AcmeSync.Service.exe
    port: "8443"
    protocol: tcp
    direction: in
registry:
  - root: HKLM
    key: Software\Acme\Agent
    name: InstallChannel
    value: stable
    type: string
environment:
  - name: ACME_AGENT_HOME
    value: "[INSTALLDIR]"
    action: set
configEdits:
  - file: appsettings.json
    path: /Logging/LogLevel/Default
    value: "[LOG_LEVEL]"
    type: string
properties:
  LOG_LEVEL: Information
```

Fields that need a place, an account or a port offer pickers: common places ("The install folder", "Shared data of all users"), accounts (Users, Administrators, SYSTEM) and ports the product already uses.

Good to know:

- Scripts run as LocalSystem by default, and a failing script rolls the install back. Prefer [install steps](#checks-and-install-steps) for work with folders and user choices.
- IIS must be turned on before the install. SQL needs the server reachable from the target computer; passwords come from hidden properties and are never stored.
- IIS sites and applications can also set authentication, default documents, compression, request limits, handlers, modules and URL Rewrite rules. See [IIS](iis.md#site-and-application-settings).
- SQL scripts can carry a `rollback` script, run once per `version` (recorded in a table in the database), skip a missing database (`ifDatabaseExists`) and repeat a batch with `GO n`. See [SQL scripts](sql.md#run-once-per-version).
- Firewall rules can also block, cover ICMP (`protocol: icmpv4` with `icmpTypes: "8:*"`), apply to one service (`service:`), and limit local addresses, interface types and edge traversal. See the [cookbook](cookbook.md#windows-service-with-a-virtual-account-and-firewall).
- Config edits can also `ensure` a value (only when missing), `add` an array item or XML element, and `remove` a value; XML paths can use `namespaces`. See the [cookbook](cookbook.md#add-ensure-and-remove-config-entries).
- Properties are plain text in the MSI. Never keep passwords or tokens there.

Details: [Scripts](scripts.md), [IIS](iis.md), [SQL scripts](sql.md), [COM](com.md), [Instances](instances.md), [Instrumentation](instrumentation.md), [Drivers](drivers.md), [Security](security.md).

## Upgrades and versions

Installo always writes a major upgrade: a new version replaces the old one. It works without extra steps when you follow three rules:

1. **Keep the upgrade code forever.** It is how Windows finds the old version.
2. **Raise `product.version`** for every release (three fields; the fourth is ignored by Windows).
3. **Give the Upgrade Guard the previous MSI** (the baseline), so the build reports changes that break upgrade, repair or uninstall (`INS4xxx`).

The **Upgrades and properties** page (also shown on Product) sets:

| Option | YAML | Notes |
|---|---|---|
| **Previous release (MSI file)** | `upgrade.baseline` | The baseline for the Upgrade Guard. |
| **When upgrading, replace** | `upgrade.replace` | **All files** (`all`, default): the old version is removed first. **Only files that changed** (`changed`): the new version is installed over the old one, so only files that differ are replaced and edited config files are kept. |
| **Allow installing an older version over a newer one** | `upgrade.allowDowngrade` | Off by default. Not with `replace: changed`. |
| **Allow reinstalling the same version as an upgrade** | `upgrade.allowSameVersionUpgrade` | Off by default. |

```yaml
upgrade:
  baseline: releases/Acme-Agent-1.0.0-x64.msi
  replace: changed
```

```powershell
installo build --baseline releases\Acme-Agent-1.0.0-x64.msi
installo diff releases\Acme-Agent-1.0.0-x64.msi "out\Acme Agent-1.1.0-x64.msi"
```

On an upgrade, the installer proposes the folder of the installed version, can show other screens than a new install ([flows](#install-and-upgrade-flows)), and runs only the steps set for `upgrade`. Release checklist: keep the released MSI, raise the version, build with the baseline, test the upgrade in the Sandbox. See [Upgrades](upgrades.md).

## Build and distribute

### Build results

![Build results: the build succeeded, the output files with Open buttons, the problems found and the Validate and Test in Windows Sandbox buttons](images/studio/results-en.png)

**Build MSI** runs the same pipeline as `installo build`: parse, sign the files, build the MSI and its cabinet, ICE validation, Upgrade Guard, sign the MSI, write the outputs. While it runs you see "Step N of M"; if the project has errors, Studio asks whether to fix them first. **Build results** then lists:

- **Output files**: the MSI, the setup.exe when there is one, the upgrade report and the other outputs, each with **Open**.
- **Problems found**, each with **Go to field** and **Why**.
- **Check the result**: **Validate** without building, or **Test in Windows Sandbox** (see [Testing](#testing)).

### Signing

Sign the files and the MSI so Windows trusts them (unsigned packages show a security warning, `INS5101`). Providers: certificate store, PFX file, Azure Artifact Signing or a custom command. Secrets are never written to the file, only the name of an environment variable.

```yaml
signing:
  provider: pfxFile
  pfxFile: certs/codesign.pfx
  pfxPasswordEnv: CODESIGN_PFX_PASSWORD
  timestampUrl: http://timestamp.digicert.com
```

Order matters and Installo follows it: the files inside the package first, then the MSI, then `setup.exe`, then the hashes for Intune and winget. Never commit a PFX or its password. See [Security](security.md#signing-order) and the [Cookbook](cookbook.md#signing-with-a-pfx-in-ci).

### Output formats

Besides the MSI: an Intune package (`.intunewin`), winget manifests, an IT deployment guide (Markdown, also PDF), an SBOM (CycloneDX or SPDX), a PSAppDeployToolkit template, an answer file, ADMX Group Policy templates and an MSIX.

```yaml
outputs:
  intune: true
  winget: true
  wingetPackageId: Acme.Agent
  guide: true
```

The MSIX places the files under `VFS` at their install folder, puts HKLM and HKCU values into `Registry.dat` and `User.dat`, and declares services, COM servers and firewall rules in the manifest. It can be bundled with other architectures (`.msixbundle`) and published with an `.appinstaller` file for automatic updates. What has no MSIX form (drivers, SQL, scripts, checks and steps, IIS) is listed as INS64xx warnings.

See [MSIX](msix.md) and [For IT admins](it-admins.md) for transforms and patches.

### Updates

Installed copies can find and install new versions by themselves: a small updater reads a signed JSON feed over https, checks the signature and the file hash, and runs the new MSI as a major upgrade. `installo feed` writes and signs the feed.

```yaml
updates:
  feed: https://downloads.example.com/acme/stable/feed.json
  channel: stable
  checkOnStart: true
  publicKey: keys/update.pub.pem
```

See [Built-in updates](updates.md).

### Profiles

Profiles change variables per build, for example for dev, staging and prod. Choose one in the **Profile** menu next to **Build MSI**, or with `installo build --profile prod`. See [Profiles](profiles.md).

```yaml
variables:
  server: dev.example.com
profiles:
  prod:
    server: example.com
```

### Tools

Tools that do not change your project:

- **Analyze an install log**: pick a verbose log (`msiexec /l*v`) and get the failing step, the cause and what to try.
- **Import an existing installer**: WiX, MSI, Inno Setup and Visual Studio setup projects. See [From WiX](migrating-from-wix.md), [From Inno Setup](migrating-from-inno.md), [From a Visual Studio setup project](migrating-from-vdproj.md) and [Repackage](repackage.md).
- Patches, transforms and update feeds: [For IT admins](it-admins.md).

## Testing

An installer changes the computer, so try it where nothing is at risk. Installo gives you four levels.

| What | Where in Studio | Command | Needs |
|---|---|---|---|
| **Real preview** of one screen | Designer, **Real preview**; **Test UI** in the command bar | `installo/preview` request | Language server, embedded UI preview build |
| **Try** the installer window: pages, navigation, validation, checks and rules, with a simulated install | **Try it** on the designer and on Install steps | `installo try` | Desktop app or editor extension, embedded UI preview build |
| **Test in Windows Sandbox**: install, repair and uninstall the built MSI in a throwaway Windows, list what was left behind | **Test in Sandbox**; Build results | `installo test` | Windows Pro or Enterprise with Windows Sandbox |
| **Test expectations**: your own assertions after each Sandbox step | Build and distribute, **Test expectations** (advanced) | `installo test` | Same as the Sandbox test |

**Try** never installs anything. Choose **New install** or **Upgrade**, the language and the theme; the progress is simulated, rules run for real except `run`, which only shows what it would start.

```powershell
installo try --mode upgrade --language he --theme dark
installo test
```

Test expectations check files, registry values, services, programs, web addresses, ports, shortcuts and environment variables after install, upgrade, repair or uninstall:

```yaml
expect:
  - service: AcmeSync
    status: running
  - http: http://localhost:8443/health
```

Without Windows Sandbox, use a virtual machine with a snapshot, or test a per-user package on your own computer with a log (`msiexec /i ... /l*v install.log`). See [Testing](testing.md).

## The command line and CI

Studio and the command line run the same pipeline, so a CI build produces what you build locally. The most used commands:

| Command | What it does |
|---|---|
| `installo init` | Write a starter `installo.yaml` (optionally from a template). |
| `installo lint` | Check the YAML without building. |
| `installo build` | Build the MSI, setup.exe and outputs (`--profile`, `--var`, `--baseline`, `--warnaserror`, `-o`). |
| `installo validate` | Run ICE validation on an MSI. |
| `installo diff` | Compare two MSIs with the Upgrade Guard rules. |
| `installo try` | Open the real installer window for a trial. |
| `installo test` | Install, upgrade, repair and uninstall in Windows Sandbox. |
| `installo explain` | Describe what an MSI or a project does, in plain words. |
| `installo log`, `installo doctor` | Analyze a failed install log; check an installed product. |
| `installo import`, `installo repackage` | Turn another installer into an Installo project. |
| `installo outputs`, `installo sign`, `installo feed`, `installo transform`, `installo patch` | Outputs, signing, update feeds, transforms and patches. |
| `installo serve` | The language server used by Studio and editors. |

```powershell
installo lint
installo build --warnaserror --baseline releases\Acme-Agent-1.0.0-x64.msi
installo test
```

Exit code 0 is success, 1 means errors, 2 is an unexpected failure. `--format json` prints machine-readable diagnostics. Full reference: [CLI reference](cli.md).

For CI:

- **MSBuild**: the `Installo.Build` and `Installo.Sdk` packages build the MSI during `dotnet build` or `dotnet publish`. See [MSBuild](msbuild.md).
- **GitHub Actions**: the composite action in `.github/actions/installo-build`:

  ```yaml
  - uses: shirel11/installo/.github/actions/installo-build@main
    with:
      project: .
  ```

  Inputs include `project`, `output`, `baseline`, `no-sign`, `warnaserror`, `extra-args`, `signing-env`, `tool-version` and `tool-source`. It installs the `Installo.Cli` dotnet tool, which must be available from a NuGet feed (`tool-source`) until a first version is published.
- **Azure DevOps**: a task extension in [`ci/azure-devops`](../ci/azure-devops/README.md).

## Conditions and properties

A **property** is a named value inside the installer. Public properties (UPPER_CASE) can be set on the command line, which is how silent installs answer the questions of your pages:

```powershell
msiexec /i "Acme Agent-1.4.0-x64.msi" /qn DB_SERVER=sql01 DB_PORT=1433
```

A **condition** is a true or false expression over properties, with `AND`, `OR`, `NOT` and comparisons. Studio uses conditions in "Show only when" on pages, fields, buttons and rules, in steps (`when`), in checks and in custom requirements:

```
DB_AUTH = "SQL"
VersionNT64 AND NOT MsiNTProductType=1
NOT INSTALLO_OLDER_FOUND
```

Every field of a page is a property named after its **Property name**. Put `[PROPERTY]` in a text to show its value. Password fields are hidden properties; never keep secrets in plain ones.

## Troubleshooting

### Reading diagnostics

Every message has a code, `INS` plus four digits. The first digit is the area: 1 parsing and schema, 2 identifiers, 3 build, 4 upgrade and lint, 5 signing, 6 outputs, 7 Sandbox test, 8 analysis, 9 import. In text mode a message looks like `installo.yaml(12,1): error INS1002: Unknown key 'shortcut' ... Did you mean 'shortcuts'?`. Errors fail the build; warnings do not, unless you use `--warnaserror`; notes are for your information. Look up any code in [Diagnostics](diagnostics.md). Messages such as `ICE03` come from Microsoft's validator.

### When an install fails

```powershell
msiexec /i "Acme Agent-1.4.0-x64.msi" /l*v install.log
installo log install.log
```

You get the result, the failing step, the likely cause, what to try, the files that were in use and the slowest steps; passwords are masked. In Studio use **Tools > Analyze an install log**. For an installed product, `installo doctor` checks the cached MSI, broken components and duplicate versions.

### Common mistakes

| Symptom | Likely cause and fix |
|---|---|
| Users get two copies after an update | The upgrade code changed. Restore the original code. |
| "Files not found" at build | A `files` source is relative to the YAML file. Check the folder and that you published first. |
| `INS3026`, `INS3028` or `INS3040` | The native DLLs are not built. Run the `build-native.ps1` scripts, or set `INSTALLO_EMBEDDED_UI_DIR`, `INSTALLO_NATIVE_CA_DIR`, `INSTALLO_BOOTSTRAPPER_DIR`. |
| The real preview or Try does not start | They need the language server, the desktop app or an editor extension, and the preview build of the embedded UI. |
| Unsigned warning on install (`INS5101`) | Add a `signing` section, or sign the files yourself. |
| The upgrade report says "breaks upgrade" | Read the `INS4xxx` finding: it names the change and the fix. |
| A check blocks a silent install | A failing error check stops the install and writes its message to the log. Pass a valid value as a property. |
| A password shows in the install log | Pass it as a property on the command line, never as a fixed property in the YAML. |
| Install fails with error 1603 | Run `installo log` on a verbose log. |

## FAQ

**Do I need WiX or the Windows SDK?** No WiX at all. The Windows SDK is used only for ICE validation and signing, and Installo finds it by itself.

**Can I edit the YAML by hand and still use Studio?** Yes. Studio reads the same file, keeps your comments and key order, and shows problems in text you wrote.

**Where do I put secrets?** Never in the YAML. Use environment variables for signing, and properties passed on the command line for install-time passwords.

**Why is there no license screen?** It appears only when a license file is set on Product.

**How do I ask a question only on the first install?** Put it on a page with `flow: install`. Its answer is remembered for upgrades.

**How do I copy a folder the user chooses?** Use **Install steps > Copy a folder the user chose**. See [Checks and install steps](#checks-and-install-steps).

**Can I try my installer without installing it?** Yes: **Try it** (or `installo try`) for the screens, and the Sandbox test (or `installo test`) for the full install.

**How do I move from WiX or Inno Setup?** `installo import wix`, `installo import inno`, `installo import msi` and `installo import vdproj` write a first `installo.yaml` and a report of what could not be mapped. See [From WiX](migrating-from-wix.md).

**Is there a release I can download?** Yes, on [Releases](https://github.com/shirel11/installo/releases). To build from source, see [Getting started](getting-started.md).

## Glossary

| Term | In plain words |
|---|---|
| **MSI** | The file format of Windows Installer: a database of tables plus a cabinet of files. |
| **Windows Installer** | The Windows service that installs, repairs, upgrades and removes MSI packages. |
| **Feature** | A part of the product the user can choose. "Optional part" in Studio. |
| **Component** | The smallest unit Windows tracks, usually one file or setting. Installo generates them. |
| **Key path** | The file or value Windows checks to decide whether a component is healthy. |
| **Property** | A named value inside the installer. UPPER_CASE properties are public and can be set on the command line. |
| **Condition** | A true or false expression over properties. |
| **Check** | A test of a value that blocks Next or the install when it fails. |
| **Step** | Work setup does during the install, such as copying a folder. Removed again on uninstall. |
| **Flow** | The path through the screens; a new install and an upgrade can have different flows. |
| **Rule (action)** | What a screen does on a trigger, such as opening a page when Next is clicked. |
| **ProductCode** | A GUID for one exact version of the product. |
| **Upgrade code** | A GUID for the product across all versions. Created once, never changed. |
| **Major upgrade** | An upgrade that replaces the old version with the new one. What Installo writes. |
| **Per-machine, per-user** | Install for all users (needs administrator) or for one user. |
| **ICE** | Microsoft's consistency rules for MSI files. Run on every build. |
| **Baseline** | The previous release that the Upgrade Guard compares against. |
| **Cabinet (CAB)** | The compressed archive inside the MSI that holds your files. |
| **Custom action** | Code the installer runs during the install, such as a firewall rule. |
| **Transform (MST)**, **Patch (MSP)** | A file that changes an MSI at install time; a package that updates an installed product. |
| **Bootstrapper (setup.exe)** | A small program that installs prerequisites first, then runs the MSI. |
| **Sandbox** | Windows Sandbox, a throwaway copy of Windows used for safe testing. |
| **Diagnostic** | A message with an `INSxxxx` code, a place in the file and an explanation. |
