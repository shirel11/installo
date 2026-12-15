// The View settings: density and UI scale. Kept in localStorage and applied as classes on <html> (a class works under a strict CSP).

export type Density = "compact" | "comfortable";
export type Scale = 90 | 100 | 110;

export interface ViewPrefs {
  density: Density;
  scale: Scale;
}

export const SCALES: readonly Scale[] = [90, 100, 110];
export const DEFAULT_VIEW: ViewPrefs = { density: "compact", scale: 100 };
const KEY = "installo.view";

/** Reads the saved settings; anything missing or wrong falls back to the default. */
export function readView(): ViewPrefs {
  try {
    const raw = JSON.parse(window.localStorage.getItem(KEY) ?? "null") as Partial<ViewPrefs> | null;
    return {
      density: raw?.density === "comfortable" ? "comfortable" : "compact",
      scale: SCALES.includes(raw?.scale as Scale) ? (raw!.scale as Scale) : 100,
    };
  } catch {
    return DEFAULT_VIEW;
  }
}

export function writeView(v: ViewPrefs): void {
  try {
    window.localStorage.setItem(KEY, JSON.stringify(v));
  } catch {
    /* storage can be blocked in a webview */
  }
}

/** Puts the settings on the root element as classes: `ui-comfortable`, `ui-scale-90`, `ui-scale-110`. */
export function applyView(root: HTMLElement, v: ViewPrefs): void {
  root.classList.toggle("ui-comfortable", v.density === "comfortable");
  root.classList.toggle("ui-scale-90", v.scale === 90);
  root.classList.toggle("ui-scale-110", v.scale === 110);
}
