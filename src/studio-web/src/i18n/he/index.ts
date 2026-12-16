// Hebrew UI strings: the same files and keys as ../en. The type forces every English key to exist here.
import type { StringKey } from "../en";
import { heCmdbar } from "./cmdbar";
import { heDesigner } from "./designer";
import { heDistribute } from "./distribute";
import { heGuides } from "./guides";
import { heFiles } from "./files";
import { heLook } from "./look";
import { heNav } from "./nav";
import { heOverview } from "./overview";
import { hePrerequisites } from "./prerequisites";
import { heProduct } from "./product";
import { hePublish } from "./publish";
import { heScreens } from "./screens";
import { heShell } from "./shell";
import { heStart } from "./start";
import { heSystem } from "./system";
import { heUi } from "./ui";
import { heValues } from "./values";
import { hePickers } from "./pickers";
import { heTexts } from "./texts";
import { heView } from "./view";
import { heRefs } from "./refs";
import { heVariables } from "./variables";
import { heProblems } from "./problems";

export const heParts = [heShell, heNav, heUi, heOverview, heStart, heProduct, heFiles, hePrerequisites, heScreens, heSystem, heDistribute, hePublish, heLook, heDesigner, heValues, heVariables, heTexts, hePickers, heView, heRefs, heProblems, heCmdbar, heGuides] as const;

export const he: Record<StringKey, string> = { ...heShell, ...heNav, ...heUi, ...heOverview, ...heStart, ...heProduct, ...heFiles, ...hePrerequisites, ...heScreens, ...heSystem, ...heDistribute, ...hePublish, ...heLook, ...heDesigner, ...heValues, ...heVariables, ...heTexts, ...hePickers, ...heView, ...heRefs, ...heProblems, ...heCmdbar, ...heGuides } as Record<StringKey, string>;
