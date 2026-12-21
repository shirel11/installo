import { Checkbox, makeStyles } from "@fluentui/react-components";
import { Advanced, Grid, Screen } from "../../components/layout";
import { HelpButton, SelectField, TextField, pathKey } from "../../components/fields";
import type { PathSegment } from "../../doc/yamlDoc";
import type { StringKey } from "../../i18n";
import { useStore, useStudio, useT } from "../../state/context";
import { space } from "../../theme/tokens";
import { useMemo } from "react";
import { choiceGroup } from "../../state/references";
import { joinSummary, str, Suggestions, useInstalledFiles, useKitStyles } from "./kit";
import { BoolField, ListSection, useItems } from "./parts";
import { isValidPortList } from "./portRules";

const useStyles = makeStyles({
  fieldset: { border: "none", margin: 0, padding: 0, minWidth: 0 },
  legend: { padding: 0, fontWeight: 600, marginBlockEnd: space.s1 },
  checks: { display: "flex", flexWrap: "wrap", alignItems: "center", gap: space.s4 },
});

const PROFILES = ["domain", "private", "public"] as const;
const INTERFACES = ["lan", "wireless", "remoteAccess"] as const;

/**
 * A key that is "all" (the default) or a comma list of some of `values`, as check boxes: all of them removes the key,
 * a subset is written as a comma list. Used for the network profiles and the network types of a rule.
 */
function CommaChecksField({ i, name, values, labels, label, helpKey }: { i: number; name: string; values: readonly string[]; labels: Record<string, string>; label: string; helpKey: StringKey }) {
  const store = useStore();
  const { doc } = useStudio();
  const styles = useStyles();
  const path: PathSegment[] = ["firewall", i, name];
  const raw = str(doc.get(path));
  const canonical = (x: string) => values.find((v) => v.toLowerCase() === x.toLowerCase()) ?? x;
  const chosen = raw === "" || raw.toLowerCase() === "all" ? [...values] : raw.split(",").map((x) => canonical(x.trim()));
  const toggle = (p: string, on: boolean) => {
    const set = new Set(chosen);
    if (on) set.add(p);
    else set.delete(p);
    const next = values.filter((x) => set.has(x));
    // A rule must apply somewhere: unchecking the last one is ignored.
    if (next.length === 0) return;
    store.edit((d) => (next.length === values.length ? (d.has(path) ? d.remove(path) : []) : d.set(path, next.join(","))));
  };
  return (
    <fieldset className={styles.fieldset} data-path={pathKey(path)} onFocus={() => store.setActivePath(path)}>
      <legend className={styles.legend}>{label}</legend>
      <div className={styles.checks}>
        {values.map((p) => (
          <Checkbox key={p} label={labels[p]} checked={chosen.includes(p)} onChange={(_, d) => toggle(p, d.checked === true)} />
        ))}
        <HelpButton path={path} helpKey={helpKey} label={label} />
      </div>
    </fieldset>
  );
}

/** Ports the product already uses (reserved web addresses, IIS bindings), then the usual web ports, for the port picker. */
function usePortChoices(t: ReturnType<typeof useT>) {
  const { project } = useStudio();
  return useMemo(() => {
    const used = new Set<string>();
    const add = (v: unknown) => {
      for (const m of String(v ?? "").matchAll(/:(\d{2,5})(?=\/|$|\s)/g)) used.add(m[1]!);
    };
    for (const r of Array.isArray(project.raw.urlReservations) ? project.raw.urlReservations : []) add((r as Record<string, unknown>)?.url);
    const iis = project.raw.iis as Record<string, unknown> | undefined;
    for (const site of Array.isArray(iis?.sites) ? (iis!.sites as unknown[]) : []) for (const b of Array.isArray((site as Record<string, unknown>)?.bindings) ? ((site as Record<string, unknown>).bindings as unknown[]) : []) { const port = (b as Record<string, unknown>)?.port; if (port !== undefined) used.add(String(port)); }
    const common = ["80", "443", "8080", "8443"].filter((p) => !used.has(p));
    return [
      ...(used.size > 0 ? [choiceGroup("ports-used", t("pick.port.used"), [...used].sort((a, b) => Number(a) - Number(b)), t("pick.port.used"), "text")] : []),
      choiceGroup("ports-common", t("pick.port.common"), common, t("pick.port.common"), "text"),
    ];
  }, [project.raw.urlReservations, project.raw.iis, t]);
}

/** Firewall rules and reserved web addresses. */
export function FirewallPage() {
  const t = useT();
  const kit = useKitStyles();
  const programs = useInstalledFiles(/\.exe$/i);
  const ports = usePortChoices(t);
  const services = useItems("services").map((s) => str(s.name)).filter((x) => x !== "");
  return (
    <Screen title={t("nav.firewall")} intro={t("page.firewall.intro")}>
      <Suggestions id="firewall-programs" values={programs} />
      <Suggestions id="firewall-services" values={services} />
      <ListSection
        section="firewall"
        title={t("fw.section")}
        emptyText={t("fw.empty")}
        addLabel={t("fw.add")}
        newItem={() => ({ name: "", protocol: "tcp", direction: "in" })}
        cardTitle={(it, i) => str(it.name) || t("fw.card", { n: i + 1 })}
        summary={(it) =>
          joinSummary(
            str(it.action) === "block" ? t("fw.actBlock") : undefined,
            str(it.direction) === "out" ? t("fw.dirOut") : t("fw.dirIn"),
            (str(it.protocol) || "tcp").toUpperCase(),
            str(it.port) ? t("fw.sumPort", { port: str(it.port) }) : undefined,
            str(it.program),
            str(it.service),
          )
        }
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(it, i) => {
          const protocol = str(it.protocol) || "tcp";
          const icmp = protocol === "icmpv4" || protocol === "icmpv6";
          const portable = protocol === "tcp" || protocol === "udp";
          const inboundAllow = str(it.direction) !== "out" && str(it.action) !== "block";
          const hasTarget = [it.program, it.port, it.service, it.remoteAddresses].some((v) => str(v) !== "") || icmp;
          return (
          <>
            <Grid>
              <TextField path={["firewall", i, "name"]} label={t("fw.name")} helpKey="help.firewall.name" required />
              {(portable || str(it.port) !== "") && <TextField path={["firewall", i, "port"]} label={t("fw.port")} helpKey="help.firewall.port" ltr placeholder="8080" choices={ports} choicesOnly validate={(v) => (isValidPortList(v) ? undefined : t("fw.portInvalid"))} />}
              <TextField path={["firewall", i, "program"]} label={t("fw.program")} helpKey="help.firewall.program" ltr list="firewall-programs" />
              <SelectField
                path={["firewall", i, "direction"]}
                label={t("fw.direction")}
                helpKey="help.firewall.direction"
                required
                options={[
                  { value: "in", label: t("fw.dirIn") },
                  { value: "out", label: t("fw.dirOut") },
                ]}
              />
              <SelectField
                path={["firewall", i, "protocol"]}
                label={t("fw.protocol")}
                helpKey="help.firewall.protocol"
                required
                options={[
                  { value: "tcp", label: t("fw.protoTcp") },
                  { value: "udp", label: t("fw.protoUdp") },
                  { value: "any", label: t("fw.protoAny") },
                  { value: "icmpv4", label: t("fw.protoIcmp4") },
                  { value: "icmpv6", label: t("fw.protoIcmp6") },
                ]}
              />
              <SelectField
                path={["firewall", i, "action"]}
                label={t("fw.action")}
                helpKey="help.firewall.action"
                emptyLabel={t("fw.actAllow")}
                options={[{ value: "block", label: t("fw.actBlock") }]}
              />
              {(icmp || str(it.icmpTypes) !== "") && <TextField path={["firewall", i, "icmpTypes"]} label={t("fw.icmpTypes")} helpKey="help.firewall.icmpTypes" ltr placeholder="8:*" />}
            </Grid>
            {!hasTarget && <p className={kit.warn} role="status">{t("fw.needsTarget")}</p>}
            {/* Keys that are already in the file are shown, even when Advanced is off. */}
            <Advanced forceOpen={["profiles", "remoteAddresses", "feature", "service", "localAddresses", "interfaceTypes", "edgeTraversal"].some((k) => it[k] !== undefined)}>
              <CommaChecksField i={i} name="profiles" values={PROFILES} labels={{ domain: t("fw.prof.domain"), private: t("fw.prof.private"), public: t("fw.prof.public") }} label={t("fw.profiles")} helpKey="help.firewall.profiles" />
              <CommaChecksField i={i} name="interfaceTypes" values={INTERFACES} labels={{ lan: t("fw.if.lan"), wireless: t("fw.if.wireless"), remoteAccess: t("fw.if.remoteAccess") }} label={t("fw.interfaceTypes")} helpKey="help.firewall.interfaceTypes" />
              <Grid>
                <TextField path={["firewall", i, "service"]} label={t("fw.service")} helpKey="help.firewall.service" ltr list="firewall-services" />
                <TextField path={["firewall", i, "remoteAddresses"]} label={t("fw.remoteAddresses")} helpKey="help.firewall.remoteAddresses" ltr placeholder="LocalSubnet" />
                <TextField path={["firewall", i, "localAddresses"]} label={t("fw.localAddresses")} helpKey="help.firewall.localAddresses" ltr placeholder="LocalSubnet" />
                <TextField path={["firewall", i, "feature"]} label={t("fw.feature")} helpKey="help.firewall.feature" ltr />
              </Grid>
              {(inboundAllow || it.edgeTraversal !== undefined) && <BoolField path={["firewall", i, "edgeTraversal"]} label={t("fw.edgeTraversal")} helpKey="help.firewall.edgeTraversal" />}
            </Advanced>
          </>
          );
        }}
      </ListSection>
      <ListSection
        section="urlReservations"
        title={t("urlres.section")}
        emptyText={t("urlres.empty")}
        addLabel={t("urlres.add")}
        newItem={() => ({ url: "http://+:8080/" })}
        cardTitle={(it, i) => str(it.url) || t("urlres.card", { n: i + 1 })}
        summary={(it) => (str(it.account) ? t("urlres.sumAccount", { account: str(it.account) }) : t("urlres.sumDefault"))}
        removeLabel={(name) => t("system.remove", { name })}
      >
        {(_, i) => (
          <>
            <Grid>
              <TextField path={["urlReservations", i, "url"]} label={t("urlres.url")} helpKey="help.urlReservations.url" ltr required placeholder="http://+:8080/" />
            </Grid>
            <Advanced>
              <Grid>
                <TextField path={["urlReservations", i, "account"]} label={t("urlres.account")} helpKey="help.urlReservations.account" ltr />
              </Grid>
            </Advanced>
          </>
        )}
      </ListSection>
    </Screen>
  );
}
