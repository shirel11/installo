import { act, fireEvent, waitFor } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { renderStudio } from "./helpers";

describe("text fields", () => {
  it("writes the typed text when the field goes away before the pause is over", async () => {
    const h = await renderStudio();
    const input = h.container.querySelector<HTMLInputElement>('[data-path="product.name"] input')!;
    fireEvent.change(input, { target: { value: "Flushed Name" } });
    await act(async () => h.store.navigate("files"));
    await waitFor(() => expect(h.text()).toContain("Flushed Name"));
  });
});
