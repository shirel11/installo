import { useStudio } from "../state/context";
import { BuildResultsPage } from "./publish/BuildResults";
import { ToolsPage } from "./publish/Tools";

/** The two pages of "Build and distribute" that are not a part of the YAML: the build results and the tools. */
export function PublishScreen() {
  const { page, whole } = useStudio();
  return page === "tools" && !whole ? <ToolsPage /> : <BuildResultsPage />;
}
