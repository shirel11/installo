import { imagePath } from "../../designer/useImages";
import { useEffect, useState } from "react";
import { useStore } from "../../state/context";

/** The icon file as a data URL, read by the server (the web UI cannot read files). Undefined while loading or when it cannot be shown. */
export function useImage(path: string | undefined): string | undefined {
  const store = useStore();
  const [url, setUrl] = useState<string | undefined>(undefined);
  useEffect(() => {
    setUrl(undefined);
    const file = path ? imagePath(path, store.getState().doc.get(["assets"])) : undefined; // ${asset:Name} and "app.ico,0" (an icon index) name a file
    if (!file) return;
    let live = true;
    const uri = store.getState().uri;
    store.client.rpc<{ mimeType: string; data: string } | null>("installo/readImage", { ...(uri ? { uri } : {}), path: file }).then(
      (r) => live && r && setUrl(`data:${r.mimeType};base64,${r.data}`),
      () => undefined,
    );
    return () => {
      live = false;
    };
  }, [path, store]);
  return url;
}
