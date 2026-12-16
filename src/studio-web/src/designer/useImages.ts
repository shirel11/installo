import { useEffect, useMemo, useState } from "react";
import { useStore } from "../state/context";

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
