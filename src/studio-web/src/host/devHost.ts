import { METHOD_NOT_FOUND, REQUEST_CANCELLED, type HostCommandName, type HostState, type HostTheme, type HostToWeb, type HostTransport, type Locale, type TextEdit, type ThemeKind, type WebToHost } from "./protocol";
import type { InspectProjectResult, ResolveFilesResult, ScanFolderResult } from "./rpcTypes";
import { parse } from "yaml";
import { localCatalog } from "../state/references";
import sampleYaml from "../../../../samples/basic/installo.yaml?raw";

/** Applies edits (all against the same text) from the last to the first. */
export function applyTextEdits(text: string, edits: TextEdit[]): string {
  const sorted = [...edits].sort((a, b) => b.offset - a.offset);
  let out = text;
  for (const e of sorted) out = out.slice(0, e.offset) + e.text + out.slice(e.offset + e.length);
  return out;
}

/** Theme that a dev host sends when it plays the IDE. Values follow the Fluent 2 palettes. */
export function devTheme(kind: ThemeKind): HostTheme {
  if (kind === "dark") {
    return { kind, vars: { "--installo-bg": "#1f1f1f", "--installo-bg-raised": "#2b2b2b", "--installo-fg": "#ffffff", "--installo-muted": "#d6d6d6", "--installo-border": "#666666", "--installo-accent": "#479ef5" } };
  }
  if (kind === "highContrast") {
    return { kind, vars: { "--installo-bg": "#000000", "--installo-bg-raised": "#000000", "--installo-fg": "#ffffff", "--installo-muted": "#ffffff", "--installo-border": "#ffffff", "--installo-accent": "#ffff00" } };
  }
  return { kind, vars: {} };
}

export interface DevHostOptions {
  text?: string;
  locale?: Locale;
  theme?: ThemeKind;
  /** Send two sample diagnostics so the Problems panel has something to show. */
  demo?: boolean;
  /** Answer the project inspection rpcs (`installo/inspectProject`, `scanFolder`, `resolveFiles`) with fake data. Default true. */
  fakeProject?: boolean;
  /** Pretend a language server is there: builds with progress, explain, quick fixes, suggestions, import, tools. For `?demo=1`. Default false. */
  fakeServer?: boolean;
  /** Sent as `init.startProject`, like an IDE command that starts from a solution. */
  startProject?: string;
}

/** What `publish/` holds in the demo: the programs of the sample project (Acme Agent) and what they need. */
const FAKE_FILES = ["AcmeAgent.Service.exe", "AcmeAgent.Console.exe", "AcmeAgent.Core.dll", "AcmeAgent.deps.json", "AcmeAgent.runtimeconfig.json", "Newtonsoft.Json.dll", "app.ico", "locales/he/strings.json", "locales/en/strings.json", "runtimes/win-x64/native/e_sqlite3.dll", "AcmeAgent.pdb"];
/** Sizes by position, so the tree shows believable numbers. */
const fakeSize = (i: number): number => 1000 * (i + 1);

/** A 1x1 PNG, so the icon previews have a real image to show in the browser demo. */
const FAKE_PNG = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/q842iQAAAABJRU5ErkJggg==";

/** Fake answer of `installo/inspectProject`: a WPF app "Acme Notes" by "Acme", plus its class library. */
export function fakeInspectProject(path: string): InspectProjectResult {
  const notes = {
    path: "AcmeNotes/AcmeNotes.csproj", name: "AcmeNotes", assemblyName: "AcmeNotes", outputType: "winexe" as const, appKind: "desktop" as const,
    product: "Acme Notes", company: "Acme", version: "1.2.0", description: "Quick notes for busy people", icon: "AcmeNotes/app.ico",
    targetFramework: "net8.0-windows", runtimeIdentifier: "win-x64", selfContained: false, publishDir: "publish/", publishDirExists: true, exeName: "AcmeNotes.exe",
  };
  if (!/\.slnx?$/i.test(path)) return { kind: "project", main: 0, projects: [{ ...notes, path }] };
  const core = { ...notes, path: "Acme.Core/Acme.Core.csproj", name: "Acme.Core", assemblyName: "Acme.Core", outputType: "library" as const, appKind: "library" as const, product: null, version: null, icon: null, publishDir: null, publishDirExists: false, exeName: null };
  return { kind: "solution", main: 1, projects: [core, notes] };
}

/** Fake answer of `installo/scanFolder`: only `publish/` exists. */
export function fakeScanFolder(folder: string): ScanFolderResult {
  if (folder.replace(/\\/g, "/").replace(/\/+$/, "") !== "publish") return { exists: false, fileCount: 0, totalBytes: 0, executables: [], icons: [] };
  return {
    exists: true, fileCount: 10, totalBytes: 4_200_000,
    executables: [{ path: "AcmeNotes.exe", productName: "Acme Notes", companyName: "Acme", fileDescription: "Acme Notes", fileVersion: "1.2.0.0", hasIcon: true }],
    icons: ["app.ico"],
  };
}

/** `*.ext` style patterns of an exclude list, as a test on a file name. */
function excluded(path: string, exclude: readonly string[]): boolean {
  const name = path.split("/").pop() ?? path;
  return exclude.some((g) => new RegExp("^" + g.replace(/[.+^${}()|[\]\\]/g, "\\$&").replace(/\*/g, ".*").replace(/\?/g, ".") + "$", "i").test(name));
}

/** A fake `installo/detectVersion` answer: a file named like "noversion" has no version, "missing" does not exist. */
function fakeDetectVersion(path: string): { exists: boolean; version: string | null; source: string | null; file: string | null } {
  if (/missing/i.test(path)) return { exists: false, version: null, source: null, file: null };
  if (/noversion/i.test(path)) return { exists: true, version: null, source: null, file: path };
  return { exists: true, version: "2.4.1.0", source: "FileVersion", file: path };
}

/** A short visible banner at the bottom of the page (DevHost only). */
function showDevNotice(text: string): void {
  const el = document.createElement("div");
  el.setAttribute("role", "status");
  el.textContent = text;
  el.style.cssText = "position:fixed;bottom:16px;left:50%;transform:translateX(-50%);background:#323130;color:#fff;padding:8px 16px;border-radius:4px;z-index:100000;font:14px sans-serif";
  document.body.appendChild(el);
  setTimeout(() => el.remove(), 4000);
}

/**
 * Fake answer of `installo/resolveFiles` for one source: the folder `publish/` holds the demo files, a single file source is one file,
 * any other folder is empty. Anything in `exclude` is left out, like the real server does.
 */
export function fakeResolveFiles(source = "publish/", exclude: readonly string[] = []): ResolveFilesResult {
  const norm = source.replace(/\\/g, "/");
  let paths: string[];
  if (/^publish\/?$/.test(norm)) paths = FAKE_FILES;
  else if (/[*?]/.test(norm)) paths = [];
  else if (/\.[A-Za-z0-9]{1,6}$/.test(norm)) paths = [norm.split("/").pop()!];
  else paths = [];
  const files = paths.filter((p) => !excluded(p, exclude)).map((path) => ({ path, size: fakeSize(FAKE_FILES.indexOf(path) >= 0 ? FAKE_FILES.indexOf(path) : 4) }));
  return { files, total: files.length };
}

/**
 * Stand-in for the IDE when the UI runs in a plain browser (`npm run dev`).
 * It keeps the text in memory, applies edits, and has no language server: only the three project inspection rpcs are faked, every other rpc answers -32601.
 */
export class DevHost implements HostTransport {
  private readonly listeners = new Set<(m: HostToWeb) => void>();
  private text: string;
  private version = 1;
  private autoSave = true;
  /** Timers of the fake requests that are still running, by rpc id. */
  private readonly running = new Map<number | string, Array<ReturnType<typeof setTimeout>>>();
  private recent = ["C:\\Projects\\Acme\\installo.yaml", "C:\\Projects\\Notes\\installo.yaml"];
  /** The host commands the web UI sent (the dev host has no files to open or save, so it only records them). */
  readonly commands: Array<{ action: string; path?: string; value?: boolean }> = [];

  constructor(private readonly options: DevHostOptions = {}) {
    this.text = options.text ?? sampleYaml;
  }

  subscribe(listener: (message: HostToWeb) => void): () => void {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  }

  send(m: WebToHost): void {
    switch (m.type) {
      case "ready":
        this.emit({ type: "init", text: this.text, version: this.version, uri: "file:///dev/installo.yaml", theme: devTheme(this.options.theme ?? "light"), locale: this.options.locale ?? "en", readOnly: false, startProject: this.options.startProject });
        if (this.options.demo) {
          this.emitDemoDiagnostics();
          this.emitHostState();
        }
        break;
      case "applyEdits": {
        const applied = m.version === this.version;
        if (applied) {
          this.text = applyTextEdits(this.text, m.edits);
          this.version++;
        }
        this.emit({ type: "textChanged", text: this.text, version: this.version });
        this.emit({ type: "editsResult", version: m.version, applied });
        break;
      }
      case "rpc":
        if (this.options.fakeServer && this.answerServerRpc(m.id, m.method, m.params)) break;
        if (m.method === "installo/preview") {
          // Same answer the server gives when the preview DLL is not built (PROTOCOL.md), so the UI shows its fallback.
          this.emit({ type: "rpcResult", id: m.id, error: { code: -32010, message: "The embedded UI preview DLL (x64) was not found. Build it with: src\\Native\\EmbeddedUi\\build-native.ps1", data: { reason: "previewDllMissing" } } });
          break;
        }
        this.emit(this.answerRpc(m.id, m.method, m.params));
        break;
      case "cancelRpc": {
        const timers = this.running.get(m.id);
        if (!timers) break;
        this.running.delete(m.id);
        timers.forEach((x) => clearTimeout(x));
        this.emit({ type: "rpcResult", id: m.id, error: { code: REQUEST_CANCELLED, message: "The request was cancelled." } });
        break;
      }
      case "flushed":
        break; // the dev host never asks
      case "pickFiles":
        this.emit({ type: "rpcResult", id: m.id, result: m.kind === "folder" ? ["publish/", "assets/"] : ["publish/AcmeAgent.exe", "docs/readme.txt"] });
        break;
      case "log":
        console.debug(`[studio:${m.level}]`, m.message);
        break;
      case "hostCommand":
        this.commands.push({ action: m.action, path: m.path, value: m.value });
        if (m.action === "autoSave") this.autoSave = m.value === true;
        if (m.action === "clearRecent") this.recent = [];
        if (this.options.demo) this.emitHostState();
        break;
      case "openFile":
        // A plain browser cannot open files: say so, instead of doing nothing.
        console.debug("[studio] host action", m);
        if (typeof document !== "undefined") showDevNotice(`Dev host: would open or show ${m.path}`);
        break;
      case "revealText":
        console.debug("[studio] host action", m);
        break;
    }
  }

  private answerRpc(id: number | string, method: string, params: unknown): HostToWeb {
    const p = (params ?? {}) as { path?: string; folder?: string };
    if (this.options.fakeProject !== false) {
      if (method === "installo/inspectProject") return { type: "rpcResult", id, result: fakeInspectProject(p.path ?? "") };
      if (method === "installo/scanFolder") return { type: "rpcResult", id, result: fakeScanFolder(p.folder ?? "") };
      if (method === "installo/resolveFiles") {
        const q = params as { source?: string; exclude?: string[] } | undefined;
        return { type: "rpcResult", id, result: fakeResolveFiles(q?.source, q?.exclude) };
      }
      if (method === "installo/hashFile") return { type: "rpcResult", id, result: { sha256: "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", size: 1024 } };
      if (method === "installo/references") {
        let raw: Record<string, unknown> = {};
        try {
          const js: unknown = parse(this.text);
          if (js && typeof js === "object" && !Array.isArray(js)) raw = js as Record<string, unknown>;
        } catch {
          /* syntax error while the user types: only the built-in groups */
        }
        return { type: "rpcResult", id, result: localCatalog(raw) };
      }
      if (method === "installo/detectVersion") return { type: "rpcResult", id, result: fakeDetectVersion(p.path ?? "") };
      if (method === "installo/readImage") return { type: "rpcResult", id, result: { mimeType: "image/png", data: FAKE_PNG } };
      if (method === "installo/suggest") return { type: "rpcResult", id, result: { suggestions: [{ kind: "prerequisite", title: ".NET 8 Desktop Runtime", reason: "AcmeAgent.runtimeconfig.json targets Microsoft.WindowsDesktop.App 8.0.", yaml: "prerequisites:\n  - dotnet-desktop-8\n", confidence: "high", section: "prerequisites" }] } };
    }
    return { type: "rpcResult", id, error: { code: METHOD_NOT_FOUND, message: "Dev host: no language server" } };
  }

  /** The `?demo=1` server: believable answers shaped like PROTOCOL.md. Returns false for a method it does not know. */
  private answerServerRpc(id: number | string, method: string, params: unknown): boolean {
    const p = (params ?? {}) as Record<string, unknown>;
    const later = (fn: () => void, delay: number) => void this.running.set(id, [...(this.running.get(id) ?? []), setTimeout(fn, delay)]);
    const reply = (result: unknown, delay = 0) => {
      if (delay === 0) this.emit({ type: "rpcResult", id, result });
      else
        later(() => {
          this.running.delete(id);
          this.emit({ type: "rpcResult", id, result });
        }, delay);
    };
    const diag = (code: string, severity: string, message: string, line?: number) => ({ code, severity, message, ...(line !== undefined ? { range: { start: { line, character: 0 }, end: { line, character: 5 } } } : {}) });
    switch (method) {
      case "installo/version":
        reply({ protocolVersion: "1.1", serverVersion: "demo", name: "installo-server" });
        return true;
      case "installo/model":
        reply({ ok: true, diagnostics: [] });
        return true;
      case "installo/build": {
        const steps = ["Reading the project", "Resolving files", "Signing files", "Building the MSI", "Running ICE checks", "Checking the upgrade", "Writing outputs", "Done"];
        steps.forEach((message, i) => later(() => this.emit({ type: "notification", method: "installo/progress", params: { operation: "build", step: i + 1, total: 8, message } }), i * 250));
        const facts = this.demoFacts();
        reply({ success: true, msiPath: `C:\\demo\\out\\${facts.msiName}`, bundlePath: null, upgradeReportPath: null, outputs: [`C:\\demo\\out\\${facts.slug}-deployment-guide.md`], diagnostics: this.demoDiagnostics().map((d) => diag(d.code, d.severity === 2 ? "warning" : "info", d.message, d.range?.start.line)) }, 8 * 250);
        return true;
      }
      case "installo/explain":
        reply({ kind: "code", found: true, code: p.code, severity: "warning", meaning: "A program file in the package has no digital signature, so Windows may show an unknown publisher warning. Add a signing section or sign the file before the build.", area: "Signing", href: "https://example.invalid/docs/diagnostics" });
        return true;
      case "installo/detectVersion":
        reply(fakeDetectVersion(String(p.path ?? "")));
        return true;
      case "installo/hashFile":
        reply({ sha256: "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", size: 1024 });
        return true;
      case "installo/quickFixes":
        reply({ fixes: [] });
        return true;
      case "installo/suggest":
        reply({
          suggestions: [
            { kind: "prerequisite", title: ".NET 8 Desktop Runtime", reason: "AcmeAgent.runtimeconfig.json asks for Microsoft.WindowsDesktop.App 8.0.", yaml: "prerequisites:\n  - dotnet-desktop-8\n", confidence: "high", section: "prerequisites" },
            { kind: "signing", title: "Sign the program files", reason: "AcmeAgent.Service.exe has no Authenticode signature.", yaml: "signing:\n  provider: certificateStore\n", confidence: "low", section: "signing" },
          ],
        });
        return true;
      case "installo/templates":
        reply({ templates: [{ id: "blank", title: "Blank project", description: "A minimal commented starter file" }, { id: "wpf", title: "WPF app", description: "A desktop app with a shortcut" }, { id: "vsto", title: "Office add-in (VSTO)", description: "An add-in that registers with Office" }] });
        return true;
      case "installo/init":
        reply({ yaml: `schemaVersion: 1\nproduct:\n  name: ${String(p.name ?? "My Product")}\n  manufacturer: ${String(p.manufacturer ?? "My Company")}\n  version: 1.0.0\n  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93\nfiles:\n  - source: publish/\n`, upgradeCode: "8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93" });
        return true;
      case "installo/import":
        reply({ success: true, yaml: "schemaVersion: 1\nproduct:\n  name: Imported Product\n  manufacturer: Acme\n  version: 2.0.0\n  upgradeCode: 1B2C3D4E-5F60-4718-9A0B-C1D2E3F40516\nfiles:\n  - source: bin/\n", report: "# Import report\n\n2 files, 1 shortcut imported.", diagnostics: [diag("INS9001", "warning", "A custom action was not imported."), diag("INS9010", "info", "The upgrade code was kept.")] }, 400);
        return true;
      case "installo/patch":
        reply({ success: true, outputPath: String(p.output ?? "patch.msp"), diagnostics: [] }, 300);
        return true;
      case "installo/transform":
        reply({ success: true, outputPath: String(p.output ?? "x.mst"), diagnostics: [] }, 300);
        return true;
      case "installo/feed":
        reply({ success: true, feedPath: "feed.json", signaturePath: "feed.json.sig", product: "Acme Notes", channel: String(p.channel ?? "stable"), version: "1.2.0", sha256: "9f2b4c1d7e0a5b6c8d3e1f4a7b2c9d0e5f6a7b8c1d2e3f4a5b6c7d8e9f001122", size: 4200000 }, 300);
        return true;
      case "installo/analyzeLog":
        reply({ product: "Acme Notes", productVersion: "1.2.0", outcome: "failed", exitCode: 1603, failingAction: "InstallServices", primaryError: { code: 1920, message: "Service 'AcmeAgent' failed to start.", line: 812 }, explanation: { code: 1920, title: "A service did not start", explanation: "Windows could not start the service after installing it.", fix: "Check the account and the program path of the service." }, filesInUse: [], rebootRequired: false, slowestActions: [{ name: "InstallFiles", elapsed: "00:00:04" }], diagnostics: [] }, 300);
        return true;
      case "installo/doctor":
        reply({ kind: "environment", healthy: false, checks: [{ id: "sandbox", title: "Windows Sandbox", status: "warning", detail: "Windows Sandbox is not turned on.", needed: "installo test", fix: "Turn on Windows Sandbox in Windows Features." }, { id: "sdk", title: "Windows SDK", status: "ok", detail: "makeappx.exe found.", needed: "MSIX output", fix: "" }] }, 300);
        return true;
      case "installo/test":
        later(() => this.emit({ type: "notification", method: "installo/progress", params: { operation: "test", step: 1, total: 4, message: "Installing" } }), 200);
        reply({ started: true, success: true, logsFolder: "C:\\demo\\logs", steps: [{ name: "install", exitCode: 0, succeeded: true }, { name: "repair", exitCode: 0, succeeded: true }, { name: "uninstall", exitCode: 0, succeeded: true }], leftovers: [], error: "", diagnostics: [] }, 1200);
        return true;
      default:
        return false;
    }
  }

  /** Pretends to be the desktop host: every file command, a recent list and the auto save setting. For `?demo=1`. */
  private emitHostState(): void {
    const commands: HostCommandName[] = ["new", "open", "save", "saveAs", "close", "undo", "redo", "diff", "preview", "restartServer", "exit", "autoSave", "openRecent", "clearRecent"];
    this.emit({ type: "notification", method: "installo/hostState", params: { commands, autoSave: this.autoSave, recent: this.recent } satisfies HostState });
  }

  private emit(message: HostToWeb): void {
    // Asynchronous like a real postMessage channel.
    queueMicrotask(() => {
      for (const l of [...this.listeners]) l(message);
    });
  }

  /** Names the demo diagnostics use, taken from the open document so they never contradict it. */
  private demoFacts(): { name: string; version: string; slug: string; msiName: string; programs: string[]; platform: string } {
    let js: Record<string, unknown> = {};
    try {
      const v: unknown = parse(this.text);
      if (v && typeof v === "object" && !Array.isArray(v)) js = v as Record<string, unknown>;
    } catch {
      /* the text has a syntax error while the user types */
    }
    const product = (js.product ?? {}) as Record<string, unknown>;
    const name = typeof product.name === "string" && product.name !== "" ? product.name : "Product";
    const version = typeof product.version === "string" && product.version !== "" ? product.version : "1.0.0";
    const platform = typeof js.platform === "string" && js.platform !== "" ? js.platform : "x64";
    const programs: string[] = [];
    const add = (v: unknown) => {
      if (typeof v === "string" && /\.exe$/i.test(v) && !programs.includes(v)) programs.push(v);
    };
    for (const sv of Array.isArray(js.services) ? js.services : []) add((sv as Record<string, unknown> | null)?.executable);
    for (const sc of Array.isArray(js.shortcuts) ? js.shortcuts : []) add((sc as Record<string, unknown> | null)?.target);
    const slug = name.replace(/[^A-Za-z0-9]+/g, "");
    return { name, version, slug, msiName: `${slug}-${version}-${platform}.msi`, programs, platform };
  }

  /** Two believable findings about the open document: an unsigned program of the project, and an upgrade finding about it. */
  private demoDiagnostics(): Array<{ code: string; severity: number; message: string; range?: { start: { line: number; character: number }; end: { line: number; character: number } } }> {
    if (this.text.trim() === "") return [];
    const { programs, version } = this.demoFacts();
    const first = programs[0];
    if (!first) return [];
    const lines = this.text.split(/\r?\n/);
    const at = lines.findIndex((l) => l.includes(first));
    const range = at >= 0 ? { start: { line: at, character: Math.max(0, lines[at]!.indexOf(first)) }, end: { line: at, character: Math.max(0, lines[at]!.indexOf(first)) + first.length } } : undefined;
    return [
      { code: "INS5101", severity: 2, message: `${first} is not signed.`, range },
      { code: "INS4010", severity: 2, message: `${first} is installed to the same place as in the baseline ${version} but its component has a different GUID.` },
    ];
  }

  private emitDemoDiagnostics(): void {
    this.emit({
      type: "notification",
      method: "textDocument/publishDiagnostics",
      params: { uri: "file:///dev/installo.yaml", diagnostics: this.demoDiagnostics().map((d) => ({ ...d, source: "installo" })) },
    });
  }
}
