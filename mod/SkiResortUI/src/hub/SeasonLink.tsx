/*
 * src/hub/SeasonLink.tsx - the row that opens a ski area's season page: "Ski season 2028/29" and its result.
 * It stands in Finances, on the Overview (`header`: the heading of the chart) and above the History charts. In summer that is the first page of History, under the closed-season note.
 * Panel file (gate R11): subscribes seasonReport$.
 */
import { useValue } from "cs2/api";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import type { Entity } from "cs2/utils";
import { sameEntity, seasonReport$ } from "../bindings";
import type { SeasonReportArea } from "../bindings";
import type { Translate } from "../l10n";
import { seasonIsOneYear } from "./historyRules";
import { seasonPick$, view$ } from "./hubState";
import { HUB_FMT, HUB_LOC } from "./hubText";
import { Glyph, LocText, SignedNum, Tip, cx } from "./parts";
import styles from "./hub.module.scss";

const pad2 = (n: number): string => String(((n % 100) + 100) % 100).padStart(2, "0");

/** "Ski season 2028/29", or "Ski season 2028" where the season starts in January. */
export function SeasonName({ season }: { season: number }): JSX.Element {
  return seasonIsOneYear() ? <LocText entry={HUB_FMT.historySeasonYear} args={{ YEAR: String(season) }} />
    : <LocText entry={HUB_FMT.historySeason} args={{ FROM: String(season), TO: pad2(season + 1) }} />;
}

export function seasonReportOf(rows: readonly SeasonReportArea[], sign: Entity | null): SeasonReportArea | null {
  return (sign && rows.find((r) => r && sameEntity(r.sign, sign))) || null;
}

/** Nothing while the area has no month of that season on record. */
export function SeasonLink({ sign, t, header }: { sign: Entity; t: Translate; header?: boolean }): JSX.Element {
  const r = seasonReportOf(useValue(seasonReport$), sign);
  if (!r || r.months <= 0) return <></>;
  return (
    <Tip tip={t(HUB_LOC.seasonLinkTip)}>
      <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.infoLine, styles.foldRow, styles.seasonLink, header && styles.infoHeader, header && styles.pagerKeepTail) }}
        onSelect={() => { seasonPick$.update(-1); view$.update("season"); }}>
        <div className={styles.infoLabel}><SeasonName season={r.season} /></div>
        <div className={styles.infoValue}><SignedNum value={r.net} unit={Unit.Money} /></div>
        <Glyph src="Media/Glyphs/ThickStrokeArrowRight.svg" className={styles.seasonLinkMark} />
      </Button>
    </Tip>
  );
}
