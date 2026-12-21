// English UI strings, one file per area, merged into one dictionary.
// To add strings: put them in the file of your area (or add a new file and list it here). Keys must be unique across files.
import { enCmdbar } from "./cmdbar";
import { enDesigner } from "./designer";
import { enDesignerFlows } from "./designerFlows";
import { enDistribute } from "./distribute";
import { enGuides } from "./guides";
import { enFiles } from "./files";
import { enLook } from "./look";
import { enNav } from "./nav";
import { enOverview } from "./overview";
import { enPrerequisites } from "./prerequisites";
import { enProduct } from "./product";
import { enPublish } from "./publish";
import { enScreens } from "./screens";
import { enShell } from "./shell";
import { enStart } from "./start";
import { enSystem } from "./system";
import { enUi } from "./ui";
import { enValues } from "./values";
import { enInputs } from "./inputs";
import { enPickers } from "./pickers";
import { enTexts } from "./texts";
import { enView } from "./view";
import { enRefs } from "./refs";
import { enVariables } from "./variables";
import { enProblems } from "./problems";
import { enSteps } from "./steps";
import { enBoard } from "./board";
import { enBoardCard } from "./boardCard";
import { enBoardWork } from "./boardWork";

/** Every part, so a test can check that no key is defined twice. */
export const enParts = [enShell, enNav, enUi, enOverview, enStart, enProduct, enFiles, enPrerequisites, enScreens, enSystem, enDistribute, enPublish, enLook, enDesigner, enDesignerFlows, enValues, enInputs, enVariables, enTexts, enPickers, enView, enRefs, enProblems, enCmdbar, enGuides, enSteps, enBoard, enBoardCard, enBoardWork] as const;

export const en = { ...enShell, ...enNav, ...enUi, ...enOverview, ...enStart, ...enProduct, ...enFiles, ...enPrerequisites, ...enScreens, ...enSystem, ...enDistribute, ...enPublish, ...enLook, ...enDesigner, ...enDesignerFlows, ...enValues, ...enInputs, ...enVariables, ...enTexts, ...enPickers, ...enView, ...enRefs, ...enProblems, ...enCmdbar, ...enGuides, ...enSteps, ...enBoard, ...enBoardCard, ...enBoardWork } as const;

export type StringKey = keyof typeof en;
