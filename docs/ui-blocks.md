# Installer screens as blocks

Every screen of the modern installer UI, both a custom page (`pages:`) and a standard screen (`ui.screens:`), can be laid out as a list of **blocks**. Blocks are placed top to bottom. Their exact position is computed by the UI, so right to left, DPI scaling, long translations and screen readers keep working. There is no pixel positioning.

A screen that is not edited keeps its built-in look. Projects that use only `fields:` and `actions:` work exactly as before.

Every text (page and screen `title` and `description`, block texts, field `label` and `hint`, action `label`) may be a translatable key, written `${text:key}` and defined under `texts`. The modern UI resolves it in the language the end user has; see [variables-and-texts.md](variables-and-texts.md). A `${asset:name}` can stand for any file path, for example an `image` block.

This file is the contract between the schema (`schema/installo.schema.json`, `$defs/block` and `$defs/screen`), the builder (`src/Installo.Core`), the native UI (`src/Native/EmbeddedUi`) and the Studio editor (`src/studio-web`).

## YAML

```yaml
pages:
  - id: database
    title: Database connection
    blocks:
      - text: Enter the server that holds the [ProductName] data.
      - columns:
          - - field: { id: DB_SERVER, label: Server, default: localhost, required: true }
          - - field: { id: DB_PORT, label: Port, type: port, default: 1433 }
      - group: Sign in
        blocks:
          - field: { id: DB_AUTH, label: Authentication, type: choice, options: [Windows, SQL] }
          - field: { id: DB_USER, label: User, when: DB_AUTH = "SQL" }
          - field: { id: DB_PASS, label: Password, type: password, when: DB_AUTH = "SQL" }
      - action: { label: Test connection, run: test-sql, arguments: "Server=[DB_SERVER],[DB_PORT]" }
      - link: Where do I find these values?
        url: https://example.com/help/db

ui:
  screens:
    welcome:
      title: Welcome to Acme Agent
      blocks:
        - image: assets/banner.png
          height: 120
          align: center
        - text: This wizard installs [ProductName] [ProductVersion].
        - part: upgradeNotice
    finish:
      blocks:
        - part: resultMessage
        - part: launchApp
        - link: Read the release notes
          url: https://example.com/notes
    ready:
      hidden: true
```

## Field ids: the property name rule

The `id` of a field (in `fields:` and in a `field` block) is a public MSI property. The rule, in one regular expression (also returned by the server as `rules.propertyName` of `installo/references`, so editors use the same one):

```
^(?!INSTALLO_)[A-Z_][A-Z0-9_]{0,39}$
```

- Upper case letters `A-Z`, digits and `_` only. The first character is a letter or `_`, not a digit. Lower case letters, `-`, `.` and spaces are not allowed (INS1052; the message suggests an upper case name).
- At most 40 characters (the parser accepts up to 72, the build rejects more than 40 with INS3050).
- Not reserved (INS3050): `INSTALLDIR`, `TARGETDIR`, `ALLUSERS`, `REINSTALL`, `REINSTALLMODE`, `REMOVE`, `ADDLOCAL`, `ADDSOURCE`, `ADVERTISE`, `ARPNOMODIFY`, `ARPNOREMOVE`, `ARPNOREPAIR`, `ARPSYSTEMCOMPONENT`, `SecureCustomProperties`, `MsiHiddenProperties`, and nothing starting with `INSTALLO_`.
- Unique across all pages and screens (INS1053) and not also defined under `properties`.

## Block kinds

Each block is a map with exactly one kind key.

| Kind key | Other keys | Meaning |
|---|---|---|
| `text` | `style` (`body`, `heading`, `note`), `when` | Text. `[ProductName]`, `[ProductVersion]` and `[PROPERTY]` are replaced at run time. |
| `field` | (inside: every `pageField` key) | An input, same rules as an item of `fields:` (public property, unique id, password hidden). Type `multiline` is a text box of 2 to 8 lines (`rows`, default 3). |
| `image` | `height` (16 to 400, default: natural size capped at 120), `align` (`start`, `center`, `end`), `when` | PNG relative to the YAML file. Embedded in the MSI. Modern UI only. |
| `link` | `url` (https only), `when` | Opens the address in the default browser. |
| `action` | (inside: every `pageAction` key) | Test button, same as an item of `actions:`. |
| `group` | `blocks` (1 or more), `when` | Framed group with a heading (the heading may be empty). |
| `columns` | `when` | 2 or 3 columns, each a list of blocks. Columns take equal width. Nested `columns` are not allowed (INS1064). |
| `spacer` | | `small` 8px, `medium` 16px, `large` 32px (at 100% scale). |
| `button` | `id` (required), `style` (`default`, `primary`, `link`), `when` | A push button in the flow. Its text is the value of `button`. It is the `target` of a `click` rule (see Actions); a button without a click rule gets the warning INS1210. Not allowed on `progress` and `features`. |
| `divider` | `when` | A 1 px line across the column, in the border color of the theme. Written `divider: true`. |
| `callout` | `kind` (`info`, `success`, `warning`, `error`; default `info`), `title`, `when` | A rounded box with a soft tint of the kind color, the kind icon at the start, an optional semi-bold title and the text (the value of `callout`, wrapped). |
| `list` | `marker` (`bullet`, `number`, `check`; default `bullet`), `when` | The value of `list` is a list of 1 to 100 items. Each item is wrapped next to its marker. |

Every block also takes `id` (see Block ids) and `appearance` (next section). A `field` block takes its `appearance` **inside** the field map, next to `label`; every other block takes it as a sibling key of its main key.
| `part` | `when` | A built-in part of a standard screen (table below). |

`when` uses the MSI condition syntax, like a page or field `when`. A field's own `when` sits inside `field:`.

## Appearance

`appearance:` is an optional map on every block. It changes how that one block looks and nothing else; a block without it looks as before. Only the keys that are written are used, so a block gets the default of its kind for the rest.

```yaml
blocks:
  - text: "Welcome"
    appearance: { size: 20, weight: bold, color: "#C42B1C", align: center }
  - group: Options
    appearance: { background: "#EEF4FF", border: accent, borderWidth: 2, radius: 12, padding: 16 }
    blocks: [ ... ]
  - callout: "Close other programs first."
    kind: warning
    appearance: { width: 80, align: center, spaceBefore: 8 }
```

| Key | Value | Meaning |
|---|---|---|
| `size` | 8 to 48 (points, decimals allowed) | Text size. One point is 4/3 DIPs. Defaults: body 10.5 (14 DIPs), `heading` 13.5 (18), `note` 9 (12), a link 10.5, a group heading 10.5 semi-bold, a field label 9.75 (13 DIPs), the hero title 21 semi-bold, the hero subtitle 11.25, the hero hint 9.75, the progress title 12. |
| `weight` | `normal`, `semibold`, `bold` | Text weight. |
| `italic`, `underline` | `true`, `false` | Text style. A link is underlined unless `underline: false`. |
| `color` | `#RRGGBB` or a theme name | Text color. Theme names are `accent`, `text`, `dim`, `success`, `warning`, `danger`: they follow the light or the dark theme. A hex color is the same in both. On a divider it is the line color. |
| `background`, `border` | `#RRGGBB` or a theme name | Fill and border color of the box of the block. |
| `borderWidth` | 0 to 4 (DIPs) | Border width. `0` draws no border. |
| `radius` | 0 to 24 (DIPs) | Corner radius. |
| `padding` | 0 to 32 (DIPs) | Space between the box and its content (on a button: the space around the text). |
| `align` | `start`, `center`, `end` | Alignment of the text, and of the block when it is narrower than the column (`width`, a button). `start` and `end` follow the reading direction, so `start` is the right in Hebrew. |
| `width` | 10 to 100 (percent) | Width of the block as a percent of its column. |
| `spaceBefore`, `spaceAfter` | 0 to 64 (DIPs) | Space added to the 8 between blocks. |

Which keys a block takes (an inapplicable key is the error INS1207 and names the key and the kind, a value out of range or of the wrong shape is INS1208):

| Block | Keys |
|---|---|
| `text`, `link`, `list`, `callout` | all |
| `button` | text keys, `background`, `border`, `borderWidth`, `radius`, `align`, `width`, `spaceBefore`, `spaceAfter` |
| `field` | text keys (on the label above the control; a check box keeps the standard control font), `width`, `spaceBefore`, `spaceAfter` |
| `image` | `border`, `borderWidth`, `radius`, `align`, `spaceBefore`, `spaceAfter` (`appearance.align` wins over the `align` key) |
| `group` | text keys (on the heading), box keys, `width`, `spaceBefore`, `spaceAfter` |
| `columns`, `spacer` | `spaceBefore`, `spaceAfter` |
| `divider` | `color`, `spaceBefore`, `spaceAfter` |
| `part` | for the text parts `title`, `subtitle`, `hint`, `upgradeNotice`, `resultMessage`, `progressStatus`: text keys, `align`, `spaceBefore`, `spaceAfter`. Every other part: `spaceBefore`, `spaceAfter`. |
| `action` (test button) | none |

A callout has a default padding of 12, a border of 1 and a radius of 8; its tint is its kind color over the surface it sits on. Heights are measured with the effective font and padding, so a larger size or padding makes the block taller and pushes the blocks below it down; nothing overlaps. Text and links inside a group that has a `background` are drawn on that background. In a high contrast theme the colors of the theme are kept and `color`, `background` and `border` are ignored.

## Standard screens

`ui.screens.<name>` keys: `title`, `description`, `hidden`, `blocks`, `card`, `buttons`. A screen with `blocks` uses exactly that layout. Without `blocks`, the default layout below is used, with the given title and description.

### A screen with blocks looks like the built-in screen

Adding, moving or editing an element must not change how the existing content looks. So a standard screen with `blocks` is drawn like the built-in screen, and only the blocks differ:

- **Subtitle.** The built-in subtitle (the line under the title) stays. It is removed only when `description` is written and empty (`description: ""`); a non-empty `description` replaces it. (Before, any `blocks` dropped the subtitle.)
- **Card.** `card: true | false` decides whether the content sits on the bordered card (24,96, 592x304). The default is per screen: `true` for `license`, `features` and for every custom page, `false` for `welcome`, `folder`, `ready`, `maint`, `progress`, `finish`, `fail`, `cancel`. A screen without `card` therefore looks like its built-in version; set `card: true` to put the blocks on a card. `pages[].card` works the same on a custom page (default `true`).
- **Where the blocks start.** Each screen has its own origin for the flowing blocks (x, y, width in DIPs of the 640x480 client area): `license` 36,108 / 568 (on the card), `folder` 40,118 / 560, `ready` 32,130 / 576, `maint` 32,120 / 576, `progress` 32,150 / 576, `finish`, `fail` and `cancel` 32,120 / 576, `welcome` 32,48 / 576 (the hero is part of the flow, see below), custom pages and `features` 40,110 / 540 on the card. Blocks are 8 apart.
- **Parts draw as the built-in screen does.** `summary`: a dim 12 pt caption, then the value in 15 pt semi-bold (product and version), the same for the install folder, then the administrator note in 13 pt dim (when elevation is needed). `progressStatus` 78 high, `progressBar` 44 high (the bar, then the percent text under it), `resultMessage` 32 high (only the restart note; the subtitle already says the rest), `errorDetails` 280 high (red error code, then the card with the details), `folderPicker` 72 high (label, then the field 32 below it, Browse 100 wide, gap 12), `licenseText` 240 high (the box is 236; the checkbox sits 12 below the box as on the built-in screen), `maintenanceOptions` 180 high. `logLink` is the footer button at the start of the footer, wherever it is in the list.

## The layout rule: one vertical flow

This is the rule the native UI follows and the Studio canvas has to mirror exactly. It holds for every standard screen with `blocks` and every custom page, in every language, at any scale.

1. **One column.** The content is a single column at the screen origin (table above), as wide as the origin says. Built-in parts and added blocks are items of the same list, in list order, each as wide as the column, `8` DIPs apart. Nothing is positioned by hand and nothing overlaps: an added block never sits on a built-in line, it pushes what follows it down.
2. **Above the flow.** Every screen except `welcome` has its title (22 pt) and its subtitle (13 pt, replaced or removed by `description`) fixed at the top, drawn by the screen, not part of the list. They end at y 108 at most, the flow starts at y 118 or lower, so they never meet. The finish pages draw their status icon left of the title.
3. **The welcome hero is in the flow.** Its four lines are the parts `logo`, `title`, `subtitle` and `hint` (only on `welcome`, optional, at most once, `title` and `subtitle` take the screen's `title` and `description`). They carry their own space under them on top of the 8: `logo` 72 high plus 20, `title` (28 pt semi-bold, measured at the column width, so a long product name wraps) plus 4, `subtitle` (15 pt, measured) plus 4, `hint` (13 pt, dim, measured) plus 8. **A welcome list that names none of the four starts with all four, in that order**, then the list. A list that names some of them draws only those, where it puts them (an input between `title` and `subtitle` is `[logo, title, field, subtitle, hint]`). The manufacturer line stays fixed under the content area.
4. **Heights** (DIPs at 100%): text and link are measured at the column width (body 14 pt, `heading` 18 pt semi-bold, `note` 12 pt, a link at least 24); a field is its label (20, none for a checkbox; taller when its `appearance.size` is larger) plus its control (a multiline field is 8 + 20 per row + 8; edit, combo, path and password 32; checkbox 28; a choice with up to 4 options is one 28 row per option) plus, **only when the field can show something under it**, 2 and a message line of 16 (a non-empty `hint`, `required`, `pattern`, `min` or `max`, or type `number`, `port`, `path`, `url`, `email`); an action is 32 plus, once it has run, 6 and its result text; an image is its height capped to the column; a group is 12 padding, a 24 heading (only when the heading is not empty), its blocks and 12 padding; columns split the width equally with 16 between and are as high as the highest column; a spacer is 8, 16 or 32 (in addition to the 8 gap); a button is 32 (more with a larger text size or padding) and as wide as its text plus 40 (at least 88; `width` makes it a percent of the column); a divider is 1; a callout is its icon column (20 plus 10) beside the title and the text, plus 12 padding and 1 border on each side; a list is its items (wrapped next to a 22 wide marker) with 4 between them. A box (`padding`, `borderWidth`) adds its padding and border on every side of the content, `spaceBefore` and `spaceAfter` are added to the gap, and `width` narrows the box inside the column. A block that is not shown (its `when` is false, an empty text part, a `launchApp` that is not offered) takes no height and no gap.
5. **Too much content scrolls.** The flow lives in a scrolling area that ends 8 above the footer (above the manufacturer line on `welcome`, inside the card on a card screen). The window never grows. The scroll bar sits at the end edge (the left in right to left), the mouse wheel and the keyboard focus scroll, and the focused field is always scrolled into view.
6. **Glass band.** Edit boxes, checkboxes, radio buttons and buttons (also the `button` block) cannot sit in the top 96 DIPs (the translucent header band of the window). When the flow would put an input or an action there (a `welcome` list that opens with one), the whole flow moves down until the first of them starts at y 96.
7. **Right to left.** The column, the order of columns, the controls and the text mirror: every block is flush with the right edge, text and labels are right aligned (also English text inside a Hebrew installer), the check box and radio glyphs are at the right, the scroll bar is at the left. Vertical positions do not change.

The preview can write the rectangles it computed (`layout=<file>` of `PreviewEmbeddedUIW`, see `tests/Installo.Core.Tests/Build/EmbeddedUi/BlockLayoutPreviewTests.cs`): the blocks of the flow and the real child windows, in DIPs of the 640 x 480 client area. The tests check rule 1, 2, 4 (the 8 gap and the message line), 5, 6 and 7 for the welcome, ready, folder, finish, fail, cancel, maintenance and progress screens in English and Hebrew.

### Inputs on every screen but progress

A `field` block (input, checkbox, choice, path, password; not `action`) fits on `welcome`, `license`, `folder`, `ready`, `maint`, `finish`, `fail`, `cancel` and custom pages. Its id is a public property like any field id.

- `welcome`, `license`, `folder`, `ready` and custom pages: the values are set as properties when the user goes on, before the install sequence starts. Next is blocked while a visible field is not valid (required, number, port, path, e-mail, url, pattern). `action` blocks (test buttons) work here only.
- `maint`: the values are set as properties like the pages before it, and are passed to the execute sequence of Repair or Remove (so an install condition or a custom action can read them). Clicking Repair or Remove validates the fields first and stays on the screen when one is not valid.
- `finish`, `fail`, `cancel`: setup has already run, so the value is not passed to the install. It is live for the screen itself: `[PROPERTY]` in texts, links and button actions (`open`, `copy`, `run` arguments), conditions (`when`) of other blocks and of the footer buttons, and the `when` of `ui.launchAfterInstall`. A checkbox ticked here can therefore show or hide a link, change the text of a button or decide whether the program starts.
- `progress`: display only (text, heading, note, image, link, spacer, group, columns, and the parts `progressStatus` and `progressBar`). Setup is running there, nobody can type, and a value could not reach the sequence that is already executing. A `field` or `action` block on `progress` (and on `features`) is the error INS1068 with that explanation. The build never ignores a block silently.

### Launch after install

`ui.launchAfterInstall` is a path (the checkbox "Launch <product>", ticked) or an object:

```yaml
ui:
  launchAfterInstall:
    path: bin/Mill.exe        # installed file, relative to the install folder (required)
    checked: false            # not ticked by default (default true)
    text: Open Mill now       # own text, may be ${text:key} (default: Launch <product>)
    when: OPEN_NOW = "1"      # offered only when it holds; may use inputs of the finish screen
```

The checkbox is a built-in part (`launchApp`) of the `finish` screen: it appears where the list puts it, or last on the default layout. `checked`, `text` and `when` are written to `pages.json` as `"launch": { "checked": false, "text": "...", "when": "..." }` (version 2, only when one of them is set). The classic dialog honours `checked` (property `INSTALLO_LAUNCH_CHECKED`); its text and `when` are modern UI only.

## Buttons

`buttons:` on any standard screen (`ui.screens.<name>.buttons`) and any custom page (`pages[].buttons`) is an ordered list of the footer buttons. **The visual order is the list order**: the leading side first (the left in left to right, the right in right to left). Buttons are placed from the inline end edge, 8 DIPs apart, each 24 from the edge (standard buttons 104 wide; a custom button as wide as its text, at least 104, at most 224), except custom buttons with `side: start`, which are placed from the inline start edge in list order (after the copy button of `fail`). When `buttons` is absent, or an empty list (`buttons: []`, the same as absent), the default set is used (below), at the same places as the list would put it. **A standard button that is not listed keeps its default place**: it is shown before the first listed standard button that comes after it in the order back, next, cancel (after the last one when none does), so a list with only `next` still shows Back and Cancel around it. To remove a standard button write it with `hidden: true` (`next` cannot be hidden). Custom buttons are never moved by this rule, they stay where the list puts them. The modern UI and the classic dialogs follow the same rule. In the built-in subtitles the button names follow your `text` for the buttons (the words Next, Back, Cancel, Install and Finish in the standard sentences are replaced by the label you gave). A hidden item takes no room.

```yaml
ui:
  screens:
    ready:
      buttons:
        - { id: help, text: Help, action: { open: "https://example.com/help" }, side: start }
        - { button: back }
        - { button: next, text: Start now }
        - { button: cancel, hidden: true }
```

Items:

- **Standard:** `{ button: back | next | cancel, text?: "...", hidden?: true }`. `next` is the forward (primary) action; its default label depends on the screen: Next, Install, Repair, Remove, Finish. `text` replaces the default label (it may be `${text:key}`). `next` cannot be hidden (it is the only way forward): `hidden: true` on it is a parser error. `back` and `cancel` can be hidden. A standard button that the flow does not show on that screen (Back on the first page, Cancel on the finish pages, Next on `maint` and `progress`) stays hidden whatever the list says.
- **Custom:** `{ id: "help", text: "...", action: { open: "https://..." } | { run: "<command>", args?: "...", wait?: true } | { goto: "<page id>" } | { copy: "<text or property>" }, side?: start | end, style?: default | primary | link, when?: "<condition>" }`. `id` is required, lower case letters, digits, `_` and `-`, at most 32, unique in the list. `text` is required. `side` defaults to `end`, `style` to `default`.
  - `open`: https address, opened in the default browser (same rule as a `link` block).
  - `run`: starts the command (an installed program or a file of the package) with `args` (`[PROPERTY]` references are replaced); with `wait: true` the installer disables the footer and shows a spinner until the program ends. Not available in the classic UI. **Security:** `run` executes only when the user clicks the button, never automatically; the program starts directly (no shell, so `args` cannot chain commands) with the rights of the installer UI process, which is the user who started setup. It never asks for elevation (no `runas`). If the UI itself already runs elevated, the program inherits that token, so use `run` only for programs you ship or that are already on the machine. The editor preview never runs anything.
  - `goto`: jumps to the custom page with that `id`, or to the standard screen with that name (`welcome`, `license`, `folder`, `ready`); nothing happens when the target is hidden or not in the flow.
  - `copy`: puts the text (with `[PROPERTY]` replaced) on the clipboard.
  - `when`: MSI condition; the button is shown only when it holds.
- Rules (parser errors): a list item has exactly one of `button` or `id` and the text is at most 60 characters (INS1165); `button` is one of the three names, each at most once, and a custom `id` is valid and unique (INS1153 for a duplicate); `next` is not hidden (INS1167); `action` has exactly one of the four keys, no unknown key (INS1166), and `open` is https (INS1069); a `run` command is not empty and `args` is one line (INS1169); a `goto` target is a page id or one of `welcome`, `license`, `folder`, `features`, `ready` (INS1168). A missing `text` is INS1003 and a wrong `side` or `style` is INS1005. An empty list is the same as no list.
- Keyboard: Tab follows the visual order (start group, then end group), Enter presses the primary button of the screen, Esc cancels only when the Cancel button is visible. A custom button has the primary look with `style: primary` (no UAC shield; the shield stays on the forward button of the final page when elevation is needed) and a link look with `style: link`. Long texts end with an ellipsis; when the row is full the custom buttons shrink to 72 wide and then the last ones are left out (never a standard button). In right to left languages the whole row and the start/end sides mirror.

Default set (when `buttons` is absent), in list order: `back`, `next`, `cancel`, minus what the flow does not show: no `back` on `welcome`, `maint`, `progress` and the finish pages; no `next` on `maint` and `progress`; no `cancel` on `finish`, `fail`, `cancel` (and on `progress` when it cannot be cancelled). The buttons are always placed from the end edge, so the single button of a finish page sits at the end, not in the middle slot.

`pages.json` gets `"buttons": [ { "button": "next", "text": "...", "hidden": false }, { "id": "help", "text": "...", "action": { "open": "..." }, "side": "start", "style": "default", "when": "" } ]` on the page or on the screen entry; an absent key means the default set.

## Actions

`actions` on a screen (`ui.screens.<name>`) or on a custom page written with `blocks` is an ordered list of rules. A rule says: when this happens (and, optionally, when a condition holds), do one thing. Rules need the modern UI. They never run in the editor preview, and never in a silent or reduced-UI install.

```yaml
ui:
  screens:
    finish:
      blocks:
        - part: resultMessage
        - field: { id: OPEN_NOTES, type: checkbox, label: Open the release notes }
        - link: Need help?
          id: help
          url: https://example.com/help
      actions:
        - on: next                      # Finish
          when: OPEN_NOTES = "1"
          open: docs/ReleaseNotes.html  # a file installed under INSTALLDIR
        - on: click
          target: help
          copy: "[ProductName] [ProductVersion]"
```

### A rule

| Key | Meaning |
|---|---|
| `on` | `enter` (the screen is shown, also when coming back with Back), `next` (the user leaves forward: Next, Install or Finish, after the field checks passed), `change` (the field in `target` changed), `click` (the link in `target` was clicked). |
| `target` | `change`: the id of a field on this screen. `click`: the `id` of a link block on this screen. Not allowed with `enter` and `next`. |
| `when` | An MSI condition, read right before the rule runs, so an earlier `set` is seen. |
| one action | Exactly one of `open`, `run`, `goto`, `copy`, `set`, `message`. |

Actions: `open` (an https address, or on the finish screen the path of an installed file), `run` (+ `args`, `wait`; no shell, the user's rights, never elevated), `goto` (a page id or a standard screen before the install), `copy` (to the clipboard), `set` (+ `value`, writes a public property on the UI side), `message` (+ `title`, `kind: info|warning|error`, one OK button). `[PROPERTY]` references are replaced in `open`, `args`, `copy`, `value` and `message`.

### Order and semantics

- Rules of one trigger run in list order. A `goto` ends the rules of that trigger; on `next` it replaces the normal next screen.
- A `change` on an edit box fires when it loses focus or Enter is pressed (the value must differ from before). A `set` never fires a `change`.
- `set` writes an overlay that every later `when`, `[PROPERTY]` text and the install see. Precedence when a property is read: the field shown on the screen, then the `set` overlay, then a hidden field, then the properties the installer already has. The screen is laid out again after a `set`, so `when` on blocks reacts at once. The names are added to `SecureCustomProperties`.
- A `run` with `wait: true` keeps the screen busy until the program ends. On the finish screen the window closes after it.
- Rules are not run on the finish, fail and cancel screens in a silent or reduced-UI install, because no window stays open.
- A `fields` page keeps its old `actions` (test buttons). Use `blocks` to get rules.
- Not allowed: `actions` on `progress` and `features`; `on: next` on `maint`; `goto` on `finish`, `fail`, `cancel` and `maint`; `open` of an installed file off `finish`.

### Open a bundled file

`open: ${asset:Name}` (exactly one asset reference, see `assets`) opens a file that the installer carries, on any screen and any trigger, for a rule or a footer button. The file is stored inside the MSI (resource `doc0.html`, `doc1.pdf` and so on, a file used twice is stored once), copied by the installer UI to a temporary folder when the rule runs and opened with the default program for its type, as the signed-in user, not elevated.

```yaml
assets:
  UserGuide: docs/UserGuide.html
ui:
  screens:
    finish:
      blocks:
        - part: resultMessage
        - field: { id: SHOW_GUIDE, type: checkbox, label: Open the user guide, default: "1" }
      actions:
        - on: next
          when: SHOW_GUIDE = "1"
          open: ${asset:UserGuide}
```

- A single file only (a folder is INS3143). Over 5 MB is a warning (INS3144): the file is stored in every MSI and extracted for every install.
- Documents only: a program, script, installer or shortcut type (`.exe`, `.bat`, `.ps1`, `.msi`, `.lnk` and the rest of the list in docs/security.md) is an error (INS1213), and the installer UI refuses it again.
- Not for link blocks (`url`). Use a rule with `on: click`.
- A literal path such as `open: docs/ReleaseNotes.html` is still a file that the package installs (finish screen only, after a successful install). The build checks it against the installed files: a path that is not installed is an error with the closest installed file as a hint (INS3147). The same check applies to a relative `run`.

### Launch after install as an ordinary element

The "start the application" choice needs no special key. A checkbox field and a rule do it:

```yaml
ui:
  screens:
    finish:
      blocks:
        - part: resultMessage
        - field: { id: LAUNCH_APP, type: checkbox, label: Start Mill now, default: "1" }
      actions:
        - on: next
          when: LAUNCH_APP = "1"
          run: bin/Mill.exe
```

On the finish screen a relative `run` is a file of the install folder: the installer UI resolves it inside that folder (links cannot lead out of it), starts it as the signed-in user (not elevated, also when the installer is elevated) and does not wait unless `wait: true`. The build checks that the file is installed (INS3147). The rules of the finish screen do not run after a failed or cancelled install. `ui.launchAfterInstall` stays supported; using it together with a rule for the same file starts the application twice, which is a warning (INS3148).

### Block ids

Any block may carry an `id` (lower case letters, digits, `_` and `-`, at most 32 characters, unique on its screen). A `link` and a `button` are the blocks a `click` rule can name: it is the `target` of that rule. A `button` must have an `id` (INS1209).

Codes: INS1198 to INS1206 (parsing), INS3145 (the classic dialogs ignore rules). File opening rules are in [security](security.md#actions-that-open-or-run-things).

## Native parity work

Status: implemented in `src/Native/EmbeddedUi` (`Ui.cpp`, `PagesLogic.cpp`) and the builder. A `blocks` list equal to the default parts of a screen renders pixel for pixel like the default screen (checked with `PreviewEmbeddedUI` PNGs in en and he for all ten screens). What was needed:

1. `Ui.cpp` `DrawBlockScreen`: draw the built-in subtitle unless the screen's `description` is present and empty (today `SubFor` returns empty for any screen with blocks); draw the card only when `card` resolves to true (`license`, custom pages, or `card: true`); draw the `welcome` hero (logo, title, text, hint) as parts of the flow (the flow starts at y 48, no fixed 268) and the manufacturer line below it.
2. Origin per screen in `LayoutBlockView`, `DrawBlocks`, `DrawBlockPart`, `PlacePart` (today `kHostX`, `kHostY`, `kPadX`, `kBlockTop`, `kBlockW` are global): use the table in "A screen with blocks looks like the built-in screen".
3. `PartText(Summary)` and `DrawBlockPart`: draw `summary` as caption and value pairs with the default page's fonts (12 dim, 15 semi-bold, 15), the administrator note last; `PartHeight` from the sizes above (`ProgressStatus` 78, `ProgressBar` 44 with the percent text, `ResultMessage` 32 and only the restart note, `ErrorDetails` 280 with the red code and the details card, `FolderPicker` 72, `LicenseText` 236).
4. `PlacePart(LogLink)`: place the copy button in the footer at the inline start (as the default fail page does), not in the host.
5. `ShowPage` footer: place Back, Next and Cancel from the end edge instead of fixed slots (Next at 512 when there is no Cancel), then read `buttons` (standard and custom items, `side`, `style`, `when`, hidden) and run the actions. Classic UI: the standard buttons follow `text`, `hidden` and the order, up to two `goto` buttons are shown, the other custom buttons are omitted with the info INS3142.
6. Parser and schema: `card`, `buttons` on screens and pages, a `pageButton` definition (the Studio reports unknown keys until the schema has them), new parser codes for the button rules; builder writes the `pages.json` keys above.

| Screen | Required parts | Optional parts | Default layout | `hidden` | Fields and actions (`fields` = fields only) |
|---|---|---|---|---|---|
| `welcome` | none | `logo`, `title`, `subtitle`, `hint`, `upgradeNotice` | `logo`, `title`, `subtitle`, `hint`, `upgradeNotice` | yes | yes |
| `license` | `licenseText`, `licenseAccept` | none | `licenseText`, `licenseAccept` | no (shown only when a license is set) | yes |
| `folder` | `folderPicker` | `diskSpace` | `folderPicker` (the built-in folder screen draws no free-space line) | yes (the default folder is used) | yes |
| `features` | `featureList` | `diskSpace` | `featureList`, `diskSpace` | yes (all features are installed by their defaults) | no |
| `ready` | none | `summary` | `summary` | yes | yes |
| `progress` | `progressBar` | `progressStatus` | `progressStatus`, `progressBar` | no | neither (display only) |
| `finish` | none | `resultMessage`, `launchApp` | `resultMessage`, `launchApp` | no | fields |
| `maint` | `maintenanceOptions` | none | `maintenanceOptions` | no | fields |
| `fail` | none | `errorDetails`, `logLink` | `errorDetails`, `logLink` | no | fields |
| `cancel` | none | none | (title and description only) | no | fields |

Rules (checked by the parser):

- A `part` may appear only on its own screen, at most once (INS1065). `diskSpace` belongs to `folder` and to `features`.
- Every required part must be present, and must not have a `when` (INS1066).
- `hidden` only on `welcome`, `folder`, `features`, `ready` (INS1067).
- `action` blocks only on `welcome`, `license`, `folder`, `ready` and custom pages, `field` blocks also on `maint`, `finish`, `fail` and `cancel` but not on `progress` and `features` (INS1068). Their ids follow the same rules as page fields and are unique across all pages and screens (INS1053).
- `part` blocks are not allowed on custom pages (INS1065). The welcome hero parts `logo`, `title`, `subtitle` and `hint` are only on `welcome`.
- A custom page gives `fields` (and optional `actions`) or `blocks`, not both, and not neither (INS1063).
- `columns` inside `columns` is not allowed (INS1064). Nesting depth (group in group and so on) is at most 4 (INS1064).
- `image` must point to an existing `.png`, `.ico` (largest frame), `.jpg`, `.jpeg` or `.bmp` file (INS1069). Other types than `.png` are converted to PNG at build time.

Free codes reserved for this feature: parser INS1063 to INS1069, builder INS3070 to INS3079.

## Flows: a different path for a new install and an upgrade

`flow: both | install | upgrade` (default `both`) on a screen (`ui.screens.<name>`) or on a custom page limits it to one kind of setup. An upgrade is a setup that found an older version of the product (the same test the upgrade notice and the previous folder use). Allowed on `welcome`, `license`, `folder`, `features`, `ready` and custom pages; an error on `progress`, `finish`, `fail`, `cancel` and `maint` (INS1214).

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

- A screen whose flow does not match is skipped in both directions (Next and Back). When nothing is left to ask, Next goes straight to the progress screen.
- The property `INSTALLO_OLDER_FOUND` is not empty during an upgrade and empty in a new install, in every `when` of the modern UI (`when: INSTALLO_OLDER_FOUND` or `when: NOT INSTALLO_OLDER_FOUND`). `flow` is the short form for a whole page or screen. A repair or modify is not an upgrade.
- A skipped page never blocks Next: its required fields are not checked.
- The values of the fields of an `install` page are remembered for the upgrade: the build writes them under `HKLM` (per-machine) or `HKCU` (per-user) `Software\<Manufacturer>\<Product>\Settings`, one value per field id, and the installer UI reads them back before the first screen of an upgrade. A value given on the command line wins. Passwords are never remembered (INS3153). A silent upgrade (`/qn`) has no UI, so it does not restore the values: pass them as properties, or the fields use their defaults. The values stay in the registry after an uninstall like any other value that the installer does not own; remove the key with a `registry` entry that is removed on uninstall if that matters.
- The classic dialogs (the fallback) ignore the `flow` of standard screens (one Info, INS3149). Custom pages keep it there as a condition on `INSTALLO_OLDER_FOUND`, joined to their own `when`; the classic wizard does not restore remembered values.

## Try the installer

`installo try <installo.yaml> [--mode install|upgrade] [--language xx] [--theme light|dark]` opens the real installer window with your pages, navigation, validation and rules, and waits until you close it. The same is available to editors as the LSP request `installo/tryUi` with `{ mode, language, theme }` (and the document as `uri`, `path` or `text`); it answers `{ started: true }` when the window is on screen, or `{ started: false, error }`.

Nothing is installed and nothing on the machine changes:

- The progress screen is simulated (about two seconds), then the finish screen shows.
- Rules run for real: `open` of an https address opens the browser, `copy`, `set`, `goto`, `message` and show/hide work. A bundled file (`${asset:...}`) and an installed file are opened from their source files on the build machine. A `run` and the launch checkbox start nothing: a notice "Trial: would start ..." shows what the installer would have started.
- `--mode upgrade` plays an upgrade: the upgrade notice, `flow: upgrade` screens and `INSTALLO_OLDER_FOUND` set. Remembered values are not restored (nothing was installed before).
- The window title ends with "(trial)" in the chosen language. One trial window exists at a time: a new trial closes the previous one.
- Test buttons (`test-http`, `test-sql`, `test-path`, `test-port`) on `fields` pages do their read-only check for real.
- It needs the preview build of the embedded UI (`src\Native\EmbeddedUi\build-native.ps1`, the `Preview` configuration), like the editor preview.

## The `features` screen (optional features the end user can choose)

The `features` screen sits between `folder` and `ready` in the install flow. It exists only when the project has at least one feature that is neither `required` nor `hidden` (see `features` in `yaml-reference.md`); a project without such a feature sees no change. It is the modern UI's replacement of the classic feature tree dialog.

```yaml
ui:
  screens:
    features:
      title: Choose what to install
      description: The files you do not need can be left out.
      blocks:
        - text: Components that are checked and grayed out are always installed.
        - part: featureList
        - part: diskSpace
```

| Part | Meaning |
|---|---|
| `featureList` (required) | A checkbox tree with the title and the description of each visible feature, nested as in the YAML. Required features are checked and disabled. A feature inside another follows its parent: unchecking a parent unchecks the features inside it, checking a child checks its parents. A hidden feature is never shown and follows its parent. Keyboard: Up and Down move, Space toggles, Home and End jump. |
| `diskSpace` | The space the selected features need (from the file sizes) and the free space of the folder drive. Without file sizes only the free space is shown. |

How the choice is applied: when the user goes on, the modern UI sets the standard `ADDLOCAL` property to the checked features and `REMOVE` to the unchecked ones (before the install sequence starts, like the folder choice sets `INSTALLDIR`). When `ADDLOCAL` or `REMOVE` is already set (a command line with the full UI), the screen starts with that selection. Maintenance mode (Repair or Remove) has no feature change UI for now. Classic UI: a dialog with a `SelectionTree` control (the standard `CustomizeDlg`).

`pages.json` (version 2) gets a `features` array when the screen is needed, parents before their children:

```json
"features": [
  { "id": "App", "title": "Application", "default": true, "required": true, "size": 5242880 },
  { "id": "Tools", "title": "Command line tools", "description": "Adds the acme command to the PATH.", "default": true, "size": 120000 },
  { "id": "Completion", "parent": "Tools", "title": "Shell completion", "default": false },
  { "id": "Telemetry", "title": "Telemetry", "default": true, "hidden": true }
]
```

`size` is the installed size in bytes of the feature's own files. The preview (`page=features`) draws the project's features, or three sample features when the project has none to choose.

Codes: parser INS1096 (nesting too deep) and INS1097 (required child made its parent required), builder INS3090 (screen set but not needed).

## Classic UI fallback (MSI Dialog tables)

The classic dialogs are a fallback (`/qr`, or when the embedded UI cannot load). They follow the blocks as far as the Dialog table allows:

- Custom pages with `blocks`: `text` becomes a Text control (`heading` bold through a text style, `note` plain), `field` and `action` as today (actions stay modern only, INS3053), `group` becomes its heading as a bold Text followed by its blocks, `columns` are stacked, `link` becomes a Text with the address, `image` and `spacer` are skipped, a `callout` and a `list` become plain text ("Title: text", one "- item" or "1. item" line each), a `button` and a `divider` are left out, a `multiline` field is a one line edit box, and `appearance` is ignored. The build says so once with the info INS3146. If the page no longer fits, it is split automatically into consecutive classic dialogs (titles with " (2)", " (3)", the same `when`, breaks only between blocks and fields, a heading stays with what follows it; required fields disable Next per part) and the build reports the info diagnostic INS3071 ("split into N classic dialogs"). Only when a single field or text alone is taller than the dialog is it INS3051. Pages of plain `fields` are never split: INS3051 as before.
- Standard screens: `title`, `description` and `hidden` are applied. A screen with `blocks` gives one info diagnostic INS3070 per build ("the layout of the standard screens is used only by the modern UI"). `card` is ignored.
- Footer `buttons`: the standard buttons (Back, Next, Cancel) take `text`, `hidden` and the list order; custom `goto` buttons to a classic dialog are shown (at most two, left of the standard buttons, `when` as a show condition); other custom buttons are omitted and the build gives one info INS3142 per page or screen.

## pages.json version 2

The builder writes `"version": 2` only when a page has `blocks` or `ui.screens` is set; otherwise it writes version 1 exactly as before (so older UI DLLs keep working with old projects). The native reader accepts both.

```json
{
  "version": 2,
  "pages": [
    { "id": "database", "title": "...", "description": "...", "when": "",
      "blocks": [
        { "kind": "text", "text": "...", "style": "body", "when": "" },
        { "kind": "field", "field": { "id": "DB_SERVER", "label": "Server", "type": "text", "default": "localhost", "required": true } },
        { "kind": "image", "image": "img0", "height": 120, "align": "center" },
        { "kind": "link", "text": "Help", "url": "https://example.com" },
        { "kind": "action", "action": { "label": "Test", "run": "test-sql", "arguments": "..." } },
        { "kind": "group", "text": "Sign in", "blocks": [ ] },
        { "kind": "columns", "columns": [ [ ], [ ] ] },
        { "kind": "spacer", "size": "medium" }
      ] },
    { "id": "simple", "title": "...", "fields": [ ], "actions": [ ] }
  ],
  "screens": {
    "welcome": { "title": "...", "description": "...", "hidden": false,
                 "blocks": [ { "kind": "part", "part": "upgradeNotice" } ] }
  }
}
```

- Every block has `kind`. Text-like content is always in `text` (text, link label, group heading). Absent keys mean empty or false.
- A version 2 page has either `fields`/`actions` (old shape) or `blocks`.
- `screens` holds only the screens the YAML edits. A screen without `blocks` in the JSON uses its default layout.
- `launch`: `{ "checked": false, "text": "...", "when": "..." }` from the object form of `ui.launchAfterInstall`, written only when one of the three differs from the default (the path itself is the property `INSTALLO_LAUNCH_PATH`). Absent keys mean ticked, built-in text, no condition.
- Images: the builder adds each distinct PNG to the MsiEmbeddedUI table as a resource named `img0`, `img1`, ... and writes that name in `image`. The native UI loads it with the same resource loader as the logo.
- Text keeps `[ProductName]`, `[ProductVersion]` and `[PROPERTY]` unexpanded; the UI expands them (same as action arguments).
- The editor preview (`installo/preview`, EmbeddedUiPreviewData) uses this same JSON, so whatever the native UI draws is what the Studio shows.

## pages.json version 3

The builder writes `"version": 3` when any page or screen has `buttons` or `card`; otherwise it writes 1 or 2 exactly as before. The native reader accepts 1, 2 and 3; `buttons` and `card` are read only from a version 3 file.

```json
{ "version": 3,
  "pages": [ { "id": "db", "title": "...", "card": false, "fields": [ ],
               "buttons": [ { "button": "next", "text": "Continue" },
                            { "id": "help", "text": "Help", "side": "start", "style": "link", "action": { "open": "https://example.com/help" } },
                            { "id": "tool", "text": "Run", "action": { "run": "tool.exe", "args": "--quiet", "wait": true }, "when": "A = \"x\"" } ] } ],
  "screens": { "finish": { "card": true, "buttons": [ { "button": "next", "text": "Close" } ] } } }
```

Defaults are not written (`side` only when `start`, `style` only when not `default`, `hidden` only on standard items when true). A custom action is one of `open`, `run` (with `args`, `wait`), `goto`, `copy`.

## pages.json version 4

The builder writes `"version": 4` only when a page or screen has `actions` rules, a block has an `id`, a block is a `button`, `divider`, `callout` or `list`, a field is `multiline`, or a block has an `appearance`; otherwise the output is byte for byte what version 1 to 3 wrote. The native reader accepts 1 to 4; `rules`, block `id` and the version 4 blocks are read only from a version 4 file. The key is `rules` (not `actions`) so it never collides with the old `actions` array of test buttons.

```json
{ "version": 4,
  "pages": [ { "id": "p", "title": "T",
               "rules": [ { "on": "enter", "when": "A = \"1\"", "message": "Hi", "title": "Note", "kind": "warning" },
                          { "on": "change", "target": "A", "set": "B", "value": "yes" },
                          { "on": "click", "target": "help", "run": "tool.exe", "args": "--quiet", "wait": true },
                          { "on": "next", "goto": "other" } ],
               "blocks": [ { "kind": "link", "id": "help", "text": "Help", "url": "https://example.com" } ] } ],
  "screens": { "finish": { "rules": [ { "on": "next", "open": "docs/ReleaseNotes.html" } ] } } }
```

The version 4 blocks and the appearance:

```json
{ "kind": "button", "id": "notes", "text": "Release notes", "style": "primary" }
{ "kind": "divider" }
{ "kind": "callout", "title": "Before you start", "text": "Close Mill.", "tone": "warning" }
{ "kind": "list", "items": ["One", "Two"], "marker": "check" }
{ "kind": "field", "field": { "id": "NOTES", "label": "Notes", "type": "multiline", "rows": 4 } }
{ "kind": "text", "text": "Hi", "appearance": { "size": 20, "weight": "bold", "color": "#C42B1C", "align": "center" } }
```

`style` of a button is written only when not `default`, `tone` of a callout only when not `info`, `marker` only when not `bullet`; `rows` of a multiline field is always written. `appearance` is a sibling key of `kind` on every block (also on a `field` block: next to `field`, not inside it) and holds only the keys that were written, with the values as in the YAML (`size` in points). The native reader rejects the whole file for an appearance value outside its range or of the wrong type, a button without an `id`, a list without items, or a multiline field with `rows` outside 2 to 8.

Also in version 4: `"flow": "install" | "upgrade"` on a page or a screen (absent for both; the file is version 4 when one is set), `"bundle": "doc0.html"` next to `"open": "UserGuide.html"` in a rule or footer button (the resource that carries the file; the open value is the display name only), and a top-level `"remember": { "key": "Software\\Contoso\\Mill\\Settings", "fields": ["TOOLKIT_PATH"] }` naming the registry key and the fields whose values an upgrade restores. A file with an invalid `flow` value, or a `bundle` that is not `doc` + digits + a document extension, is rejected as a whole.

A rule has `on`, optional `target` and `when`, and exactly one of `open`, `run` (+ `args`, `wait`), `goto`, `copy`, `set` (+ `value`), `message` (+ `title`, `kind`). Defaults are not written. A file with an invalid rule (bad trigger, missing target, not exactly one action, a bad `open`, more than 64 rules) is rejected as a whole, like any other invalid `pages.json`.

## Right to left (Hebrew, Arabic)

Everything mirrors: text alignment and reading order, field labels, edit boxes (right aligned), checkbox and radio glyphs (right), combo arrow (left), the Browse and Show buttons, group headings, the column order, image `align` start/end, action result icons, status icons, the progress bar fill direction, the scroll bar (left) and the footer order. Drive paths, UNC paths, URLs, version numbers and amounts inside right to left text are wrapped in left to right embedding marks, so `C:\Program Files\App\` keeps its trailing backslash and `54 MB` is not reversed.

## Studio editor

- Simple mode: the screen list, edit title and texts inline, add a field from a short palette (text, checkbox, choice, password), drag to reorder.
- Advanced mode: the full palette (every block kind and every part), `when` conditions, columns and groups, hide standard screens.
- Drag and drop works with the mouse (HTML5 drag events) and with the keyboard (move up and down buttons and Alt+Arrow keys). Required parts show a lock and have no delete button.
- The preview is the real UI rendering when the language server is running; otherwise a drawn mock of the blocks.
