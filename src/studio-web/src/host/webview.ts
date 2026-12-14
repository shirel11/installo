import type { HostToWeb, HostTransport, WebToHost } from "./protocol";

interface VsCodeApi {
  postMessage(message: unknown): void;
}
interface WebView2Bridge {
  postMessage(message: unknown): void;
  addEventListener(type: "message", listener: (e: MessageEvent) => void): void;
  removeEventListener(type: "message", listener: (e: MessageEvent) => void): void;
}
interface HostWindow extends Window {
  acquireVsCodeApi?: () => VsCodeApi;
  chrome?: { webview?: WebView2Bridge };
}

const isHostMessage = (d: unknown): d is HostToWeb => typeof d === "object" && d !== null && typeof (d as { type?: unknown }).type === "string";

/** Transport for a VS Code webview: `acquireVsCodeApi().postMessage` out, `window` message events in. */
export function vscodeTransport(w: HostWindow = window): HostTransport | undefined {
  if (typeof w.acquireVsCodeApi !== "function") return undefined;
  const api = w.acquireVsCodeApi();
  return {
    send: (m: WebToHost) => api.postMessage(m),
    subscribe(listener) {
      const fn = (e: MessageEvent) => {
        if (isHostMessage(e.data)) listener(e.data);
      };
      w.addEventListener("message", fn);
      return () => w.removeEventListener("message", fn);
    },
  };
}

/** Transport for a WebView2 control (Visual Studio tool window, standalone shell). */
export function webView2Transport(w: HostWindow = window): HostTransport | undefined {
  const bridge = w.chrome?.webview;
  if (!bridge) return undefined;
  return {
    send: (m: WebToHost) => bridge.postMessage(m),
    subscribe(listener) {
      const fn = (e: MessageEvent) => {
        // WebView2 can deliver either an object or a JSON string.
        const data: unknown = typeof e.data === "string" ? safeParse(e.data) : e.data;
        if (isHostMessage(data)) listener(data);
      };
      bridge.addEventListener("message", fn);
      return () => bridge.removeEventListener("message", fn);
    },
  };
}

function safeParse(s: string): unknown {
  try {
    return JSON.parse(s);
  } catch {
    return undefined;
  }
}
