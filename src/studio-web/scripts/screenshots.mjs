// Takes the Studio screenshots of the user guide and the README (docs/images/studio/<name>-<locale>.png) from the built UI (dist/),
// with the demo project, in English and Hebrew.
// Usage: npm run build && npx playwright install chromium && npm run screenshots
import { createServer } from "node:http";
import { mkdir, readFile } from "node:fs/promises";
import { extname, join, dirname } from "node:path";
import { fileURLToPath } from "node:url";
import { chromium } from "playwright";

const root = join(dirname(fileURLToPath(import.meta.url)), "..");
const outDir = join(root, "..", "..", "docs", "images", "studio");
const types = { ".html": "text/html", ".js": "text/javascript", ".css": "text/css" };
const server = createServer(async (req, res) => {
  const path = new URL(req.url, "http://x").pathname;
  try {
    const body = await readFile(join(root, "dist", path === "/" ? "index.html" : path));
    res.writeHead(200, { "content-type": types[extname(path || ".html")] ?? "text/html" });
    res.end(body);
  } catch {
    res.writeHead(404).end();
  }
}).listen(0);
const port = server.address().port;

// The labels the script clicks, per interface language (from src/i18n).
const labels = {
  en: {
    overview: "Overview", product: "Product", install: "What gets installed", files: "Files", steps: "Install steps",
    prerequisites: "Required software", screens: "Installer screens", split: "Split", visual: "Visual",
    recipe: "Copy a folder the user chose", recipeAdd: "Add to the project", build: "Build MSI", distribute: "Build and distribute", results: "Build results", dismiss: "Dismiss message",
  },
  he: {
    overview: "סקירה", product: "מוצר", install: "מה מותקן", files: "קבצים", steps: "שלבי ההתקנה",
    prerequisites: "תוכנות נדרשות", screens: "מסכי ההתקנה", split: "מפוצל", visual: "ויזואלי",
    recipe: "העתקת תיקייה שהמשתמש בחר", recipeAdd: "הוספה לפרויקט", build: "בניית MSI", distribute: "בנייה והפצה", results: "תוצאות הבנייה", dismiss: "סגירת הודעה",
  },
};

await mkdir(outDir, { recursive: true });
const browser = await chromium.launch();
for (const locale of ["en", "he"]) {
  const L = labels[locale];
  const page = await browser.newPage({ viewport: { width: 1400, height: 860 } });
  await page.goto(`http://localhost:${port}/?demo=1&locale=${locale}`);
  const nav = page.getByRole("navigation");
  const go = async (...names) => {
    for (const name of names) await nav.getByRole("button", { name }).first().click();
    await page.waitForTimeout(600);
  };
  const shot = async (name) => {
    await page.mouse.move(0, 0);
    const dismiss = page.getByRole("button", { name: L.dismiss });
    if (await dismiss.count()) await dismiss.first().click();
    await page.screenshot({ path: join(outDir, `${name}-${locale}.png`) });
  };

  await go(L.overview);
  await shot("overview");

  await go(L.product);
  await page.getByRole("tab", { name: L.split, exact: true }).click();
  await page.waitForTimeout(600);
  await shot("split");
  await page.getByRole("tab", { name: L.visual, exact: true }).click();

  await go(L.install, L.files);
  await shot("files");

  // The recipe adds a page with a folder question, its checks and a copy step, so the steps page and the board have content.
  await go(L.steps);
  await page.getByRole("button", { name: L.recipe }).click();
  await page.getByPlaceholder("bin\\Tool.exe").fill("bin\\Toolkit.exe");
  await page.getByPlaceholder("bin\\Tool.exe").press("Enter");
  await page.getByRole("button", { name: L.recipeAdd }).click();
  await page.waitForTimeout(600);
  await shot("steps");

  await go(L.prerequisites);
  await shot("prerequisites");

  await go(L.screens);
  await shot("designer");
  await page.locator("[data-experience-mode=board]").click();
  await page.waitForTimeout(1200);
  await shot("board");

  await page.getByRole("button", { name: L.build }).first().click();
  await page.waitForTimeout(3500);
  await go(L.distribute, L.results);
  await shot("results");

  await page.close();
}
await browser.close();
server.close();
