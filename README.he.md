<div dir="rtl" align="right">

# Installo

בניית חבילות MSI אמינות מקובץ YAML קצר. בלי WiX, בלי XML.

[English](README.md) | עברית

> **מצב: לפני 1.0.** פורמט ה-YAML, ה-CLI והאבחונים כבר שמישים ומכוסים בבדיקות, אבל פרטים עוד עשויים להשתנות. ראו את [CHANGELOG.md](CHANGELOG.md).

Installo הוא כלי שורת פקודה ב-<span dir="ltr">.NET 10</span> שכותב חבילת Windows Installer (<span dir="ltr">`.msi`</span>) ישירות דרך <span dir="ltr">`msi.dll`</span> ו-<span dir="ltr">`cabinet.dll`</span>. מתארים את המוצר בקובץ <span dir="ltr">`installo.yaml`</span>, וההתקנה יוצאת נכונה כברירת מחדל, נבדקת בכללי <span dir="ltr">ICE</span> של מיקרוסופט, מושווית לגרסה הקודמת כדי שהשדרוגים ימשיכו לעבוד, נחתמת, ומקבלת קבצים מוכנים ל-<span dir="ltr">Intune</span> ול-<span dir="ltr">winget</span>.

## דוגמה ב-30 שניות

<span dir="ltr">`installo.yaml`</span>:

</div>

```yaml
schemaVersion: 1

product:
  name: Acme Agent
  manufacturer: Acme Ltd
  version: 1.4.0
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93   # נוצר פעם אחת ולא משתנה

files:
  - source: publish/
    exclude: ["*.pdb"]

shortcuts:
  - name: Acme Agent
    target: AcmeAgent.exe
    location: startMenu
```

<div dir="rtl" align="right">

בנייה:

</div>

```powershell
installo build
```

<div dir="rtl" align="right">

התוצאה היא <span dir="ltr">`out\Acme Agent-1.4.0-x64.msi`</span> אחרי בדיקת <span dir="ltr">ICE</span>. הפקודה <span dir="ltr">`installo init`</span> יוצרת קובץ התחלה מוער עם <span dir="ltr">`upgradeCode`</span> חדש.

## יכולות עיקריות

- **נכון כברירת מחדל.** רכיבים, <span dir="ltr">GUID</span>ים ורצף השדרוג נוצרים אוטומטית, ודטרמיניסטיים: אותו קלט נותן אותה חבילה.
- **בדיקות <span dir="ltr">ICE</span> בכל בנייה.** שגיאה מפילה את הבנייה.
- **<span dir="ltr">Upgrade Guard</span>.** משווה לגרסה שפורסמה ומזהיר על שינויים ששוברים שדרוג, תיקון או הסרה. ראו [upgrades](docs/upgrades.md).
- **ממשק התקנה מודרני** בתוך ה-MSI עצמו (בלי EXE עוטף): ערכת נושא בהירה וכהה, <span dir="ltr">DPI</span> לכל מסך, ופריסה מימין לשמאל. אם הוא לא נטען, חוזרים לדיאלוגים הקלאסיים.
- **הרשאות** על תיקיות, מפתחות רג'יסטרי ושירותים, כולל <span dir="ltr">SDDL</span> גולמי, עם אזהרות על הרשאות מסוכנות.
- **חומת אש, שירותים, הזמנות <span dir="ltr">URL</span>, משימות מתוזמנות ועריכת קובצי הגדרות.** הכול הצהרתי ועם <span dir="ltr">Rollback</span>.
- **פלט ל-<span dir="ltr">Intune</span> ול-<span dir="ltr">winget</span>** ומדריך פריסה ל-IT.
- **חתימה:** מאגר תעודות, קובץ <span dir="ltr">PFX</span>, <span dir="ltr">Azure Artifact Signing</span> או פקודה חיצונית.
- **בדיקת מחזור חיים ב-<span dir="ltr">Windows Sandbox</span>:** <span dir="ltr">`installo test`</span> מתקין, משדרג, מתקן ומסיר, ומדווח על שאריות.
- **אבחונים ברורים** עם קודים יציבים <span dir="ltr">`INSxxxx`</span>. ראו [diagnostics](docs/diagnostics.md).

## התקנה

</div>

```powershell
# אחרי שהגרסה הראשונה תתפרסם ב-NuGet
dotnet tool install -g Installo.Cli
installo version
```

<div dir="rtl" align="right">

בנייה מהמקור: נדרש <span dir="ltr">.NET 10 SDK</span>, ולחלקים הנייטיביים גם <span dir="ltr">Visual Studio</span> עם עומס העבודה "<span dir="ltr">Desktop development with C++</span>".

</div>

```powershell
git clone https://github.com/installo/installo.git
cd installo
./src/Native/CustomActions/build-native.ps1
./src/Native/EmbeddedUi/build-native.ps1
dotnet build Installo.slnx
dotnet test Installo.slnx
```

<div dir="rtl" align="right">

## דרישות

- **להרצת הכלי:** <span dir="ltr">Windows 10</span> או <span dir="ltr">Server 2016</span> ומעלה, ו-<span dir="ltr">.NET 10</span>.
- **לבדיקות <span dir="ltr">ICE</span> ולחתימה:** <span dir="ltr">Windows SDK</span> (<span dir="ltr">`darice.cub`</span> ו-<span dir="ltr">`signtool.exe`</span>).
- **לבניית החלקים הנייטיביים:** כלי <span dir="ltr">C++</span> של <span dir="ltr">Visual Studio</span>.
- **ל-<span dir="ltr">`installo test`</span>:** <span dir="ltr">Windows Pro</span> או <span dir="ltr">Enterprise</span> עם <span dir="ltr">Windows Sandbox</span> מופעל.

## השוואה בקצרה

ל-<span dir="ltr">WiX</span>, ל-<span dir="ltr">Advanced Installer</span> ול-<span dir="ltr">Visual Studio Installer Projects</span> יש יכולות ש-Installo עדיין חסרות (חבילות עדכון <span dir="ltr">MSP</span>, <span dir="ltr">Bootstrapper</span> מלא, עורך ויזואלי). הטבלה המלאה והעדכנית ב-[README באנגלית](README.md#how-it-compares). Installo מתאים כשרוצים הגדרה קטנה וקריאה שנשמרת ב-<span dir="ltr">git</span>, שדרוגים בטוחים ובנייה ידידותית ל-<span dir="ltr">CI</span>.

## מצב הפרויקט

לפני 1.0. עובד היום: ניתוח ו-<span dir="ltr">lint</span>, בניית <span dir="ltr">MSI</span>, <span dir="ltr">ICE</span>, <span dir="ltr">Upgrade Guard</span>, חתימה, פלט ל-<span dir="ltr">Intune</span> ול-<span dir="ltr">winget</span>, הרשאות, חומת אש, הזמנות <span dir="ltr">URL</span>, משימות מתוזמנות, עריכת הגדרות, הממשק המודרני ובדיקת <span dir="ltr">Sandbox</span>. עדיין לא זמין ב-YAML: דרישות קדם, חבילת ההתקנה (<span dir="ltr">bundle</span>), עמודי אשף מותאמים, ועורך ויזואלי ([Installo Studio](docs/STUDIO.md)).

## תיעוד

- [תחילת עבודה](docs/getting-started.md)
- [מדריך ה-YAML](docs/yaml-reference.md)
- [מתכונים](docs/cookbook.md)
- [פקודות ה-CLI](docs/cli.md)
- [קודי אבחון](docs/diagnostics.md)
- [שדרוגים](docs/upgrades.md)
- [אבטחה](docs/security.md)
- [ארכיטקטורה](docs/architecture.md)
- [תרומה לפרויקט](CONTRIBUTING.md)

## רישיון

<span dir="ltr">Installo</span> ברישיון [Apache 2.0](LICENSE). זכויות יוצרים 2026 שירל שטרית ותורמים. ראו [NOTICE](NOTICE).

<span dir="ltr">Installo</span> לא משתמש ב-<span dir="ltr">WiX Toolset</span> ולא תלוי בו. הוא כותב קובצי <span dir="ltr">MSI</span> דרך ממשקי Windows עצמה, ולכן אין חובות רישוי של <span dir="ltr">WiX</span> או של <span dir="ltr">OSMF</span> לא בשימוש בכלי ולא בחבילות שהוא מייצר.

</div>
