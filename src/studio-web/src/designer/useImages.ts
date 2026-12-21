import { useEffect, useMemo, useState } from "react";
import { str } from "../doc/model";
import { useStore } from "../state/context";

/** The project path a field value names: `${asset:Name}` goes through the `assets` map, "app.ico,0" loses its icon index. Other values stay as written. */
export function imagePath(value: string, assets: unknown): string {
  const v = value.replace(/,\s*-?\d+$/, "").trim();
  const m = /^\$\{asset:([^}]+)\}$/.exec(v);
  if (!m) return v;
  const a: unknown = assets && typeof assets === "object" ? (assets as Record<string, unknown>)[m[1]!.trim()] : undefined;
  return (typeof a === "object" && a !== null ? str((a as Record<string, unknown>).path) : str(a))?.trim() ?? v;
}

/** One image file as a data URL; `failed` is true when the server could not read it (missing, too big, not an image). */
export function useImageState(path: string): { url: string | undefined; failed: boolean } {
  const url = useImages([path])[path.trim()];
  const store = useStore();
  const [failed, setFailed] = useState(false);
  useEffect(() => {
    setFailed(false);
    const file = path.trim();
    if (file === "" || file.includes("${")) return;
    let live = true;
    const uri = store.getState().uri;
    store.client.rpc<unknown>("installo/readImage", { ...(uri ? { uri } : {}), path: file }).then(
      (r) => live && setFailed(!r),
      () => live && setFailed(true),
    );
    return () => {
      live = false;
    };
  }, [path, store]);
  return { url, failed: failed && !url };
}

/**
 * Files of the project as data URLs, read by the server (`installo/readImage`: the web UI cannot read project files, and the strict CSP
 * allows `data:` images only). Paths that cannot be shown (missing, too big, not an image) are left out.
 */
export function useImages(paths: readonly string[]): Record<string, string> {
  const store = useStore();
  const [urls, setUrls] = useState<Record<string, string>>({});
  const wanted = useMemo(() => Array.from(new Set(paths.map((p) => p.trim()).filter((p) => p !== "" && !p.includes("${") && !p.includes("[")))).sort(), [paths.join("\n")]); // eslint-disable-line react-hooks/exhaustive-deps
  const key = wanted.join("\n");
  useEffect(() => {
    let live = true;
    const uri = store.getState().uri;
    for (const path of wanted) {
      store.client.rpc<{ mimeType: string; data: string } | null>("installo/readImage", { ...(uri ? { uri } : {}), path }).then(
        (r) => live && r && setUrls((old) => (old[path] ? old : { ...old, [path]: `data:${r.mimeType};base64,${r.data}` })),
        () => undefined,
      );
    }
    return () => {
      live = false;
    };
  }, [key, store]); // eslint-disable-line react-hooks/exhaustive-deps
  return urls;
}
