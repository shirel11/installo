// The advanced-only pages: each one is a Screen around a section that already uses the shared components.
import { PageScope, Screen } from "../../components/layout";
import { useT } from "../../state/context";
import { ComSection, IisSection } from "./iisCom";
import { InstancesSection, SqlSection } from "./sql";

export function IisPage() {
  const t = useT();
  return (
    <PageScope value={{ advanced: true }}>
      <Screen title={t("nav.iis")} intro={t("page.iis.intro")}>
        <IisSection />
      </Screen>
    </PageScope>
  );
}

export function SqlPage() {
  const t = useT();
  return (
    <PageScope value={{ advanced: true }}>
      <Screen title={t("nav.sql")} intro={t("page.sql.intro")}>
        <SqlSection />
      </Screen>
    </PageScope>
  );
}

export function ComPage() {
  const t = useT();
  return (
    <PageScope value={{ advanced: true }}>
      <Screen title={t("nav.com")} intro={t("page.com.intro")}>
        <ComSection />
      </Screen>
    </PageScope>
  );
}

export function InstancesPage() {
  const t = useT();
  return (
    <PageScope value={{ advanced: true }}>
      <Screen title={t("nav.instances")} intro={t("page.instances.intro")}>
        <InstancesSection />
      </Screen>
    </PageScope>
  );
}
