# Installo: תוכנית מוצר v1.0

> טיוטה 2, 2026-12-14. פרויקט אישי וקוד פתוח (Apache-2.0).
> המטרה: ישר ל-v1.0 Production, בלי MVP ציבורי.
> מחירים ופרטי רישוי של מתחרים צריך לאמת לפני שמסתמכים עליהם.

---

## 1. השורה התחתונה

- **הפער בשוק:** מפתחים ו-IT צריכים MSI ארגוני אמין, אבל כל אפשרות קיימת נופלת במקום אחר:
  - WiX: קשה. מאז 2025 יש לו חובת תשלום (OSMF) לשימוש מסחרי, וגרסה ששוברת תאימות כל שנה.
  - VS Installer Projects: קפוא ומוגבל.
  - Advanced Installer ו-InstallShield: יקרים וכבדים.
- **ההבטחה:** קובץ הגדרה פשוט נכנס, ויוצא MSI חתום שעבר בדיקות, עם ממשק ברמה של מוצר מסחרי, מוכן ל-Intune ול-winget, ושהשדרוגים שלו עובדים לנצח.
- **החלטות קיימות:**
  - קוד פתוח.
  - מנוע משלנו מעל `msi.dll` ו-`cabinet.dll`, בלי WiX.
  - קהל: מפתחים וגם IT.
  - קודם הליבה וה-CLI, אחר כך תוסף VS.
  - תמיכה מ-Windows 10 ו-Server 2016 ומעלה, x64 ו-ARM64 (x86 אופציונלי).

---

## 2. מצב השוק (תקציר)

| כלי | מחיר (בערך) | חוזק | חולשה |
|---|---|---|---|
| WiX v7 / HeatWave | חינם, עם OSMF מעל כ-10K$ הכנסה. FireGiant מתחיל ב-6,500$ לשנה | כיסוי מלא, טקסט, CI | XML קשה, אין עורך ויזואלי, Harvest מתקדם בתשלום, ממשק Burn דורש WPF, שבירת תאימות כל שנה |
| Advanced Installer | 349$ עד 3,099$ למשתמש לשנה | הכי מקיף, GUI | ממשק עמוס, פיצ'רים נעולים לפי מהדורה |
| InstallShield | אלפי $, רק מנוי | עומק ותיק | יקר ומיושן |
| VS Installer Projects | חינם | פשוט | קפוא, CI כואב |
| EMCO / Master Packager | בינוני | Repackaging ל-IT | לא למפתחים |
| MSIX | חינם | נקי | אין Drivers, Services מלאים או HKLM |
| Inno / NSIS / Velopack | חינם | פשוט | לא MSI, וארגונים לא אוהבים |
| כלים חדשים עם AI (2026) | ? | Repackaging | מכוונים רק ל-IT |

**מגמות שמשפיעות על המוצר:**
- Intune ו-winget הם יעד חובה.
- תעודת חתימה תקפה עד 460 יום, והמפתח חייב להיות ב-HSM או בענן (Azure Artifact Signing).
- ARM64 גדל.
- גוברת הדרישה ל-SBOM ולשרשרת אספקה מאובטחת.
- CI בענן.

---

## 3. עקרונות המוצר

1. **ברירת מחדל נכונה לכל דבר.** המתקדמים משנים, המתחילים לא צריכים לדעת שהאפשרות קיימת.
2. **אי אפשר לבנות MSI שבור.** חוקי Components, חוקי שדרוג ו-ICE הם שגיאת בנייה.
3. **מקור אמת אחד בטקסט** (`installer.yaml` עם JSON Schema). ה-GUI ב-VS רק עורך אותו.
4. **בנייה עצמאית:** CLI ו-MSBuild, בלי VS ובלי WiX, גם על build agent נקי.
5. **הצהרתי לפני Custom Actions.** כל פעולה מובנית כוללת Rollback.
6. **דטרמיניסטי:** אותו קלט נותן אותו MSI, כולל GUIDs יציבים.
7. **יציבות לטווח ארוך:** פורמט ה-YAML מקבל גרסה ונשאר תואם אחורה. אין שבירה שנתית כמו ב-WiX.
8. **שקיפות מלאה:** לכל החלטה שהמנוע מסיק יש הסבר (`installo explain`).

---

## 4. ממשק ההתקנה: ברמה מקצועית

### 4.1 ההחלטה הטכנית: Embedded UI
טבלאות ה-Dialog הרגילות של MSI מוגבלות: פקדים בסיסיים, ביטמפים ומראה של Windows XP. לכן הממשק בנוי משתי שכבות:

| שכבה | מה זה | מתי רץ |
|---|---|---|
| **Embedded UI handler** (Windows Installer 4.5 ומעלה, טבלת `MsiEmbeddedUI`) | DLL native ב-C++ **בתוך ה-MSI עצמו**, שמצייר ממשק מודרני ומקבל את כל הודעות ההתקנה | התקנה רגילה עם לחיצה כפולה על ה-MSI |
| **MSI Dialogs מחוללים** | אותם מסכים בטבלאות MSI, במראה נקי ככל האפשר | גיבוי: `/qr`, ומקרה שבו ה-Embedded UI לא נטען |
| התקנה שקטה | `/qn` | ללא ממשק בכלל, וחייב לעבוד באותה צורה בדיוק |

- **היתרון:** MSI אחד עם ממשק מודרני, בלי EXE עוטף. ארגונים מקבלים MSI "אמיתי".
- **אותו מנוע ציור משמש גם את ה-Bootstrapper**, כשיש Prerequisites. כך יש חוויה אחידה.
- **טכנולוגיה:** Win32 native עם Direct2D ו-DirectWrite. בלי .NET ובלי WebView, כי ממשק התקנה לא יכול להיות תלוי ברכיב שאולי לא מותקן. הנפח הצפוי קטן מ-1MB.

### 4.2 עיצוב וחוויה
- **Theme מערכת:**
  - Light ו-Dark אוטומטי לפי Windows.
  - Accent color.
  - רקע Mica ב-Windows 11, ונפילה חלקה ב-Windows 10.
- **מיתוג בלי קוד:** לוגו, צבעים, גופן, תמונת צד או כותרת, ואייקון, כולם מוגדרים ב-YAML. תבניות מוכנות: Modern, Classic, Minimal ו-Enterprise.
- **Per-monitor DPI** (100% עד 300%), גרפיקה וקטורית (SVG).
- **RTL מלא** לעברית ולערבית, כולל היפוך פריסה.
- **נגישות:**
  - UI Automation ל-Screen readers.
  - ניווט מלא מהמקלדת ו-Accelerators.
  - High contrast.
  - יעד: WCAG 2.1 AA.
- **אנימציות עדינות** שמכבדות את ההגדרה "הפחת אנימציות" של Windows.
- **שפות:** כ-20 שפות מובנות, כולל עברית. בחירה אוטומטית לפי שפת המערכת, עם אפשרות החלפה.

### 4.3 המסכים
| מסך | פרטים |
|---|---|
| Welcome | שם, גרסה, לוגו. **זיהוי מצב:** התקנה חדשה, שדרוג מגרסה X (עם מה חדש), או גרסה חדשה יותר כבר מותקנת (חסימה מנומסת) |
| License | RTF או Markdown, תיבת "מסכים", הדפסה ושמירה |
| בדיקות מקדימות | מערכת הפעלה, ארכיטקטורה, מקום בדיסק, Prerequisites (.NET ו-VC++), אתחול ממתין, פורטים תפוסים. כל בדיקה מסומנת ✓ או ✗ עם הסבר ופתרון |
| סוג התקנה | Typical, Custom או Complete (אופציונלי) |
| Features | עץ רכיבים עם תיאור, גודל ונפח בכל כונן, ובחירת "התקן הכל / לפי דרישה / לא" |
| תיקייה | בחירה עם בדיקת הרשאות ומקום, ואזהרה על נתיב ארוך |
| **מסכי הגדרה מותאמים** | נבנים ב-YAML, בלי קוד (ראו 4.4) |
| Scope | "לכל המשתמשים" עם אייקון UAC, או "רק לי" בלי הרשאות מנהל |
| Ready | סיכום כל הבחירות, וכפתור Install עם מגן UAC רק אם צריך הרשאות |
| Progress | פס התקדמות אמיתי (לפי ticks של MSI), הפעולה הנוכחית, הערכת זמן, וביטול עם Rollback |
| Files in use | אינטגרציה עם Restart Manager: רשימת אפליקציות פתוחות ו"סגור אוטומטית" |
| Finish | הצלחה, "הפעל עכשיו", פתיחת Readme, ודרישת אתחול אם צריך |
| Error | הודעה בשפה אנושית ("פורט 8080 תפוס על ידי X") במקום "Error 1603", עם קישור ללוג וכפתור "העתק פרטים" |
| Maintenance | Modify, Repair או Remove מתוך "הוספה/הסרה של תוכניות" |
| הסרה | שאלה אופציונלית "למחוק גם הגדרות ונתוני משתמש?" |

### 4.4 בונה מסכים הצהרתי
```yaml
pages:
  - id: database
    title: חיבור לבסיס נתונים
    when: feature.Server          # מוצג רק אם ה-Feature נבחר
    fields:
      - { id: DB_SERVER, label: שרת, type: text, default: localhost, required: true }
      - { id: DB_AUTH,   label: אימות, type: choice, options: [Windows, SQL] }
      - { id: DB_USER,   type: text,     when: DB_AUTH == SQL }
      - { id: DB_PASS,   type: password, when: DB_AUTH == SQL, secret: true }
    actions:
      - { label: בדוק חיבור, run: test-sql }   # בדיקות מובנות: SQL, HTTP, פורט, תיקייה, AD user
```
- **סוגי שדות:** text, password, number, port, path, choice, checkbox, combo, service-account, certificate-picker, url ו-email.
- **ולידציה:** regex, טווח, ובדיקות מובנות.
- **כל שדה הופך אוטומטית ל-Public property** שאפשר להעביר בהתקנה שקטה (`DB_SERVER=x`), ומתועד במדריך ה-IT (ראו סעיף 7).
- **סודות** מסומנים ב-MsiHiddenProperties, לא נכתבים ללוג ולא נשמרים ברג'יסטרי.

---

## 5. הרשאות ואבטחה

### 5.1 היקף התקנה והרשאות מנהל
- **Per-machine, Per-user ו-Dual-purpose**, עם הגדרה אוטומטית של ALLUSERS, MSIINSTALLPERUSER, ביט ההרשאות ותיקיות היעד.
- **הרשאות מנהל רק כשצריך:** המנוע מנתח את החבילה ומתריע אם התקנה Per-user דורשת בטעות הרשאות מנהל, למשל בגלל כתיבה ל-HKLM.
- **Linter** שחוסם תוכן Per-user בתוך חבילה Per-machine. זה מונע את בעיית ה-Self-repair.

### 5.2 חשבונות שירות
| אפשרות | הערה |
|---|---|
| LocalService / NetworkService / LocalSystem | אזהרה על LocalSystem ("השתמש בהרשאה מינימלית") |
| **Virtual account** (`NT SERVICE\Name`) | ברירת המחדל המומלצת |
| gMSA | לסביבת דומיין |
| משתמש דומיין או מקומי | סיסמה כ-secret. מוענקת אוטומטית הזכות "Log on as a service" |
| Recovery | הפעלה מחדש אחרי כישלון, השהיה, ו-Delayed start |

### 5.3 הרשאות על משאבים (ACL)
הגדרה ידידותית, שהמנוע מתרגם ל-SDDL דרך `MsiLockPermissionsEx`:
```yaml
permissions:
  - { path: "[INSTALLDIR]logs", grant: { Users: modify, "NT SERVICE\\AcmeAgent": full } }
  - { registry: "HKLM\\Software\\Acme", grant: { Users: read } }
  - { service: AcmeAgent, grant: { Users: start-stop } }
  - { urlacl: "http://+:8080/", user: "NT SERVICE\\AcmeAgent" }
  - { certificate: "CN=Acme", privateKey: { "NT SERVICE\\AcmeAgent": read } }
```
- **סוגי משאבים:** תיקיות, קבצים, רג'יסטרי, שירותים, URL reservations (http.sys), מפתחות פרטיים של תעודות, Named pipes, Event log sources ו-Performance counters.
- **Linter:**
  - Everyone עם Full.
  - כתיבה של Users לתיקיית Program Files.
  - שירות שרץ כ-SYSTEM עם תיקייה שאפשר לכתוב אליה (מסלול נפוץ להסלמת הרשאות).

### 5.4 אבטחת החבילה
- **חתימה של הכל:** כל EXE ו-DLL בפנים, ה-MSI, וה-Bootstrapper, עם RFC 3161 timestamp ו-SHA-256.
- **ספקי חתימה:** Azure Artifact Signing, תעודה מקומית, HSM או Key Vault, או פקודה חיצונית.
- **אזהרה על כל binary לא חתום** בחבילה.
- **שרשרת אספקה:** SBOM (CycloneDX ו-SPDX), SLSA provenance, ו-build הדטרמיניסטי עם hash להשוואה.
- **בטיחות Custom Actions:** בלי VBScript או JScript (מיקרוסופט מוציאה אותם משימוש), ובלי הרצה מתיקיית Temp שאפשר לכתוב אליה.
- **תאימות ל-AppLocker ו-WDAC:** הכל חתום ונטען מנתיבים מוגנים.

---

## 6. יכולות ההתקנה (כל מה ש-v1.0 כולל)

### קבצים ומבנה
- Harvest מפרויקט .NET (publish profile), מתיקייה או מ-glob, מחדש בכל build.
- **זיהוי אוטומטי:**
  - Runtime של .NET מתוך `runtimeconfig.json`.
  - VC++ לפי ה-imports של קבצי ה-PE.
  - DLL בארכיטקטורה לא תואמת.
  - COM, ותיקיות שהאפליקציה כותבת אליהן.
- Features ו-sub-features, Conditions, ו-Merge modules (צריכה וגם יצירה).

### מערכת
- Shortcuts (Start, Desktop, Startup) כולל AppUserModelID ו-Toast activator.
- Registry, משתני סביבה (append/prepend), File associations, Protocol handlers (`acme://`), ו-Context menu.
- Windows Services ו-Scheduled tasks (כולל Triggers ו-Rollback).
- Firewall rules, תעודות (Store, PFX), ו-Fonts.
- עריכת XML, JSON, INI ו-`appsettings.json`, עם שמירת שינויים של המשתמש בשדרוג.
- COM ו-Registration-free COM.
- Event log sources, Performance counters ו-ETW manifests.
- IIS (אתר, App pool, Bindings, HTTPS), ושירות Kestrel ל-ASP.NET Core.
- SQL scripts (SQL Server, ואחר כך PostgreSQL), עם הרצה אידמפוטנטית וגרסאות.
- Drivers דרך pnputil, חתומים.
- PowerShell (`.ps1`) כ-Custom action מבוקר, עם Rollback script, לוג וטיימאאוט.

### שדרוגים וגרסאות
- Major upgrade אוטומטי וחסימת Downgrade.
- **שמירת נתונים בשדרוג:** קבצי config, נתוני משתמש ו-Properties קודמים (המערכת זוכרת מה המשתמש בחר בהתקנה הקודמת).
- **Upgrade guard:** השוואה מול ה-MSI הקודם שחוסמת שינוי GUID, הזזה של Component, UpgradeCode אחר או גרסה שלא עלתה.
- Minor upgrades ו-Patches (MSP).
- **Multi-instance:** כמה מופעים של אותו שירות על אותה מכונה.

### Prerequisites ו-Bundle
- Bootstrapper EXE native (Per-monitor DPI, אותו Theme) עם קטלוג מובנה: .NET 6 עד 10 (Desktop, ASP.NET), VC++ 2015 עד 2022, WebView2, SQL Express, Windows App SDK ו-ODBC.
- הורדה מהאינטרנט או חבילה Offline מלאה, עם בדיקת hash וחתימה על כל הורדה.
- **אזהרה מתוכננת:** MSI לא יכול להתקין MSI אחר, ולכן Prerequisites מחייבים EXE.

### עדכונים (מובנה וקוד פתוח)
- **Update service אופציונלי:** feed (JSON) שהאפליקציה בודקת דרך NuGet קטן (`Installo.Updater`). העדכון מוריד MSI חתום ומריץ Major upgrade.
- ערוצים: stable, beta. תמיכה ב-Delta דרך MSP.
- בלי שרת חובה: ה-feed יכול לשבת ב-GitHub Releases, ב-Azure Blob או בכל שרת קבצים.

---

## 7. פלטים ופריסה ארגונית
מפרויקט אחד יוצאים:
- `.msi`, ו-`.exe` כשיש Prerequisites.
- `.intunewin`, כולל Detection rule, פקודות install ו-uninstall ומטא-דאטה.
- winget manifest, ו-PR אוטומטי ל-winget-pkgs (אופציונלי).
- MSIX כשאפשר, עם דוח מה לא נתמך.
- **MST generator:** IT מגדירים Properties ויוצאים עם Transform מוכן.
- **Answer file:** הרצה של הממשק במצב "הקלטה" שמוציאה קובץ Properties להתקנה שקטה.
- **מדריך פריסה ל-IT שנוצר אוטומטית** (Markdown ו-PDF):
  - פקודות שקטות וכל ה-Properties.
  - קודי יציאה.
  - Detection rule, נתיבים, שירותים, פורטים, Firewall והרשאות.
  - דרישות מערכת.
- תבנית PSADT (אופציונלי), ADMX ל-Group Policy להגדרות האפליקציה, ו-Chocolatey ו-Scoop (בהמשך).

---

## 8. איכות ובדיקות (המובנות במוצר)
- **Linter:** חוקי Components, ICE (MsiVal2 ו-darice.cub), חוקי הרשאות, נתיבים ארוכים, binaries לא חתומים ו-Upgrade guard.
- **Test harness** (`installo test`):
  - מריץ ב-Windows Sandbox או Hyper-V את המטריצה: התקנה, תיקון, Modify, שדרוג מ-N-1 ו-N-2, הסרה, Rollback מאולץ, שקט מול UI, Per-user מול Per-machine, ו-Win10, Win11 ו-Server.
  - **System diff** לפני ואחרי: קבצים, רג'יסטרי, שירותים, משימות ו-ACL. מוכיח שההסרה נקייה.
  - **Assertions ב-YAML:** `expect: { service: AcmeAgent, status: running }`.
  - עובד גם ב-GitHub Actions.
- **מנתח לוגים** (`installo log analyze`): מוצא בלוג `/l*v` את השורה שנכשלה ומסביר אותה. בהמשך גם עם AI.
- **Doctor** (`installo doctor`): בודק מוצר מותקן על מכונה. מה חסר, Cache של MSI, רג'יסטרי שבור.

---

## 9. חוויית המפתח

### CLI
`init` (wizard ו-templates), `build`, `lint`, `test`, `sign`, `explain`, `diff v1.msi v2.msi`, `log analyze`, `doctor`, `import` (מ-WiX, `.vdproj`, Inno ו-Advanced Installer `.aip`, ברמה מיטבית), ו-`repackage` (צילום מצב לפני ואחרי, שמומר ל-YAML, בשביל IT).

### Templates
WPF, WinForms, WinUI 3, Windows Service, ASP.NET Core (IIS ו-Kestrel), Worker, Console tool, VSTO/Office add-in, ו-C++ app.

### תוסף Visual Studio (2022 ו-2026)
- פרויקט `.installoproj` ב-Solution, והפניה לפרויקטים אחרים לצורך Harvest.
- **עורך ויזואלי:** טפסים לכל אזור, עם סנכרון דו-כיווני ל-YAML.
- **Live preview של מסכי ההתקנה בתוך VS** (אותו מנוע ציור), עם החלפת שפה ו-Theme.
- Squiggles מה-Linter, IntelliSense מה-Schema, ו-Quick fixes.
- כפתורים: "Run in Sandbox", "Install / Uninstall locally" ו-"Open log".
- VS Code: אותו עורך ויזואלי (Custom editor), ובנוסף אפליקציה עצמאית (Installo Studio) לאנשי IT בלי VS. Rider: בהמשך.
- **התכנון המלא של העורך (Installo Studio):** [docs/STUDIO.md](docs/STUDIO.md).

### Studio: שיפורי חוויה (משוב 2026-12-14)
- **פרויקט חדש מתוך פרויקט קיים:** ייבוא `.sln`, `.slnx`, `.csproj`, `.vbproj` או `.fsproj`. השם, היצרן, הגרסה, קובץ ה-EXE, האייקון, תיקיית ה-publish וסוג האפליקציה (שירות, ASP.NET) נשלפים אוטומטית.
- **אשף פתיחה עם דילוג:** מקור, מוצר, קבצים, קיצורי דרך ומסכים. כל שלב ממולא מראש ואפשר לדלג עליו.
- **Advanced:** הבלוק לא נפתח (תוקן).
- **קבצים:** זיהוי אוטומטי של תיקיית הפלט. כברירת מחדל כל הקבצים נכנסים ישירות לתיקיית ההתקנה, בלי תת-תיקיות. הסבר ברור מה עושים בכל צד.
- **קיצורי דרך:** זיהוי אוטומטי של שם, EXE ואייקון. ברירת מחדל: שולחן עבודה ותפריט התחל.
- **מסכי ההתקנה:** מסך אחד שמראה את רצף המסכים, מאפשר להפעיל ולכבות כל מסך, לערוך מסכים מותאמים, ומציג תצוגה מקדימה חיה (`installo/preview`).

### CI
- GitHub Action ו-Azure DevOps task רשמיים.
- `dotnet tool` ו-NuGet MSBuild SDK.

### Build profiles
- משתנים לפי סביבה (dev, staging, prod).
- Build variables מ-Git (tag ו-commit).

---

## 10. ארכיטקטורה

```
installer.yaml ─► Parser+Schema ─► Model ─► Inference (defaults) ─► Rules/Lint ─► MSI Writer ─► Sign ─► Outputs
                                                                                  │  (msi.dll + cabinet.dll)
UI Theme+Pages ─► Embedded UI DLL (C++/D2D) ───────────────────────────────────────┘
VS Extension / CLI / MSBuild ─► Core API
```

| רכיב | טכנולוגיה |
|---|---|
| Core (מודל, חוקים, כתיבה) | .NET 10, ספרייה אחת עם API ציבורי |
| MSI ו-CAB | P/Invoke ל-`msi.dll` ול-`cabinet.dll` |
| Custom actions מובנים | C++ native, DLL לכל ארכיטקטורה (x86, x64, ARM64) |
| Embedded UI ו-Bootstrapper | C++ ו-Direct2D/DirectWrite, ללא תלויות |
| CLI | `dotnet tool` (וגם קובץ self-contained יחיד) |
| VS Extension | VisualStudio.Extensibility (out-of-proc) |
| Test harness | Windows Sandbox ו-Hyper-V PowerShell |

### מבנה הריפו (מתוכנן)
```
src/Core  src/Cli  src/MsBuild  src/Native/CustomActions  src/Native/UI  src/Native/Bootstrapper
src/VisualStudio  src/Updater  schema/  templates/  tests/{Unit,Golden,Integration}  docs/
```

---

## 11. הנדסה ברמת Production
- **בדיקות:**
  - Unit.
  - **Golden tests:** השוואה של טבלאות ה-MSI ל-snapshot.
  - ICE על כל דוגמה.
  - Integration על מטריצת VM (Win10 22H2, Win11 24H2 ו-25H2 על x64 ו-ARM64, Server 2016, 2019, 2022 ו-2025).
  - Fuzzing של ה-parser.
- **CI:** GitHub Actions, עם runners של Windows x64 ו-ARM64.
- **השחרורים שלנו:** חתומים, SBOM, ו-Installo בונה את המתקין של עצמו (Dogfooding).
- **גרסאות:** SemVer. גרסת Schema נפרדת עם התחייבות לתאימות אחורה.
- **תיעוד:** אתר docs (Quick start, Cookbook לכל תרחיש, Reference מלא מה-Schema, מדריכי מעבר מ-WiX ו-vdproj).
- **קהילה:** CONTRIBUTING, SECURITY.md (דיווח פרטי), Code of Conduct, Issue templates ו-Discussions.
- **פרטיות:** אפס טלמטריה כברירת מחדל.

---

## 12. מה אתה לא יודע שאתה לא יודע
1. **השדרוג הוא החלק הקשה.** הבעיות מתגלות בגרסה 2. לכן חייבים Upgrade guard.
2. **רק 3 השדות הראשונים בגרסה נספרים** (`1.2.3.4` ו-`1.2.3.5` הן אותה גרסה). המקסימום הוא 255.255.65535.
3. **UpgradeCode הוא לכל החיים.** אם הוא אובד, אין שדרוג אצל הלקוחות הקיימים.
4. **קבצים בלי גרסה** לא מוחלפים אם המשתמש שינה אותם. קובץ עם אותה גרסה לא מוחלף גם אם התוכן שונה.
5. **Custom action מסוג Deferred לא רואה Properties.** Custom action שנמצא ב-UI sequence לא רץ בהתקנה שקטה.
6. **Intune מריץ כ-SYSTEM ובלי UI.** לכן גם ה-Embedded UI חייב להיות "קישוט" בלבד, וכל הלוגיקה צריכה להיות ב-Execute sequence.
7. **MSI לא מתקין MSI אחר.** Prerequisites מחייבים Bootstrapper.
8. **Self-repair:** Shortcut מסוג Advertised או KeyPath ב-HKCU גורמים ל"Windows Installer מתקין..." אצל משתמשים אחרים.
9. **MSI אחד לכל פלטפורמה.**
10. **Properties ציבוריים חייבים אותיות גדולות**, וסודות חייבים MsiHiddenProperties.
11. **סדר חתימה:** קודם ה-binaries בפנים, אחר כך ה-MSI, ורק אז hash. התעודה מחזיקה עד 460 יום.
12. **SmartScreen** מזהיר גם על MSI חתום, עד שנבנה מוניטין.
13. **קודי יציאה:** 3010 הוא הצלחה שדורשת אתחול. 1618 אומר שהתקנה אחרת רצה. 1603 מחייב לוג.
14. **`C:\Windows\Installer`** מחזיק עותק של ה-MSI. בלעדיו אי אפשר להסיר.
15. **MSIX הוא לא תחליף מלא.**
16. **Embedded UI** רץ רק במצב Full UI, חייב לטפל בכל סוגי ההודעות של MSI, ואסור לו לקרוס. קריסה שלו היא כישלון התקנה. לכן ה-DLL הזה הוא הקוד הקריטי ביותר במוצר.
17. **VBScript יוצא משימוש ב-Windows.** כל MSI ישן עם Script CA ישבר בעתיד.
18. **"Log on as a service"** לא ניתן אוטומטית למשתמש רגיל, ובלעדיה השירות לא יעלה.
19. **URL ACL:** שירות שמאזין ל-HTTP בלי הרשאת http.sys ייכשל עם Access denied.
20. **עברית:** codepage 1255, דגלי RTL, וגופן שתומך. במסך Error זה גם עניין של הודעות מערכת.
21. **נגישות:** ממשק התקנה של מוצר שנמכר לממשלה או לארגונים גדולים חייב לעמוד בתקן (Section 508 או EN 301 549).

---

## 13. סיכונים
| סיכון | הפחתה |
|---|---|
| היקף v1.0 גדול מאוד | פיתוח פנימי במסלולים מקבילים. **אין MVP ציבורי, אבל יש אבני דרך פנימיות שנבדקות על פרויקט אמיתי** |
| Embedded UI קורס ומפיל התקנה | Fuzz של הודעות, נפילה אוטומטית ל-MSI Dialogs, ובדיקות על כל מטריצת ה-OS |
| המנוע שלנו מפספס מקרה קצה ב-MSI | ICE של מיקרוסופט כשופט, Golden tests מול MSI שנבנו ב-WiX ככלי השוואה |
| תמיכה בקהילה | מנתח לוגים, הודעות שגיאה ברורות ו-Cookbook |
| קוד פתוח בלי מימון | GitHub Sponsors, ובהמשך תמיכה ארגונית בתשלום |

---

## 14. מסלולי פיתוח ל-v1.0 (הערכה: מפתח אחד מנוסה ועם AI, 9 עד 12 חודשים)
| מסלול | תוכן | זמן |
|---|---|---|
| A. Core | Schema, מודל, Inference, MSI Writer, CAB, Linter, Upgrade guard, חתימה | 3 עד 4 חודשים |
| B. Native | Custom actions (Services, ACL, Firewall, XML/JSON, Tasks, Certs, IIS, SQL) | 2 עד 3 חודשים |
| C. UI | Embedded UI, Theme, מסכים, Page builder, שפות, RTL, נגישות, Bootstrapper | 3 עד 4 חודשים |
| D. Outputs | Intune, winget, MST, Answer file, מדריך IT, SBOM, MSIX | 1 עד 2 חודשים |
| E. Quality | Test harness, System diff, Log analyzer, Doctor | 1.5 עד 2 חודשים |
| F. DX | CLI מלא, תוסף VS עם Live preview, GitHub Action, Templates, Import | 2 עד 3 חודשים |
| G. Release | Docs, Dogfooding, Beta סגורה על פרויקט אמיתי, 1.0 | 1 עד 1.5 חודשים |

סדר מומלץ: A, ואז B ו-C במקביל, ואז D, E ו-F, ובסוף G.
**שווה לשקול ל-v1.1, כדי לא לעכב את 1.0:** MSP, MSIX, Drivers, Repackage, Import מכלים אחרים ו-AI. זה מקצר ב-2 עד 3 חודשים.

---

## 15. החלטות שהתקבלו
- קוד פתוח, Apache-2.0.
- מנוע משלנו, בלי WiX.
- קהל: מפתחים וגם IT.
- קודם הליבה וה-CLI, אחר כך VS.
- ישר ל-Production, בלי MVP ציבורי.
- Windows 10 ו-Server 2016 ומעלה.
- פרויקט אישי עם git מקומי, וריפו מרוחק בהמשך.

## 16. שאלות פתוחות
1. ~~שם המוצר~~: נבחר **Installo** (CLI: `installo build`). לבדוק זמינות ב-GitHub, NuGet ודומיין.
2. מסלולי v1.1: להוציא אותם מ-1.0 או להשאיר?
3. Update service מובנה: בתוך 1.0?
