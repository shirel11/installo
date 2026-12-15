import { act, fireEvent, screen } from "@testing-library/react";

/** Opens every collapsed "More options" in the document (what a user does after turning Advanced on). */
export async function expandMore(): Promise<void> {
  for (let guard = 0; guard < 10; guard++) {
    const closed = screen.queryAllByRole("button", { name: /^More options$/ }).filter((b) => b.getAttribute("aria-expanded") === "false");
    if (closed.length === 0) return;
    await act(async () => {
      closed.forEach((b) => fireEvent.click(b));
    });
  }
}

let expander: MutationObserver | undefined;

/** Keeps opening every "More options" that appears (new items included) until the test ends. Call from an `open` helper. */
export function autoExpandMore(): void {
  expander?.disconnect();
  const run = () => {
    for (const b of screen.queryAllByRole("button", { name: /^More options$/ })) if (b.getAttribute("aria-expanded") === "false") fireEvent.click(b);
  };
  expander = new MutationObserver(() => run());
  expander.observe(document.body, { subtree: true, childList: true });
  run();
}

export function stopAutoExpandMore(): void {
  expander?.disconnect();
  expander = undefined;
}
