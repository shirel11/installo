import { HostClient } from "./client";
import { DevHost } from "./devHost";
import type { Locale, ThemeKind } from "./protocol";
import { vscodeTransport, webView2Transport } from "./webview";

export * from "./protocol";
export { HostClient, RpcFailure } from "./client";
export { DevHost, applyTextEdits, devTheme } from "./devHost";

/** Picks the transport of the environment the UI runs in; a browser gets the in-memory {@link DevHost}. */
export function createHostClient(): HostClient {
  const transport = vscodeTransport() ?? webView2Transport();
  if (transport) return new HostClient(transport);
  const q = new URLSearchParams(window.location.search);
  const locale = q.get("locale") === "he" ? ("he" as Locale) : ("en" as Locale);
  const t = q.get("theme");
  const theme: ThemeKind = t === "dark" ? "dark" : t === "hc" ? "highContrast" : "light";
  return new HostClient(new DevHost({ locale, theme, demo: q.has("demo"), fakeServer: q.has("demo"), text: q.get("empty") || q.get("start") ? "" : undefined, startProject: q.get("start") ?? undefined }));
}
