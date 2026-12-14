import { createContext, useContext, useMemo, useSyncExternalStore, type ReactNode } from "react";
import { makeT, type TFunction } from "../i18n";
import type { StudioState, StudioStore } from "./store";

const StoreContext = createContext<StudioStore | null>(null);

export function StudioProvider({ store, children }: { store: StudioStore; children: ReactNode }) {
  return <StoreContext.Provider value={store}>{children}</StoreContext.Provider>;
}

export function useStore(): StudioStore {
  const s = useContext(StoreContext);
  if (!s) throw new Error("StudioProvider is missing");
  return s;
}

/** The whole state; components re-render on any change, which is fine for a document this size. */
export function useStudio(): StudioState {
  const store = useStore();
  return useSyncExternalStore(store.subscribe, store.getState, store.getState);
}

export function useT(): TFunction {
  const { locale } = useStudio();
  return useMemo(() => makeT(locale), [locale]);
}
