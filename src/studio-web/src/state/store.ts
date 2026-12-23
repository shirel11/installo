import { readProject, topicOfPath, type ProjectModel, type Topic } from "../doc/model";
import { pageById, resolvePage, type PageId } from "../doc/nav";
import { TOP_LEVEL_ORDER } from "../schema";
import { applyEdits, EditError, YamlDoc, type PathSegment, type TextEdit } from "../doc/yamlDoc";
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
  /** The user asked to cancel the running build. */
  cancelling?: boolean;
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
export type SandboxState = { status: "idle" } | { status: "running"; message?: string; cancelling?: boolean } | { status: "done"; result: SandboxResult } | { status: "error"; message: string };

export interface StudioState {
  ready: boolean;
  text: string;
  version: number;
  uri: string;
  readOnly: boolean;
  /** A solution or project file (relative to the YAML folder) the host asked to start from; the start screen opens the wizard on it. */
  startProject?: string;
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
  /** The place of the text the YAML view shows (see StudioStore.revealText). A new object for every jump. */
  yamlTarget: { offset: number } | undefined;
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

/** An edit the host has not answered yet. The builder is kept so the edit can be computed again on a newer text. */
interface InFlightEdit {
  builder: Builder;
  /** The version the edits were computed against; the host names it in `editsResult`. */
  version: number;
  /** The text the edits were computed against, and the text they lead to. */
  base: string;
  expected: string;
  attempt: number;
  timer: ReturnType<typeof setTimeout>;
}

/** How often one edit is sent before the user is told it was not applied. */
const MAX_EDIT_ATTEMPTS = 3;
const EDIT_TIMEOUT_MS = 3000;

const EMPTY_THEME: HostTheme = { kind: "light", vars: {} };

/** Central state of the Studio UI: mirrors the host document, queues edits, holds navigation state. */
export class StudioStore {
  private state: StudioState;
  private readonly listeners = new Set<() => void>();
  private queue: Builder[] = [];
  private inFlight: InFlightEdit | undefined;
  /** Every `applyEdits` that has no `editsResult` yet, oldest first: the host answers in order, so this tells whose answer arrived. */
  private unanswered: Array<{ version: number; builder: Builder }> = [];
  /** Whoever waits until no edit is queued or in flight. */
  private idleWaiters: Array<() => void> = [];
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
      yamlTarget: undefined,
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
        // The same document again: Save As gave it a new uri (the desktop host), or the host repeats itself. The user stays where they are.
        if (this.state.ready && m.text === this.state.text) {
          this.renamed(m.uri, { version: m.version, theme: m.theme, readOnly: m.readOnly });
          break;
        }
        const advanced = readAdvanced(m.uri);
        const landing = m.text.trim() === "" || !readProject(new YamlDoc(m.text).toJS()).hasProject ? "start" : "overview";
        this.t = makeT(m.locale);
        this.applyText(m.text, m.version, {
          ready: true,
          uri: m.uri,
          theme: m.theme,
          locale: m.locale,
          readOnly: m.readOnly,
          startProject: landing === "start" && typeof m.startProject === "string" && m.startProject !== "" ? m.startProject : undefined,
          showAdvanced: advanced,
          screen: landing,
          page: landing,
        });
        this.probeLanguageServer();
        break;
      }
      case "textChanged":
        this.applyText(m.text, m.version);
        // Our own edit arrived. Any other text says nothing about it: `editsResult` (or the timer) decides.
        if (m.text === this.inFlight?.expected) this.releaseInFlight();
        this.pump();
        break;
      case "editsResult":
        if (this.answersInFlight(m.version)) {
          if (m.applied) this.releaseInFlight();
          else this.retryInFlight();
          this.pump();
        }
        break;
      case "flush":
        void this.flush().then(() => this.client.flushed(m.id));
        break;
      case "theme":
        this.set({ theme: m.theme });
        break;
      case "notification":
        if (m.method === "installo/progress") {
          const p = m.params as { operation?: string; step?: number; total?: number; message?: string };
          if (p.operation === "build" && this.state.build.status === "running") this.setBuild({ ...this.state.build, step: p.step, total: p.total, message: p.message, log: p.step === undefined ? this.state.build.log : [...(this.state.build.log ?? []).filter((x) => x.step !== p.step), { step: p.step, message: p.message ?? "" }] });
          else if (p.operation === "test" && this.state.sandbox.status === "running") this.set({ sandbox: { ...this.state.sandbox, message: p.message } });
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

  /** The open document got another uri: what is kept per uri moves with it. */
  private renamed(uri: string, patch: Partial<StudioState>): void {
    const { [this.state.uri]: profile, ...rest } = this.state.profileChoice;
    writeAdvanced(uri, this.state.showAdvanced);
    this.set({ ...patch, uri, profileChoice: profile === undefined ? rest : { ...rest, [uri]: profile } });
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
   * edits never use a stale text or version. One edit is in flight at a time, and it is kept until the host
   * confirms it: a refused edit runs again against the new text, so a builder can run more than once.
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
      this.sendEdit(this.queue.shift()!);
    }
    if (!this.inFlight) this.idleWaiters.splice(0).forEach((done) => done());
  }

  /**
   * Writes what the user typed in the last moment (fields write after a short pause) and waits until the host has every edit.
   * The host asks for it before it saves.
   */
  flush(): Promise<void> {
    // Every field writes its text when it loses the focus; this is that event without moving the focus.
    document.activeElement?.dispatchEvent(new FocusEvent("focusout", { bubbles: true }));
    return new Promise((done) => {
      this.idleWaiters.push(done);
      this.pump();
    });
  }

  /** Computes the edits against the current text and sends them. `previous` is the attempt that did not go through. */
  private sendEdit(builder: Builder, previous?: InFlightEdit): void {
    const { doc, text, version } = this.state;
    let edits: TextEdit[];
    try {
      edits = builder(doc);
    } catch (e) {
      if (e instanceof EditError) {
        this.notify("error", e.reason === "syntax" ? this.t("notice.syntaxBlocksEdit") : this.t("notice.editFailed", { reason: e.message }));
        return;
      }
      throw e;
    }
    if (edits.length === 0) return;
    const expected = applyEdits(text, edits);
    // The same result from a different text means the retry would erase what changed in between (the designer's undo writes a whole text back).
    if (previous && previous.base !== text && previous.expected === expected) {
      this.notify("error", this.t("notice.editNotApplied"));
      return;
    }
    // Guards against a host that drops the message. If it was only slow, the version check of the host refuses the second copy.
    const timer = setTimeout(() => {
      this.retryInFlight();
      this.pump();
    }, EDIT_TIMEOUT_MS);
    this.inFlight = { builder, version, base: text, expected, attempt: (previous?.attempt ?? 0) + 1, timer };
    this.unanswered.push({ version, builder });
    this.client.applyEdits(version, edits);
  }

  /** Takes the oldest message the answer fits, and tells whether it is the edit in flight. A late answer to a settled or abandoned edit is not. */
  private answersInFlight(version: number): boolean {
    const at = this.unanswered.findIndex((u) => u.version === version);
    if (at < 0) return false;
    const answered = this.unanswered[at]!;
    this.unanswered.splice(0, at + 1);
    return answered.builder === this.inFlight?.builder && version === this.inFlight.version;
  }

  /** The edit in flight was refused or got no answer: sends it again, ahead of the queue, or tells the user it was not applied. */
  private retryInFlight(): void {
    const edit = this.inFlight;
    if (!edit) return;
    this.releaseInFlight();
    if (edit.attempt < MAX_EDIT_ATTEMPTS) this.sendEdit(edit.builder, edit);
    else this.notify("error", this.t("notice.editNotApplied"));
  }

  private releaseInFlight(): void {
    clearTimeout(this.inFlight?.timer);
    this.inFlight = undefined;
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
      if (!here && p.offset !== undefined && this.state.viewMode !== "visual") this.revealText(p.offset);
      return;
    }
    if (p.path && p.path.length > 0) {
      this.navigate(topicOfPath(p.path), p.path);
      // The form is not on screen in the YAML view: show the place in the text.
      if (p.offset !== undefined && this.state.viewMode === "yaml") this.revealText(p.offset);
      return;
    }
    if (p.offset !== undefined) {
      this.revealText(p.offset);
      return;
    }
    // About the package as a whole: no field and no line to jump to.
    this.navigatePage("results");
    this.notify("info", this.t("problems.noPlace"));
  }

  /** Shows a place of the YAML text: in the text editor of the IDE, or in the YAML view when the host has no text editor (see hasTextEditor). */
  revealText(offset: number): void {
    if (hasTextEditor(this.state)) this.client.revealText(offset);
    else this.set({ viewMode: this.state.viewMode === "split" ? "split" : "yaml", yamlTarget: { offset }, paletteOpen: false });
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
    if (loc) this.revealText(loc.offset);
  }

  setActivePath(path: PathSegment[] | undefined): void {
    this.set({ activePath: path });
  }

  setAdvanced(show: boolean): void {
    writeAdvanced(this.state.uri, show);
    this.set({ showAdvanced: show });
  }

  setViewMode(viewMode: ViewMode): void {
    this.set({ viewMode, yamlTarget: undefined });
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

/** True when the host shows text in an editor of its own (an IDE). A host that owns the files itself, the desktop app, has none. */
export const hasTextEditor = (s: Pick<StudioState, "host">): boolean => s.host.commands.length === 0;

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
