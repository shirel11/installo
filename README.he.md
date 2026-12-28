<div dir="rtl" align="right">

# Installo

[![CI](https://github.com/shirel11/installo/actions/workflows/ci.yml/badge.svg)](https://github.com/shirel11/installo/actions/workflows/ci.yml)
[![License: Apache-2.0](https://img.shields.io/badge/license-Apache--2.0-blue.svg)](LICENSE)

**בניית התקנות <span dir="ltr">MSI</span> אמינות מקובץ <span dir="ltr">YAML</span> קצר, או בעורך ויזואלי. בלי <span dir="ltr">WiX</span>, בלי <span dir="ltr">XML</span>.**

[English](README.md) | עברית

<span dir="ltr">Installo</span> הוא כלי קוד פתוח להתקנות <span dir="ltr">Windows</span>. מתארים את המוצר בקובץ <span dir="ltr">`installo.yaml`</span>, ביד או ב-<span dir="ltr">**Installo Studio**</span>, ו-<span dir="ltr">Installo</span> כותב את ה-<span dir="ltr">`.msi`</span> ישירות דרך <span dir="ltr">`msi.dll`</span> ו-<span dir="ltr">`cabinet.dll`</span>, הספריות שמגיעות עם <span dir="ltr">Windows</span>. החבילה יוצאת נכונה כברירת מחדל, נבדקת בכללי <span dir="ltr">ICE</span> של מיקרוסופט, נבדקת מול הגרסה הקודמת כדי שהשדרוגים ימשיכו לעבוד, נחתמת, ומגיעה עם מה שצוותי <span dir="ltr">IT</span> צריכים ל-<span dir="ltr">Intune</span> ול-<span dir="ltr">winget</span>.

![Installo Studio: לוח הזרימה מציג את כל מסכי ההתקנה, את המסלולים ביניהם ואת העבודה שנעשית בזמן ההתקנה](docs/images/studio/board-he.png)

> **מצב: לפני 1.0.** פורמט ה-<span dir="ltr">YAML</span>, ה-<span dir="ltr">CLI</span> והאבחון שמישים ומכוסים בבדיקות, אבל פרטים עוד עשויים להשתנות. אפשר להוריד מ-[<span dir="ltr">Releases</span>](https://github.com/shirel11/installo/releases). ראו [מצב הפרויקט](#מצב-הפרויקט) ואת [CHANGELOG.md](CHANGELOG.md).

## למה Installo

<span dir="ltr">MSI</span> הוא הפורמט שמחלקות <span dir="ltr">IT</span> סומכות עליו, אבל כתיבה שלו דורשת בדרך כלל <span dir="ltr">XML</span> של <span dir="ltr">WiX</span>, ניהול ידני של <span dir="ltr">GUID</span>ים וכללי שדרוג שלומדים בדרך הקשה. <span dir="ltr">Installo</span> שומר על ה-<span dir="ltr">MSI</span> ומוריד את הטקס:

- **קובץ אחד וקריא.** <span dir="ltr">YAML</span> קצר עם <span dir="ltr">JSON Schema</span>, נקי ב-<span dir="ltr">pull request</span>, במקום <span dir="ltr">XML</span>.
- **בלי <span dir="ltr">WiX</span> ובלי <span dir="ltr">DTF</span>.** ה-<span dir="ltr">MSI</span> נכתב דרך ממשק <span dir="ltr">Windows Installer</span> עצמו.
- **נכון כברירת מחדל.** רכיבים, <span dir="ltr">key paths</span>, <span dir="ltr">GUID</span>ים ושדרוג ה-<span dir="ltr">major upgrade</span> נוצרים אוטומטית, ואותו קלט נותן אותה תוצאה.
- **שחרורים בטוחים.** בדיקת <span dir="ltr">ICE</span> בכל בנייה, ו-<span dir="ltr">Upgrade Guard</span> שמשווה כל בנייה לגרסה הקודמת.
- **עורך ויזואלי שכותב את אותו <span dir="ltr">YAML</span>**, ושומר על ההערות ועל סדר המפתחות.

## יכולות עיקריות

| תחום | מה מקבלים |
|---|---|
| **כתיבה** | <span dir="ltr">YAML</span> עם <span dir="ltr">JSON Schema</span>, אבחון עם קודי <span dir="ltr">`INSxxxx`</span> ומספרי שורות והצעות "האם התכוונת ל...", משתנים, נכסים וטקסטים לתרגום, פרופילים לכל סביבה, תבניות לסוגי אפליקציות נפוצים, ייבוא מ-<span dir="ltr">WiX</span>, <span dir="ltr">Inno Setup</span>, פרויקטי התקנה של <span dir="ltr">Visual Studio</span> ו-<span dir="ltr">MSI</span>, ואריזה מחדש של כל <span dir="ltr">`setup.exe`</span>. |
| **<span dir="ltr">Installo Studio</span>** | אפליקציית שולחן עבודה, הרחבה ל-<span dir="ltr">VS Code</span> והרחבה ל-<span dir="ltr">Visual Studio</span>. טפסים לכל חלק, מעצב מסכים <span dir="ltr">WYSIWYG</span>, **לוח זרימה** למסלול בין המסכים, חלונית בעיות עם תיקונים מהירים, חיפוש פקודות, וממשק באנגלית ובעברית. |
| **מה מותקן** | קבצים עם תבניות והחרגות, רכיבים אופציונליים, קיצורי דרך, סוגי קבצים, פרוטוקולי <span dir="ltr">URL</span> ותפריטי לחצן ימני, שירותים, רג'יסטרי, משתני סביבה, חומת אש, הזמנות <span dir="ltr">URL</span>, משימות מתוזמנות, הרשאות, עריכת קובצי הגדרות, סקריפטים, <span dir="ltr">custom actions</span> (<span dir="ltr">native</span> או <span dir="ltr">C#</span>), דרייברים, <span dir="ltr">COM</span>, <span dir="ltr">IIS</span>, <span dir="ltr">SQL</span>, גופנים, תעודות, <span dir="ltr">ETW</span> ומוני ביצועים, מודולי מיזוג, ומופעים מרובים. הכול הצהרתי, עם החזרה לאחור. |
| **חוויית ההתקנה** | ממשק מודרני מקורי בתוך ה-<span dir="ltr">MSI</span> (בהיר וכהה, מותאם לכל מסך, מימין לשמאל, אחת עשרה שפות) עם חלופה קלאסית. עמודים משלכם עם שדות ואימות, כללים במסכים, כפתורי תחתית, ומסכים שונים להתקנה חדשה ולשדרוג. |
| **בדיקות ושלבי התקנה** | בדיקות שעוצרות בחירה שגויה לפני שמשהו משתנה (תיקייה שמכילה קבצים, מקום פנוי, פורט, כתובת, סקריפט), ושלבים שמעתיקים תיקייה שהמשתמש בחר, יוצרים תיקיות, כותבים קבצים, מריצים תוכנות או סוגרים אפליקציה, ומוסרים שוב בהסרה. |
| **תוכנות נדרשות** | <span dir="ltr">`setup.exe`</span> שמתקין קודם את <span dir="ltr">.NET</span>, <span dir="ltr">VC++</span>, <span dir="ltr">WebView2</span>, <span dir="ltr">Windows App SDK</span> או מתקינים משלכם, עם כללי זיהוי וגיבובים מוצמדים. דרישות מערכת עם הודעות ברורות. |
| **איכות** | בדיקת <span dir="ltr">ICE</span>, <span dir="ltr">Upgrade Guard</span>, ניסוי של חלון ההתקנה האמיתי (<span dir="ltr">`installo try`</span>), התקנה, שדרוג, תיקון והסרה ב-<span dir="ltr">Windows Sandbox</span> עם בדיקות משלכם (<span dir="ltr">`installo test`</span>), ניתוח יומני התקנה ו-<span dir="ltr">`installo doctor`</span>. |
| **הפצה** | חתימה בסדר הנכון (מאגר תעודות, <span dir="ltr">PFX</span>, <span dir="ltr">Azure Artifact Signing</span>, פקודה משלכם), חבילת <span dir="ltr">Intune</span>, קובצי <span dir="ltr">winget</span>, מדריך פריסה ל-<span dir="ltr">IT</span>, <span dir="ltr">SBOM</span>, <span dir="ltr">PSADT</span>, קובץ תשובות, <span dir="ltr">ADMX</span>, <span dir="ltr">MSIX</span>, עדכונים מובנים עם <span dir="ltr">feed</span> חתום, <span dir="ltr">transforms</span> ו-<span dir="ltr">patches</span>. <span dir="ltr">CLI</span>, <span dir="ltr">MSBuild SDK</span>, <span dir="ltr">GitHub Action</span> ומשימה ל-<span dir="ltr">Azure DevOps</span>. |

## דוגמה מינימלית

<div dir="ltr">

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

</div>

מקבלים את <span dir="ltr">`out\Acme Agent-1.4.0-x64.msi`</span>, אחרי בדיקת <span dir="ltr">ICE</span>, ואיתו מדריך פריסה, חבילת <span dir="ltr">Intune</span> וקובצי <span dir="ltr">winget</span>. <span dir="ltr">`installo init`</span> כותב קובץ התחלה עם הערות וקוד שדרוג חדש; <span dir="ltr">`installo init --list-templates`</span> מציג את התבניות.

## התחלה מהירה

הדרך הקלה להתחיל היא <span dir="ltr">`setup.exe`</span> של <span dir="ltr">Installo Studio</span> מ-[<span dir="ltr">Releases</span>](https://github.com/shirel11/installo/releases). הקבצים לא חתומים, ולכן <span dir="ltr">Windows SmartScreen</span> עשוי להציג אזהרה.

כדי לבנות מקוד המקור צריך את <span dir="ltr">.NET 10 SDK</span>, ול-<span dir="ltr">Visual Studio</span> עם רכיב העבודה <span dir="ltr">"Desktop development with C++"</span> בשביל החלקים המקוריים.

<div dir="ltr">

```powershell
git clone https://github.com/shirel11/installo.git
cd installo

./src/Native/CustomActions/build-native.ps1
./src/Native/EmbeddedUi/build-native.ps1
./src/Native/Bootstrapper/build-native.ps1   # only for projects with prerequisites (setup.exe)

dotnet build Installo.slnx
```

</div>

**שורת הפקודה:**

<div dir="ltr">

```powershell
dotnet run --project src/Installo.Cli -- build samples/basic
```

</div>

לאפליקציה שלכם, <span dir="ltr">`installo init --template wpf`</span> (או תבנית אחרת) כותב קובץ <span dir="ltr">`installo.yaml`</span> ראשוני ליד תיקיית ה-<span dir="ltr">publish</span>.

**<span dir="ltr">Installo Studio</span>:** מפעילים את אפליקציית שולחן העבודה (<span dir="ltr">`src/hosts/desktop`</span>), או פותחים את <span dir="ltr">`installo.yaml`</span> ב-<span dir="ltr">VS Code</span> עם <span dir="ltr">**Open with Installo Studio**</span>. כדי להסתכל בלי לבנות את המארחים, מריצים את ממשק ה-<span dir="ltr">web</span> עם פרויקט הדגמה:

<div dir="ltr">

```powershell
cd src/studio-web
npm ci
npm run dev    # then open http://localhost:5173/?demo=1&locale=he
```

</div>

בלי ה-<span dir="ltr">DLL</span>ים המקוריים, <span dir="ltr">`installo build`</span> מדווח <span dir="ltr">`INS3026`</span> (ממשק מודרני), <span dir="ltr">`INS3028`</span> (פעולות מקוריות) או <span dir="ltr">`INS3040`</span> (<span dir="ltr">`setup.exe`</span>) כשפרויקט צריך אותם. ההסבר המלא ב-[תחילת עבודה](docs/he/getting-started.md).

## <span dir="ltr">Installo Studio</span>

| | |
|---|---|
| ![מעצב המסכים: ארגז הכלים, חלון ההתקנה במשטח העבודה ומאפייני המסך](docs/images/studio/designer-he.png) | ![שלבי ההתקנה: בדיקות לפני שההתקנה מתחילה ושלב העתקה, על ציר זמן](docs/images/studio/steps-he.png) |
| ![דף הקבצים, עם תיקיית ההתקנה כפי שהמשתמש יקבל אותה](docs/images/studio/files-he.png) | ![תוצאות הבנייה, עם קובצי הפלט ובדיקת ה-Sandbox](docs/images/studio/results-he.png) |

### איך ההתקנה נראית

| | |
|---|---|
| ![מסך הפתיחה, עברית, בהיר](docs/screenshots/welcome-he-light.png) | ![מסך הסיום, עברית, כהה](docs/screenshots/finish-he-dark.png) |
| ![עמוד משלכם עם כפתור בדיקה, אנגלית](docs/screenshots/custom-en-dark.png) | ![אותו עמוד בעברית, מימין לשמאל](docs/screenshots/custom-he-dark.png) |

## תיעוד

מתחילים ב[אינדקס התיעוד](docs/README.md).

| קוראים | בשביל |
|---|---|
| [תחילת עבודה](docs/he/getting-started.md) | ההתקנה הראשונה בכעשר דקות |
| [המדריך למשתמש](docs/he/user-guide.md) ([English](docs/user-guide.md)) | כל משימה ב-<span dir="ltr">Studio</span> וב-<span dir="ltr">YAML</span> |
| [YAML reference](docs/yaml-reference.md), [CLI reference](docs/cli.md), [Diagnostics](docs/diagnostics.md) | ההפניה המלאה (באנגלית) |
| [Installer screens](docs/ui-blocks.md), [Checks and steps](docs/steps.md), [Upgrades](docs/upgrades.md) | המדריכים ליכולות המרכזיות |
| [Cookbook](docs/cookbook.md), [Testing](docs/testing.md), [Security](docs/security.md) | מתכונים, בדיקות וחתימה |

## דרישות

| בשביל | צריך |
|---|---|
| הרצת <span dir="ltr">Installo</span> | <span dir="ltr">Windows 10</span> או <span dir="ltr">Windows Server 2016</span> ומעלה, <span dir="ltr">.NET 10 runtime</span> |
| החבילות שהוא בונה | <span dir="ltr">Windows 10 / Server 2016</span> ומעלה, <span dir="ltr">x64</span> או <span dir="ltr">ARM64</span> (<span dir="ltr">x86</span> לפי בחירה) |
| בדיקת <span dir="ltr">ICE</span> וחתימה | <span dir="ltr">Windows SDK</span> (<span dir="ltr">`darice.cub`</span>, <span dir="ltr">`signtool.exe`</span>); <span dir="ltr">Installo</span> מוצא אותם, או שקובעים <span dir="ltr">`INSTALLO_DARICE_CUB`</span> ו-<span dir="ltr">`INSTALLO_SIGNTOOL`</span> |
| <span dir="ltr">`installo test`</span> | <span dir="ltr">Windows Pro</span> או <span dir="ltr">Enterprise</span> עם <span dir="ltr">Windows Sandbox</span> מופעל |

## השוואה לכלים אחרים

סקירה קצרה ועובדתית; את הפרטים העדכניים כדאי לבדוק אצל היצרנים.

| | <span dir="ltr">Installo</span> | <span dir="ltr">WiX Toolset</span> | <span dir="ltr">Advanced Installer</span> | <span dir="ltr">VS Installer Projects</span> |
|---|---|---|---|---|
| כתיבה | <span dir="ltr">YAML</span> עם <span dir="ltr">JSON Schema</span> | <span dir="ltr">XML</span> | פרויקט בממשק גרפי | ממשק גרפי ב-<span dir="ltr">Visual Studio</span> |
| רישיון | <span dir="ltr">Apache-2.0</span> | קוד פתוח, עם בקשת דמי תחזוקה לשימוש מסחרי | מסחרי, עם גרסה חינמית | הרחבה חינמית |
| בדיקת <span dir="ltr">ICE</span> בכל בנייה | כן | שלב נפרד | לפי היצרן | שלב נפרד |
| בדיקות בטיחות לשדרוג | <span dir="ltr">Upgrade Guard</span> | ידני | לפי היצרן | ידני |
| ממשק מודרני בלי קוד | כן | עבודה מותאמת | ערכות נושא | חלונות בסיסיים |
| בדיקת מחזור חיים ב-<span dir="ltr">Sandbox</span> | <span dir="ltr">`installo test`</span> | ידני | ידני | ידני |
| <span dir="ltr">Managed custom actions</span> | כן, <span dir="ltr">C#</span> בתהליך נפרד (<span dir="ltr">.NET 8+</span>) | כן | כן | מוגבל |
| בשלות | לפני 1.0 | ותיק | ותיק | ותיק |

<span dir="ltr">Installo</span> מתאים כשרוצים הגדרה קטנה, קריאה ומנוהלת בגרסאות, שדרוגים בטוחים ובנייה שמתאימה ל-<span dir="ltr">CI</span>. כלי אחר מתאים יותר כשצריך היום כלי עם ותק ארוך, או <span dir="ltr">bootstrapper</span> עם ממשק משתמש מותאם לגמרי.

## מצב הפרויקט

לפני 1.0. ב-[<span dir="ltr">Releases</span>](https://github.com/shirel11/installo/releases) יש מתקין של <span dir="ltr">Studio</span>, הרחבות ל-<span dir="ltr">VS Code</span> ול-<span dir="ltr">Visual Studio</span> וחבילות <span dir="ltr">NuGet</span> כקבצים. הם לא חתומים, ועדיין אין חבילות ב-<span dir="ltr">nuget.org</span>.

- **עובד ומכוסה בבדיקות:** קריאה ו-<span dir="ltr">lint</span>, בניית ה-<span dir="ltr">MSI</span>, בדיקת <span dir="ltr">ICE</span>, <span dir="ltr">Upgrade Guard</span>, חתימה, פלטים, שינויים במערכת, הממשק המודרני, עמודים משלכם, בדיקות ושלבים, תוכנות נדרשות ו-<span dir="ltr">`setup.exe`</span>, בדיקת ה-<span dir="ltr">Sandbox</span>, <span dir="ltr">`installo log`</span>, <span dir="ltr">`installo doctor`</span>, <span dir="ltr">`installo serve`</span>, וממשק ה-<span dir="ltr">web</span> של <span dir="ltr">Studio</span> עם בדיקות יחידה ונגישות.
- **לא נבדק ב-<span dir="ltr">CI</span>:** בדיקת ה-<span dir="ltr">Sandbox</span> והאריזה מחדש צריכות <span dir="ltr">Windows Sandbox</span>, שאין בשרתי הבנייה המתארחים. למארחי <span dir="ltr">VS Code</span> ו-<span dir="ltr">Visual Studio</span> יש בדיקות יחידה, אבל אין בדיקות מקצה לקצה ב-<span dir="ltr">CI</span>.
- **חדשים יותר ופחות מוכחים מהבנייה עצמה:** <span dir="ltr">custom actions</span>, שרשור חבילות ב-<span dir="ltr">setup.exe</span>, בניית <span dir="ltr">merge module</span>, <span dir="ltr">patches</span> ו-<span dir="ltr">transforms</span> ב-<span dir="ltr">YAML</span>, התקנת דרייברים נייטיבית, והאפשרויות החדשות של <span dir="ltr">MSIX</span>, <span dir="ltr">IIS</span>, <span dir="ltr">SQL</span>, <span dir="ltr">firewall</span> ועריכת קובצי הגדרות. <span dir="ltr">Custom actions</span> ב-<span dir="ltr">C#</span>, עריכת קובצי הגדרות וכללי <span dir="ltr">firewall</span> עברו התקנה, תיקון והסרה ב-<span dir="ltr">Windows Sandbox</span>. דרייברים, <span dir="ltr">MSIX</span>, <span dir="ltr">IIS</span>, <span dir="ltr">SQL</span> ושרשור החבילות מכוסים בבדיקות יחידה, אבל עדיין לא הותקנו על מחשב אמיתי.

## תרומה לפרויקט

שאלות, רעיונות ו-<span dir="ltr">pull requests</span> מתקבלים בשמחה. ב-[CONTRIBUTING.md](CONTRIBUTING.md) מוסבר איך בונים, בודקים ומוסיפים יכולות, ושאלות אפשר להעלות ב-[Discussions](https://github.com/shirel11/installo/discussions). ראו גם את [קוד ההתנהגות](CODE_OF_CONDUCT.md) ואת [מדיניות האבטחה](SECURITY.md).

## רישיון

<span dir="ltr">Installo</span> מופץ ברישיון [Apache License 2.0](LICENSE). <span dir="ltr">Copyright 2026 Shirel Shitrit and contributors</span>. ייחוס לצד שלישי נמצא ב-[NOTICE](NOTICE).

<span dir="ltr">Installo</span> לא משתמש ב-<span dir="ltr">WiX Toolset</span>, לא מקושר אליו ולא תלוי בו או בקוד שלו. הוא כותב קובצי <span dir="ltr">MSI</span> דרך ממשק <span dir="ltr">Windows Installer</span> (<span dir="ltr">`msi.dll`</span>) ו-<span dir="ltr">cabinet</span>ים דרך <span dir="ltr">`cabinet.dll`</span>, שמגיעים עם <span dir="ltr">Windows</span>. לכן תנאי הרישיון של <span dir="ltr">WiX</span> והתחייבויות <span dir="ltr">Open Source Maintenance Foundation</span> לא חלים על <span dir="ltr">Installo</span> או על החבילות שהוא מייצר.

</div>
