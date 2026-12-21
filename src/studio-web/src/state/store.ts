import { readProject, topicOfPath, type ProjectModel, type Topic } from "../doc/model";
import { pageById, resolvePage, type PageId } from "../doc/nav";
import { TOP_LEVEL_ORDER } from "../schema";
import { EditError, YamlDoc, type PathSegment, type TextEdit } from "../doc/yamlDoc";
import type { HostClient } from "../host/client";
import { RpcFailure } from "../host/client";
import type { HostState, HostTheme, HostToWeb, Locale } from "../host/protocol";
import { makeT, type StringKey, type TFunction } from "../i18n";
import type { LastBuild } from "./buildTypes";
import { applyView, readView, writeView, type ViewPrefs } from "../theme/view";
import { computeProblems, countByTopic, mergeBuildProblems, type LspDiagnostic, type Problem } from "./problems";

export type ViewMode = "visual" | "yaml" | "split";

export interface Notice {
  kind: "info" | "error";
  message: string;
  id: number;
}

/** State of the last "Build MSI" run, shown in the header. */
export interface BuildState {
  status: "idle" | "running" | "done" | "failed";
  step?: number;
  total?: number;
  message?: string;
  msiPath?: string;
  /** Number of diagnostics of a failed run. */
  diagnostics?: number;
  /** The steps reported so far by `installo/progress`, in order. */
  log?: Array<{ step: number; message: string }>;
}

/** The sandbox test (Windows Sandbox install, repair, uninstall). It lives in the store so the command bar and the results page share one run. */
export interface SandboxResult {
  started?: boolean;
  success?: boolean;
  logsFolder?: string;
  steps?: Array<{ name: string; exitCode?: number; succeeded?: boolean; log?: string }>;
  leftovers?: string[];
  error?: string;
  diagnostics?: import("./buildTypes").ServerDiagnostic[];
}
export type SandboxState = { status: "idle" } | { status: "running"; message?: string } | { status: "done"; result: SandboxResult } | { status: "error"; message: string };

export interface StudioState {
  ready: boolean;
  text: string;
  version: number;
  uri: string;
  readOnly: boolean;
  theme: HostTheme;
  locale: Locale;
  doc: YamlDoc;
  project: ProjectModel;
  hostDiagnostics: LspDiagnostic[];
  problems: Problem[];
  problemCounts: Partial<Record<Topic, number>>;
  /** undefined until the first rpc answered; false when the host has no language server. */
  languageServer: boolean | undefined;
  screen: Topic;
  /** The page inside the screen (a screen can show several pages, for example Services and Firewall). */
  page: PageId;
  /** True after navigate(topic) without a path or page: the screen shows all its sections, not one page of them. */
  whole: boolean;
  build: BuildState;
  /** The last finished build (result, outputs, diagnostics). Kept when the status strip is dismissed. */
  lastBuild: LastBuild | undefined;
  /** The build profile chosen in the command bar, per project (document URI), for this session. Absent: the default values. */
  profileChoice: Record<string, string>;
  /** The last Windows Sandbox test of this session. */
  sandbox: SandboxState;
  /** What the host can do with files and its own windows (`installo/hostState`). Empty commands: the host has none, and the command bar shows no file commands. */
  host: HostState;
  /** Suggestions the user dismissed in this session (kind and title). */
  dismissedSuggestions: string[];
  /** Path to focus on the current screen (set by Problems, search and the palette). */
  focusPath: PathSegment[] | undefined;
  focusToken: number;
  /** Path of the field that has the focus; the context panel explains it. */
  activePath: PathSegment[] | undefined;
  showAdvanced: boolean;
  viewMode: ViewMode;
  paletteOpen: boolean;
  problemsOpen: boolean;
  notice: Notice | undefined;
  /** Source files and folders the user picked this session (they are not stored in the YAML until used). */
  pickedSources: string[];
  /** Density and UI scale (View menu), saved in localStorage. */
  view: ViewPrefs;
  /** Counts build or save attempts: required-field errors show on every field once it is above 0. */
  attempts: number;
  /** Changes when something asks the Problems panel to take the focus. */
  problemsFocusToken: number;
}

type Builder = (doc: YamlDoc) => TextEdit[];

const EMPTY_THEME: HostTheme = { kind: "light", vars: {} };

/** Central state of the Studio UI: mirrors the host document, queues edits, holds navigation state. */
export class StudioStore {
  private state: StudioState;
  private readonly listeners = new Set<() => void>();
  private queue: Builder[] = [];
  private inFlight = false;
  private inFlightTimer: ReturnType<typeof setTimeout> | undefined;
  private noticeId = 0;
  private t: TFunction;

  constructor(readonly client: HostClient) {
    const doc = new YamlDoc("", TOP_LEVEL_ORDER);
    this.t = makeT("en");
    this.state = {
      ready: false,
      text: "",
      version: 0,
      uri: "",
      readOnly: false,
      theme: EMPTY_THEME,
      locale: "en",
      doc,
      project: readProject(undefined),
      hostDiagnostics: [],
      problems: [],
      problemCounts: {},
      languageServer: undefined,
      screen: "start",
      page: "start",
      whole: false,
      build: { status: "idle" },
      lastBuild: undefined,
      profileChoice: {},
      sandbox: { status: "idle" },
      host: { commands: [], autoSave: false, recent: [] },
      dismissedSuggestions: [],
      focusPath: undefined,
      focusToken: 0,
      activePath: undefined,
      showAdvanced: false,
      viewMode: "visual",
      paletteOpen: false,
      problemsOpen: true,
      notice: undefined,
      pickedSources: [],
      view: readView(),
      attempts: 0,
      problemsFocusToken: 0,
    };
    applyView(document.documentElement, this.state.view);
    client.onMessage((m) => this.onHostMessage(m));
  }

  // ------------------------------------------------------------ subscription

  subscribe = (listener: () => void): (() => void) => {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  };

  getState = (): StudioState => this.state;

  private set(patch: Partial<StudioState>): void {
    this.state = { ...this.state, ...patch };
    for (const l of [...this.listeners]) l();
  }

  /** Starts the conversation with the host. */
  start(): void {
    this.client.ready();
  }

  // ------------------------------------------------------------ host messages

  private onHostMessage(m: HostToWeb): void {
    switch (m.type) {
      case "init": {
        const advanced = readAdvanced(m.uri);
        const landing = m.text.trim() === "" || !readProject(new YamlDoc(m.text).toJS()).hasProject ? "start" : "overview";
        this.t = makeT(m.locale);
        this.applyText(m.text, m.version, {
          ready: true,
          uri: m.uri,
          theme: m.theme,
          locale: m.locale,
          readOnly: m.readOnly,
          showAdvanced: advanced,
          screen: landing,
          page: landing,
        });
        this.probeLanguageServer();
        break;
      }
      case "textChanged":
        this.releaseInFlight();
        this.applyText(m.text, m.version);
        this.pump();
        break;
      case "theme":
        this.set({ theme: m.theme });
        break;
      case "notification":
        if (m.method === "installo/progress") {
          const p = m.params as { operation?: string; step?: number; total?: number; message?: string };
          if (p.operation === "build" && this.state.build.status === "running") this.setBuild({ ...this.state.build, step: p.step, total: p.total, message: p.message, log: p.step === undefined ? this.state.build.log : [...(this.state.build.log ?? []).filter((x) => x.step !== p.step), { step: p.step, message: p.message ?? "" }] });
          else if (p.operation === "test" && this.state.sandbox.status === "running") this.set({ sandbox: { status: "running", message: p.message } });
        } else if (m.method === "installo/hostState") {
          const p = m.params as Partial<HostState> | null;
          if (p && Array.isArray(p.commands)) this.set({ host: { commands: p.commands, autoSave: p.autoSave === true, recent: Array.isArray(p.recent) ? p.recent : [] } });
        } else if (m.method === "textDocument/publishDiagnostics") {
          const p = m.params as { uri?: string; diagnostics?: LspDiagnostic[] };
          this.setHostDiagnostics(p.diagnostics ?? []);
        }
        break;
      case "rpcResult":
        break;
    }
  }

  private probeLanguageServer(): void {
    this.client.rpc("installo/version").then(
      () => this.set({ languageServer: true }),
      (e: unknown) => this.set({ languageServer: e instanceof RpcFailure && e.unavailable ? false : undefined }),
    );
  }

  /**
   * The problems of the editor (YAML, schema, references, language server) plus the diagnostics of the last build.
   * The build's diagnostics describe the text it was started with: they are listed until the document changes or a new build starts.
   */
  private allProblems(doc: YamlDoc, text: string, hostDiagnostics: LspDiagnostic[], t: TFunction, lastBuild: LastBuild | undefined, building: boolean): Problem[] {
    const editor = computeProblems(doc, text, hostDiagnostics, t);
    if (!lastBuild || building || lastBuild.text !== text) return editor;
    const name = decodeURIComponent(this.state.uri.split("/").pop() ?? "") || "installo.yaml";
    return mergeBuildProblems(editor, lastBuild.diagnostics, doc, text, name);
  }

  /** Recomputes `problems` after the build state, the build result or the language changed. */
  private refreshProblems(patch: Partial<StudioState> = {}): void {
    const s = { ...this.state, ...patch };
    const problems = this.allProblems(s.doc, s.text, s.hostDiagnostics, makeT(s.locale), s.lastBuild, s.build.status === "running");
    this.set({ ...patch, problems, problemCounts: countByTopic(problems) });
  }

  private applyText(text: string, version: number, extra: Partial<StudioState> = {}): void {
    const doc = new YamlDoc(text, TOP_LEVEL_ORDER);
    this.refreshProblems({ ...extra, text, version, doc, project: readProject(doc.toJS()) });
  }

  private setHostDiagnostics(list: LspDiagnostic[]): void {
    this.refreshProblems({ hostDiagnostics: list });
  }

  // ------------------------------------------------------------ editing

  /**
   * Queues an edit. The builder runs against the newest text when it is its turn, so quick successive
   * edits never use a stale text or version. One edit is in flight at a time.
   */
  edit(builder: Builder): void {
    if (this.state.readOnly) {
      this.notify("info", this.t("notice.readOnly"));
      return;
    }
    this.queue.push(builder);
    this.pump();
  }

  private pump(): void {
    while (!this.inFlight && this.queue.length > 0) {
      const builder = this.queue.shift()!;
      let edits: TextEdit[];
      try {
        edits = builder(this.state.doc);
      } catch (e) {
        if (e instanceof EditError) {
          this.notify("error", e.reason === "syntax" ? this.t("notice.syntaxBlocksEdit") : this.t("notice.editFailed", { reason: e.message }));
          continue;
        }
        throw e;
      }
      if (edits.length === 0) continue;
      this.inFlight = true;
      // The host always answers with textChanged. A timer guards against a host that drops the message.
      this.inFlightTimer = setTimeout(() => {
        this.inFlight = false;
        this.pump();
      }, 3000);
      this.client.applyEdits(this.state.version, edits);
    }
  }

  private releaseInFlight(): void {
    this.inFlight = false;
    if (this.inFlightTimer) clearTimeout(this.inFlightTimer);
    this.inFlightTimer = undefined;
  }

  /** Edit that sets a scalar and removes the key when the value is empty and the key is optional. */
  setField(path: PathSegment[], value: string | number | boolean | null, opts: { removeWhenEmpty?: boolean } = {}): void {
    this.edit((doc) => {
      if (opts.removeWhenEmpty && (value === "" || value === null)) return doc.has(path) ? doc.remove(path) : [];
      if (doc.get(path) === value) return [];
      return doc.set(path, value);
    });
  }

  // ------------------------------------------------------------ navigation and UI state

  navigate(screen: Topic, path?: PathSegment[], page?: PageId): void {
    this.set({ screen, page: resolvePage(screen, path, page), whole: !path && !page, focusPath: path, focusToken: this.state.focusToken + 1, paletteOpen: false });
  }

  /** Opens a page of the navigation. (navigate(topic) alone shows the whole screen of the topic; prefer navigatePage.) A sub-page such as Firewall shows its screen filtered to that page. */
  navigatePage(page: PageId, path?: PathSegment[]): void {
    this.navigate(pageById(page).topic, path, page);
  }

  setBuild(build: BuildState): void {
    // The build's diagnostics leave the Problems list while a new build runs and come back with its result.
    if ((build.status === "running") !== (this.state.build.status === "running")) this.refreshProblems({ build });
    else this.set({ build });
  }

  setLastBuild(lastBuild: LastBuild | undefined): void {
    this.refreshProblems({ lastBuild });
  }

  /** Chooses the build profile for the open project (undefined: the default values). Kept for this session. */
  setProfile(profile: string | undefined): void {
    const { [this.state.uri]: _gone, ...rest } = this.state.profileChoice;
    this.set({ profileChoice: profile === undefined ? rest : { ...rest, [this.state.uri]: profile } });
  }

  setSandbox(sandbox: SandboxState): void {
    this.set({ sandbox });
  }

  /** Hides a suggestion for the rest of the session. */
  dismissSuggestion(key: string): void {
    if (!this.state.dismissedSuggestions.includes(key)) this.set({ dismissedSuggestions: [...this.state.dismissedSuggestions, key] });
  }

  /** Jumps to the page and field of a problem: the page its code names, else the field's page, else the YAML text. */
  goToProblem(p: Problem): void {
    if (p.page) {
      const here = p.path && p.path.length > 0 ? p.path : undefined;
      this.navigatePage(p.page, here);
      if (!here && p.offset !== undefined && this.state.viewMode !== "visual") this.client.revealText(p.offset);
      return;
    }
    if (p.path && p.path.length > 0) {
      this.navigate(topicOfPath(p.path), p.path);
      return;
    }
    if (p.offset !== undefined) this.client.revealText(p.offset);
  }

  /** A build or save was tried: from now on every required field that is empty shows its error. */
  noteAttempt(): void {
    this.set({ attempts: this.state.attempts + 1 });
  }

  /** Opens the Problems panel and moves the focus into it. */
  focusProblems(): void {
    this.set({ problemsOpen: true, problemsFocusToken: this.state.problemsFocusToken + 1 });
  }

  revealPath(path: PathSegment[]): void {
    const loc = this.state.doc.locate(path);
    if (loc) this.client.revealText(loc.offset);
  }

  setActivePath(path: PathSegment[] | undefined): void {
    this.set({ activePath: path });
  }

  setAdvanced(show: boolean): void {
    writeAdvanced(this.state.uri, show);
    this.set({ showAdvanced: show });
  }

  setViewMode(viewMode: ViewMode): void {
    this.set({ viewMode });
  }

  setPalette(paletteOpen: boolean): void {
    this.set({ paletteOpen });
  }

  setProblemsOpen(problemsOpen: boolean): void {
    this.set({ problemsOpen });
  }

  setLocale(locale: Locale): void {
    this.t = makeT(locale);
    this.refreshProblems({ locale });
  }

  /** Changes density and/or UI scale, saves them and applies them to the page. */
  setView(patch: Partial<ViewPrefs>): void {
    const view = { ...this.state.view, ...patch };
    writeView(view);
    applyView(document.documentElement, view);
    this.set({ view });
  }

  addPickedSources(paths: string[]): void {
    const merged = [...this.state.pickedSources];
    for (const p of paths) if (!merged.includes(p)) merged.push(p);
    this.set({ pickedSources: merged });
  }

  notify(kind: Notice["kind"], message: string): void {
    this.set({ notice: { kind, message, id: ++this.noticeId } });
  }

  clearNotice(): void {
    this.set({ notice: undefined });
  }

  translate(key: StringKey, params?: Record<string, string | number>): string {
    return this.t(key, params);
  }
}

function readAdvanced(uri: string): boolean {
  try {
    return window.localStorage.getItem("installo.advanced." + uri) === "1";
  } catch {
    return false;
  }
}

function writeAdvanced(uri: string, v: boolean): void {
  try {
    window.localStorage.setItem("installo.advanced." + uri, v ? "1" : "0");
  } catch {
    /* storage can be blocked in a webview */
  }
}
