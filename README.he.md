<div dir="rtl" align="right">

# Installo

[![CI](https://github.com/shirel11/installo/actions/workflows/ci.yml/badge.svg)](https://github.com/shirel11/installo/actions/workflows/ci.yml)
[![License: Apache-2.0](https://img.shields.io/badge/license-Apache--2.0-blue.svg)](LICENSE)

**בניית התקנות <span dir="ltr">MSI</span> אמינות מקובץ <span dir="ltr">YAML</span> קצר, או בעורך ויזואלי. בלי <span dir="ltr">WiX</span>, בלי <span dir="ltr">XML</span>.**

[English](README.md) | עברית

<span dir="ltr">Installo</span> הוא כלי ב-<span dir="ltr">.NET 10</span> שכותב חבילת <span dir="ltr">Windows Installer</span> (<span dir="ltr">`.msi`</span>) ישירות דרך <span dir="ltr">`msi.dll`</span> ו-<span dir="ltr">`cabinet.dll`</span>. מתארים את המוצר בקובץ <span dir="ltr">`installo.yaml`</span>, ביד או ב-<span dir="ltr">**Installo Studio**</span>, עורך ויזואלי עם מעצב מסכים שמראה את ההתקנה כמו שהיא תיראה באמת. ההתקנה יוצאת נכונה כברירת מחדל, נבדקת בכללי <span dir="ltr">ICE</span> של מיקרוסופט, מושווית לגרסה הקודמת כדי שהשדרוגים ימשיכו לעבוד, נחתמת, ומקבלת קבצים מוכנים ל-<span dir="ltr">Intune</span> ול-<span dir="ltr">winget</span>.

> **מצב: לפני 1.0, ועדיין בלי גרסה שפורסמה.** פורמט ה-<span dir="ltr">YAML</span>, ה-<span dir="ltr">CLI</span> והאבחונים שמישים ומכוסים בבדיקות, אבל פרטים עוד עשויים להשתנות. כרגע בונים מהמקור. ראו [מצב הפרויקט](#מצב-הפרויקט) ואת [CHANGELOG.md](CHANGELOG.md).

## מה מייחד אותו

- **קובץ <span dir="ltr">YAML</span> קצר** עם <span dir="ltr">JSON Schema</span> במקום <span dir="ltr">XML</span>. קריא ב-<span dir="ltr">pull request</span>.
- **בלי <span dir="ltr">WiX</span> ובלי <span dir="ltr">DTF</span>.** ה-<span dir="ltr">MSI</span> נכתב דרך ממשקי <span dir="ltr">Windows</span> עצמה.
- **<span dir="ltr">Studio</span> ויזואלי** (אפליקציית שולחן עבודה, <span dir="ltr">VS Code</span>, <span dir="ltr">Visual Studio</span>) שעורך את אותו <span dir="ltr">YAML</span> ושומר על ההערות שלכם.
- **מעצב מסכים:** גוררים ועורכים את עמודי ההתקנה על קנבס שנראה כמו ההתקנה האמיתית.
- **נכון כברירת מחדל.** <span dir="ltr">Components</span>, <span dir="ltr">GUID</span>ים ולוגיקת השדרוג נוצרים אוטומטית, ואותו קלט נותן אותם מזהים.
- **שדרוגים בטוחים.** בדיקת <span dir="ltr">ICE</span> בכל בנייה, ו-<span dir="ltr">Upgrade Guard</span> שמשווה לגרסה הקודמת.
- **שפות, כולל מימין לשמאל.** אחת-עשרה שפות מובנות, וממשק מודרני שמתהפך לעברית ולערבית.

## דוגמה מינימלית

<span dir="ltr">`installo.yaml`</span>:

```yaml
# yaml-language-server: $schema=https://raw.githubusercontent.com/shirel11/installo/main/schema/installo.schema.json
schemaVersion: 1

product:
  name: Acme Agent
  manufacturer: Acme Ltd
  version: 1.4.0
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93   # generated once, never changes

files:
  - source: publish/
    exclude: ["*.pdb"]

shortcuts:
  - name: Acme Agent
    target: AcmeAgent.exe
    location: startMenu
```

```powershell
installo build
```

מתקבל הקובץ <span dir="ltr">`out\Acme Agent-1.4.0-x64.msi`</span>, אחרי בדיקת <span dir="ltr">ICE</span>. הפקודה <span dir="ltr">`installo init`</span> יוצרת קובץ התחלה עם הערות ו-<span dir="ltr">`upgradeCode`</span> חדש, ו-<span dir="ltr">`installo init --list-templates`</span> מציגה תבניות לסוגי אפליקציות נפוצים.

## התחלה מהירה

עדיין אין גרסה ארוזה, לכן בונים מהמקור (נדרש <span dir="ltr">.NET 10 SDK</span>. לחלקים הנייטיביים נדרש <span dir="ltr">Visual Studio</span> עם עומס העבודה "Desktop development with C++"):

```powershell
git clone https://github.com/shirel11/installo.git
cd installo

./src/Native/CustomActions/build-native.ps1
./src/Native/EmbeddedUi/build-native.ps1
./src/Native/Bootstrapper/build-native.ps1   # only for projects with prerequisites (setup.exe)

dotnet build Installo.slnx
dotnet run --project src/Installo.Cli -- build samples/basic
```

הפקודה <span dir="ltr">`dotnet build`</span> לא בונה קוד נייטיבי, לכן מריצים את הסקריפטים פעם אחת, ושוב אחרי שינוי בקוד הנייטיבי. בלי ה-<span dir="ltr">DLL</span>ים, <span dir="ltr">`installo build`</span> מדווח <span dir="ltr">INS3026</span>, <span dir="ltr">INS3028</span> או <span dir="ltr">INS3040</span> בפרויקט שצריך אותם.

המשיכו ל[תחילת עבודה](docs/he/getting-started.md): ההתקנה הראשונה שלכם תוך כ-10 דקות, עם <span dir="ltr">Studio</span> או משורת הפקודה. חבילת <span dir="ltr">dotnet tool</span> (<span dir="ltr">`Installo.Cli`</span>) מתוכננת אך עדיין לא פורסמה.

## יכולות

**כתיבה**
- <span dir="ltr">YAML</span> עם <span dir="ltr">JSON Schema</span>, אבחונים עם מספר שורה וקודים יציבים (<span dir="ltr">`INSxxxx`</span>) והצעות "התכוונת ל...".
- <span dir="ltr">Installo Studio</span>: טפסים לכל חלק, מעצב המסכים, משתנים, קבצים בשם וטקסטים לתרגום, לוח בעיות, פלטת פקודות וממשק באנגלית ובעברית.
- תבניות ל-<span dir="ltr">WPF</span>, <span dir="ltr">WinForms</span>, <span dir="ltr">WinUI 3</span>, שירותים, <span dir="ltr">ASP.NET Core</span>, <span dir="ltr">worker</span>, <span dir="ltr">console</span>, <span dir="ltr">VSTO</span> ו-<span dir="ltr">C++</span>. ייבוא מ-<span dir="ltr">WiX</span>, <span dir="ltr">Inno Setup</span>, פרויקטי התקנה של <span dir="ltr">Visual Studio</span> ו-<span dir="ltr">MSI</span> קיים, או אריזה מחדש של <span dir="ltr">setup.exe</span>.

**מה מותקן**
- קבצים עם דפוסים והחרגות, <span dir="ltr">features</span> מקוננים, קיצורי דרך, סוגי קבצים, פרוטוקולי <span dir="ltr">URL</span>, תפריט קליק ימני, פונטים ותעודות, <span dir="ltr">merge modules</span>, מופעים מרובים.
- רג'יסטרי, משתני סביבה, שירותים, הרשאות עם בדיקות, חומת אש, משימות מתוזמנות, עריכת קובצי הגדרות, סקריפטים, <span dir="ltr">COM</span>, <span dir="ltr">IIS</span>, סקריפטי <span dir="ltr">SQL</span>, דרייברים. הכול הצהרתי, עם גלגול לאחור.

**חוויית ההתקנה**
- ממשק מודרני נייטיבי בתוך ה-<span dir="ltr">MSI</span> (בהיר וכהה, <span dir="ltr">DPI</span> לכל מסך, מימין לשמאל) עם גיבוי קלאסי, עמודים מותאמים עם שדות, ולידציה וכפתורי בדיקה, כפתורי תחתית ניתנים לעריכה, אחת-עשרה שפות, ומפתחות טקסט לתרגומים שלכם.
- דרישות קדם ו-<span dir="ltr">setup.exe</span>: <span dir="ltr">.NET</span>, <span dir="ltr">VC++</span>, <span dir="ltr">WebView2</span>, <span dir="ltr">Windows App SDK</span> או תוכנות ודרייברים משלכם, עם כללי זיהוי. דרישות מערכת שעוצרות את ההתקנה מוקדם עם הודעה ברורה.

**איכות ופריסה**
- <span dir="ltr">ICE</span>, <span dir="ltr">Upgrade Guard</span> מול גרסת בסיס, בדיקת התקנה, תיקון, שדרוג והסרה ב-<span dir="ltr">Windows Sandbox</span> עם בדיקות משלכם, <span dir="ltr">`installo log`</span> ו-<span dir="ltr">`installo doctor`</span>.
- חתימה בסדר הנכון.
- פלטים: חבילת <span dir="ltr">Intune</span>, קובצי <span dir="ltr">winget</span>, מדריך פריסה ל-<span dir="ltr">IT</span>, <span dir="ltr">SBOM</span>, <span dir="ltr">PSADT</span>, <span dir="ltr">ADMX</span>, <span dir="ltr">MSIX</span>, עדכונים מובנים, וטרנספורמים ו-<span dir="ltr">patches</span> למנהלי מערכות.
- <span dir="ltr">CLI</span>, שילוב <span dir="ltr">MSBuild</span>, <span dir="ltr">GitHub Action</span>, משימה ל-<span dir="ltr">Azure DevOps</span> ושרת שפה (<span dir="ltr">`installo serve`</span>).

## דרישות

- **להרצת הכלי:** <span dir="ltr">Windows 10</span> או <span dir="ltr">Server 2016</span> ומעלה, ו-<span dir="ltr">.NET 10</span>.
- **לבדיקות <span dir="ltr">ICE</span> ולחתימה:** <span dir="ltr">Windows SDK</span> (<span dir="ltr">`darice.cub`</span> ו-<span dir="ltr">`signtool.exe`</span>).
- **לבניית החלקים הנייטיביים:** כלי <span dir="ltr">C++</span> של <span dir="ltr">Visual Studio</span>.
- **ל-<span dir="ltr">`installo test`</span>:** <span dir="ltr">Windows Pro</span> או <span dir="ltr">Enterprise</span> עם <span dir="ltr">Windows Sandbox</span> מופעל.

## השוואה בקצרה

ל-<span dir="ltr">WiX</span>, ל-<span dir="ltr">Advanced Installer</span> ול-<span dir="ltr">Visual Studio Installer Projects</span> יש יכולות ש-Installo עדיין חסרות (למשל <span dir="ltr">managed custom actions</span> ו-<span dir="ltr">Bootstrapper</span> רב-חבילות שניתן להתאמה מלאה). הטבלה המלאה ב-[README באנגלית](README.md#how-it-compares). Installo מתאים כשרוצים הגדרה קטנה וקריאה שנשמרת ב-<span dir="ltr">git</span>, שדרוגים בטוחים ובנייה ידידותית ל-<span dir="ltr">CI</span>.

## מצב הפרויקט

לפני 1.0 ובלי גרסה שפורסמה. אין עדיין חבילת <span dir="ltr">NuGet</span>, מתקין או הרחבה ל-<span dir="ltr">VS Code</span> או ל-<span dir="ltr">Visual Studio</span> להורדה.

- **עובד ומכוסה בבדיקות:** ניתוח ו-<span dir="ltr">lint</span>, בניית <span dir="ltr">MSI</span>, <span dir="ltr">ICE</span>, <span dir="ltr">Upgrade Guard</span>, חתימה, פלטים, שינויי מערכת, הממשק המודרני, עמודים מותאמים, דרישות קדם ו-<span dir="ltr">setup.exe</span>, בדיקת <span dir="ltr">Sandbox</span>, <span dir="ltr">`installo log`</span>, <span dir="ltr">`installo doctor`</span>, <span dir="ltr">`installo serve`</span> וה-<span dir="ltr">UI</span> של <span dir="ltr">Studio</span>.
- **לא מאומת ב-<span dir="ltr">CI</span>:** בדיקת ה-<span dir="ltr">Sandbox</span> ואריזה מחדש דורשות <span dir="ltr">Windows Sandbox</span>, שאין בריצות המתארחות. משימת <span dir="ltr">ARM64</span> היא רשות. ה-hosts של <span dir="ltr">VS Code</span> ו-<span dir="ltr">Visual Studio</span> מכוסים בבדיקות יחידה בלבד.
- **לא זמין:** <span dir="ltr">managed custom actions</span>. טרנספורמים ו-<span dir="ltr">patches</span> קיימים אך חדשים ופחות מנוסים.

## תיעוד

התחילו ב[אינדקס התיעוד](docs/README.md).

- [תחילת עבודה](docs/he/getting-started.md) ו[מדריך למשתמש](docs/he/user-guide.md) (בעברית)
- [Concepts](docs/concepts.md) ו[User guide](docs/user-guide.md) (באנגלית)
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
