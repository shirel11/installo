import { Button } from "@fluentui/react-components";
import { Component, type ReactNode } from "react";
import { useT } from "../state/context";
import { space } from "../theme/tokens";

function Fallback({ onReload }: { onReload: () => void }) {
  const t = useT();
  return (
    <div role="alert" style={{ display: "flex", flexDirection: "column", alignItems: "flex-start", gap: space.s2, padding: space.s4 }}>
      <span>{t("shell.crash")}</span>
      <Button onClick={onReload}>{t("shell.reloadView")}</Button>
    </div>
  );
}

/** Catches render errors below it, so one broken view does not blank the editor. A new `resetKey` (another page) tries again. */
export class ErrorBoundary extends Component<{ children: ReactNode; resetKey?: string }, { failed: boolean }> {
  override state = { failed: false };

  static getDerivedStateFromError() {
    return { failed: true };
  }

  override componentDidUpdate(prev: { resetKey?: string }) {
    if (this.state.failed && prev.resetKey !== this.props.resetKey) this.setState({ failed: false });
  }

  override render() {
    return this.state.failed ? <Fallback onReload={() => this.setState({ failed: false })} /> : this.props.children;
  }
}
