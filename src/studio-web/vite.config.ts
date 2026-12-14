import { defineConfig } from "vitest/config";
import react from "@vitejs/plugin-react";

// One bundle (index.html, studio.js, studio.css), no CDN, no inline scripts, no eval.
export default defineConfig({
  base: "./",
  plugins: [react()],
  build: {
    outDir: "dist",
    emptyOutDir: true,
    cssCodeSplit: false,
    sourcemap: false,
    chunkSizeWarningLimit: 4000,
    rollupOptions: {
      output: {
        entryFileNames: "studio.js",
        chunkFileNames: "studio.js",
        assetFileNames: (info) => (info.names?.some((n) => n.endsWith(".css")) ? "studio.css" : "assets/[name][extname]"),
        inlineDynamicImports: true,
      },
    },
  },
  test: {
    environment: "jsdom",
    globals: true,
    setupFiles: ["./tests/setup.ts"],
    include: ["tests/**/*.test.{ts,tsx}"],
    css: false,
    testTimeout: 120000,
    hookTimeout: 120000,
    // Fluent UI and its icons are thousands of small ES modules; pre-bundle them once so tests start fast.
    deps: { optimizer: { client: { enabled: true, include: ["@fluentui/react-components", "@fluentui/react-icons", "react", "react-dom", "react/jsx-runtime", "@testing-library/react"] } } },
  },
});
