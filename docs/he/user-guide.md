<div dir="rtl">

# מדריך למשתמש ב-Installo Studio

המדריך הזה מסביר את Installo Studio, העורך הוויזואלי של `installo.yaml`, דף אחר דף, ואחר כך את הנושאים שחוצים כמה דפים: משתנים, שפות, תנאים, שדרוגים, חתימה ו-CI. הוא נכתב למפתחים שמעולם לא בנו MSI.

Studio עורך את אותו קובץ YAML שאפשר לכתוב ביד. כל דף מציג "ה-YAML שהוא כותב", כך שאפשר ללמוד את פורמט הקובץ תוך כדי הקלקות. מי שמעדיף שורת פקודה יכול לעבוד בלי Studio בכלל: ראו [תחילת עבודה](getting-started.md) ואת [הפניה ל-CLI](../cli.md).

שמות הדפים והכפתורים להלן הם אלה שבממשק האנגלי של קוד המקור הנוכחי. ל-Studio יש גם ממשק בעברית (ראו [שפת הממשק](#שפת-הממשק)).

## תוכן עניינים

- [סיור ב-Studio](#סיור-ב-studio)
  - [מבנה המסך](#מבנה-המסך)
  - [Visual YAML ו-Split](#visual-yaml-ו-split)
  - [חלונית Problems](#חלונית-problems)
  - [עזרה תוך כדי עבודה](#עזרה-תוך-כדי-עבודה)
  - [תפריט View](#תפריט-view)
  - [שפת הממשק](#שפת-הממשק)
  - [שמירה וביטול](#שמירה-וביטול)
  - [Studio ב-VS Code וב-Visual Studio](#studio-ב-vs-code-וב-visual-studio)
- [Start ואשף ה-New installer](#start-ואשף-ה-new-installer)
- [סקירה (Overview)](#סקירה-overview)
- [מוצר (Product)](#מוצר-product)
- [משתנים ונכסים (Variables and assets)](#משתנים-ונכסים-variables-and-assets)
- [מה מותקן (What gets installed)](#מה-מותקן-what-gets-installed)
  - [קבצים (Files)](#קבצים-files)
  - [חלקים אופציונליים (Optional parts)](#חלקים-אופציונליים-optional-parts)
  - [קיצורי דרך (Shortcuts)](#קיצורי-דרך-shortcuts)
  - [סוגי קבצים ופרוטוקולים (File types and protocols)](#סוגי-קבצים-ופרוטוקולים-file-types-and-protocols)
- [תוכנה נדרשת (Required software)](#תוכנה-נדרשת-required-software)
- [מסכי ההתקנה (Installer screens)](#מסכי-ההתקנה-installer-screens)
  - [המעצב (Screens)](#המעצב-screens)
  - [מראה ושפות (Look and languages)](#מראה-ושפות-look-and-languages)
  - [תרגומים (Translations)](#תרגומים-translations)
- [שינויים במערכת (System changes)](#שינויים-במערכת-system-changes)
- [בנייה והפצה (Build and distribute)](#בנייה-והפצה-build-and-distribute)
- [משתנים, נכסים ומפתחות טקסט לעומק](#משתנים-נכסים-ומפתחות-טקסט-לעומק)
- [מתקינים מרובי שפות וימין לשמאל](#מתקינים-מרובי-שפות-וימין-לשמאל)
- [תנאים ומאפיינים](#תנאים-ומאפיינים)
- [דרישות](#דרישות)
- [שדרוגים וגרסאות](#שדרוגים-וגרסאות)
- [חתימה בפועל](#חתימה-בפועל)
- [בנייה ב-CI](#בנייה-ב-ci)
- [פתרון בעיות](#פתרון-בעיות)
- [שאלות נפוצות](#שאלות-נפוצות)
- [מילון מונחים](#מילון-מונחים)

## סיור ב-Studio

### מבנה המסך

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

- **Header (הכותרת העליונה).** שם הפרויקט, המצב שלו (Valid, או "N problems"), מתג התצוגות, חיפוש (Ctrl+K), מתג עזרה, ושתי פעולות: **Test UI** (משנית) ו-**Build MSI** (הכפתור הראשי היחיד). **Build MSI** מריץ את אותו תהליך כמו `installo build`. אם יש בפרויקט בעיות, Studio שואל אם לתקן אותן או לבנות בכל זאת.
- **Navigation (הניווט).** החלונית השמאלית מקבצת את הדפים לפי משימה, בסדר הזה: **Overview**, **Product**, **Variables and assets**, **What gets installed**, **Required software**, **Installer screens**, **System changes**, **Build and distribute**. תג על קבוצה או על דף מראה כמה בעיות יש בתוכם. **Start** עומד מחוץ לקבוצות.
- **Show advanced.** מתג בניווט. דפים שנדרשים לעיתים רחוקות (IIS, SQL, COM, Fonts, certificates, INI and event logs, Instances, Test expectations) מוסתרים עד שמדליקים אותו, או עד שכבר יש בהם תוכן או בעיות. שדות מתקדמים בתוך דף נמצאים תחת הרחבה בשם "More options".
- **Command palette.** ‏Ctrl+K (או Ctrl+Shift+P) פותח תיבה שבה מקלידים שם של דף, פקודה כמו "Files: add a source folder", או חלק מערך כלשהו בפרויקט.
- **Status bar (שורת המצב).** מראה אם ה-language server מחובר, אם ה-YAML תקין, מתג לשפת הממשק, ואת תפריט **View**.

### Visual YAML ו-Split

למתג בכותרת יש שלוש תצוגות:

| תצוגה | מה רואים |
|---|---|
| **Visual** | הטפסים של הדף. כאן עובדים. |
| **YAML** | הטקסט של `installo.yaml`. ב-Studio הוא לקריאה בלבד; כדי לערוך את הטקסט משתמשים ב-**Open in the text editor**. |
| **Split** | טפסים ו-YAML זה לצד זה. גוררים את המחיצה כדי לשנות גודל. מתאים ללמוד מה כל קליק כותב. |

Studio עורך את הקובץ בשינויים מינימליים. ההערות, סדר המפתחות, המירכאות וההזחה שלכם נשמרים, כך ששינוי בטפסים הופך ל-diff קטן ונקי ב-git.

אם יש בטקסט שגיאת תחביר, הטפסים מסרבים לערוך עד שמתקנים אותה בעורך הטקסט.

### חלונית Problems

החלונית בתחתית מפרטת כל מה ש-Installo מצא: שגיאות (מכשילות את הבנייה), אזהרות והערות. לכל פריט יש קוד יציב כמו `INS3016`. לחיצה על פריט קופצת לשדה שמתקן אותו, או שאפשר לבחור **Show in YAML**. לחלק מהפריטים יש תיקון בקליק אחד. **Hide** ו-**Show** מכווצים ומרחיבים את החלונית. ראו [קריאת אבחנות](#קריאת-אבחנות).

### עזרה תוך כדי עבודה

- ליד כל שדה יש **?** קטן עם הסבר בשפה פשוטה והערכים המותרים.
- המתג **Help** בכותרת פותח בצד ימין את החלונית **About this field**. לוחצים על שדה כלשהו ורואים מה הוא אומר, מה הסוג שלו, אילו ערכים מותרים, מה ברירת המחדל והאם הוא חובה.
- רשימות ריקות מלמדות: בדף "Shortcuts" ריק כתוב מה זה קיצור דרך, ומוצע הצעד הבא.

### תפריט View

בשורת המצב. הוא משנה את צפיפות הממשק וגודלו, והבחירה נשמרת:

- **Density:** ‏Compact (ברירת המחדל) או Comfortable.
- **Size:** ‏90%, ‏100% או 110%.

### שפת הממשק

בשורת המצב יש מתג לשפת הממשק, אנגלית או עברית. הממשק העברי הוא מימין לשמאל. זו רק שפת העורך. את שפת המתקין שלכם בוחרים ב-[מראה ושפות](#מראה-ושפות-look-and-languages).

### שמירה וביטול

- **אפליקציית שולחן העבודה.** בתפריט **File** יש New, Open, Open recent, Save, Save as, Close ו-**Auto save**. כש-Auto save דלוק, השינויים נכתבים ל-`installo.yaml` זמן קצר אחרי שעושים אותם. Undo ו-Redo נמצאים בתפריט **Edit**, וגם Ctrl+Z, Ctrl+Y ו-Ctrl+S עובדים. בתפריט **Project** יש Build, Test in Sandbox, Diff MSI files, Preview installer page ו-Restart the server.
- **VS Code ו-Visual Studio.** Studio עורך את המסמך הפתוח, ולכן שמירה, ביטול ומצב "לא שמור" הם של העורך עצמו.
- **המעצב.** למעצב המסכים יש כפתורי Undo ו-Redo משלו לשינויי פריסה.

### Studio ב-VS Code וב-Visual Studio

Studio הוא אפליקציית web אחת עם שלושה hosts:

| Host | איך פותחים |
|---|---|
| אפליקציית שולחן עבודה | מפעילים את `Installo Studio.exe` |
| VS Code | לחצן ימני על `installo.yaml` ואז **Open with Installo Studio**, או כפתור בסרגל הכלים. עורך הטקסט נשאר ברירת המחדל. ראו [`src/hosts/vscode/README.md`](../../src/hosts/vscode/README.md) |
| Visual Studio 2022 ו-2026 | ה-VSIX של Installo. ראו [`src/hosts/visualstudio/README.md`](../../src/hosts/visualstudio/README.md) |

כל ה-hosts משתמשים ב-`installo serve`, ה-language server, לאבחנות, לתצוגה המקדימה האמיתית של המתקין, לבנייה ולבדיקה. בדפדפן רגיל (`npm run dev` בתיקייה `src/studio-web`) אין שרת, ולכן הבנייה, התצוגה המקדימה האמיתית ובדיקת ה-Sandbox יציגו "This host does not provide one". הוראות הבנייה של ה-hosts נמצאות ב-[תחילת עבודה](getting-started.md) וב-[CONTRIBUTING](../../CONTRIBUTING.md).

## Start ואשף ה-New installer

**Start** הוא המקום שבו מתחיל קובץ ריק או חדש. אפשר:

- **Start from a template (להתחיל מתבנית).** Desktop app (תוכנית WPF או WinForms עם קיצור דרך בתפריט Start), Windows service, ASP.NET Core service (עם כלל חומת אש לפורט שלו), Command-line tool (נוסף ל-PATH).
- **Create from a Visual Studio project (ליצור מפרויקט Visual Studio).** בוחרים קובץ `.sln`, ‏`.slnx` או קובץ פרויקט (`.csproj`, ‏`.vbproj`, ‏`.fsproj`). השם, הגרסה, הקבצים וקיצורי הדרך מתמלאים לבד.
- **Open installo.yaml** כדי לערוך את הטקסט ישירות.

האשף, **New installer**, כולל שישה שלבים: **Source**, **Product**, **Files**, **Shortcuts**, **Installer screens** ו-**Summary**. לכל שלב יש הסבר קצר למה הוא חשוב, ואפשר לדלג על כל אחד (**Skip**, או **Skip the wizard and use the defaults**).

- *Source:* מצביעים על פרויקט Visual Studio, או על תיקיית פלט הבנייה (בדרך כלל `publish`) כשאין קובץ פרויקט.
- *Files:* מציג כמה קבצים נמצאו והגודל הכולל שלהם. קובצי debug ‏(`*.pdb`) נשארים בחוץ. אם התיקייה עוד לא קיימת, קודם בונים את האפליקציה.
- *Shortcuts:* בוחרים את התוכנית הראשית ואת המקום של קיצורי הדרך (שולחן עבודה, תפריט Start).
- *Installer screens:* מסכי ה-welcome, תיקיית ההתקנה וה-ready הם חלק מכל מתקין. אפשר להוסיף את מסך הרישיון (בוחרים קובץ `.rtf` או `.md`) והצעה להפעיל את האפליקציה בסיום.

מה נכתב: קובץ התחלה מלא, למשל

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

טיפ: אפשר לשנות הכול אחר כך. האשף רק חוסך לכם את עשר הדקות הראשונות.

## סקירה (Overview)

למה זה טוב: לראות איפה הפרויקט עומד ומה נשאר לפני הבנייה.

- **Checklist (רשימת משימות)**: Product details, Files to install, Shortcuts, Installer screens, Signing. כל פריט מציג Done, To do, Optional או Needs attention, ופותח את הדף שלו.
- **Before you build:** "No problems found" או "N problems to fix before you build", עם **Show problems**.
- **Suggestions (הצעות):** נמצאות על ידי חיפוש בתוך תיקיית ה-publish (למשל שירות, runtime נדרש, קובץ רישיון). מוסיפים מה שמתאים ודוחים את השאר.
- **Last build:** תוצאת הבנייה האחרונה וקישור לתוצאות המלאות.

שום דבר כאן לא כותב YAML בעצמו, חוץ מהמקרה שבו מאשרים הצעה.

## מוצר (Product)

למה זה טוב: הזהות של המוצר שלכם. זה המידע ש-Windows מציג ב-**Apps and features** ושהמתקין משתמש בו כדי לזהות את המוצר בעתיד.

| שדה | הערות |
|---|---|
| **Product name** | מוצג לאנשים. |
| **Manufacturer** | החברה שלכם. מוצג כ-publisher וכחלק מתיקיית ההתקנה המוגדרת כברירת מחדל. |
| **Version** | `major.minor.build`, למשל `1.4.0`. Windows מתעלם מהמספר הרביעי בשדרוגים. בוחרים **Take the version from the main program** ‏(`from-assembly`) כדי לקרוא אותה מקובץ התוכנית בזמן הבנייה. |
| **Installer language** | שפת ברירת המחדל של טקסטי המתקין. עברית נותנת מתקין מימין לשמאל. שפות נוספות ב-[מראה ושפות](#מראה-ושפות-look-and-languages). |
| **Description**, **Help link**, **Support link** | מוצגים ב-Apps and features. |
| **Install for** | **For all users (needs administrator)** (‏`perMachine`, מתקין תחת Program Files), **Only for the current user** (‏`perUser`, בלי הרשאות מנהל, מתקין בפרופיל המשתמש), או **Let the user choose** (‏`dual`). |
| **Platform** | ‏`x64` ברוב האפליקציות. יש גם `x86` ו-`arm64`. |
| **Install folder** | לאן הולכים הקבצים. סוגריים מרובעים מציינים תיקיות של Windows: ‏`[ProgramFiles64Folder]` הוא `C:\Program Files`. |
| **Icon**, **License file** | נתיבים יחסיים ל-YAML. הרישיון (`.rtf` או `.md`) מוסיף מסך רישיון. |
| **Upgrade code** | GUID שמזהה את המוצר בכל הגרסאות. נוצר בשבילכם. **Generate new** מבקש אישור, כי שינויו שובר שדרוגים. |

בדף יש גם את האפשרויות של **Upgrades** (ראו [שדרוגים ומאפיינים](#שדרוגים-ומאפיינים-upgrades-and-properties) תחת System changes, שם הן נמצאות).

ה-YAML שנכתב:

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

מלכודות:

- **לעולם אל תשנו את ה-upgrade code של מוצר ששוחרר.** הלקוחות יסיימו עם שני עותקים. הוא נוצר פעם אחת ונשמר לכל חיי המוצר.
- התקנת per-machine דורשת הרשאות מנהל. אם רוב המשתמשים שלכם אינם מנהלים, שקלו `perUser` או `dual`.
- אל תכניסו סודות לאף אחד מהשדות האלה. MSI הוא קובץ שאפשר לקרוא.

## משתנים ונכסים (Variables and assets)

למה זה טוב: נותנים שם לערך או לקובץ פעם אחת, ומשתמשים בו בכל מקום. הדף הזה נמצא תחת **Variables and assets**, ממש מתחת ל-Product.

- **Variables** הם ערכים בעלי שם, כמו שם חברה או כתובת שרת. משתמשים בהם בצורה `${name}`.
- **Assets** הם קבצים בעלי שם: אייקון, לוגו, טקסט רישיון. מוסיפים את הקובץ פעם אחת (**Add an asset**, ואז **Choose a file**) ומפנים אליו כ-`${asset:name}` מהמוצר, מקיצורי הדרך ומהמסכים. Studio מציג תצוגה מקדימה, את הסוג (Icon, Image, Text, File) וכמה פעמים כל אחד בשימוש.

ה-YAML שנכתב:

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

טיפים: מחיקה של משהו שבשימוש שואלת אם לנקות את ההפניות. Profiles משנים משתנים לכל בנייה, ראו [פרופילים](#פרופילים-profiles). עוד ב-[משתנים, נכסים ומפתחות טקסט לעומק](#משתנים-נכסים-ומפתחות-טקסט-לעומק).

## מה מותקן (What gets installed)

### קבצים (Files)

למה זה טוב: הקבצים שמגיעים למחשב של המשתמש. בוחרים את התיקייה שהבנייה שלכם מייצרת (בדרך כלל `publish`). כל מה שבה מותקן בתיקיית ההתקנה, וקבצים חדשים נאספים בכל בנייה.

איך משתמשים:

1. בוחרים **Choose build folder...**, או **Auto-detect** כדי ש-Installo יחפש במקומות הרגילים.
2. משתמשים ב-**Add single files...** או ב-**Add another folder...** כדי להוסיף עוד.
3. משתמשים ב-**Put some files in a subfolder** רק כשחלק מהקבצים צריכים לשבת בתת-תיקייה, כמו `config`. כל השאר נשאר ישירות בתיקיית ההתקנה.
4. הצד הימני, **What the user gets**, מראה את תיקיית ההתקנה כפי שתיראה במחשב, עם מספר קבצים וגדלים. אפשר להשאיר קובץ מחוץ לעץ.

לכל כלל יש **Source** (תיקייה, קובץ או תבנית), **Target subfolder** אופציונלי ותבניות **Leave out**. בבורר ההחרגות, **Choose from the files** מפרט את הקבצים שהכלל מוצא. אפשר לחפש, לסמן קבצים, או להשתמש בתבניות מהירות כמו `*.pdb` עם הספירה שלהן. הבורר צריך את ה-language server.

ה-YAML שנכתב:

```yaml
files:
  - source: publish/
    exclude: ["*.pdb"]
  - source: config/appsettings.default.json
    target: config
```

כלל שנכתב כנתיב פשוט (`- publish/`) הופך לכלל מלא כשמוסיפים target או החרגה. גם **Merge modules** (קובצי `.msm`) נמצאים בדף הזה.

מלכודות: הנתיבים יחסיים לתיקייה של `installo.yaml`. אם בונים לתיקייה אחרת לכל קונפיגורציה, השתמשו ב-[משתנה](#משתנים-ונכסים-variables-and-assets) בנתיב ה-source.

### חלקים אופציונליים (Optional parts)

למה זה טוב: חלקים שהמשתמש יכול לבחור להתקין או לדלג עליהם, כמו תיעוד או דוגמאות. כל מה שלא שויך לחלק הוא התוכנית הראשית ותמיד מותקן. במונחי MSI חלק הוא **feature**.

- **Add an optional part**, נותנים לו שם (ותיאור) שמוצגים למשתמש.
- בוחרים **Installed unless the user clears it**, **Always installed**, או **Do not show it on the selection screen**.
- חלקים יכולים להיות מקוננים: מזיחים חלק כדי להפוך אותו לילד של זה שמעליו. מחיקת חלק מחזירה את מה ששייך אליו, ולכן שום דבר לא הולך לאיבוד.
- כל חלק מראה מי משתמש בו: כללי קבצים, קיצורי דרך ופריטים אחרים. משייכים כלל קבצים, קיצור דרך או פריט אחר לחלק על ידי בחירת **Optional part** שלו.

כשיש לפחות חלק אופציונלי אחד, המתקין מוסיף מסך בחירה אוטומטית. אפשר לערוך אותו במעצב, ראו [מסך Features](#המעצב-screens).

ה-YAML שנכתב:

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

### קיצורי דרך (Shortcuts)

למה זה טוב: אייקונים שהמתקין יוצר. **Detect automatically** מוצא בקבצים שלכם את התוכנית להרצה ומציע קיצור דרך עם האייקון של התוכנית.

שדות לכל קיצור דרך: **Name**, **Installed file** (היעד), **Arguments**, **Icon**, **Start in**, **Tooltip**. בוחרים איפה הוא מופיע: **In the Start menu**, **On the desktop**, **At sign-in (startup)**.

```yaml
shortcuts:
  - name: Acme Agent
    target: AcmeAgent.exe
    location: startMenu
    description: Open the Acme Agent console
```

### סוגי קבצים ופרוטוקולים (File types and protocols)

למה זה טוב: איזו תוכנית פותחת אילו קבצים, אילו קישורים פותחים את האפליקציה שלכם, ופריטים בתפריט הלחצן הימני.

- **File types:** סיומות עם נקודה (`.acme, .acmex`), תיאור, התוכנית שפותחת אותן, ProgId ו-MIME type אופציונליים, ופעולות נוספות (verbs). האפשרות "Make it the default app when no app owns the type yet" אף פעם לא דורסת בחירה קיימת של המשתמש.
- **URL protocols:** scheme בלי נקודתיים (`acme`), כך שקישור כמו `acme://open` מפעיל את התוכנית שלכם. schemes של Windows ושל דפדפנים כמו `http` נדחים.
- **Right-click menu entries:** פקודה על כל קובץ, על תיקיות, על מקום ריק בתיקייה, או על סוגי קבצים שמפרטים. ב-Windows 11 הן מופיעות תחת **Show more options**.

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

מתכונים: [Cookbook](../cookbook.md#file-associations-url-protocols-and-context-menu).

## תוכנה נדרשת (Required software)

למה זה טוב: תוכנה שהאפליקציה צריכה כדי לרוץ, ומה שהמחשב חייב לכלול כדי שההתקנה תתחיל. בדף שני חלקים.

**Required software** (ב-YAML: ‏`prerequisites`, ‏`bundle`): Installo מתקין אותן קודם ומדלג על מה שכבר קיים. כשהרשימה לא ריקה הבנייה מייצרת גם **setup.exe** לצד ה-MSI. את ה-setup.exe מוסרים למשתמשים במקום ה-MSI.

- **Detected for your app** בודק את פלט הבנייה ומציע את מה שצריך (למשל ה-.NET Desktop Runtime).
- **Catalog:** runtimes נפוצים (.NET, ‏ASP.NET Core, ‏VC++ 2015-2022, ‏WebView2, ‏Windows App SDK). בוחרים אחד ו-Installo יודע איך להוריד, להתקין ולזהות אותו.
- **Add custom software:** מתקין משלכם מקובץ בפרויקט, קישור הורדה (עם טביעת האצבע SHA-256 שלו) או `.inf` של דרייבר התקן, עם ארגומנטים שקטים, קודי יציאה שמשמעותם הצלחה או הפעלה מחדש, ו-**How to tell it is already installed** (registry, קובץ, מוצר מותקן, שירות, דרייבר, בשילוב "all checks pass" או "any check passes").
- **אפשרויות setup.exe:** **Include everything inside setup.exe so it works without internet**, שם הקובץ וצבע ההדגשה.

```yaml
prerequisites:
  - id: dotnet-desktop-10
bundle:
  offline: false
```

**System requirements** (ב-YAML: ‏`requirements`): ההתקנה נעצרת מוקדם עם הודעה ברורה כשהמחשב לא מתאים: **Minimum Windows**, **Processor**, **Must be installed by an administrator**, **Minimum memory**, **Must be installed** (תוכנה אחרת שחייבת, או אסור שתהיה, נוכחת, שנמצאת לפי registry, קובץ או מוצר מותקן), ו-**Custom conditions**. הדף מציג בדיוק מה המשתמש יקרא. ראו [דרישות](#דרישות).

מלכודת: הורדות נבדקות לפי SHA-256 או לפי החותם, ו-setup.exe מוודא אחר כך שהתוכנה באמת קיימת (קוד יציאה 20701 אם לא). אל תסירו את טביעת האצבע כדי ש"זה יעבוד". ראו [Security](../security.md).

## מסכי ההתקנה (Installer screens)

הדפים שאנשים עוברים בהם כשהם מתקינים. בקבוצה הזאת שלושה דפים: **Screens**, **Look and languages** ו-**Translations**.

![The welcome page of the modern installer](../screenshots/welcome-en-light.png)

### המעצב (Screens)

למה זה טוב: עורך WYSIWYG לכל מסך של המתקין. בוחרים מסך ברצועת הזרימה למעלה, ואז גוררים, עורכים ומסדרים ישירות על חלון המתקין. הקנבס מצייר את המסכים כמו המתקין האמיתי. על המבנה של מסך ראו [מסכי התקנה כבלוקים](../ui-blocks.md).

![A custom page with a test button](../screenshots/custom-en-dark.png)

**Flow strip (רצועת הזרימה).** רשימת מסכי המתקין לפי הסדר, בשתי קבוצות: **Install** ו-**Other situations**.

| מסך | תפקיד |
|---|---|
| **Welcome** | מברך את המשתמש עם שם המוצר והגרסה, ומזהה שדרוג. |
| **License** | הטקסט שהמשתמש חייב לאשר. מוצג רק כשמוגדר קובץ רישיון. |
| **Install folder** | איפה המוצר מותקן. ברירת המחדל באה מ-Product. |
| **Features** | מופיע כשיש חלקים אופציונליים. נבנה מה-features שלכם, ונערך תחת [חלקים אופציונליים](#חלקים-אופציונליים-optional-parts). |
| **Ready to install** | סיכום לפני ששום דבר משתנה, עם מגן המנהל כשצריך. |
| **Progress** | התקדמות אמיתית, עם כפתור Cancel. |
| **Finished** | אומר שההתקנה הסתיימה, ויכול להציע להפעיל את האפליקציה. |
| **Modify, repair or remove** | מופיע כשהמוצר כבר מותקן. |
| **Setup failed**, **Setup cancelled** | מסכי הכישלון והביטול. ביטול מחזיר שינויים לאחור (rollback). |

חלק מהמסכים הם חלק מכל התקנה ואי אפשר לדלג עליהם. אחרים אפשר לכבות במאפיינים שלהם (**Show this screen**): מסך שנדלג מופיע עמום והמתקין משתמש בערכי ברירת מחדל. הכפתור **Screen** מוסיף דף מותאם אישית בין מסך התיקייה למסך ה-ready. אפשר לשנות שם, להזיז קדימה או אחורה ולמחוק דפים משלכם (אחרי מחיקה מופיע Undo).

**Toolbox (ארגז הכלים, משמאל).** גוררים כלי אל הקנבס, או לוחצים עליו כדי להוסיף אחרי האלמנט הנבחר.

| כלי | מה זה |
|---|---|
| **Text** | פסקה. אפשר לכתוב בה `[ProductName]`, ‏`[ProductVersion]` ו-`[PROPERTY]`. |
| **Heading** | טקסט גדול. |
| **Input field** | תיבה שהמשתמש מקליד בה ערך. הערך נשמר כמאפיין (property) שאפשר להשתמש בו בתנאים ובסקריפטים. |
| **Checkbox**, **Choice** | כן או לא, או אחת מכמה אפשרויות. |
| **Image** | קובץ `.png` מהפרויקט, בגובה של 16 עד 400 פיקסלים. |
| **Button (action)** | כפתור שמריץ בדיקה, כמו בדיקת חיבור למסד נתונים, בדיקת פורט, בדיקת כתובת web, או בדיקה שקובץ קיים. |
| **Group**, **Two columns**, **Space** | פריסה: קופסה ממוסגרת עם כותרת, עמודות זו לצד זו, רווח ריק. |
| **Link** | פותח כתובת `https`. |
| **More** | **Path field** (עם Browse), **Password field** (מסתיר את מה שמוקלד), **Three columns**. |
| **Built-in parts** | חלקים שהמתקין מצייר בעצמו, כמו טקסט הרישיון, בורר התיקייה, מקום פנוי בדיסק, סיכום, פס התקדמות, הודעת תוצאה, אפשרות הפעלה וקישור ללוג. |
| **Footer buttons** | הכלי **Button** של הכותרת התחתונה, ראו בהמשך. |

**Canvas (הקנבס, באמצע).** לוחצים על אלמנט כדי לבחור אותו. **לחיצה כפולה על טקסט עורכת אותו במקום.** גוררים כדי להזיז; במקלדת, Space מרים אלמנט, החצים בוחרים מקום, Space מניח, Escape מבטל, ו-Alt עם החצים מזיז את האלמנט הנבחר. בסרגל קטן על הבחירה יש Move up, Move down, Move to..., Duplicate ו-Delete. אם הנחה נדחית רואים למה (למשל "Groups and columns nest up to four deep"). חלקים נדרשים מציגים מנעול ואי אפשר למחוק אותם. מעל הקנבס:

- **Zoom** ו-**Fit**.
- **Appearance of the installer:** ‏**Light** או **Dark**.
- **Language of the installer:** איזו שפה של הפרויקט הקנבס מציג. טקסטים שמשתמשים במפתח עורכים את התרגום של השפה הזאת.
- **Undo** ו-**Redo**.
- **Reset this screen to default** (מוחק את הפריסה, הטקסטים וההגדרות שלכם למסך).
- **Real preview**, ראו בהמשך.

**Properties (המאפיינים, מימין).** מציג את מאפייני **Screen** (כותרת, טקסט מתחת לכותרת, **Show this screen**, מסגרת סביב התוכן, קובץ רישיון) או את **Selected element** עם **Content**, **Layout** ו-**Behavior**: תווית, רמז, חובה, פורמט מותר (pattern), ברירת מחדל, תנאי **Show only when (condition)** כמו `DB_AUTH = "SQL"`, וכן הלאה. לכל בקרה יש עזרה "?". **Property name** של שדה חייב להיות ייחודי ולהיכתב באותיות UPPER_CASE, ספרות וקווים תחתונים; Studio מציע שם מתוך התווית.

**Footer buttons (כפתורי הכותרת התחתונה).** בתחתית כל מסך יש footer עם Back, הכפתור הראשי (Next, Install, Finish...) ו-Cancel. בוחרים כפתור footer כדי לערוך אותו.

- אפשר להסתיר כפתורים מובנים, לא למחוק אותם. הכפתור הראשי הוא הדרך היחידה קדימה, ולכן אי אפשר להסתיר אותו, אבל אפשר לשנות את הטקסט שלו. **Reset the footer** מחזיר את ברירות המחדל.
- מוסיפים כפתור משלכם (עד 11 ב-footer). קובעים את **Button text**, **Side** (תחילת ה-footer או סופו), **Look** (Normal, Highlighted, Link), תנאי **Show when**, ואת **Action**:

| פעולה | מה היא עושה |
|---|---|
| **Open a web page** | פותחת כתובת `https` בדפדפן ברירת המחדל. **Test** פותח אותה בשבילכם. |
| **Run a program** | מפעילה תוכנית עם ארגומנטים. **Wait until it finishes** משאיר את המתקין על המסך עד שהיא מסתיימת. |
| **Go to a screen** | קופצת למסך לפי ה-id שלו. |
| **Copy text** | מעתיקה ללוח טקסט, או את הערך של מאפיין. |

במתקין הקלאסי הכפתורים האלה מושמטים (הבנייה מדווחת על כך כהודעת info בשם INS3142). רק המתקין המודרני מציג אותם.

**דפים מותאמים אישית.** שדות יכולים להיות text, password, number, port, נתיב תיקייה או קובץ, choice, checkbox, כתובת web או email. כל שדה הופך למאפיין ציבורי (public property), ולכן התקנות שקטות קובעות אותו בשורת הפקודה. כך נראה ה-YAML של דף מסד נתונים:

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

**מסכים סטנדרטיים** מתאימים אישית תחת `ui.screens`:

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

**Real preview ו-Test UI.** הקנבס הוא העתק בתוך הדפדפן. **Real preview** מציג את המסך כפי שהמתקין האמיתי מצייר אותו, כך שאפשר להשוות. **Test UI** בכותרת פותח את הדף הזה ומציג את הציור האמיתי של המסך הפתוח. התצוגה האמיתית מצוירת על ידי ה-language server וצריכה את ה-DLL הנייטיבי של המתקין. אם הוא חסר, Studio מציג את הפקודה לבנות אותו (`./src/Native/EmbeddedUi/build-native.ps1`). כדי לראות את התצוגה, למסך צריך שם שמורכב מאותיות, ספרות וקווים תחתונים.

מלכודות:

- אם `ui.style` הוא `none`, המשתמשים רואים רק פס התקדמות והמסכים האלה לא מוצגים. אם הוא `classic`, ההתקנה משתמשת בדיאלוגים הסטנדרטיים של Windows, והתצוגה המקדימה עדיין מראה את המראה המודרני.
- שדות לא מותרים בכל מסך. המעצב אומר לכם כשהנחה נדחית.
- שמרו על placeholders כמו `[ProductName]` שלמים בתרגומים.

### מראה ושפות (Look and languages)

למה זה טוב: איך המתקין נראה, ואילו שפות הוא מדבר.

| הגדרה | הערות |
|---|---|
| **Style** | **Modern (recommended)**: מראה עגול ועדכני עם הלוגו שלכם וכל שפה שמוסיפים; חוזר ל-Classic אם אינו מצליח לעלות. **Classic**: דיאלוגים סטנדרטיים של Windows, שפה אחת, בלי לוגו. **None**: רק פס התקדמות, בלי שאלות. |
| **Logo** | קובץ PNG, יחסי לפרויקט. מוצג בסגנון המודרני. |
| **Accent color** | ‏`#RRGGBB`. כפתורים ופס ההתקדמות. ריק עוקב אחרי צבע ההדגשה של Windows. |
| **Offer to start the program when finished** | תוכנית מותקנת; המסך האחרון מציג **Launch now**. |
| **Default language** ו-**Also offer** | המתקין בוחר לבד את השפה של ה-Windows של האדם, ומשתמש בברירת המחדל אם אין לו טקסטים בשפה הזאת. Classic משתמש רק בברירת המחדל. |
| **Change single texts** | מחליפים טקסט מובנה של המתקין בשפה אחת (למשל הכותרת של מסך ה-welcome). מחפשים בין הטקסטים המוכרים ואז משנים אחד. השאירו את `[ProductName]`, ‏`%PRODUCT%` ודומיהם כמו שהם. |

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

(שמות המפתחות באים מקובצי השפה, למשל `Eui.WelcomeTitle` לכותרת ה-welcome במתקין המודרני. השתמשו בחיפוש בדף הזה כדי למצוא את המפתח הנכון במקום לנחש.)

שפות מובנות: אנגלית, עברית, גרמנית, צרפתית, ספרדית, איטלקית, פורטוגזית (ברזיל), רוסית, ערבית, יפנית וסינית (מפושטת). ראו [שפות המתקין](../languages.md).

### תרגומים (Translations)

למה זה טוב: טקסטים משלכם שצריכים תרגום אחד לכל שפה. שורה אחת היא **text key**, עמודה אחת היא שפת מתקין. משתמשים במפתח כ-`${text:key}` בכל טקסט של מסכי ההתקנה.

- **Add a text key**, או הופכים טקסט שהוקלד למפתח מרשימת ההוספה ("Create a text key from this text") של כל שדה טקסט.
- **Only missing translations** מסנן למפתחות שחסרה בהם שפה. שפה בלי טקסט משלה מציגה את שפת ברירת המחדל במקומו.
- **Export CSV** ו-**Import CSV** מאפשרים למתרגמים לעבוד בגיליון אלקטרוני. עמודות שאינן שפה של הפרויקט מדולגות.
- מפתח שנכתב כערך יחיד (אותו דבר בכל שפה) מציג "same in every language".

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

## שינויים במערכת (System changes)

כל מה שהמתקין משנה במחשב מלבד העתקת קבצים. הכול הצהרתי (declarative), עם rollback. רוב הדפים הם רשימה: **Add** פריט, ממלאים את הכרטיס שלו, מסדרים מחדש או מסירים. לכל דף יש שורת פתיחה, ו-"?" ליד כל שדה. דפים מתקדמים דורשים **Show advanced** אלא אם כבר יש בהם תוכן.

| דף | למה הוא טוב | מפתחות YAML |
|---|---|---|
| **Services** | שירותי Windows שרצים ברקע. חשבונות וירטואליים (`NT SERVICE\Name`) הם ברירת המחדל המומלצת; תומך ב-delayed start, תלויות ופעולות recovery | `services` |
| **Registry and environment** | ערכי registry, עם עץ מפתחות וייבוא `.reg`, ומשתני סביבה (set, append, prepend; לכל משתמש או למערכת) | `registry`, `environment` |
| **Firewall and network** | כללי חומת אש (תוכנית, פורט, פרוטוקול, כיוון) וכתובות web שמורות (URL reservations) | `firewall`, `urlReservations` |
| **Scheduled tasks** | משימות ש-Windows מריץ לפי לוח זמנים, מקובץ XML של Task Scheduler | `scheduledTasks` |
| **Permissions** | מי רשאי לקרוא, לכתוב או להריץ מה אחרי ההתקנה: רמות פשוטות (`read`, `modify`, `full`), הרשאות מפורטות או SDDL גולמי. הרשאות מסוכנות (Everyone full control) מעוררות אזהרות | `permissions` |
| **Config files and scripts** | עריכות של קובצי JSON או XML מותקנים, וסקריפטים שרצים בהתקנה, בהסרה או בתיקון (LocalSystem כברירת מחדל) | `configEdits`, `scripts` |
| **Drivers** | דרייברים להתקנים שמתווספים עם `pnputil` | `drivers` |
| **Upgrades and properties** | איך גרסאות חדשות מחליפות ישנות, ומאפייני המתקין | `upgrade`, `properties` |
| **IIS** (advanced) | Application pools ואתרים. רק התקנות per-machine | `iis` |
| **SQL** (advanced) | סקריפטי SQL Server שרצים דרך ODBC בהתקנה, בתיקון ובהסרה | `sql` |
| **COM** (advanced) | מחלקות COM, type libraries וממשקים | `com` |
| **Fonts, certificates, INI and event logs** (advanced) | שינויי מערכת שנדרשים לעיתים רחוקות | `fonts`, `certificates`, `iniFiles`, `eventLogs`, `instrumentation` |
| **Instances** (advanced) | התקנת אותו מוצר יותר מפעם אחת במחשב | `instances` |

דוגמאות למה שהדפים האלה כותבים:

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

כששדה צריך מקום, חשבון או פורט, מוצע לו בורר: מקומות נפוצים ("The install folder", "Shared data of all users"), חשבונות (Users, Administrators, SYSTEM, ...), ופורטים שהמוצר כבר משתמש בהם.

### שדרוגים ומאפיינים (Upgrades and properties)

האפשרויות של **Upgrades** (מוצגות גם ב-Product): **Allow installing an older version over a newer one** (כבויה כברירת מחדל; רק ל-rollbacks שאתם שולטים בהם), **Allow reinstalling the same version as an upgrade** (כבויה כברירת מחדל), ו-**Previous release (MSI file)**, ה-baseline שאיתו ה-Upgrade Guard משווה. **When upgrading, replace** בוחר בין **All files (remove the old version first)**, ברירת המחדל, שמסירה את הגרסה הישנה לגמרי ומתקינה את החדשה מאפס, לבין **Only files that changed**, שמתקינה את הגרסה החדשה מעל הישנה ו-Windows Installer מחליף רק את הקבצים השונים. השתמשו באפשרות השנייה כשמשתמשים עורכים קבצים אחרי ההתקנה, למשל קובצי הגדרות ללא גרסה: העריכות שלהם נשמרות, וקובץ נחשב ששונה לפי מספר הגרסה שלו, או לפי התוכן אם אין לו גרסה. אי אפשר לשלב אותה עם התקנת גרסה ישנה מעל חדשה. בשדרוג, המתקין מציע את התיקייה של ההתקנה הקודמת. **Properties** הם הגדרות בעלות שם שהמתקין, או מי שמתקין, יכולים לשנות. מאפיינים ציבוריים הם UPPER_CASE ואפשר לקבוע אותם בשורת הפקודה של `msiexec`. מאפיינים נשמרים ב-MSI כטקסט רגיל, ולכן לעולם אל תשמרו שם סיסמאות או tokens.

מלכודות ב-System changes:

- סקריפטים רצים כ-LocalSystem, וסקריפט שנכשל מחזיר את ההתקנה לאחור. מה שהסקריפט שינה מבוטל רק אם נתתם לו סקריפט ביטול (undo).
- IIS דורש ש-IIS יהיה מופעל לפני ההתקנה. בהסרה מוסר רק מה שהמתקין יצר.
- SQL דורש שהשרת יהיה נגיש מהמחשב היעד. הסיסמה אף פעם לא נשמרת: חיבור מציין שם של מאפיין.

פרטים: [Scripts](../scripts.md), [IIS](../iis.md), [סקריפטי SQL](../sql.md), [COM](../com.md), [Instances](../instances.md), [Instrumentation](../instrumentation.md), [Drivers](../drivers.md), [Security](../security.md).

## בנייה והפצה (Build and distribute)

### תוצאות הבנייה (Build results)

למה זה טוב: מה הבנייה האחרונה ייצרה, מה השתבש ואיך לתקן. משתמשים ב-**Build MSI** בכותרת. בזמן ההרצה רואים "Step N of M". אחר כך:

- **Output files:** ה-Installer (MSI), תוכנית ה-Setup (setup.exe) כשיש, ודוח השדרוג (Upgrade report). לכל אחד כפתור **Open**.
- **Problems found:** ‏Errors, Warnings ו-Notes, ולכל אחד **Go to field** ו-**Show in YAML**.
- **Check the result:** ‏**Validate** של הפרויקט בלי לבנות, או **Test in Windows Sandbox**, שמתקין, מתקן ומסיר את ה-MSI האחרון שנבנה בתוך עותק חד-פעמי של Windows, ואז מציג מה נשאר אחרי ההסרה. שום דבר לא נוגע במחשב שלכם. הוא צריך את Windows Sandbox.

### חתימה (Signing)

חותמים על הקבצים ועל ה-MSI כדי ש-Windows יסמוך עליהם. חבילות לא חתומות מציגות אזהרת אבטחה בהתקנה. בוחרים ספק: certificate store, קובץ PFX, Azure Artifact Signing, או פקודה מותאמת. סודות אף פעם לא נכתבים לקובץ, רק השם של משתנה סביבה.

```yaml
signing:
  provider: pfxFile
  pfxFile: certs/codesign.pfx
  pfxPasswordEnv: CODESIGN_PFX_PASSWORD
  timestampUrl: http://timestamp.digicert.com
```

ראו [חתימה בפועל](#חתימה-בפועל) בהמשך ואת [Security](../security.md#signing-order).

### פורמטי פלט (Output formats)

מה עוד לייצר מלבד ה-MSI: חבילת Intune, קובצי manifest של winget, מדריך פריסה ל-IT (גם כ-PDF), software bill of materials (SBOM), תבנית PSAppDeployToolkit, קובץ תשובות (answer file), תבניות ADMX של Group Policy ו-MSIX.

```yaml
outputs:
  intune: true
  winget: true
  wingetPackageId: Acme.Agent
  guide: true
```

### עדכונים (Updates)

מאפשרים לעותקים מותקנים של המוצר למצוא ולהתקין גרסאות חדשות. updater קטן קורא feed חתום בפורמט JSON דרך https, בודק את החתימה ואת ה-hash של הקובץ, ומריץ את ה-MSI החדש כ-major upgrade.

```yaml
updates:
  feed: https://downloads.example.com/acme/stable/feed.json
  channel: stable
  checkOnStart: true
  publicKey: keys/update.pub.pem
```

ראו [עדכונים מובנים](../updates.md). את ה-feed יוצרים עם `installo feed`.

### פרופילים (Profiles)

Profiles משנים את המשתנים לכל בנייה, למשל ל-dev, ל-staging ול-prod. בוחרים אחד בזמן הבנייה (`installo build --profile prod`). ראו [Profiles](../profiles.md).

```yaml
variables:
  server: dev.example.com
profiles:
  prod:
    server: example.com
```

### כלים (Tools)

כלים נוספים שלא משנים את קובץ הפרויקט:

- **Analyze an install log.** בוחרים לוג verbose (`msiexec /l*v`) ומקבלים את השלב שנכשל, את השגיאה ומה לנסות, במילים פשוטות.
- **Import an existing installer** (WiX, MSI, Inno Setup ופרויקטי setup של Visual Studio).
- כלים ל-patches ול-feeds של עדכונים. ראו [למנהלי IT](../it-admins.md) ו-[עדכונים מובנים](../updates.md).

### ציפיות בדיקה (Test expectations)

מתקדם. בדיקות שרצות אחרי התקנת בדיקה ב-Windows Sandbox (`installo test`). בדיקה שנכשלת מכשילה את הטסט. הסוגים: קובץ או תיקייה קיימים (עם גרסה מינימלית), מפתח או ערך registry, שירות (רץ, נעצר, סוג הפעלה), תוכנית רצה (קוד יציאה, פלט), כתובת web מקומית עונה, פורט מאזין, קיצור דרך קיים, משתנה סביבה מוגדר. כל בדיקה רצה **אחרי** Install, Upgrade, Repair או Uninstall (ואחרי uninstall אפשר לדרוש שמשהו נעלם). ראו [בדיקות](../testing.md).

```yaml
expect:
  - service: AcmeSync
    status: running
  - http: http://localhost:8443/health
```

## משתנים, נכסים ומפתחות טקסט לעומק

תחביר אחד, `${...}`, לשלושה סוגים של ערכים בעלי שם:

| מה כותבים | מה זה | איפה מגדירים | מתי מוחלף |
|---|---|---|---|
| `${name}` | משתנה בנייה | Variables and assets, Profiles, `--var` | כשהפרויקט נקרא |
| `${asset:name}` | קובץ | Variables and assets | כשהפרויקט נקרא, לפי נתיב הקובץ |
| `${text:key}` | טקסט עם תרגום לכל שפה | Translations | במתקין המודרני: בזמן ריצה, בשפת המשתמש. במקומות אחרים: בזמן הבנייה, בשפת ברירת המחדל |

מובנים גם: ‏`${git.tag}`, ‏`${git.version}`, ‏`${git.commit}`, ‏`${git.shortCommit}`, ‏`${git.branch}` ו-`${env:NAME}`. כותבים `$${` כדי לקבל `${` מילולי. מאפייני MSI כמו `[ProductName]` ו-`[INSTALLDIR]` (בסוגריים מרובעים) הם דבר אחר ולא נוגעים בהם.

**בורר הערכים.** בשדות שמקבלים הפניות יש כפתור הוספה, או שלוחצים **Ctrl+Space**. הרשימה מקובצת: **Variables**, **Files (assets)**, **Texts (translatable)**, **Installer values**, **Answers from installer pages**, **Software found by requirements**, **Features**, **Services** ו-**Accounts**, ומסוננת למה שמתאים לשדה. הפניה שלא קיימת מקבלת אזהרה עם הצעה ("Did you mean..."). ב-YAML flow mapping צריך לשים מירכאות סביב ערך שמתחיל ב-`${`.

בדיקות: נכס או מפתח טקסט לא מוכר הם שגיאה עם הצעה (INS1137, INS1138). מפתח בלי תרגום לשפה של הפרויקט הוא אזהרה (INS3128). הכללים המלאים ב-[משתנים, נכסים וטקסטים](../variables-and-texts.md).

## מתקינים מרובי שפות וימין לשמאל

1. ב-**Look and languages** קובעים את **Default language** ומוסיפים שפות תחת **Also offer** (‏`ui.languages`). הראשונה היא ברירת המחדל.
2. בזמן ריצה המתקין המודרני בוחר שפה בסדר הזה: המאפיין `INSTALLO_LANG` (‏`msiexec /i app.msi INSTALLO_LANG=de`), אחר כך שפות התצוגה של Windows אצל המשתמש, ואחר כך שפת ברירת המחדל.
3. מוסיפים טקסטים משלכם כמפתחות ב-**Translations**.
4. במעצב מחליפים את **Language of the installer** כדי לבדוק כל שפה. עברית וערבית הופכות את המסכים לימין לשמאל, והפריסה מתהפכת.

![A custom page in Hebrew, right to left](../screenshots/custom-he-dark.png)

מלכודות: הסגנון classic משתמש רק בשפת ברירת המחדל. הסיכום והטבלאות של ה-MSI נכתבים פעם אחת, בשפת ברירת המחדל. שמרו על placeholders כמו `[ProductName]` ללא שינוי בכל תרגום. פרטים ב-[שפות המתקין](../languages.md).

## תנאים ומאפיינים

**Property (מאפיין)** הוא ערך בעל שם בתוך המתקין. מאפיינים ציבוריים (UPPER_CASE) אפשר לקבוע בשורת הפקודה, וזה מה שמאפשר התקנות שקטות:

```powershell
msiexec /i "Acme Agent-1.4.0-x64.msi" /qn DB_SERVER=sql01 DB_PORT=1433
```

**Condition (תנאי)** הוא ביטוי שהוא אמת או שקר, עם מאפיינים, `AND`, ‏`OR`, ‏`NOT` והשוואות. Studio משתמש בתנאים בתיבות "Show only when" בדפים, בשדות, בכפתורים ובסקריפטים, ובדרישות מותאמות אישית:

```
DB_AUTH = "SQL"
VersionNT64 AND NOT MsiNTProductType=1
```

טיפים: כל שדה בדף מותאם אישית הוא מאפיין ששמו כשם ה-**Property name** שלו. שימו `[PROPERTY]` בטקסט כדי להציג את הערך שלו. לעולם אל תשמרו סודות במאפיינים רגילים. שדות סיסמה הם מאפיינים מוסתרים.

## דרישות

השתמשו בחלק **System requirements** של [תוכנה נדרשת](#תוכנה-נדרשת-required-software) כדי לעצור את ההתקנה מוקדם, עם הודעה ברורה, כשהמחשב לא מתאים.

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

משתמשים בדיוק באחד מהבאים כדי למצוא תוכנה: registry, קובץ או מוצר. חבילת per-user לא יכולה לדרוש הרשאות מנהל. ראו [Requirements](../requirements.md).

## שדרוגים וגרסאות

שדרוג מחליף את הגרסה הישנה בחדשה. Installo תמיד כותב לוגיקה של major upgrade, ולכן זה עובד בלי צעדים נוספים אם מקפידים על שלושה כללים:

1. **שומרים את ה-upgrade code לתמיד.** בעזרתו Windows מוצא את המוצר הישן.
2. **מעלים את `product.version`** בכל שחרור. משתמשים בשלושה שדות.
3. **נותנים ל-Upgrade Guard את ה-MSI הקודם** (ה-baseline) כדי שידווח על שינויים ששוברים שדרוג, תיקון או הסרה: UpgradeCode ששונה, components שזזו, גרסאות קבצים נמוכות יותר, וכן הלאה.

```powershell
installo build --baseline releases\Acme-Agent-1.0.0-x64.msi
```

רשימת בדיקה לשחרור: שומרים את ה-MSI ששוחרר, מעלים את הגרסה, בונים עם ה-baseline, מריצים את בדיקת ה-Sandbox. ראו [שדרוגים](../upgrades.md).

## חתימה בפועל

הסדר חשוב, ו-Installo מקפיד עליו בשבילכם: קודם חותמים על הקבצים שבתוך החבילה, אחר כך בונים וחותמים על ה-MSI, אחר כך בונים וחותמים על `setup.exe` (אם יש) אחרון, ורק אז מחשבים hashes ל-Intune ול-winget.

לעולם אל תעשו commit לקובץ PFX או לסיסמה שלו. שמרו את ה-PFX ואת הסיסמה כסודות של ה-CI ומסרו ל-Installo רק את שם משתנה הסביבה. השתמשו בשרת timestamp כדי שהחתימה תישאר תקפה גם אחרי שהתעודה פגה. ראו [Security](../security.md) ואת ה-[Cookbook](../cookbook.md#signing-with-a-pfx-in-ci).

## בנייה ב-CI

Studio ושורת הפקודה משתמשים באותו תהליך, ולכן ה-CI בונה את מה שאתם בונים מקומית.

- **שורת פקודה.** מתקינים או בונים את הכלי, ואז `installo lint`, ‏`installo build --warnaserror`, ובאופן אופציונלי `installo validate` ו-`installo test`. קוד יציאה 0 הוא הצלחה, 1 אומר שגיאות, 2 הוא כשל בלתי צפוי. ‏`--format json` מדפיס אבחנות למכונות. ראו [הפניה ל-CLI](../cli.md).
- **MSBuild.** החבילות `Installo.Build` ו-`Installo.Sdk` בונות את ה-MSI כחלק מ-`dotnet build` או `dotnet publish`. ראו [MSBuild](../msbuild.md).
- **GitHub Action.** ב-repository הזה יש composite action לשימוש חוזר, בנתיב `.github/actions/installo-build`. הוא מתקין את הכלי ומריץ `installo build`. דוגמת שימוש:

```yaml
- uses: shirel11/installo/.github/actions/installo-build@main
  with:
    project: .
```

  ה-inputs כוללים `project`, ‏`output`, ‏`baseline`, ‏`no-sign`, ‏`warnaserror`, ‏`extra-args`, ‏`signing-env`, ‏`tool-version` ו-`tool-source`. ה-action מתקין את כלי ה-dotnet בשם `Installo.Cli`, שצריך להיות זמין מ-feed של NuGet ‏(`tool-source`) עד שתפורסם גרסה ראשונה.
- **Azure DevOps.** תוסף task נמצא ב-[`ci/azure-devops`](../../ci/azure-devops/README.md).

ה-CI של ה-repository עצמו (`.github/workflows/ci.yml`) בונה ובודק מקוד המקור ולא משתמש ב-action.

## פתרון בעיות

### קריאת אבחנות

לכל הודעה יש קוד, `INS` ועוד ארבע ספרות. הספרה הראשונה היא התחום: 1 ניתוח וסכמה, 2 מזהים, 3 בנייה, 4 שדרוג ו-lint, 5 חתימה, 6 פלטים, 7 בדיקת Sandbox, 8 ניתוח, 9 ייבוא. במצב טקסט הודעה נראית כך: `installo.yaml(12,1): error INS1002: Unknown key 'shortcut' ... Did you mean 'shortcuts'?`. חפשו כל קוד ב-[Diagnostics](../diagnostics.md). הודעות ICE (למשל `ICE03`) באות מהוולידטור של Microsoft.

- **Errors** מכשילות את הבנייה. **Warnings** לא, אלא אם משתמשים ב-`--warnaserror`. **Notes** הן לידיעה בלבד.
- ב-Studio שגיאות ואזהרות מופיעות בחלונית Problems יחד עם השדה לתיקון.

### מנתח הלוגים

כשהתקנה נכשלת, יוצרים לוג verbose ומנתחים אותו:

```powershell
msiexec /i "Acme Agent-1.4.0-x64.msi" /l*v install.log
installo log install.log
```

מקבלים את התוצאה, את השלב שנכשל, את הסיבה הסבירה, מה לנסות, קבצים שהיו בשימוש ואת השלבים האיטיים ביותר. סיסמאות בלוג מוסתרות. ב-Studio משתמשים ב-**Tools**, ואז **Analyze an install log**. עבור מוצר שכבר מותקן, `installo doctor` בודק את ה-MSI שבמטמון, components שבורים וגרסאות כפולות.

### טעויות נפוצות

| סימפטום | סיבה סבירה ותיקון |
|---|---|
| לקוחות מקבלים שני עותקים אחרי עדכון | ה-upgrade code השתנה. החזירו את הקוד המקורי |
| "Files not found" בבנייה | ה-source ב-`files` יחסי לקובץ ה-YAML. בדקו את שם התיקייה ושפרסמתם קודם |
| INS3026 או INS3028 או INS3040 | ה-DLLs הנייטיביים לא נבנו. הריצו את סקריפטי `build-native.ps1`, או קבעו את `INSTALLO_NATIVE_CA_DIR`, ‏`INSTALLO_EMBEDDED_UI_DIR`, ‏`INSTALLO_BOOTSTRAPPER_DIR` |
| אזהרת "לא חתום" בהתקנה (INS5101) | הוסיפו סעיף `signing`, או חתמו על הקבצים בעצמכם |
| התצוגה המקדימה האמיתית לא מופיעה | היא צריכה את ה-language server ואת ה-DLL של ה-embedded UI שנבנה |
| דוח השדרוג אומר "breaks upgrade" | קראו את הממצא INS4xxx. הוא מציין את השינוי ואת התיקון |
| סיסמה מופיעה בלוג ההתקנה | מעבירים אותה כמאפיין בשורת הפקודה, אף פעם לא כמאפיין קבוע ב-YAML |
| ההתקנה נכשלת עם שגיאה 1603 | הריצו `installo log` על לוג verbose |
| דרישה חוסמת את ההתקנה | ההודעה שמוצגת למשתמש היא זו שכתבתם בדף Required software |

## שאלות נפוצות

**האם צריך WiX או את ה-Windows SDK?** בלי WiX בכלל. ה-Windows SDK משמש רק לולידציית ICE ולחתימה, ו-Installo מוצא אותו בעצמו.

**אפשר לערוך את ה-YAML ביד ועדיין להשתמש ב-Studio?** כן. Studio קורא את אותו קובץ, שומר את ההערות ואת סדר המפתחות, ומציג בעיות בטקסט שכתבתם.

**איפה שמים סודות?** לעולם לא ב-YAML. משתמשים במשתני סביבה לחתימה, ובמאפיינים שמועברים בשורת הפקודה לסיסמאות בזמן ההתקנה.

**למה המתקין שלי לא הציג מסך רישיון?** מסך הרישיון מופיע רק כשמוגדר קובץ רישיון ב-Product.

**אפשר לנסות בלי להתקין על המחשב שלי?** כן: `installo test`, או **Test in Windows Sandbox**. ראו [תחילת עבודה](getting-started.md#6-לנסות-בבטחה).

**יש גרסה להורדה?** עדיין לא. בונים מקוד המקור, ראו [תחילת עבודה](getting-started.md).

**איך עוברים מ-WiX או מ-Inno Setup?** הפקודות `installo import wix`, ‏`installo import inno`, ‏`installo import msi` ו-`installo import vdproj` כותבות `installo.yaml` ראשון ודוח על מה שלא ניתן היה למפות. ראו [מעבר מ-WiX](../migrating-from-wix.md).

## מילון מונחים

| מונח | במילים פשוטות |
|---|---|
| **MSI** | פורמט הקובץ ש-Windows Installer משתמש בו. מסד נתונים של טבלאות ועוד cabinet של קבצים |
| **Windows Installer** | שירות Windows שקורא MSI ומתקין, מתקן, משדרג ומסיר תוכנה |
| **Feature** | חלק מהמוצר שהמשתמש יכול לבחור להתקין או לדלג עליו. מוצג כ-"Optional parts" ב-Studio |
| **Component** | היחידה הקטנה ש-Windows עוקב אחריה, בדרך כלל קובץ או הגדרה אחת. Installo מייצר אותם |
| **Key path** | הקובץ או הערך היחיד ב-component ש-Windows בודק כדי להחליט אם ה-component תקין |
| **Property** | ערך בעל שם בתוך המתקין. מאפיינים ב-UPPER_CASE הם ציבוריים ואפשר לקבוע אותם בשורת הפקודה |
| **Condition** | ביטוי אמת או שקר על מאפיינים, לשימוש בהצגת דף או בהרצת שלב |
| **ProductCode** | GUID שמזהה גרסה מדויקת אחת של המוצר |
| **Upgrade code** | GUID שמזהה את המוצר בכל הגרסאות. נוצר פעם אחת, לא משתנה לעולם |
| **Major upgrade** | שדרוג שמסיר את הגרסה הישנה ומתקין את החדשה. זה מה ש-Installo כותב |
| **Per-machine ו-per-user** | התקנה לכל המשתמשים (דורשת מנהל) או למשתמש אחד (בלי מנהל) |
| **ICE** | ‏Internal Consistency Evaluators: הכללים של Microsoft ל-MSI תקין. רצים בכל בנייה |
| **Cabinet (CAB)** | הארכיון הדחוס בתוך ה-MSI שמחזיק את הקבצים שלכם |
| **Custom action** | קוד שהמתקין מריץ במהלך ההתקנה, כמו כלל חומת אש או סקריפט |
| **Transform (MST)** | קובץ קטן שמשנה MSI בזמן ההתקנה, בשימוש מנהלי IT |
| **Patch (MSP)** | חבילה שמעדכנת מוצר מותקן בלי התקנה מחדש מלאה |
| **Bootstrapper (setup.exe)** | תוכנית קטנה שמתקינה קודם דרישות קדם ואז מריצה את ה-MSI |
| **Prerequisite** | תוכנה שהאפליקציה שלכם צריכה, כמו ה-.NET runtime |
| **Baseline** | ה-MSI הקודם ששוחרר, שאיתו ה-Upgrade Guard משווה |
| **Sandbox** | ‏Windows Sandbox, עותק חד-פעמי של Windows לבדיקות בטוחות |
| **Diagnostic** | הודעה עם קוד `INSxxxx`, מקום בקובץ והסבר |

</div>
