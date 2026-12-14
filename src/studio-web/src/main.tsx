import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { App } from "./App";
import { createHostClient } from "./host";
import { StudioStore } from "./state/store";
import "./theme/studio.css";

const client = createHostClient();
const store = new StudioStore(client);
createRoot(document.getElementById("root")!).render(
  <StrictMode>
    <App store={store} />
  </StrictMode>,
);
store.start();
