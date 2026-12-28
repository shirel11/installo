<div dir="rtl">

# תחילת עבודה

המדריך הזה לוקח אתכם מאפס ועד קובץ MSI שעבר ולידציה, בערך תוך 10 דקות. אין צורך להכיר את Windows Installer.

MSI הוא הקובץ ש-Windows משתמש בו כדי להתקין, לתקן, לשדרג ולהסיר תוכנה. Installo בונה אותו מקובץ YAML קצר בשם `installo.yaml`. אפשר לכתוב את הקובץ ביד, או להשתמש בעורך הוויזואלי, Installo Studio, שכותב אותו בשבילכם.

## 1. מה צריך

| מה צריך | למה |
|---|---|
| Windows 10 או Windows Server 2016 ומעלה | Installo והחבילות שהוא בונה עובדים רק ב-Windows |
| ה-.NET 10 SDK | כדי לבנות ולהריץ את Installo |
| Git | כדי להוריד את קוד המקור |
| Visual Studio עם ה-workload בשם "Desktop development with C++" | רק לחלקים הנייטיביים: ממשק ההתקנה המודרני, פעולות חומת האש, שירותים וקובצי קונפיגורציה, ו-`setup.exe`. בלי זה, `installo build` ידווח INS3026 או INS3028 עבור פרויקטים שזקוקים להם |
| ה-Windows SDK | לולידציית ICE (`darice.cub`) ולחתימה (`signtool.exe`). Installo מוצא אותם לבד |
| Node.js ו-npm | רק אם רוצים לבנות את Installo Studio מקוד המקור |
| Windows Pro או Enterprise עם Windows Sandbox | רק בשביל `installo test`, הדרך הבטוחה לנסות מתקין |

## 2. להשיג את Installo

אפשר להוריד את Installo Studio, את ההרחבות לעורכים או את חבילת שורת הפקודה מ-[Releases](https://github.com/shirel11/installo/releases) (ראו את ה-[status](../../README.md#status)), או לבנות מקוד המקור. הפקודות האלה תואמות את תהליך ה-CI בקובץ `.github/workflows/ci.yml`.

```powershell
git clone https://github.com/shirel11/installo.git
cd installo

# Native parts: run once, and again when native sources change
./src/Native/CustomActions/build-native.ps1
./src/Native/EmbeddedUi/build-native.ps1
./src/Native/Bootstrapper/build-native.ps1   # only for projects with prerequisites (setup.exe)

dotnet build Installo.slnx
dotnet test Installo.slnx                    # optional
```

הפקודה `dotnet build` לא בונה את קוד ה-C++, ולכן קיימים סקריפטי `build-native.ps1`. הסקריפטים מדלגים על פלטפורמה שכלי ה-C++ שלה לא מותקנים.

כלי שורת הפקודה נמצא עכשיו ב-`src\Installo.Cli\bin\Debug\net10.0-windows\installo.exe`. אפשר להוסיף את התיקייה הזאת ל-PATH, או להריץ דרך `dotnet`:

```powershell
dotnet run --project src/Installo.Cli -- version
```

בהמשך המדריך כתוב `installo ...`. השתמשו בצורה שנוחה לכם.

## 3. לפרסם את האפליקציה

Installo אורז קבצים. את הקבצים מייצרים עם תהליך הבנייה הרגיל שלכם, למשל:

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -o publish
```

## 4a. המתקין הראשון שלכם עם Installo Studio

Studio הוא העורך הוויזואלי. הוא זמין כאפליקציית שולחן עבודה, כתוסף ל-VS Code וכתוסף ל-Visual Studio. כדי לנסות את אפליקציית שולחן העבודה מקוד המקור:

```powershell
cd src/studio-web
npm ci
npm run build          # makes src/studio-web/dist
cd ../..
dotnet build src/Installo.Cli
dotnet build src/hosts/desktop
```

אחר כך מפעילים את `src\hosts\desktop\bin\Debug\net10.0-windows\Installo Studio.exe`. Studio מחפש את `installo` קודם לצד האפליקציה, אחר כך ב-PATH, ואחר כך בבנייה של המאגר שבניתם הרגע. כפתורי הבנייה, התצוגה המקדימה והבדיקה צריכים אותו.

1. בוחרים **New** ומחליטים איפה לשמור את `installo.yaml`. בדף Start אפשר להתחיל מתבנית (Desktop app, Windows service, ASP.NET Core service, Command-line tool), מפרויקט Visual Studio, או לפתוח קובץ קיים.
2. עוברים על האשף **New installer**: Source, Product, Files, Shortcuts, Installer screens, Summary. מצביעים על תיקיית ה-`publish` ובוחרים את התוכנית הראשית. אפשר לדלג על כל שלב.
3. ב-**Overview** קוראים את רשימת המשימות. כל פריט שמסומן "To do" או "Needs attention" פותח את הדף שמתקן אותו.
4. בוחרים **Build MSI** בחלק העליון. התוצאה מופיעה ב-**Build results**.

[המדריך למשתמש](user-guide.md) מסביר כל דף.

## 4b. המתקין הראשון שלכם משורת הפקודה

```powershell
installo init --name "Acme Agent" --manufacturer "Acme Ltd"
```

הפקודה כותבת קובץ `installo.yaml` עם הערות ועם `upgradeCode` חדש. לאפליקציה טיפוסית כדאי להתחיל דווקא מתבנית (`installo init --list-templates` מציג אותן; ראו [תבניות](../templates.md)). אחר כך עורכים את הקובץ:

```yaml
# yaml-language-server: $schema=https://raw.githubusercontent.com/shirel11/installo/main/schema/installo.schema.json
schemaVersion: 1

product:
  name: Acme Agent
  manufacturer: Acme Ltd
  version: 1.0.0
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93   # generated once, never changes

files:
  - source: publish/
    exclude: ["*.pdb"]

shortcuts:
  - name: Acme Agent
    target: AcmeAgent.exe
    location: startMenu
```

שלושה כללים שכדאי לזכור מהיום הראשון:

- **ה-`upgradeCode` נוצר פעם אחת ולעולם לא משתנה.** בעזרתו Windows מוצא גרסאות ישנות כדי להחליף אותן. ראו [שדרוגים](../upgrades.md).
- **משתמשים בשלושה שדות בגרסה** (`1.0.0`). Windows Installer מתעלם מהשדה הרביעי כשהוא מחליט על שדרוגים.
- הנתיבים הם יחסיים לתיקייה שמכילה את `installo.yaml`.

השורה `# yaml-language-server` נותנת השלמה אוטומטית וולידציה ב-VS Code ובעורכים אחרים. כל המפתחות מתוארים ב-[מדריך ה-YAML](../yaml-reference.md).

בודקים ואז בונים:

```powershell
installo lint        # parse only, very fast
installo build       # the full pipeline
```

## 5. מה מקבלים

`installo build` מריץ שמונה שלבים ונעצר בשלב הראשון שיש בו שגיאות:

1. ניתוח ה-YAML.
2. קריאת הגדרות החתימה.
3. חתימה על קבצים בינאריים לא חתומים (או אזהרה עליהם).
4. בניית ה-MSI וה-cabinet שלו.
5. ולידציה עם ICE (הכללים של Microsoft ל-MSI תקין).
6. Upgrade Guard, כשמוסרים לו את הגרסה הקודמת.
7. חתימה על ה-MSI.
8. כתיבת קובצי הפלט.

הקבצים מופיעים לצד `installo.yaml`:

| קובץ | מה זה |
|---|---|
| `out\Acme Agent-1.0.0-x64.msi` | המתקין. עם `-o` אפשר לבחור נתיב אחר |
| `out\outputs\...-deployment-guide.md` | מדריך Markdown לצוות ה-IT (פקודות התקנה שקטה, מאפיינים) |
| `out\outputs\` (קבצים נוספים) | חבילת Intune ‏(`.intunewin`) וקובצי manifest של winget, אלא אם כיבו אותם |
| `...-setup.exe` | רק כשהפרויקט מפרט `prerequisites`: תוכנית קטנה שמתקינה אותן קודם ואז מריצה את ה-MSI |

אזהרות לא מכשילות את הבנייה. הוסיפו `--warnaserror` ב-CI אם אתם רוצים שהן יכשילו. לכל הודעה יש קוד כמו `INS3016`; חפשו אותו ב-[Diagnostics](../diagnostics.md).

## 6. לנסות בבטחה

מתקין משנה את המחשב, ולכן כדאי לנסות אותו במקום שאפשר לזרוק.

- **Windows Sandbox (הכי טוב).** הפקודה `installo test` מתקינה, מתקנת ומסירה את ה-MSI בתוך עותק חד-פעמי של Windows, ומציגה כל מה שנשאר מאחור. שום דבר לא נוגע במחשב שלכם. ב-Studio זה הכפתור **Test in Windows Sandbox** ב-**Build results**. ראו [בדיקות](../testing.md).
- **מכונה וירטואלית.** משתמשים ב-snapshot וחוזרים אליו אחרי הבדיקה.
- **המחשב שלכם.** רק לחבילות per-user ‏(`scope: perUser`), ותמיד עם לוג:

```powershell
msiexec /i "out\Acme Agent-1.0.0-x64.msi" /l*v install.log
msiexec /x "out\Acme Agent-1.0.0-x64.msi" /l*v uninstall.log
```

אם ההתקנה נכשלת, הריצו `installo log install.log` כדי לקבל את השלב שנכשל במילים פשוטות.

## 7. לשחרר את הגרסה הבאה

1. שומרים את ה-MSI ששוחרר, למשל בתיקייה בשם `releases`.
2. מעלים את `product.version`.
3. בונים עם baseline כדי שה-Upgrade Guard יבדוק ששדרוגים עדיין עובדים:

```powershell
installo build --baseline releases\Acme-Agent-1.0.0-x64.msi
```

או מגדירים פעם אחת את `upgrade.baseline` ב-YAML. ראו [שדרוגים](../upgrades.md).

## לאן ממשיכים

- [מושגים](../concepts.md): מה Installo מייצר בשבילכם.
- [המדריך למשתמש](user-guide.md): כל דף ב-Studio.
- [Cookbook](../cookbook.md): אפליקציות WPF, שירותים, ASP.NET Core, התקנות per-user, חתימה ועוד.
- [הפניה ל-CLI](../cli.md)

</div>
