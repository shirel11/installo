import { readProject, topicOfPath, type ProjectModel, type Topic } from "../doc/model";
import { TOP_LEVEL_ORDER } from "../schema";
import { EditError, YamlDoc, type PathSegment, type TextEdit } from "../doc/yamlDoc";
import type { HostClient } from "../host/client";
import { RpcFailure } from "../host/client";
import type { HostTheme, HostToWeb, Locale } from "../host/protocol";
import { makeT, type StringKey, type TFunction } from "../i18n";
import { computeProblems, countByTopic, type LspDiagnostic, type Problem } from "./problems";

export type ViewMode = "visual" | "yaml" | "split";

export interface Notice {
  kind: "info" | "error";
  message: string;
  id: number;
}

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
      focusPath: undefined,
      focusToken: 0,
      activePath: undefined,
      showAdvanced: false,
      viewMode: "visual",
      paletteOpen: false,
      problemsOpen: true,
      notice: undefined,
      pickedSources: [],
    };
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
        this.t = makeT(m.locale);
        this.applyText(m.text, m.version, {
          ready: true,
          uri: m.uri,
          theme: m.theme,
          locale: m.locale,
          readOnly: m.readOnly,
          showAdvanced: advanced,
          screen: m.text.trim() === "" || !readProject(new YamlDoc(m.text).toJS()).hasProject ? "start" : "product",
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
        if (m.method === "textDocument/publishDiagnostics") {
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

  private applyText(text: string, version: number, extra: Partial<StudioState> = {}): void {
    const doc = new YamlDoc(text, TOP_LEVEL_ORDER);
    const locale = extra.locale ?? this.state.locale;
    const t = makeT(locale);
    const hostDiagnostics = this.state.hostDiagnostics;
    const problems = computeProblems(doc, text, hostDiagnostics, t);
    this.set({ ...extra, text, version, doc, project: readProject(doc.toJS()), problems, problemCounts: countByTopic(problems) });
  }

  private setHostDiagnostics(list: LspDiagnostic[]): void {
    const { doc, text, locale } = this.state;
    const problems = computeProblems(doc, text, list, makeT(locale));
    this.set({ hostDiagnostics: list, problems, problemCounts: countByTopic(problems) });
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

  navigate(screen: Topic, path?: PathSegment[]): void {
    this.set({ screen, focusPath: path, focusToken: this.state.focusToken + 1, paletteOpen: false });
  }

  /** Jumps to the screen and field of a problem, or shows the YAML text when it has no screen. */
  goToProblem(p: Problem): void {
    if (p.path && p.path.length > 0) {
      this.navigate(topicOfPath(p.path), p.path);
      return;
    }
    if (p.offset !== undefined) this.client.revealText(p.offset);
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
    const problems = computeProblems(this.state.doc, this.state.text, this.state.hostDiagnostics, this.t);
    this.set({ locale, problems, problemCounts: countByTopic(problems) });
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
