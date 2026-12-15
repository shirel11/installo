import "@testing-library/jest-dom/vitest";
import { cleanup, configure } from "@testing-library/react";
import { afterEach, beforeEach } from "vitest";
import { resetAdvancedMemory } from "../src/components/layout";
import { stopAutoExpandMore } from "./ui/expand";

// The default 1 s wait is shorter than what a dialog or an edit round trip takes when the many parallel test workers share the CPU;
// that made some tests (a dialog that opens, an edit that comes back from the host) fail only in the full run. A wait that succeeds still returns at once.
configure({ asyncUtilTimeout: 10000 });

afterEach(() => {
  stopAutoExpandMore();
  cleanup();
});
// "More options" remembers its open state per section: every test starts closed.
beforeEach(() => {
  resetAdvancedMemory();
  try {
    window.localStorage.clear();
  } catch {
    /* no storage */
  }
});

// jsdom lacks these browser APIs that Fluent UI uses.
if (!window.matchMedia) {
  window.matchMedia = (query: string) =>
    ({ matches: false, media: query, onchange: null, addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {}, dispatchEvent: () => false }) as MediaQueryList;
}
class RO { observe() {} unobserve() {} disconnect() {} }
(globalThis as { ResizeObserver?: unknown }).ResizeObserver ??= RO;
Element.prototype.scrollIntoView ??= function () {};
