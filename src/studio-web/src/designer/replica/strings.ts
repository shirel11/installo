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
  welcomeHint: ["Click Next to continue.", "לחץ על הבא כדי להמשיך."],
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
  readySub: ["Review your choices, then click Install to begin.", "בדוק את הבחירות שלך ולחץ על התקן כדי להתחיל."],
  readyFolder: ["Install location", "מיקום ההתקנה"],
  readyProduct: ["Product", "מוצר"],
  readyAdmin: ["Administrator permission is required. Windows will ask you to confirm.", "נדרשת הרשאת מנהל. Windows תבקש ממך אישור."],
  readyRepairTitle: ["Ready to repair", "מוכן לתיקון"],
  readyRepairSub: ["Click Repair to fix missing or damaged files in %PRODUCT%.", "לחץ על תיקון כדי לתקן קבצים חסרים או פגומים ב-%PRODUCT%."],
  readyRemoveTitle: ["Ready to remove", "מוכן להסרה"],
  readyRemoveSub: ["Click Remove to uninstall %PRODUCT% from your computer.", "לחץ על הסרה כדי להסיר את %PRODUCT% מהמחשב."],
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
  doneSub: ["Click Finish to close Setup.", "לחץ על סיום כדי לסגור את האשף."],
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
}

/** Replaces %PRODUCT%, %VERSION%, %OLD%, %CODE%, %DIR%, %1 and the block placeholders [ProductName] and [ProductVersion]. */
export function expandText(text: string, v: ReplicaVars): string {
  let out = text;
  if (v.product !== undefined) out = out.split("%PRODUCT%").join(v.product).split("[ProductName]").join(v.product);
  if (v.version !== undefined) out = out.split("%VERSION%").join(v.version).split("[ProductVersion]").join(v.version);
  if (v.old !== undefined) out = out.split("%OLD%").join(v.old);
  if (v.code !== undefined) out = out.split("%CODE%").join(String(v.code));
  if (v.arg !== undefined) out = out.split("%1").join(v.arg);
  return out;
}

/** Window title text: "<Product> Setup", "<Product> התקנה" in Hebrew. */
export function windowTitle(lang: ReplicaLang, product: string): string {
  return `${product} ${T.setupSuffix[lang === "he" ? 1 : 0]}`;
}

/** The native strings of one language. Without `vars` the %PLACEHOLDERS% stay in; with `vars` they are substituted. */
export function replicaStrings(lang: ReplicaLang, vars?: ReplicaVars): ReplicaStrings {
  const i = lang === "he" ? 1 : 0;
  const out = {} as Record<string, string>;
  for (const [k, pair] of Object.entries(T)) out[k] = vars ? expandText(pair[i], vars) : pair[i];
  return out as ReplicaStrings;
}

/** Text without the "&" mnemonic marker. */
export function stripMnemonic(s: string): string {
  return s.replace(/&(.)/g, "$1");
}
