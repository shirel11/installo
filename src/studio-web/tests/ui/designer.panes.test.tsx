import { fireEvent, render, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { PaneResizer } from "../../src/designer/PaneResizer";

describe("PaneResizer", () => {
  const base = { label: "Resize the properties panel", width: 300, min: 260, max: 720, initial: 300 };

  it("widens the pane after it with the arrow that points away from it, inside its limits", () => {
    const onChange = vi.fn();
    render(<PaneResizer side="end" {...base} enabled onChange={onChange} />);
    const handle = screen.getByRole("separator", { name: base.label });
    fireEvent.keyDown(handle, { key: "ArrowLeft" });
    expect(onChange).toHaveBeenLastCalledWith(316);
    fireEvent.keyDown(handle, { key: "ArrowRight" });
    expect(onChange).toHaveBeenLastCalledWith(284);
    fireEvent.keyDown(handle, { key: "End" });
    expect(onChange).toHaveBeenLastCalledWith(720);
    fireEvent.doubleClick(handle);
    expect(onChange).toHaveBeenLastCalledWith(300);
  });

  it("never narrows below the minimum, and a folded pane has no handle", () => {
    const onChange = vi.fn();
    const { rerender } = render(<PaneResizer side="start" {...base} width={262} enabled onChange={onChange} />);
    fireEvent.keyDown(screen.getByRole("separator"), { key: "ArrowLeft" });
    expect(onChange).toHaveBeenLastCalledWith(260);
    rerender(<PaneResizer side="start" {...base} enabled={false} onChange={onChange} />);
    expect(screen.queryByRole("separator")).toBeNull();
  });
});
