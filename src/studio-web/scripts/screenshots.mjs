// Takes screenshots of the built UI (dist/) in light, dark and Hebrew with Playwright.
// Usage: npm run build && npx playwright install chromium && npm run screenshots
import { createServer } from "node:http";
import { readFile } from "node:fs/promises";
import { extname, join, dirname } from "node:path";
import { fileURLToPath } from "node:url";
import { chromium } from "playwright";

const root = join(dirname(fileURLToPath(import.meta.url)), "..");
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
const browser = await chromium.launch();
const shots = [
  ["shell-light", "?theme=light&demo=1", "files"],
  ["shell-dark", "?theme=dark&demo=1", "product"],
  ["shell-hebrew", "?locale=he&demo=1", "product"],
];
for (const [name, query, screen] of shots) {
  const page = await browser.newPage({ viewport: { width: 1400, height: 860 } });
  await page.goto(`http://localhost:${port}/${query}`);
  await page.getByRole("navigation").getByRole("button").nth(screen === "files" ? 2 : 1).click();
  await page.waitForTimeout(500);
  await page.screenshot({ path: join(root, "docs", `${name}.png`) });
  await page.close();
}
await browser.close();
server.close();
