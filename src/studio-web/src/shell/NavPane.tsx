import { Badge, Button, Switch, makeStyles, mergeClasses, tokens } from "@fluentui/react-components";
import {
  Box20Filled,
  Box20Regular,
  Home20Filled,
  Home20Regular,
  PuzzlePiece20Filled,
  PuzzlePiece20Regular,
  Rocket20Filled,
  Rocket20Regular,
  Settings20Filled,
  Settings20Regular,
  ArrowDownload20Filled,
  ArrowDownload20Regular,
  Window20Filled,
  Window20Regular,
  Braces20Filled,
  Braces20Regular,
} from "@fluentui/react-icons";
import type { ReactElement } from "react";
import { NAV, START_PAGE, countByGroup, countByPage, groupOfPage, pageHasContent, type GroupId, type NavGroup, type NavPage } from "../doc/nav";
import { useStore, useStudio, useT } from "../state/context";
import { space, typeScale } from "../theme/tokens";

const useStyles = makeStyles({
  nav: {
    display: "flex",
    flexDirection: "column",
    gap: space.s1,
    padding: space.s2,
    borderRight: `1px solid ${tokens.colorNeutralStroke2}`,
    overflowY: "auto",
    backgroundColor: tokens.colorNeutralBackground2,
  },
  list: { listStyle: "none", margin: 0, padding: 0, display: "flex", flexDirection: "column", gap: "2px" },
  sub: { listStyle: "none", margin: 0, paddingBlock: "2px", paddingInlineStart: space.s6, display: "flex", flexDirection: "column", gap: "2px" },
  item: { width: "100%", justifyContent: "flex-start", minHeight: "36px", ...typeScale.body },
  subItem: { width: "100%", justifyContent: "flex-start", minHeight: "30px", fontWeight: 400, color: tokens.colorNeutralForeground2 },
  current: { backgroundColor: tokens.colorSubtleBackgroundSelected, fontWeight: tokens.fontWeightSemibold, color: tokens.colorNeutralForeground1 },
  label: { flexGrow: 1, textAlign: "start" },
  spacer: { flexGrow: 1 },
});

const ICONS: Record<GroupId, [ReactElement, ReactElement]> = {
  overview: [<Home20Regular key="r" />, <Home20Filled key="f" />],
  product: [<Box20Regular key="r" />, <Box20Filled key="f" />],
  values: [<Braces20Regular key="r" />, <Braces20Filled key="f" />],
  install: [<ArrowDownload20Regular key="r" />, <ArrowDownload20Filled key="f" />],
  prerequisites: [<PuzzlePiece20Regular key="r" />, <PuzzlePiece20Filled key="f" />],
  experience: [<Window20Regular key="r" />, <Window20Filled key="f" />],
  system: [<Settings20Regular key="r" />, <Settings20Filled key="f" />],
  distribute: [<Rocket20Regular key="r" />, <Rocket20Filled key="f" />],
};

/** Left navigation by task: seven groups, sub-pages under the selected group, problem counts rolled up to the group. */
export function NavPane() {
  const s = useStudio();
  const store = useStore();
  const t = useT();
  const styles = useStyles();
  const counts = countByPage(s.problems);
  const currentGroup = groupOfPage(s.page);

  const visibleSubs = (g: NavGroup): NavPage[] =>
    g.pages.filter((p) => !p.advanced || s.showAdvanced || s.page === p.id || (counts[p.id]?.count ?? 0) > 0 || pageHasContent(p, s.project.raw));

  const badge = (count: number, errors: number) =>
    count > 0 ? (
      <Badge appearance="filled" color={errors > 0 ? "danger" : "warning"} size="small" aria-label={t("nav.problemsBadge", { count })}>
        {count}
      </Badge>
    ) : null;

  const showStart = !s.project.hasProject || s.page === "start";

  return (
    <nav className={styles.nav} aria-label={t("nav.label")}>
      <ul className={styles.list}>
        {showStart && (
          <li>
            <Button appearance="subtle" className={mergeClasses(styles.item, s.page === "start" && styles.current)} icon={<Home20Regular />} aria-label={t("nav.start")} aria-current={s.page === "start" ? "page" : undefined} onClick={() => store.navigatePage(START_PAGE.id)}>
              <span className={styles.label}>{t("nav.start")}</span>
            </Button>
          </li>
        )}
        {NAV.map((g) => {
          const selected = currentGroup?.id === g.id;
          const subs = visibleSubs(g);
          const { count, errors } = countByGroup(g, counts);
          const first = g.page ?? subs[0] ?? g.pages[0]!;
          const isPage = g.page !== undefined && s.page === g.page.id;
          const [regular, filled] = ICONS[g.id];
          return (
            <li key={g.id}>
              <Button
                appearance="subtle"
                className={mergeClasses(styles.item, selected && styles.current)}
                icon={selected ? filled : regular}
                aria-current={isPage ? "page" : selected ? "true" : undefined}
                aria-label={count > 0 ? `${t(g.title)}, ${t("nav.problemsBadge", { count })}` : t(g.title)}
                aria-expanded={g.pages.length > 0 ? selected : undefined}
                onClick={() => store.navigatePage(selected && g.pages.length > 0 ? s.page : first.id)}
              >
                <span className={styles.label}>{t(g.title)}</span>
                {badge(count, errors)}
              </Button>
              {selected && subs.length > 0 && (
                <ul className={styles.sub} aria-label={t("nav.subpages", { group: t(g.title) })}>
                  {subs.map((p) => {
                    const c = counts[p.id];
                    const current = s.page === p.id;
                    return (
                      <li key={p.id}>
                        <Button appearance="subtle" size="small" className={mergeClasses(styles.subItem, current && styles.current)} aria-label={(c?.count ?? 0) > 0 ? `${t(p.title)}, ${t("nav.problemsBadge", { count: c!.count })}` : t(p.title)} aria-current={current ? "page" : undefined} onClick={() => store.navigatePage(p.id)}>
                          <span className={styles.label}>{t(p.title)}</span>
                          {badge(c?.count ?? 0, c?.errors ?? 0)}
                        </Button>
                      </li>
                    );
                  })}
                </ul>
              )}
            </li>
          );
        })}
      </ul>
      <span className={styles.spacer} />
      <Switch label={t("nav.advanced")} checked={s.showAdvanced} onChange={(_, d) => store.setAdvanced(d.checked)} />
    </nav>
  );
}
