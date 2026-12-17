# Installo Studio user guide

This guide explains Installo Studio, the visual editor for `installo.yaml`, page by page, and then the ideas that cut across pages: variables, languages, conditions, upgrades, signing and CI. It is written for a developer who has never built an MSI.

Studio edits the same YAML file you could write by hand. Every page shows "the YAML it writes", so you can learn the file format while you click. If you prefer the command line, everything here also works without Studio: see [Getting started](getting-started.md) and the [CLI reference](cli.md).

Page names and button labels below are the ones in the English interface of the current source. Studio also has a Hebrew interface (see [Interface language](#interface-language)).

## Contents

- [The Studio tour](#the-studio-tour)
  - [Layout](#layout)
  - [Visual, YAML and Split](#visual-yaml-and-split)
  - [The Problems panel](#the-problems-panel)
  - [Help while you work](#help-while-you-work)
  - [The View menu](#the-view-menu)
  - [Interface language](#interface-language)
  - [Saving and undo](#saving-and-undo)
  - [Studio in VS Code and Visual Studio](#studio-in-vs-code-and-visual-studio)
- [Start and the new installer wizard](#start-and-the-new-installer-wizard)
- [Overview](#overview)
- [Product](#product)
- [Variables and assets](#variables-and-assets)
- [What gets installed](#what-gets-installed)
  - [Files](#files)
  - [Optional parts](#optional-parts)
  - [Shortcuts](#shortcuts)
  - [File types and protocols](#file-types-and-protocols)
- [Required software](#required-software)
- [Installer screens](#installer-screens)
  - [Screens: the designer](#screens-the-designer)
  - [Look and languages](#look-and-languages)
  - [Translations](#translations)
- [System changes](#system-changes)
- [Build and distribute](#build-and-distribute)
- [Variables, assets and text keys in depth](#variables-assets-and-text-keys-in-depth)
- [Multi-language installers and right-to-left](#multi-language-installers-and-right-to-left)
- [Conditions and properties](#conditions-and-properties)
- [Requirements](#requirements)
- [Upgrades and versions](#upgrades-and-versions)
- [Signing in practice](#signing-in-practice)
- [Building in CI](#building-in-ci)
- [Troubleshooting](#troubleshooting)
- [FAQ](#faq)
- [Glossary](#glossary)

## The Studio tour

### Layout

```
+------------------------------------------------------------------------------+
| Header: project name and status | Visual / YAML / Split | Search | ? | Test UI | Build MSI |
+----------------+-------------------------------------------+-----------------+
| Navigation     | The page you chose                        | About this field|
| (groups and    | (forms, lists, or the screen designer)    | (optional)      |
| pages)         |                                           |                 |
+----------------+-------------------------------------------+-----------------+
| Problems panel (errors, warnings, notes)                                     |
+------------------------------------------------------------------------------+
| Status bar: language server, YAML status, language switch, View menu         |
+------------------------------------------------------------------------------+
```

- **Header.** The project name, its status (Valid, or "N problems"), the view switch, search (Ctrl+K), a help toggle, and two actions: **Test UI** (secondary) and **Build MSI** (the one primary button). **Build MSI** runs the same pipeline as `installo build`. If the project has problems it asks whether to fix them or build anyway.
- **Navigation.** The left pane groups pages by task, in this order: **Overview**, **Product**, **Variables and assets**, **What gets installed**, **Required software**, **Installer screens**, **System changes**, **Build and distribute**. A badge on a group or page shows how many problems are inside. **Start** sits outside the groups.
- **Show advanced.** A switch in the navigation. Rarely needed pages (IIS, SQL, COM, Fonts, certificates, INI and event logs, Instances, Test expectations) are hidden until you turn it on, or until they already hold content or problems. Advanced fields inside a page live under a "More options" disclosure.
- **Command palette.** Ctrl+K (or Ctrl+Shift+P) opens a box where you type a page name, a command such as "Files: add a source folder", or part of a value in your project.
- **Status bar.** Shows whether the language server is connected, whether the YAML is valid, a switch for the interface language, and the **View** menu.

### Visual, YAML and Split

The header switch has three views:

| View | What you see |
|---|---|
| **Visual** | The forms of the page. This is where you work. |
| **YAML** | The text of `installo.yaml`. In Studio it is read only; use **Open in the text editor** to edit the text. |
| **Split** | Forms and YAML side by side. Drag the divider to resize. Good for learning what each click writes. |

Studio edits the file with minimal changes. Your comments, key order, quoting and indentation are kept, so a change in the forms is a small, clean diff in git.

If the text has a syntax error, the forms refuse to edit until you fix it in the text editor.

### The Problems panel

The panel at the bottom lists everything Installo found: errors (they fail the build), warnings and notes. Each item has a stable code such as `INS3016`. Click an item to jump to the field that fixes it, or choose **Show in YAML**. Some items offer a one-click fix. **Hide** and **Show** collapse the panel. See [Reading diagnostics](#reading-diagnostics).

### Help while you work

- Every field has a small **?** with a plain-language explanation and the allowed values.
- The **Help** toggle in the header opens the **About this field** panel on the right. Click any field to see what it means, its type, allowed values, default and whether it is required.
- Empty lists teach: an empty "Shortcuts" page says what a shortcut is and offers the next step.

### The View menu

In the status bar. It changes how dense and how big the interface is, and is remembered:

- **Density:** Compact (the default) or Comfortable.
- **Size:** 90%, 100% or 110%.

### Interface language

The status bar has a switch for the interface language, English or Hebrew. The Hebrew interface is right to left. This is only the language of the editor. The language of your installer is chosen on [Look and languages](#look-and-languages).

### Saving and undo

- **Desktop app.** The **File** menu has New, Open, Open recent, Save, Save as, Close and **Auto save**. With Auto save on, changes are written to `installo.yaml` shortly after you make them. Undo and Redo are in the **Edit** menu, and Ctrl+Z, Ctrl+Y and Ctrl+S work. The **Project** menu has Build, Test in Sandbox, Diff MSI files, Preview installer page and Restart the server.
- **VS Code and Visual Studio.** Studio edits the open document, so saving, undo and dirty state are the editor's own.
- **Designer.** The screen designer has its own Undo and Redo buttons for layout changes.

### Studio in VS Code and Visual Studio

Studio is one web app with three hosts:

| Host | How you open it |
|---|---|
| Desktop app | Start `Installo Studio.exe` |
| VS Code | Right-click `installo.yaml`, then **Open with Installo Studio**, or the toolbar button. The text editor stays the default. See [`src/hosts/vscode/README.md`](../src/hosts/vscode/README.md) |
| Visual Studio 2022 and 2026 | The Installo VSIX. See [`src/hosts/visualstudio/README.md`](../src/hosts/visualstudio/README.md) |

All hosts use `installo serve`, the language server, for diagnostics, the real installer preview, build and test. In a plain browser (`npm run dev` in `src/studio-web`) there is no server, so the build, the real preview and the Sandbox test say "This host does not provide one". Build instructions for the hosts are in [Getting started](getting-started.md) and [CONTRIBUTING](../CONTRIBUTING.md).

## Start and the new installer wizard

**Start** is where an empty or new file begins. You can:

- **Start from a template.** Desktop app (a WPF or WinForms program with a Start menu shortcut), Windows service, ASP.NET Core service (with a firewall rule for its port), Command-line tool (added to PATH).
- **Create from a Visual Studio project.** Pick a `.sln`, `.slnx` or project file (`.csproj`, `.vbproj`, `.fsproj`). Name, version, files and shortcuts are filled in.
- **Open installo.yaml** to edit the text directly.

The wizard, **New installer**, has six steps: **Source**, **Product**, **Files**, **Shortcuts**, **Installer screens** and **Summary**. Each step has a short explanation of why it matters, and each can be skipped (**Skip**, or **Skip the wizard and use the defaults**).

- *Source:* point to the Visual Studio project, or to the build output folder (usually `publish`) when you have no project file.
- *Files:* shows how many files were found and their total size. Debug files (`*.pdb`) are left out. If the folder does not exist yet, build your app first.
- *Shortcuts:* pick the main program and where shortcuts go (desktop, Start menu).
- *Installer screens:* the welcome, install folder and ready pages are part of every installer. You can add the license page (choose a `.rtf` or `.md` file) and an offer to launch the app when it finishes.

What it writes: a complete starter file, for example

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

Tip: you can change everything later. The wizard only saves you the first ten minutes.

## Overview

What it is for: where the project stands and what is left before you build.

- A **Checklist**: Product details, Files to install, Shortcuts, Installer screens, Signing. Each shows Done, To do, Optional or Needs attention, and opens its page.
- **Before you build:** "No problems found" or "N problems to fix before you build", with **Show problems**.
- **Suggestions:** found by looking inside your publish folder (for example a service, a required runtime, a license file). Add what fits, dismiss the rest.
- **Last build:** the result of the last build and a link to the full results.

Nothing here writes YAML by itself, except when you accept a suggestion.

## Product

What it is for: the identity of your product. This is the information Windows shows in **Apps and features** and that the installer uses to recognize your product later.

| Field | Notes |
|---|---|
| **Product name** | Shown to people. |
| **Manufacturer** | Your company. Shown as the publisher and part of the default install folder. |
| **Version** | `major.minor.build`, for example `1.4.0`. Windows ignores the fourth number for upgrades. Choose **Take the version from the main program** (`from-assembly`) to read it from the program file at build time. |
| **Installer language** | The default language of the installer text. Hebrew gives a right-to-left installer. More languages are on [Look and languages](#look-and-languages). |
| **Description**, **Help link**, **Support link** | Shown in Apps and features. |
| **Install for** | **For all users (needs administrator)** (`perMachine`, installs under Program Files), **Only for the current user** (`perUser`, no admin rights, installs in the user profile), or **Let the user choose** (`dual`). |
| **Platform** | `x64` for most apps. Also `x86` and `arm64`. |
| **Install folder** | Where the files go. Square brackets name Windows folders: `[ProgramFiles64Folder]` is `C:\Program Files`. |
| **Icon**, **License file** | Paths relative to the YAML. The license (`.rtf` or `.md`) adds a license page. |
| **Upgrade code** | A GUID that identifies the product across all versions. Created for you. **Generate new** asks you to confirm, because changing it breaks upgrades. |

The page also has the **Upgrades** options (see [Upgrades and properties](#upgrades-and-properties) in System changes, where they live).

YAML it writes:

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

Pitfalls:

- **Never change the upgrade code of a released product.** Customers would end up with two copies. It is created once and kept for the life of the product.
- A per-machine install needs administrator rights. If most of your users are not administrators, consider `perUser` or `dual`.
- Do not put secrets in any of these fields. An MSI is a readable file.

## Variables and assets

What it is for: name a value or a file once, and use it anywhere. This page is under **Variables and assets**, right below Product.

- **Variables** are named values such as a company name or a server address. Use one as `${name}`.
- **Assets** are named files: an icon, a logo, a license text. Add the file once (**Add an asset**, then **Choose a file**) and refer to it as `${asset:name}` from the product, the shortcuts and the screens. Studio shows a preview and the type (Icon, Image, Text, File) and how many times each one is used.

YAML it writes:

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

Tips: deleting something that is in use asks whether to clear the references. Profiles change variables per build, see [Profiles](#profiles). More in [Variables, assets and text keys in depth](#variables-assets-and-text-keys-in-depth).

## What gets installed

### Files

What it is for: the files that go to the user's computer. Choose the folder your build produces (usually `publish`). Everything in it is installed into the install folder, and new files are picked up on every build.

How to use it:

1. Choose **Choose build folder...**, or **Auto-detect** to let Installo look in the usual places.
2. Use **Add single files...** or **Add another folder...** for more.
3. Use **Put some files in a subfolder** only when some files must live in a subfolder, such as `config`. Everything else stays directly in the install folder.
4. The right side, **What the user gets**, shows the install folder as it will look on the computer, with file counts and sizes. A file can be left out from the tree.

Each rule has a **Source** (folder, file or pattern), an optional **Target subfolder** and **Leave out** patterns. In the exclusion picker, **Choose from the files** lists the files the rule finds. You can search, tick files, or use quick patterns such as `*.pdb` with their counts. The picker needs the language server.

YAML it writes:

```yaml
files:
  - source: publish/
    exclude: ["*.pdb"]
  - source: config/appsettings.default.json
    target: config
```

A rule written as a plain path (`- publish/`) becomes a full rule when you add a target or an exclusion. **Merge modules** (`.msm` files) are also on this page.

Pitfalls: paths are relative to the folder of `installo.yaml`. If you build into a different folder per configuration, use a [variable](#variables-and-assets) in the source path.

### Optional parts

What it is for: parts the user can choose to install or skip, such as documentation or samples. Everything not assigned to a part is the main program and is always installed. In MSI terms a part is a **feature**.

- **Add an optional part**, give it a name (and a description) shown to the user.
- Choose **Installed unless the user clears it**, **Always installed**, or **Do not show it on the selection screen**.
- Parts can nest: indent a part to make it a child of the one above. Deleting a part moves what belonged to it back, so nothing is lost.
- Each part shows what uses it: file rules, shortcuts and other items. Assign a file rule, shortcut or other item to a part by choosing its **Optional part**.

When at least one optional part exists, the installer adds a selection screen automatically. You can edit it in the designer, see [Features screen](#screens-the-designer).

YAML it writes:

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

What it is for: icons the installer creates. **Detect automatically** finds the program to run in your files and suggests a shortcut with the program's icon.

Fields per shortcut: **Name**, **Installed file** (the target), **Arguments**, **Icon**, **Start in**, **Tooltip**. Choose where it appears: **In the Start menu**, **On the desktop**, **At sign-in (startup)**.

```yaml
shortcuts:
  - name: Acme Agent
    target: AcmeAgent.exe
    location: startMenu
    description: Open the Acme Agent console
```

### File types and protocols

What it is for: which program opens which files, which links open your app, and entries in the right-click menu.

- **File types:** extensions with the dot (`.acme, .acmex`), a description, the program that opens them, an optional ProgId and MIME type, and extra actions (verbs). "Make it the default app when no app owns the type yet" never overrides an existing choice by the user.
- **URL protocols:** a scheme without the colon (`acme`), so a link such as `acme://open` starts your program. Windows and browser schemes such as `http` are refused.
- **Right-click menu entries:** a command on every file, on folders, on empty space in a folder, or on listed file types. On Windows 11 these appear under **Show more options**.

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

## Required software

What it is for: software your app needs before it can run, and what the computer must have for the install to start. The page has two parts.

**Required software** (YAML `prerequisites`, `bundle`): Installo installs these first and skips what is already there. When the list is not empty the build also produces a **setup.exe** next to the MSI. Give your users the setup.exe instead of the MSI.

- **Detected for your app** looks at your build output and proposes what it needs (for example the .NET Desktop Runtime).
- **Catalog:** common runtimes (.NET, ASP.NET Core, VC++ 2015-2022, WebView2, the Windows App SDK). Pick one and Installo knows how to download, install and detect it.
- **Add custom software:** your own installer from a file in the project, a download link (with its SHA-256 fingerprint) or a device driver `.inf`, with silent arguments, exit codes that mean success or restart, and **How to tell it is already installed** (registry, file, installed product, service, driver, combined with "all checks pass" or "any check passes").
- **setup.exe options:** **Include everything inside setup.exe so it works without internet**, the file name and the accent color.

```yaml
prerequisites:
  - id: dotnet-desktop-10
bundle:
  offline: false
```

**System requirements** (YAML `requirements`): the install stops early with a clear message when the computer does not fit: **Minimum Windows**, **Processor**, **Must be installed by an administrator**, **Minimum memory**, **Must be installed** (other software that must, or must not, be present, found by registry, file or installed product), and **Custom conditions**. The page shows exactly what the user will read. See [Requirements](#requirements).

Pitfall: downloads are checked by SHA-256 or by signer, and setup.exe verifies that the software is really there afterwards (exit code 20701 if not). Do not remove the fingerprint to "make it work". See [Security](security.md).

## Installer screens

The pages people click through when they install. This group has three pages: **Screens**, **Look and languages** and **Translations**.

![The welcome page of the modern installer](screenshots/welcome-en-light.png)

### Screens: the designer

What it is for: a WYSIWYG editor for every installer screen. Pick a screen in the flow strip at the top, then drag, edit and arrange it right on the installer window. The canvas draws the screens like the real installer. For the structure of a screen see [Installer screens as blocks](ui-blocks.md).

![A custom page with a test button](screenshots/custom-en-dark.png)

**Flow strip.** The list of screens of the installer, in order, in two groups: **Install** and **Other situations**.

| Screen | Purpose |
|---|---|
| **Welcome** | Greets the user with the product name and version, and detects an upgrade. |
| **License** | The text the user must accept. Shown only when a license file is set. |
| **Install folder** | Where the product is installed. The default comes from Product. |
| **Features** | Appears when there are optional parts. Built from your features, edited under [Optional parts](#optional-parts). |
| **Ready to install** | A summary before anything changes, with the administrator shield when needed. |
| **Progress** | Real progress, with a Cancel button. |
| **Finished** | Says setup is done, and can offer to launch the app. |
| **Modify, repair or remove** | Appears when the product is already installed. |
| **Setup failed**, **Setup cancelled** | The failure and cancel screens. Cancel rolls back changes. |

Some screens are part of every installation and cannot be skipped. Others can be turned off in their properties (**Show this screen**): a skipped screen appears dimmed and the installer uses default values. The **Screen** button adds a custom page between the folder and ready screens. You can rename, move earlier or later, and delete your own pages (an Undo appears after a delete).

**Toolbox** (left). Drag a tool onto the canvas, or press it to add after the selected element.

| Tool | What it is |
|---|---|
| **Text** | A paragraph. Use `[ProductName]`, `[ProductVersion]` and `[PROPERTY]` in it. |
| **Heading** | Large text. |
| **Input field** | A box where the user types a value. It is saved as a property you can use in conditions and scripts. |
| **Checkbox**, **Choice** | A yes or no, or one of a few options. |
| **Image** | An image of your project (`.png`, `.ico`, `.jpg`, `.jpeg` or `.bmp`), 16 to 400 pixels high. |
| **Button (action)** | A button that runs a check, such as a database connection test, a port test, a web address check, or a file exists check. |
| **Group**, **Two columns**, **Space** | Layout: a framed box with a heading, side by side columns, empty space. |
| **Link** | Opens an `https` address. |
| **More** | **Path field** (with Browse), **Password field** (hides what is typed), **Three columns**. |
| **Built-in parts** | Pieces the installer draws itself, such as the license text, folder picker, disk space, summary, progress bar, result message, launch option and log link. |
| **Footer buttons** | The **Button** tool for the footer, see below. |

**Canvas** (middle). Click an element to select it. **Double-click a text to edit it in place.** Drag to move; with the keyboard, Space picks an element up, arrows choose a place, Space drops it, Escape cancels, and Alt with the arrows moves the selected element. A small toolbar on the selection has Move up, Move down, Move to..., Duplicate and Delete. If a drop is refused you see why (for example "Groups and columns nest up to four deep"). Required parts show a lock and cannot be deleted. Above the canvas:

- **Zoom** and **Fit**.
- **Appearance of the installer:** **Light** or **Dark**.
- **Language of the installer:** which project language the canvas shows. Texts that use a key edit the translation of this language.
- **Undo** and **Redo**.
- **Reset this screen to default** (removes your layout, texts and settings for the screen).
- **Real preview**, see below.

**Properties** (right). Shows **Screen** properties (title, text under the title, **Show this screen**, frame around the content, license file) or the **Selected element** with **Content**, **Layout** and **Behavior**: label, hint, required, allowed format (pattern), default, a **Show only when (condition)** such as `DB_AUTH = "SQL"`, and so on. Every control has a "?" help. A field's **Property name** must be unique and written in UPPER_CASE letters, digits and underscores; Studio suggests one from the label.

**Footer buttons.** The bottom of each screen has a footer with Back, the main button (Next, Install, Finish...) and Cancel. Select a footer button to edit it.

- Built-in buttons can be hidden, not deleted. The main button is the only way forward, so it cannot be hidden, but its text can change. **Reset the footer** restores the defaults.
- Add a button of your own (up to 11 in a footer). Set its **Button text**, **Side** (start or end of the footer), **Look** (Normal, Highlighted, Link), **Show when** condition, and the **Action**:

| Action | What it does |
|---|---|
| **Open a web page** | Opens an `https` address in the default browser. **Test** opens it for you. |
| **Run a program** | Starts a program with arguments. **Wait until it finishes** keeps the installer on the screen until it ends. |
| **Go to a screen** | Jumps to a screen by its id. |
| **Copy text** | Puts text, or the value of a property, on the clipboard. |

In the classic installer these buttons are left out (the build reports it as info INS3142). Only the modern installer shows them.

**Custom pages.** Fields can be text, password, number, port, folder or file path, choice, checkbox, web address, or email. Every field becomes a public property, so silent installs set it on the command line. For a database page the YAML looks like this:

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

**Standard screens** are customized under `ui.screens`:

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

**Real preview and Test UI.** The canvas is an in-browser replica. **Real preview** shows the screen as the real installer draws it, so you can compare. **Test UI** in the header opens this page and shows the real drawing of the open screen. The real preview is drawn by the language server and needs the native installer DLL. If it is missing, Studio shows the command to build it (`./src/Native/EmbeddedUi/build-native.ps1`). To see the preview, the screen needs a name made of letters, digits and underscores.

Pitfalls:

- If `ui.style` is `none`, users see only a progress bar and these screens are not shown. If it is `classic`, setup uses standard Windows dialogs and the preview still shows the modern look.
- Fields are not allowed on every screen. The designer tells you when a drop is refused.
- Keep placeholders such as `[ProductName]` intact in translations.

### Look and languages

What it is for: how the installer looks, and which languages it speaks.

| Setting | Notes |
|---|---|
| **Style** | **Modern (recommended)**: rounded, current look with your logo and every language you add; falls back to Classic if it cannot start. **Classic**: the standard Windows dialogs, one language, no logo. **None**: only a progress bar, no questions. |
| **Logo** | A PNG file, relative to the project. Shown by the modern style. |
| **Accent color** | `#RRGGBB`. Buttons and the progress bar. Empty follows the Windows accent color. |
| **Offer to start the program when finished** | An installed program; the last screen shows **Launch now**. In YAML write `launchAfterInstall: { path: AcmeAgent.exe, checked: false, text: Open Acme now }` to leave the box unticked, give it your own text, or show it only when a condition holds (`when`). See [Installer screens as blocks](ui-blocks.md#launch-after-install). |
| **Default language** and **Also offer** | The installer picks the language of the person's Windows by itself, and uses the default if it has no texts for it. Classic uses the default only. |
| **Change single texts** | Replace a built-in installer text in one language (for example the title of the welcome screen). Search the known texts, then change one. Keep `[ProductName]`, `%PRODUCT%` and similar as they are. |

```yaml
ui:
  style: modern
  logo: ${asset:logo}
  accent: "#0A6CFF"
  launchAfterInstall: AcmeAgent.exe
  languages: [en, he, de]
  strings:
    he:
      Eui.WelcomeTitle: "ברוכים הבאים ל-%PRODUCT%"
```

(Key names come from the language files, for example `Eui.WelcomeTitle` for the modern welcome title. Use the search on this page to find the right key instead of guessing.)

Built-in languages: English, Hebrew, German, French, Spanish, Italian, Portuguese (Brazil), Russian, Arabic, Japanese and Chinese (Simplified). See [Installer languages](languages.md).

### Translations

What it is for: texts of your own that need one translation per language. One row is a **text key**, one column is an installer language. Use a key as `${text:key}` in any text of the installer screens.

- **Add a text key**, or turn a typed text into a key from the insert list ("Create a text key from this text") of any text field.
- **Only missing translations** filters to keys that miss a language. A language without its own text shows the default language instead.
- **Export CSV** and **Import CSV** let translators work in a spreadsheet. Columns that are not a language of the project are skipped.
- A key written as a single value (the same in every language) shows "same in every language".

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
```

## System changes

Everything the installer changes on the computer besides copying files. All of it is declarative, with rollback. Most pages are a list: **Add** an item, fill in its card, reorder or remove it. Each page has an intro line, and a "?" on every field. Advanced pages need **Show advanced** unless they already have content.

| Page | What it is for | YAML keys |
|---|---|---|
| **Services** | Windows services that run in the background. Virtual accounts (`NT SERVICE\Name`) are the recommended default; supports delayed start, dependencies and recovery actions | `services` |
| **Registry and environment** | Registry values, with a key tree and `.reg` import, and environment variables (set, append, prepend; per user or system) | `registry`, `environment` |
| **Firewall and network** | Firewall rules (program, port, protocol, direction) and reserved web addresses (URL reservations) | `firewall`, `urlReservations` |
| **Scheduled tasks** | Tasks Windows runs on a schedule, from a Task Scheduler XML file | `scheduledTasks` |
| **Permissions** | Who may read, write or run what after the install: simple levels (`read`, `modify`, `full`), detailed rights or raw SDDL. Dangerous grants (Everyone full control) give warnings | `permissions` |
| **Config files and scripts** | Edits to installed JSON or XML files, and scripts that run at install, uninstall or repair (LocalSystem by default) | `configEdits`, `scripts` |
| **Drivers** | Device drivers added with `pnputil` | `drivers` |
| **Upgrades and properties** | How new versions replace old ones, and installer properties | `upgrade`, `properties` |
| **IIS** (advanced) | Application pools and sites. Per-machine installs only | `iis` |
| **SQL** (advanced) | SQL Server scripts run through ODBC at install, repair and uninstall | `sql` |
| **COM** (advanced) | COM classes, type libraries and interfaces | `com` |
| **Fonts, certificates, INI and event logs** (advanced) | Rarely needed system changes | `fonts`, `certificates`, `iniFiles`, `eventLogs`, `instrumentation` |
| **Instances** (advanced) | Install the same product more than once on a computer | `instances` |

Examples of what these pages write:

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

Where a field needs a place, an account or a port, it offers a picker: common places ("The install folder", "Shared data of all users"), accounts (Users, Administrators, SYSTEM, ...), and ports the product already uses.

### Upgrades and properties

The **Upgrades** options (also shown on Product): **Allow installing an older version over a newer one** (off by default; only for rollbacks you control), **Allow reinstalling the same version as an upgrade** (off by default), and **Previous release (MSI file)**, the baseline that the Upgrade Guard compares against. **When upgrading, replace** chooses between **All files (remove the old version first)**, the default, which removes the old version completely and installs the new one from scratch, and **Only files that changed**, which installs the new version over the old one so that Windows Installer replaces only the files that differ. Use the second option when users edit files after install, such as config files without a version: their edits are kept, and a file counts as changed by its version number, or by its content when it has no version. It cannot be combined with allowing an older version over a newer one. On an upgrade, the installer proposes the folder of the previous installation. **Properties** are named settings that the installer, or the person who installs, can change. Public properties are UPPER_CASE and can be set on the `msiexec` command line. Properties are stored in the MSI as plain text, so never keep passwords or tokens there.

Pitfalls for System changes:

- Scripts run as LocalSystem, and a failing script rolls the install back. What the script changed is undone only if you give it an undo script.
- IIS needs IIS turned on before the install. Only what the installer created is removed on uninstall.
- SQL needs the server reachable from the target computer. The password is never saved: a connection names a property.

Details: [Scripts](scripts.md), [IIS](iis.md), [SQL scripts](sql.md), [COM](com.md), [Instances](instances.md), [Instrumentation](instrumentation.md), [Drivers](drivers.md), [Security](security.md).

## Build and distribute

### Build results

What it is for: what the last build produced, what went wrong, and how to fix it. Use **Build MSI** in the header. While it runs you see "Step N of M". Afterwards:

- **Output files:** the Installer (MSI), the Setup program (setup.exe) when there is one, and the Upgrade report. Each has an **Open** button.
- **Problems found:** Errors, Warnings and Notes, each with **Go to field** and **Show in YAML**.
- **Check the result:** **Validate** the project without building, or **Test in Windows Sandbox**, which installs, repairs and uninstalls the last built MSI inside a throwaway copy of Windows, then lists what an uninstall left behind. Nothing touches your computer. It needs Windows Sandbox.

### Signing

Sign the files and the MSI so Windows trusts them. Unsigned packages show a security warning on install. Choose a provider: certificate store, PFX file, Azure Artifact Signing, or a custom command. Secrets are never written to the file, only the name of an environment variable.

```yaml
signing:
  provider: pfxFile
  pfxFile: certs/codesign.pfx
  pfxPasswordEnv: CODESIGN_PFX_PASSWORD
  timestampUrl: http://timestamp.digicert.com
```

See [Signing in practice](#signing-in-practice) below and [Security](security.md#signing-order).

### Output formats

What else to produce besides the MSI: an Intune package, winget manifests, an IT deployment guide (also as PDF), a software bill of materials (SBOM), a PSAppDeployToolkit template, an answer file, ADMX Group Policy templates and an MSIX.

```yaml
outputs:
  intune: true
  winget: true
  wingetPackageId: Acme.Agent
  guide: true
```

### Updates

Let installed copies of your product find and install new versions. A small updater reads a signed JSON feed over https, checks the signature and the file hash, and runs the new MSI as a major upgrade.

```yaml
updates:
  feed: https://downloads.example.com/acme/stable/feed.json
  channel: stable
  checkOnStart: true
  publicKey: keys/update.pub.pem
```

See [Built-in updates](updates.md). The feed is created with `installo feed`.

### Profiles

Profiles change the variables per build, for example for dev, staging and prod. Choose one when you build (`installo build --profile prod`). See [Profiles](profiles.md).

```yaml
variables:
  server: dev.example.com
profiles:
  prod:
    server: example.com
```

### Tools

Extra tools that do not change your project file:

- **Analyze an install log.** Pick a verbose log (`msiexec /l*v`) and get the failing step, the error and what to try, in plain words.
- **Import an existing installer** (WiX, MSI, Inno Setup and Visual Studio setup projects).
- Tools for patches and update feeds. See [For IT admins](it-admins.md) and [Built-in updates](updates.md).

### Test expectations

Advanced. Checks that run after a test install in Windows Sandbox (`installo test`). A failed check fails the test. Kinds: a file or folder exists (with a minimum version), a registry key or value, a service (running, stopped, start type), a program runs (exit code, output), a local web address answers, a port is listening, a shortcut exists, an environment variable is set. Each check runs **after** Install, Upgrade, Repair or Uninstall (and after uninstall it can require that something is gone). See [Testing](testing.md).

```yaml
expect:
  - service: AcmeSync
    status: running
  - http: http://localhost:8443/health
```

## Variables, assets and text keys in depth

One syntax, `${...}`, for three kinds of named values:

| You write | What it is | Defined on | Replaced |
|---|---|---|---|
| `${name}` | A build variable | Variables and assets, Profiles, `--var` | when the project is read |
| `${asset:name}` | A file | Variables and assets | when the project is read, by the file path |
| `${text:key}` | A text with a translation per language | Translations | modern UI: at run time, in the user's language. Elsewhere: at build time, in the default language |

Also built in: `${git.tag}`, `${git.version}`, `${git.commit}`, `${git.shortCommit}`, `${git.branch}` and `${env:NAME}`. Write `$${` for a literal `${`. MSI properties such as `[ProductName]` and `[INSTALLDIR]` (square brackets) are a different thing and are not touched.

**The value picker.** Fields that accept references have an insert button, or press **Ctrl+Space**. The list is grouped: **Variables**, **Files (assets)**, **Texts (translatable)**, **Installer values**, **Answers from installer pages**, **Software found by requirements**, **Features**, **Services** and **Accounts**, filtered to what fits the field. A reference that does not exist gets a warning with a suggestion ("Did you mean..."). In a YAML flow mapping, quote a value that starts with `${`.

Checks: an unknown asset or text key is an error with a suggestion (INS1137, INS1138). A key with no translation for a project language is a warning (INS3128). Full rules in [Variables, assets and texts](variables-and-texts.md).

## Multi-language installers and right-to-left

1. On **Look and languages**, set the **Default language** and add languages under **Also offer** (`ui.languages`). The first one is the default.
2. At run time the modern installer picks the language in this order: the `INSTALLO_LANG` property (`msiexec /i app.msi INSTALLO_LANG=de`), then the user's Windows display languages, then the default language.
3. Add your own texts as keys on **Translations**.
4. In the designer, switch **Language of the installer** to check each language. Hebrew and Arabic switch the screens to right to left, and the layout mirrors.

![A custom page in Hebrew, right to left](screenshots/custom-he-dark.png)

Pitfalls: the classic style uses the default language only. The MSI summary and tables are written once, in the default language. Keep placeholders such as `[ProductName]` unchanged in every translation. Details in [Installer languages](languages.md).

## Conditions and properties

A **property** is a named value inside the installer. Public properties (UPPER_CASE) can be set on the command line, which makes silent installs possible:

```powershell
msiexec /i "Acme Agent-1.4.0-x64.msi" /qn DB_SERVER=sql01 DB_PORT=1433
```

A **condition** is an expression that is true or false, using properties, `AND`, `OR`, `NOT` and comparisons. Studio uses conditions in "Show only when" boxes on pages, fields, buttons and scripts, and in custom requirements:

```
DB_AUTH = "SQL"
VersionNT64 AND NOT MsiNTProductType=1
```

Tips: every field on a custom page is a property named after its **Property name**. Put `[PROPERTY]` in a text to show its value. Never keep secrets in plain properties. Password fields are hidden properties.

## Requirements

Use the **System requirements** part of [Required software](#required-software) to stop the install early, with a clear message, when the computer does not fit.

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

Use exactly one of registry, file or product to find software. A per-user package cannot require administrator rights. See [Requirements](requirements.md).

## Upgrades and versions

An upgrade replaces the old version with the new one. Installo always writes major-upgrade logic, so this works without extra steps if you follow three rules:

1. **Keep the upgrade code forever.** It is how Windows finds the old product.
2. **Raise `product.version`** for every release. Use three fields.
3. **Give the Upgrade Guard the previous MSI** (the baseline) so it can report changes that break upgrade, repair or uninstall: a changed UpgradeCode, moved components, lower file versions, and so on.

```powershell
installo build --baseline releases\Acme-Agent-1.0.0-x64.msi
```

Release checklist: keep the released MSI, raise the version, build with the baseline, run the Sandbox test. See [Upgrades](upgrades.md).

## Signing in practice

Order matters, and Installo follows it for you: files inside the package are signed first, then the MSI is built and signed, then `setup.exe` (if any) is built and signed last, then hashes for Intune and winget are computed.

Never commit a PFX file or its password. Store the PFX and password as CI secrets and give Installo only the name of the environment variable. Use a timestamp server so the signature stays valid after the certificate expires. See [Security](security.md) and the [Cookbook](cookbook.md#signing-with-a-pfx-in-ci).

## Building in CI

Studio and the command line use the same pipeline, so CI builds what you build locally.

- **Command line.** Install or build the tool, then `installo lint`, `installo build --warnaserror`, optionally `installo validate` and `installo test`. Exit code 0 is success, 1 means errors, 2 is an unexpected failure. `--format json` prints diagnostics for machines. See [CLI reference](cli.md).
- **MSBuild.** The `Installo.Build` and `Installo.Sdk` packages build the MSI as part of `dotnet build` or `dotnet publish`. See [MSBuild](msbuild.md).
- **GitHub Action.** A reusable composite action lives in this repository, at `.github/actions/installo-build`. It installs the tool and runs `installo build`. Usage example:

```yaml
- uses: shirel11/installo/.github/actions/installo-build@main
  with:
    project: .
```

  Inputs include `project`, `output`, `baseline`, `no-sign`, `warnaserror`, `extra-args`, `signing-env`, `tool-version` and `tool-source`. The action installs the `Installo.Cli` dotnet tool, which needs to be available from a NuGet feed (`tool-source`) until a first version is published.
- **Azure DevOps.** A task extension is in [`ci/azure-devops`](../ci/azure-devops/README.md).

This repository's own CI (`.github/workflows/ci.yml`) builds and tests from source and does not use the action.

## Troubleshooting

### Reading diagnostics

Every message has a code, `INS` plus four digits. The first digit is the area: 1 parsing and schema, 2 identifiers, 3 build, 4 upgrade and lint, 5 signing, 6 outputs, 7 Sandbox test, 8 analysis, 9 import. In text mode a message looks like `installo.yaml(12,1): error INS1002: Unknown key 'shortcut' ... Did you mean 'shortcuts'?`. Look up any code in [Diagnostics](diagnostics.md). ICE messages (for example `ICE03`) come from Microsoft's validator.

- **Errors** fail the build. **Warnings** do not, unless you use `--warnaserror`. **Notes** are for your information.
- In Studio, errors and warnings appear in the Problems panel with the field to fix.

### The log analyzer

When an install fails, create a verbose log and analyze it:

```powershell
msiexec /i "Acme Agent-1.4.0-x64.msi" /l*v install.log
installo log install.log
```

You get the result, the failing step, the likely cause, what to try, files that were in use and the slowest steps. Passwords in the log are masked. In Studio use **Tools**, **Analyze an install log**. For an already installed product, `installo doctor` checks the cached MSI, broken components and duplicate versions.

### Common mistakes

| Symptom | Likely cause and fix |
|---|---|
| Customers get two copies after an update | The upgrade code changed. Restore the original code |
| "Files not found" at build | A `files` source is relative to the YAML file. Check the folder name and that you published first |
| INS3026 or INS3028 or INS3040 | The native DLLs are not built. Run the `build-native.ps1` scripts, or set `INSTALLO_NATIVE_CA_DIR`, `INSTALLO_EMBEDDED_UI_DIR`, `INSTALLO_BOOTSTRAPPER_DIR` |
| Unsigned warning on install (INS5101) | Add a `signing` section, or sign the files yourself |
| The real preview does not show | It needs the language server and the built embedded UI DLL |
| The upgrade report says "breaks upgrade" | Read the INS4xxx finding. It names the change and the fix |
| A password shows in the install log | Pass it as a property on the command line, never as a fixed property in the YAML |
| Install fails with error 1603 | Run `installo log` on a verbose log |
| A requirement blocks the install | The message shown to the user is the one you wrote on the Required software page |

## FAQ

**Do I need WiX or the Windows SDK?** No WiX at all. The Windows SDK is only used for ICE validation and signing, and Installo finds it itself.

**Can I edit the YAML by hand and still use Studio?** Yes. Studio reads the same file, keeps your comments and key order, and shows problems in text you wrote.

**Where do I put secrets?** Never in the YAML. Use environment variables for signing, and properties passed on the command line for install-time passwords.

**Why did my installer not show a license page?** The license page appears only when a license file is set on Product.

**Can I try it without installing on my machine?** Yes: `installo test`, or **Test in Windows Sandbox**. See [Getting started](getting-started.md#6-try-it-safely).

**Is there a release I can download?** Not yet. Build from source, see [Getting started](getting-started.md).

**How do I move from WiX or Inno Setup?** `installo import wix`, `installo import inno`, `installo import msi` and `installo import vdproj` write a first `installo.yaml` and a report of what could not be mapped. See [From WiX](migrating-from-wix.md).

## Glossary

| Term | In plain words |
|---|---|
| **MSI** | The file format Windows Installer uses. A database of tables plus a cabinet of files |
| **Windows Installer** | The Windows service that reads an MSI and installs, repairs, upgrades and removes software |
| **Feature** | A part of the product the user can choose to install or skip. Shown as "Optional parts" in Studio |
| **Component** | The smallest unit Windows tracks, usually one file or setting. Installo generates them |
| **Key path** | The one file or value of a component that Windows checks to decide if the component is healthy |
| **Property** | A named value inside the installer. UPPER_CASE properties are public and can be set on the command line |
| **Condition** | A true or false expression over properties, used to show a page or run a step |
| **ProductCode** | A GUID that identifies one exact version of the product |
| **Upgrade code** | A GUID that identifies the product across all versions. Created once, never changed |
| **Major upgrade** | An upgrade that removes the old version and installs the new one. What Installo writes |
| **Per-machine and per-user** | Install for all users (needs administrator) or for one user (no administrator) |
| **ICE** | Internal Consistency Evaluators: Microsoft's rules for a correct MSI. Run on every build |
| **Cabinet (CAB)** | The compressed archive inside the MSI that holds your files |
| **Custom action** | Code the installer runs during the install, such as a firewall rule or a script |
| **Transform (MST)** | A small file that changes an MSI at install time, used by IT admins |
| **Patch (MSP)** | A package that updates an installed product without a full reinstall |
| **Bootstrapper (setup.exe)** | A small program that installs prerequisites first, then runs the MSI |
| **Prerequisite** | Software your app needs, such as the .NET runtime |
| **Baseline** | The previous released MSI that the Upgrade Guard compares against |
| **Sandbox** | Windows Sandbox, a throwaway copy of Windows used for safe testing |
| **Diagnostic** | A message with an `INSxxxx` code, a place in the file and an explanation |
