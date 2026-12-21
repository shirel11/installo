import type { ReactNode } from "react";
import type { BlockNode, ScreenModel } from "../../screens/experience/blocks";
import type { ButtonItem } from "../../screens/experience/buttons";
import type { ReplicaLang } from "./strings";

/** The part of a `ScreenModel` the replica reads. A full `ScreenModel` fits. */
export type ReplicaScreen = Pick<ScreenModel, "screen" | "shape" | "blocksPath" | "nodes" | "title" | "description"> &
  Partial<Pick<ScreenModel, "descriptionSet" | "card" | "buttons">>;

export interface ReplicaProduct {
  name: string;
  version: string;
  manufacturer?: string;
  /** Logo of the welcome screen. Without it the replica draws the accent square with the first letter. */
  logoUrl?: string;
  /** Icon of the window (`product.icon`). Without it the title bar shows the default installer icon. */
  iconUrl?: string;
  /** Text of the license box. Without it the box shows grey lines. */
  license?: string;
}

/** What the installer is doing; it changes the ready page, the progress texts and the finish texts. */
export type ReplicaAction = "install" | "repair" | "remove";

/** What `renderBlock` receives for every block and part. */
export interface BlockRenderInfo {
  node: BlockNode;
  /** The replica's own element for the block, already carrying the data attributes. Return it (or a wrapper around it). */
  element: ReactNode;
  /** True for a required part of the screen (it cannot be removed). */
  locked: boolean;
  /** Key of the list the block sits in (same as `data-drop-container`). */
  containerKey: string;
  /** Number of blocks above this one (0 for a top-level block). */
  depth: number;
}

/** What `renderButton` receives for every footer button. */
export interface ButtonRenderInfo {
  item: ButtonItem;
  /** The replica's own element for the button, already carrying `data-button-path`. Return it (or a wrapper around it). */
  element: ReactNode;
  /** The text the button shows. */
  label: string;
}

export interface InstallerReplicaProps {
  screen: ReplicaScreen;
  product: ReplicaProduct;
  lang?: ReplicaLang;
  dark?: boolean;
  /** Accent color as `#RRGGBB`. Default 0067C0 (a lightened variant in dark mode). */
  accent?: string;
  /** Scale of the whole window (CSS transform). Default 1. */
  zoom?: number;
  /** Wraps every block and part, to add selection and drag chrome. */
  renderBlock?: (info: BlockRenderInfo) => ReactNode;
  /** Wraps every footer button, to add selection and drag chrome. */
  renderButton?: (info: ButtonRenderInfo) => ReactNode;
  /** Draws buttons with `hidden: true` ghosted in their place (the designer), instead of leaving them out (the installer). */
  showHiddenButtons?: boolean;
  /** Turns a text of the document into the text shown, before the placeholders are expanded (for `${text:key}` references). */
  resolveText?: (text: string) => string;
  /** True for text that is written into the project (built-in defaults): no bidi isolates are added. */
  plain?: boolean;
  /** The project's `ui.strings` of the canvas language, by key (`Eui.ReadyProduct`): they replace the built-in texts of the window. */
  strings?: Readonly<Record<string, string>>;
  /** Maps the path of an `image` block to a URL the browser can load. Without it (or when it returns nothing) a placeholder is drawn. */
  resolveImage?: (path: string) => string | undefined;

  // Context of the page in the flow. All optional, with the defaults of a first run install.
  action?: ReplicaAction;
  /** True on the first page of the flow: Back is hidden. Default: the welcome screen. */
  first?: boolean;
  /** True when this page is the last before the work starts (Next reads Install). The ready screen is always final. */
  finalPage?: boolean;
  /** False hides Cancel on the progress screen. Default true. */
  cancelVisible?: boolean;
  /** The designer: parts that draw nothing right now (the launch check box without a program, the restart note) are drawn as a faint placeholder, so they can be selected and set up. */
  ghostParts?: boolean;
  /** True when the project sets `ui.launchAfterInstall`: only then the finish screen draws the launch option. Default false. */
  launchApp?: boolean;
  /** The launch check box starts ticked (`ui.launchAfterInstall.checked`, default true). */
  launchChecked?: boolean;
  /** Own caption of the launch check box (`ui.launchAfterInstall.text`, may be a text key, expanded like any text). Default: the built-in "Launch <product>". */
  launchText?: string;
  /** Installed version of an upgrade. When given, the welcome text becomes the upgrade text and the `upgradeNotice` part draws (only if the project wrote its own welcome `description`). Without it the setup is a first install. */
  oldVersion?: string;
  /** Install folder shown by the folder and ready screens. */
  installDir?: string;
  /** Error code and text of the fail screen. */
  errorCode?: number;
  errorText?: string;
  /** Percent of the progress bar. Default 42. */
  progress?: number;
  /** True when the ready page shows the administrator note. Default true. */
  needsElevation?: boolean;
  /** True when the finished install needs a restart: the `resultMessage` part then draws the restart note (it is 0 high without it). Default false. */
  restartNote?: boolean;
  /** A problem with the folder path: the `folderPicker` part draws the message 78 below its top and is 22 taller (native `PathCheck`). Default none. */
  pathError?: "empty" | "relative" | "invalid" | "tooLong";
}
