
import { Screen, Section } from "../components/layout";
import { useT } from "../state/context";
import { BundleSection } from "./prerequisites/BundleSection";
import { CatalogSection, DetectedSection } from "./prerequisites/CatalogPicker";
import { PrereqList } from "./prerequisites/PrereqList";
import { RequirementsSection } from "./prerequisites/RequirementsSection";


/** Required software (`prerequisites`, `bundle`) and system requirements (`requirements`). */
export function PrerequisitesScreen() {
  const t = useT();
  return (
    <Screen title={t("rs.title")} intro={t("rs.intro")}>
      <DetectedSection />
      <Section title={t("prq.listTitle")} description={t("prq.setupNote")}>
        <PrereqList />
      </Section>
      <CatalogSection />
      <BundleSection />
      <RequirementsSection />
    </Screen>
  );
}
