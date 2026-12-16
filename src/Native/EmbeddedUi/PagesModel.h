// Installo Embedded UI: custom wizard pages. Data model, the pages.json reader, the condition evaluator and the field
// validators. No window code here (see Ui.cpp) and no MSI calls (see Exports.cpp), so everything in PagesLogic.cpp can be
// tested on its own (selftest\PagesLogicTest.cpp).
//
// pages.json (UTF-8, written by the Installo builder, MsiEmbeddedUI resource "pages.json"):
//   { "version": 1,
//     "pages": [ { "id": "database", "title": "...", "description": "...", "when": "&Server=3",
//                  "fields": [ { "id": "DB_SERVER", "label": "Server", "type": "text", "default": "localhost",
//                                "required": true, "when": "DB_AUTH = \"SQL\"", "options": ["Windows", "SQL"],
//                                "pattern": "^[a-z]+$", "min": 1, "max": 9, "hint": "..." } ],
//                  "actions": [ { "label": "Test connection", "run": "test-sql", "arguments": "Server=[DB_SERVER],[DB_PORT]" } ] } ] }
// type is one of text, password, number, port, path, choice, checkbox, url, email. Absent keys are empty/false.
// Password fields never carry a default. The page and field "when" conditions use the MSI condition syntax.
//
// Version 2 (docs/ui-blocks.md) adds blocks to a page (instead of fields/actions) and "screens" for the standard screens:
//   { "version": 2,
//     "pages": [ { "id": "database", "title": "...", "description": "...", "when": "",
//                  "blocks": [ { "kind": "text", "text": "...", "style": "body|heading|note", "when": "" },
//                              { "kind": "field", "field": { ...same keys as a field above... } },
//                              { "kind": "image", "image": "img0", "height": 120, "align": "start|center|end" },
//                              { "kind": "link", "text": "Help", "url": "https://example.com" },
//                              { "kind": "action", "action": { ...same keys as an action above... } },
//                              { "kind": "group", "text": "Heading", "blocks": [ ... ] },
//                              { "kind": "columns", "columns": [ [ ... ], [ ... ] ] },
//                              { "kind": "spacer", "size": "small|medium|large" },
//                              { "kind": "part", "part": "licenseText" } ] },
//                { "id": "simple", "title": "...", "fields": [ ... ] } ],
//     "screens": { "welcome": { "title": "...", "description": "...", "hidden": false, "blocks": [ ... ] } } }
// Version 3 adds footer buttons to a page or a screen (docs/ui-blocks.md, "Buttons"):
//     "buttons": [ { "button": "back|next|cancel", "text": "...", "hidden": true },
//                  { "id": "help", "text": "Help", "action": { "open": "https://..." } | { "run": "cmd", "args": "...", "wait": true }
//                    | { "goto": "pageId|welcome|license|folder|features|ready" } | { "copy": "text with [PROPERTY]" },
//                    "side": "start|end (default end)", "style": "default|primary|link", "when": "" } ]
// A version 3 file is read like version 2 plus the buttons. Without "buttons" the default footer is used.
// Every block may carry "when". Screen names: welcome, license, folder, features, ready, progress, finish, maint, fail, cancel.
// A page has "fields" or "blocks", never both. Version 1 files (no blocks, no screens) are read exactly as before.
// Version 2 also carries the selectable features for the "features" screen (parents before their children):
//     "features": [ { "id": "Tools", "parent": "", "title": "...", "description": "...", "default": true, "required": false,
//                     "hidden": false, "size": 120000 } ]
#pragma once

#include <array>
#include <functional>
#include <map>
#include <set>
#include <string>
#include <vector>

namespace eui
{
namespace pages
{

enum class FieldType { Text, Password, Number, Port, Path, Choice, Checkbox, Url, Email };

struct Field
{
    std::wstring id;
    std::wstring label;
    FieldType type = FieldType::Text;
    std::wstring def;
    bool required = false;
    std::wstring when;
    std::vector<std::wstring> options;
    std::wstring pattern;
    bool hasMin = false;
    bool hasMax = false;
    long long min = 0;
    long long max = 0;
    std::wstring hint;
};

struct Action
{
    std::wstring label;
    std::wstring run;       // test-sql, test-port, test-http, test-path
    std::wstring arguments; // template with [PROPERTY] references
    bool trustServerCertificate = false; // test-sql only: accept an untrusted server certificate (pages.json "trustServerCertificate": true)
};

// ---- blocks (pages.json version 2) ----

enum class BlockKind { Text, Field, Image, Link, Action, Group, Columns, Spacer, Part };
enum class TextStyle { Body, Heading, Note };
enum class Align { Start, Center, End };
enum class SpacerSize { Small, Medium, Large };

/// Built-in pieces of the standard screens that a block layout can place.
enum class PartKind
{
    UpgradeNotice, LicenseText, LicenseAccept, FolderPicker, DiskSpace, Summary, ProgressBar, ProgressStatus, ResultMessage,
    LaunchApp, MaintenanceOptions, ErrorDetails, LogLink, FeatureList,
    // the hero of the welcome screen: logo, title, subtitle (the description) and the hint line under it
    Logo, Title, Subtitle, Hint,
};

/// The standard screens. Finish, Fail and Cancel are the three results of the last page.
/// Features comes last so that the numbering of the other screens is unchanged; its place in the flow is between Folder and Ready.
enum class ScreenId { Welcome, License, Folder, Ready, Progress, Finish, Maint, Fail, Cancel, Features };
constexpr size_t kScreenCount = 10;

/// One block. Which members are used depends on kind: text (text, style), field (field), image (image, height, align),
/// link (text, url), action (action), group (text, blocks), columns (columns), spacer (size), part (part).
struct Block
{
    BlockKind kind = BlockKind::Text;
    std::wstring when;
    std::wstring text;                 // text, link label, group heading
    TextStyle style = TextStyle::Body;
    std::wstring url;
    std::wstring image;                // resource name (img0, img1, ...)
    int height = 0;                    // image height in DIPs, 0 = natural size capped at kDefaultImageHeight
    Align align = Align::Start;
    SpacerSize size = SpacerSize::Small;
    PartKind part = PartKind::UpgradeNotice;
    Field field;
    Action action;
    std::vector<Block> blocks;                  // group
    std::vector<std::vector<Block>> columns;    // columns (2 or 3)
};

// ---- footer buttons (pages.json version 3) ----

enum class ButtonRole { Back, Next, Cancel };
enum class ButtonAction { None, Open, Run, Goto, Copy };
enum class ButtonStyle { Default, Primary, Link };

/// One item of "buttons": a standard button (standard is true: role, optional text, hidden) or a custom button (id, text, action).
struct FooterButton
{
    bool standard = false;
    ButtonRole role = ButtonRole::Next;
    std::wstring id;
    std::wstring text;                 // empty: the built-in label of a standard button
    bool hidden = false;
    ButtonAction action = ButtonAction::None;
    std::wstring value;                // address, command, target or text
    std::wstring args;                 // run
    bool wait = false;                 // run
    bool startSide = false;            // custom: placed from the inline start edge (default: with the standard buttons, at the end)
    ButtonStyle style = ButtonStyle::Default;
    std::wstring when;
};

/// What the YAML changes on a standard screen.
struct ScreenDef
{
    bool present = false;
    bool hasTitle = false;
    bool hasDescription = false;
    std::wstring title;
    std::wstring description;
    bool hidden = false;
    std::vector<Block> blocks;         // empty: the built-in layout is used
    std::vector<FooterButton> buttons; // empty: the default footer
    int card = -1;                     // -1: the default of the screen, 0: no card, 1: card
};

struct PageDef
{
    std::wstring id;
    std::wstring title;
    std::wstring description;
    std::wstring when;
    std::vector<Field> fields;
    std::vector<Action> actions;
    std::vector<Block> blocks;         // version 2: used instead of fields and actions
    std::vector<FooterButton> buttons; // version 3: empty means the default footer
    int card = -1;                     // -1 or 1: the content sits on the card, 0: no card
    bool UsesBlocks() const { return !blocks.empty(); }
};

/// One selectable feature of the "features" screen (pages.json "features").
struct Feature
{
    std::wstring id;
    std::wstring parent;               // id of the feature it is nested in, empty for a top level feature
    std::wstring title;
    std::wstring description;
    bool isDefault = true;             // installed by default
    bool required = false;             // cannot be unchecked
    bool hidden = false;               // never shown, follows its parent
    long long size = 0;                // installed bytes of the feature's own files, 0 when unknown
};

/// ui.launchAfterInstall details (pages.json "launch"): whether the checkbox starts ticked, its own text and the condition that shows it.
struct LaunchDef
{
    bool present = false;
    bool checked = true;
    std::wstring text;                 // empty: the built-in "Launch <product>"
    std::wstring when;                 // empty: always offered after a successful install
};

/// The pages plus what the condition evaluator needs that is not a field: a snapshot of other properties and the
/// results of feature/component conditions (for example "&Server=3"), both taken once while the installer handle is valid.
struct Model
{
    std::vector<PageDef> pages;
    std::array<ScreenDef, kScreenCount> screens;
    std::map<std::wstring, std::wstring> props;
    std::map<std::wstring, bool> atoms;
    std::vector<Feature> features;     // selectable features, empty when the package has nothing to choose
    LaunchDef launch;
    bool Empty() const
    {
        if (!pages.empty() || !features.empty() || launch.present)
        {
            return false;
        }

        for (const ScreenDef& s : screens)
        {
            if (s.present)
            {
                return false;
            }
        }

        return true;
    }

    /// The edit of a standard screen, or nullptr when the YAML does not touch it.
    const ScreenDef* Screen(ScreenId id) const
    {
        const ScreenDef& s = screens[static_cast<size_t>(id)];
        return s.present ? &s : nullptr;
    }
};

/// Parses pages.json. Returns false (and leaves the model empty) for malformed or unsupported input.
/// Looks up a project text (the Text.<key> line of the strings resource) for a ${text:key} reference; false when the key is unknown.
using TextLookup = bool (*)(const std::wstring& key, std::wstring& value);

/// With a lookup, every ${text:key} reference in the JSON is replaced by the text of the chosen language (an unknown key shows the key name).
bool ParseModel(const std::string& utf8, Model& out, TextLookup lookup = nullptr);

constexpr int kDefaultImageHeight = 120;   // natural image height cap in DIPs when the block gives no height
constexpr int kMaxBlockDepth = 6;          // nesting of groups and columns accepted by the reader

/// Name of a screen in pages.json ("welcome", ... "cancel").
const wchar_t* ScreenName(ScreenId id);

/// True when the part belongs on that screen (a part is only meaningful on its own screen).
bool PartBelongsTo(PartKind part, ScreenId screen);

/// True when the screen's blocks can replace its built-in layout: there are blocks, every part belongs on the screen, and every
/// required part (licenseText and licenseAccept, folderPicker, progressBar, maintenanceOptions) is present without a "when".
/// When this is false the UI keeps the built-in layout (it never breaks the install because of a bad layout).
bool ScreenLayoutUsable(ScreenId id, const ScreenDef& screen);

/// True when the list (groups and columns included) places any of the welcome hero parts (logo, title, subtitle, hint). A welcome list
/// that places none of them starts with the whole hero.
bool HasHeroPart(const std::vector<Block>& blocks);

/// Every field in the model (pages written with fields, with blocks, and the screens), in document order.
std::vector<const Field*> AllFields(const Model& model);

/// Property names, feature atoms and [PROPERTY] references used by the whole model (conditions and texts).
void CollectModelReferences(const Model& model, std::set<std::wstring>& identifiers, std::set<std::wstring>& atoms);

/// The blocks that are shown (their own "when" and every ancestor's "when" hold), as a flat list in visit order: a group is
/// followed by its blocks, columns are followed by the blocks of each column, left to right.
std::vector<const Block*> VisibleBlocks(const std::vector<Block>& blocks, const std::function<bool(const Block&)>& visible);

// ---- feature tree (the "features" screen; pure state, tested in selftest) ----

/// State of the checkbox tree of the features screen. Features are in parent-first order, as in pages.json.
class FeatureTree
{
public:
    enum class Check { Off, On, Mixed };

    struct Node
    {
        Feature def;
        int parent = -1;               // index of the parent node, -1 for a top level feature
        int depth = 0;
        bool checked = false;
    };

    /// Builds the tree and the starting selection: the defaults and the required features, then addLocal (comma or semicolon
    /// separated feature ids, or ALL) checks features and remove unchecks them. Both may be empty.
    void Init(const std::vector<Feature>& features, const std::wstring& addLocal, const std::wstring& remove);

    const std::vector<Node>& Nodes() const { return nodes_; }

    /// Indexes of the nodes the list shows (not hidden), in display order. A hidden feature hides what is inside it.
    std::vector<size_t> Rows() const;

    /// Checked, unchecked, or checked with an unchecked visible feature inside it.
    Check StateOf(size_t index) const;

    /// False for a required feature and for a feature that has a required feature inside it.
    bool CanToggle(size_t index) const;

    /// What a click does. Off becomes On (with its parents, and the features inside it that are on by default), Mixed becomes On
    /// (with everything inside it) and On becomes Off (with everything inside it). Returns false when nothing changed.
    bool Toggle(size_t index);

    /// Ids of the checked features (hidden and required included), comma separated, for the ADDLOCAL property.
    std::wstring AddLocal() const;

    /// Ids of the unchecked features, comma separated, for the REMOVE property. Empty when everything is checked.
    std::wstring Remove() const;

    /// Installed bytes of the checked features (the sum of their own sizes).
    long long SelectedSize() const;

private:
    void Follow();                     // hidden features take the state of their parent
    void SetSubtree(size_t index, bool checked, bool defaultsOnly);
    bool HasRequiredInside(size_t index) const;
    std::vector<Node> nodes_;
};

/// Formats a byte count like the installer shows it ("512 KB", "12 MB", "1.5 GB"). Zero gives "0 KB".
std::wstring FormatSize(long long bytes);

// ---- footer layout (pure: no window code, tested in selftest) ----

constexpr float kFooterBtnW = 104.0f;      // standard button width
constexpr float kFooterBtnH = 32.0f;
constexpr float kFooterGap = 8.0f;
constexpr float kFooterMargin = 24.0f;
constexpr float kFooterMaxBtnW = 224.0f;   // widest a button grows for a long text, then the text gets an ellipsis
constexpr float kFooterMinBtnW = 72.0f;    // narrowest a custom button shrinks to when the footer is full
constexpr size_t kMaxFooterButtons = 8;    // custom buttons read per page or screen

/// The buttons of a footer in visual order (leading side first): the YAML list, then every standard button the list leaves out,
/// each placed before the first listed standard button that follows it in the default order Back, Next, Cancel (or after the last).
/// Only roles in "available" are kept (a screen without a Back button never gets one). An empty list gives the default order.
std::vector<FooterButton> EffectiveButtons(const std::vector<FooterButton>& list, const std::vector<ButtonRole>& available);

/// One place of the footer row. The caller fills key, end, want and minWidth; LayoutFooterRow fills x, w and shown.
struct FooterItem
{
    int key = 0;
    bool end = true;                   // the end group (the standard buttons) or the start group (left in LTR, the window mirrors)
    bool custom = false;               // a custom button can shrink and can be left out
    float want = kFooterBtnW;
    float minWidth = kFooterBtnW;
    float x = 0, w = 0;
    bool shown = true;
};

/// Places the items (given in visual order) in a row of totalWidth DIPs: the start group from the left margin, the end group
/// ending at the right margin. When they do not fit together the custom buttons shrink to their minimum width, then custom buttons
/// from the end of the list are left out (shown = false) until the row fits. Standard buttons are never left out.
void LayoutFooterRow(std::vector<FooterItem>& items, float totalWidth);

// ---- block layout (pure: no window code, tested in selftest) ----

constexpr float kBlockGap = 8.0f;          // vertical gap between two blocks
constexpr float kColumnGap = 16.0f;
constexpr float kGroupPad = 12.0f;
constexpr float kGroupHeadingH = 24.0f;    // height of the heading line of a group (when it has a heading)

/// Height of a spacer in DIPs at 100% scale.
float SpacerHeight(SpacerSize size);

/// A block with its place. x and y are relative to the top left of the content area, in DIPs (left to right; the window
/// mirrors them for right to left). A group is placed first (its frame), then the blocks inside it.
struct Placed
{
    const Block* block = nullptr;
    float x = 0, y = 0, w = 0, h = 0;
    int depth = 0;
};

struct LayoutHooks
{
    /// Evaluates the "when" of a block (and a field's own "when"). A hidden block takes no space.
    std::function<bool(const Block&)> visible;
    /// Height of a leaf block (text, field, image, link, action, part) when it is width DIPs wide. 0 or less: not shown.
    std::function<float(const Block&, float width)> height;
};

/// Lays blocks out top to bottom inside width DIPs. Spacers take their size and are not returned. Columns are equal width.
/// totalHeight receives the height of the whole content.
std::vector<Placed> LayoutBlocks(const std::vector<Block>& blocks, float width, const LayoutHooks& hooks, float& totalHeight);

// ---- conditions ----

struct CondEnv
{
    std::function<std::wstring(const std::wstring&)> prop; // value of a property, empty when unset
    const std::map<std::wstring, bool>* atoms = nullptr;   // results of feature conditions, key like "&Server=3"
};

/// Evaluates a subset of the MSI condition syntax: PROP, NOT, AND, OR, = <> < > <= >=, string ("x") and integer literals,
/// parentheses, and feature atoms (&F=3, !F=3, $C=3, ?C=3) that are looked up in env.atoms. An empty condition is true.
/// A condition that cannot be parsed is true (a typo must not hide a page); ok (optional) reports false in that case.
bool EvalCondition(const std::wstring& condition, const CondEnv& env, bool* ok = nullptr);

/// Property names and feature atoms used by a condition.
void CollectCondition(const std::wstring& condition, std::set<std::wstring>& identifiers, std::set<std::wstring>& atoms);

// ---- validation ----

/// Longest value and longest pattern that are matched with std::wregex (it recurses; long input can overflow the stack).
constexpr size_t kMaxPatternInput = 1024;
constexpr size_t kMaxPatternLength = 512;

enum class Problem
{
    None, Required, Pattern, NotNumber, NumberRange, Port, Email, Url,
};

/// Checks a value against the field (required, number, port, e-mail, url, pattern). Path fields are checked by the window code.
/// An empty value is only a problem for a required field. A checkbox is "empty" unless its value is "1".
Problem Validate(const Field& field, const std::wstring& value);

/// True when the text is a whole number; value receives it.
bool ParseInteger(const std::wstring& text, long long& value);

// ---- checks run by the test buttons (PageChecks.cpp) ----

enum class CheckCode
{
    Ok, BadArguments, NotFound, NotWritable, Refused, Timeout, HttpStatus, NoDriver, LoginFailed, Failed, InsecureDriver,
};

struct CheckResult
{
    bool ok = false;
    CheckCode code = CheckCode::Failed;
    std::wstring detail; // technical text from the system or driver (never contains the password)
    int status = 0;      // HTTP status for test-http
};

struct NamedValue
{
    std::wstring name;
    std::wstring value;
};

/// Splits an arguments template at ';' into Key=Value pairs (before property expansion, so that a value containing ';' or '='
/// cannot change the structure). A part without '=' becomes a pair with an empty name.
std::vector<NamedValue> SplitArguments(const std::wstring& argumentTemplate);

/// Replaces [NAME] with getValue(NAME); "[\[]" and "[\]]" give literal brackets.
std::wstring ExpandReferences(const std::wstring& text, const std::function<std::wstring(const std::wstring&)>& getValue);

// Right to left text: wraps the left to right parts (every run of Latin letters and digits with the spaces and punctuation between them: product names such as
// "3-Axis Mill Controller", drive paths, UNC paths, URLs, version numbers, amounts) in U+202A ... U+202C (DirectWrite does not honour the newer isolates) so a path or address keeps its own order and its trailing "\\" or "/" stays with it.
std::wstring IsolateLtr(const std::wstring& text);
/// True when the text has a Hebrew, Arabic or other right to left letter.
bool HasRtl(const std::wstring& text);
/// True when the text has a left to right letter or digit (Latin, Greek, Cyrillic, ASCII digits).
bool HasLtr(const std::wstring& text);

/// Runs test-sql, test-port, test-http or test-path with already expanded values. Blocks (at most a few seconds); call from a worker thread.
/// test-sql validates the server certificate unless trustServerCertificate (the page author's explicit opt in) is set; with a password it never
/// uses a driver that cannot encrypt (CheckCode::InsecureDriver). test-path and test-http reach whatever the user typed, a UNC path or a remote
/// host included (Windows may send NTLM credentials to it): they are checks of what the user entered, see docs/security.md.
CheckResult RunCheck(const std::wstring& run, const std::vector<NamedValue>& args, bool trustServerCertificate = false);

} // namespace pages
} // namespace eui
