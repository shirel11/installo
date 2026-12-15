// Hebrew catalog of the server diagnostics: one explanation per INS code, keyed by code. Data only; parts are split by code area.
import { heDiagBuild } from "./diag/build";
import { heDiagOther } from "./diag/other";
import { heDiagParsing } from "./diag/parsing";
import { heDiagUpgrade } from "./diag/upgrade";

export const heDiagnostics: Record<string, string> = { ...heDiagParsing, ...heDiagBuild, ...heDiagUpgrade, ...heDiagOther };
