import { FluentProvider, RendererProvider } from "@fluentui/react-components";
import { useEffect, useMemo } from "react";
import { ErrorBoundary } from "./components/ErrorBoundary";
import { Shell } from "./shell/Shell";
import { StudioProvider, useStudio } from "./state/context";
import type { StudioStore } from "./state/store";
import { isRtl } from "./i18n";
import { applyThemeVars, buildFluentTheme, createNonceRenderer } from "./theme/theme";

function Themed() {
  const { theme, locale } = useStudio();
  const rtl = isRtl(locale);
  const forced = typeof window.matchMedia === "function" && window.matchMedia("(forced-colors: active)").matches;
  const fluent = useMemo(() => buildFluentTheme(theme, forced), [theme, forced]);
  useEffect(() => {
    document.documentElement.dir = rtl ? "rtl" : "ltr";
    document.documentElement.lang = locale;
    applyThemeVars(document.documentElement, theme);
  }, [rtl, locale, theme]);
  return (
    <FluentProvider theme={fluent} dir={rtl ? "rtl" : "ltr"} style={{ height: "100%" }}>
      <ErrorBoundary>
        <Shell />
      </ErrorBoundary>
    </FluentProvider>
  );
}

/** The renderer is created once; its style tags carry the CSP nonce when the host provides one. */
const renderer = createNonceRenderer();

export function App({ store }: { store: StudioStore }) {
  return (
    <RendererProvider renderer={renderer}>
      <StudioProvider store={store}>
        <Themed />
      </StudioProvider>
    </RendererProvider>
  );
}
