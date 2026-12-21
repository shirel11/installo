// The icon of a screen kind, for the header of a card and for the tile that stands in for a picture.
import {
  Apps16Regular,
  ArrowDownload16Regular,
  CheckmarkCircle16Regular,
  DismissCircle16Regular,
  DocumentText16Regular,
  ErrorCircle16Regular,
  Folder16Regular,
  HandRight16Regular,
  Rocket16Regular,
  Window16Regular,
  Wrench16Regular,
} from "@fluentui/react-icons";
import type { ReactElement } from "react";

const ICONS: Record<string, ReactElement> = {
  welcome: <HandRight16Regular />,
  license: <DocumentText16Regular />,
  folder: <Folder16Regular />,
  features: <Apps16Regular />,
  ready: <Rocket16Regular />,
  progress: <ArrowDownload16Regular />,
  finish: <CheckmarkCircle16Regular />,
  maint: <Wrench16Regular />,
  fail: <ErrorCircle16Regular />,
  cancel: <DismissCircle16Regular />,
};

/** The icon of a screen by its board key (`welcome`, `custom:2`...); a custom page gets the plain window. */
export const kindIcon = (key: string): ReactElement => ICONS[key] ?? <Window16Regular />;
