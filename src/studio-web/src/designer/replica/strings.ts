// Strings of the native installer window, copied from src/Native/EmbeddedUi/Strings.cpp (kTable) and the page texts of Ui.cpp (kPageText).
// "&" marks the keyboard mnemonic, exactly as in the native table.

export type ReplicaLang = "en" | "he";

type Pair = readonly [en: string, he: string];

const T = {
  back: ["&Back", "&חזור"],
  next: ["&Next", "&הבא"],
  install: ["&Install", "&התקן"],
  repair: ["&Repair", "&תיקון"],
  remove: ["Re&move", "ה&סרה"],
  cancel: ["&Cancel", "&ביטול"],
  finish: ["&Finish", "&סיום"],
  browse: ["B&rowse...", "&עיון..."],
  copyDetails: ["Copy &details", "העתק &פרטים"],
  copied: ["Copied", "הועתק"],
  welcomeTitle: ["Welcome to %PRODUCT% Setup", "ברוכים הבאים להתקנת %PRODUCT%"],
  welcomeText: ["This wizard installs %PRODUCT% %VERSION% on your computer.", "אשף זה יתקין את %PRODUCT% %VERSION% במחשב שלך."],
  upgradeText: [
    "Version %OLD% is already installed. Setup will upgrade it to version %VERSION% and keep your settings.",
    "גרסה %OLD% כבר מותקנת. האשף ישדרג אותה לגרסה %VERSION% וישמור על ההגדרות שלך.",
  ],
  welcomeHint: ["Click %NEXT% to continue.", "לחץ על %NEXT% כדי להמשיך."],
  licenseTitle: ["License agreement", "הסכם רישיון"],
  licenseSub: ["Please read the license terms before you continue.", "אנא קרא את תנאי הרישיון לפני שתמשיך."],
  licenseAccept: ["I &accept the terms in the license agreement", "אני &מסכים לתנאי הסכם הרישיון"],
  licenseMissing: ["The license text could not be displayed.", "לא ניתן להציג את טקסט הרישיון."],
  folderTitle: ["Install location", "תיקיית התקנה"],
  folderSub: ["Choose the folder where %PRODUCT% will be installed.", "בחר את התיקייה שבה יותקן %PRODUCT%."],
  folderLabel: ["Install folder", "תיקיית יעד"],
  folderEmpty: ["Enter a folder path.", "הזן נתיב תיקייה."],
  folderRelative: ["Enter a full path, for example C:\\Program Files\\App.", "הזן נתיב מלא, למשל C:\\Program Files\\App."],
  folderInvalid: ["The path contains characters that are not allowed.", "הנתיב מכיל תווים שאינם מותרים."],
  folderLong: ["The path is too long.", "הנתיב ארוך מדי."],
  readyTitle: ["Ready to install", "מוכן להתקנה"],
  readySub: ["Review your choices, then click %NEXT% to begin.", "בדוק את הבחירות שלך ולחץ על %NEXT% כדי להתחיל."],
  readyFolder: ["Install location", "מיקום ההתקנה"],
  readyProduct: ["Product", "מוצר"],
  readyAdmin: ["Administrator permission is required. Windows will ask you to confirm.", "נדרשת הרשאת מנהל. Windows תבקש ממך אישור."],
  readyRepairTitle: ["Ready to repair", "מוכן לתיקון"],
  readyRepairSub: ["Click %NEXT% to fix missing or damaged files in %PRODUCT%.", "לחץ על %NEXT% כדי לתקן קבצים חסרים או פגומים ב-%PRODUCT%."],
  readyRemoveTitle: ["Ready to remove", "מוכן להסרה"],
  readyRemoveSub: ["Click %NEXT% to uninstall %PRODUCT% from your computer.", "לחץ על %NEXT% כדי להסיר את %PRODUCT% מהמחשב."],
  maintTitle: ["Repair or remove %PRODUCT%", "תיקון או הסרה של %PRODUCT%"],
  maintSub: ["%PRODUCT% is already installed. What would you like to do?", "%PRODUCT% כבר מותקן. מה ברצונך לעשות?"],
  maintRepair: ["&Repair", "&תיקון"],
  maintRepairDesc: ["Fix missing or damaged files, shortcuts and settings.", "תיקון קבצים, קיצורי דרך והגדרות חסרים או פגומים."],
  maintRemove: ["Re&move", "ה&סרה"],
  maintRemoveDesc: ["Uninstall %PRODUCT% from this computer.", "הסרת %PRODUCT% מהמחשב."],
  progressInstall: ["Installing %PRODUCT%", "מתקין את %PRODUCT%"],
  progressRepair: ["Repairing %PRODUCT%", "מתקן את %PRODUCT%"],
  progressRemove: ["Removing %PRODUCT%", "מסיר את %PRODUCT%"],
  progressPrepare: ["Preparing...", "מתכונן..."],
  progressSub: ["Please wait. This can take a few minutes.", "אנא המתן. פעולה זו עשויה להימשך מספר דקות."],
  doneInstall: ["%PRODUCT% was installed", "%PRODUCT% הותקן"],
  doneRepair: ["%PRODUCT% was repaired", "%PRODUCT% תוקן"],
  doneRemove: ["%PRODUCT% was removed", "%PRODUCT% הוסר"],
  doneSub: ["Click %NEXT% to close Setup.", "לחץ על %NEXT% כדי לסגור את האשף."],
  doneReboot: ["Restart your computer to finish the changes.", "הפעל מחדש את המחשב כדי להשלים את השינויים."],
  failTitle: ["Setup did not finish", "ההתקנה לא הושלמה"],
  failSub: ["Something went wrong. Changes were rolled back where possible.", "אירעה שגיאה. השינויים בוטלו ככל שניתן."],
  failCode: ["Error code %CODE%", "קוד שגיאה %CODE%"],
  failNoDetail: ["No further details are available.", "אין פרטים נוספים."],
  cancelledTitle: ["Setup was cancelled", "ההתקנה בוטלה"],
  cancelledSub: ["Your computer was restored to its previous state.", "המחשב שוחזר למצבו הקודם."],
  setupSuffix: ["Setup", "התקנה"],
  // page texts of Ui.cpp (kPageText)
  show: ["Show", "הצג"],
  diskFree: ["Free space on the destination drive: %1", "מקום פנוי בכונן היעד: %1"],
  // not in the native tables (design time only): the native UI has no launch text because the package carries no program to start
  chooseImage: ["Choose an image", "בחרו תמונה"],
  launchApp: ["Launch %PRODUCT%", "הפעל את %PRODUCT%"],
  launchGhost: ["Launch check box: choose a program to show it", "תיבת הפעלה: בחרו תוכנה כדי להציג אותה"],
  subtitleGhost: ["Subtitle: empty, so it is not shown", "כותרת משנה: ריקה ולכן לא מוצגת"],
  restartGhost: ["Restart note: shown only when a restart is needed", "הערת הפעלה מחדש: מוצגת רק כשנדרשת הפעלה מחדש"],
} as const satisfies Record<string, Pair>;

export type ReplicaStringKey = keyof typeof T;
export type ReplicaStrings = Record<ReplicaStringKey, string>;

/** Values for the placeholders of the native strings. `[ProductName]`, `[ProductVersion]` of block texts are replaced too. */
export interface ReplicaVars {
  product?: string;
  version?: string;
  /** Installed version shown by the upgrade text. */
  old?: string;
  code?: string | number;
  /** First argument of the page texts (%1). */
  arg?: string;
  /** Text of the Next button (no mnemonic), for `%NEXT%`. */
  next?: string;
  /** Texts of the Back and Cancel buttons (no mnemonic), for `%BACK%` and `%CANCEL%`. */
  back?: string;
  cancel?: string;
  /** Right to left canvas: the finished text follows the native bidi rule (`bidiText`), so digits, punctuation and Latin words keep their order. */
  isolate?: boolean;
}

const LRI = "\u2066";
const FSI = "\u2068";
const PDI = "\u2069";
const LRE = "\u202A";
const PDF = "\u202C";
/** Removes the bidi marks again (the text a person edits must not carry them). */
export const stripIsolates = (s: string): string => s.replace(/[\u2066-\u2069\u202A-\u202C]/g, "");

/** A value that must keep its own order in a right to left line: left to right (versions, properties, paths). */
export const ltrRun = (s: string): string => `${LRI}${s}${PDI}`;
/** A value whose direction is its own (a product name: Latin or Hebrew). */
export const autoRun = (s: string): string => `${FSI}${s}${PDI}`;

// The bidi rule of the native UI (PagesLogic.cpp IsolateLtr, Ui.cpp BidiText), so a mixed text reads in the same order in the Studio.
const isRtlChar = (c: number) => (c >= 0x0590 && c <= 0x08ff) || (c >= 0xfb1d && c <= 0xfeff) || c === 0x200f || c === 0x061c;
/** A letter or digit that reads left to right: ASCII, Latin, Greek and Cyrillic. */
const isLtrStrong = (c: number) =>
  (c >= 0x30 && c <= 0x39) || (c >= 0x41 && c <= 0x5a) || (c >= 0x61 && c <= 0x7a) || (c >= 0xc0 && c <= 0x24f && c !== 0xd7 && c !== 0xf7) || (c >= 0x370 && c <= 0x3ff) || (c >= 0x400 && c <= 0x4ff);
const CONNECTORS = new Set(Array.from(" -.,:;/\\_@#%+&'()=?!~$*[]\"\u2013\u00a0").map((c) => c.charCodeAt(0)));

/** True when the text holds a Hebrew or Arabic letter. */
export const hasRtl = (text: string): boolean => Array.from(text).some((ch) => isRtlChar(ch.charCodeAt(0)));
/** True when the text holds a Latin, Greek or Cyrillic letter or a digit. */
export const hasLtr = (text: string): boolean => Array.from(text).some((ch) => isLtrStrong(ch.charCodeAt(0)));

/**
 * Port of `pages::IsolateLtr`: inside a text that has a right to left letter, every run that starts at a left to right letter or digit and goes on
 * through letters, digits and connectors (a space, `-`, `.`, `:`, `\`, `[`...) as long as another letter or digit follows is wrapped in U+202A ... U+202C.
 * So "Toolkit: [TOOLKIT_PATH]" and "3-Axis Mill Controller 1.0.0" are each one run and keep their order.
 */
export function isolateLtr(text: string): string {
  if (!hasRtl(text)) return text;
  const t = Array.from(text);
  const code = (i: number) => t[i]!.charCodeAt(0);
  let out = "";
  let i = 0;
  while (i < t.length) {
    if (!isLtrStrong(code(i))) {
      out += t[i++];
      continue;
    }
    let end = i + 1;
    for (let k = i + 1; k < t.length; k++) {
      if (isLtrStrong(code(k))) end = k + 1;
      else if (!CONNECTORS.has(code(k))) break;
    }
    // A closing bracket belongs to the run when the run opened it: "(Ctrl+K)", and (design time) a "[PROPERTY]" that only gets its value when the installer runs.
    let opened = 0;
    let square = 0;
    for (let k = i; k < end; k++) {
      if (t[k] === "(") opened++;
      else if (t[k] === ")" && opened > 0) opened--;
      else if (t[k] === "[") square++;
      else if (t[k] === "]" && square > 0) square--;
    }
    while (end < t.length && (t[end] === "\\" || t[end] === "/" || t[end] === "%" || (t[end] === ")" && opened > 0) || (t[end] === "]" && square > 0))) {
      if (t[end] === ")") opened--;
      if (t[end] === "]") square--;
      end++;
    }
    out += LRE + t.slice(i, end).join("") + PDF;
    i = end;
  }
  return out;
}

/** Port of `BidiText(rtl = true, ...)`: a text with only left to right letters is one left to right run (still aligned to the right edge like the rest of the page), otherwise `isolateLtr`. */
export function bidiText(text: string): string {
  if (!hasRtl(text) && hasLtr(text)) return LRE + text + PDF;
  return isolateLtr(text);
}

/** Replaces %PRODUCT%, %VERSION%, %OLD%, %CODE%, %1, %NEXT% and the block placeholders [ProductName] and [ProductVersion]; with `isolate` the result then follows the native bidi rule (a text with a mnemonic marker is left alone, as in the native UI). */
export function expandText(text: string, v: ReplicaVars): string {
  let out = text;
  if (v.product !== undefined) out = out.split("%PRODUCT%").join(v.product).split("[ProductName]").join(v.product);
  if (v.version !== undefined) out = out.split("%VERSION%").join(v.version).split("[ProductVersion]").join(v.version);
  if (v.old !== undefined) out = out.split("%OLD%").join(v.old);
  if (v.code !== undefined) out = out.split("%CODE%").join(String(v.code));
  if (v.arg !== undefined) out = out.split("%1").join(v.arg);
  if (v.next !== undefined) out = out.split("%NEXT%").join(v.next);
  if (v.back !== undefined) out = out.split("%BACK%").join(v.back);
  if (v.cancel !== undefined) out = out.split("%CANCEL%").join(v.cancel);
  return v.isolate === true && !/&[^&]/.test(out) ? bidiText(out) : out;
}

/** Wraps every `[PROPERTY]`, `${...}` and `%TOKEN%` of a text of the Studio (a label, a chip) in a left to right isolate, so a name next to Hebrew keeps its order. */
export const isolateRuns = (text: string): string => text.replace(/\[[A-Za-z_][A-Za-z0-9_.]*\]|\$\{[^}]*\}|%[A-Z]+%/g, (m) => ltrRun(m));

/** Window title text: "<Product> Setup", "<Product> התקנה" in Hebrew (the Hebrew one follows the native bidi rule). */
export function windowTitle(lang: ReplicaLang, product: string): string {
  return lang === "he" ? bidiText(`${product} ${T.setupSuffix[1]}`) : `${product} ${T.setupSuffix[0]}`;
}

/** The Eui key of a replica string (`readyProduct` is `Eui.ReadyProduct`); `launchApp` is `Eui.Launch`. */
export const euiKey = (k: ReplicaStringKey): string => "Eui." + (k === "launchApp" ? "Launch" : k[0]!.toUpperCase() + k.slice(1));

/** The native strings of one language. Without `vars` the %PLACEHOLDERS% stay in; with `vars` they are substituted. `overrides` are the project's `ui.strings` of the language, by Eui key. */
export function replicaStrings(lang: ReplicaLang, vars?: ReplicaVars, overrides?: Readonly<Record<string, string>>): ReplicaStrings {
  const i = lang === "he" ? 1 : 0;
  const out = {} as Record<string, string>;
  for (const [k, pair] of Object.entries(T)) {
    const own = overrides?.[euiKey(k as ReplicaStringKey)];
    const text = own !== undefined && own !== "" ? own : pair[i];
    out[k] = vars ? expandText(text, { ...vars, next: vars.next ?? stripMnemonic(T.next[i]), back: vars.back ?? stripMnemonic(T.back[i]), cancel: vars.cancel ?? stripMnemonic(T.cancel[i]) }) : text;
  }
  return out as ReplicaStrings;
}

/** Text without the "&" mnemonic marker. */
export function stripMnemonic(s: string): string {
  return s.replace(/&(.)/g, "$1");
}

/** The built-in text of every window string of one language by its Eui key (`Eui.ReadyProduct`), placeholders left in. */
export function builtInByKey(lang: ReplicaLang): Record<string, string> {
  const raw = replicaStrings(lang);
  const out: Record<string, string> = {};
  for (const k of Object.keys(T) as ReplicaStringKey[]) out[euiKey(k)] = raw[k];
  return out;
}
