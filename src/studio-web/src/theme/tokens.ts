// Spacing and type scale of Studio. One place, used by every shared component. Colors always come from Fluent tokens.
// Sizes are CSS variables defined in studio.css: tight by default (compact density) and the roomier values under `html.ui-comfortable`.
// The fallback after each variable is the comfortable value, so a component that renders before the stylesheet still looks right.

/** 4px spacing scale (compact density trims the larger steps). */
export const space = {
  s1: "var(--ins-s1, 4px)",
  s2: "var(--ins-s2, 8px)",
  s3: "var(--ins-s3, 12px)",
  s4: "var(--ins-s4, 16px)",
  s5: "var(--ins-s5, 24px)",
  s6: "var(--ins-s6, 32px)",
  s7: "var(--ins-s7, 48px)",
} as const;

/** Type steps: 12 caption, 13 body, then subtitle, title and display that shrink a little in compact density. Weight and line height travel with the size. */
export const typeScale = {
  caption: { fontSize: "12px", lineHeight: "16px", fontWeight: 400 },
  body: { fontSize: "13px", lineHeight: "var(--ins-lh-body, 20px)", fontWeight: 400 },
  bodyStrong: { fontSize: "13px", lineHeight: "var(--ins-lh-body, 20px)", fontWeight: 600 },
  subtitle: { fontSize: "var(--ins-fs-subtitle, 16px)", lineHeight: "var(--ins-lh-subtitle, 24px)", fontWeight: 600 },
  title: { fontSize: "var(--ins-fs-title, 20px)", lineHeight: "var(--ins-lh-title, 28px)", fontWeight: 600 },
  display: { fontSize: "var(--ins-fs-display, 28px)", lineHeight: "var(--ins-lh-display, 36px)", fontWeight: 600 },
} as const;

/** Layout constants. */
export const layout = {
  /** Content width of a normal page; the designer opts out with `wide`. */
  contentWidth: "1040px",
  navWidth: "var(--ins-nav-width, 248px)",
} as const;
