/*
 * src/hub/SeasonNet.tsx - the Overview's chart of the ski season: the net of each month, last season's in gray behind it, the ski months
 * shaded, the month now framed, and a line under the months in which the season pass is on sale. A click opens the season page.
 * The bars are the ones of the season page (HistoryChart.tsx) with one value a month instead of three.
 * Panel file (gate R11): subscribes nothing. OverviewPage.tsx hands it the months.
 */
import { useState } from "react";
import { Unit } from "cs2/l10n";
import type { ResortLive } from "../bindings";
import type { Translate } from "../l10n";
import { BarChart, HISTORY_COLOR, Legend } from "./HistoryChart";
import { axisLabels, bucketTitle, slotsOf, stateLine } from "./HistoryView";
import { monthOfKey, niceMax, yearOfKey } from "./historyRules";
import type { HistoryBucket } from "./historyRules";
import { HUB_FMT, HUB_LOC, monthName } from "./hubText";
import { skiMonthsOf } from "./overviewRules";
import { LocText, Num, SignedNum, TipLines, cx, numArg } from "./parts";
import { seasonShort } from "./SeasonView";
import styles from "./hub.module.scss";

const pos = (v: number): number => (v > 0 ? v : 0);

export function SeasonNet({ now, before, season, live, height, onOpen, t }: {
  now: readonly HistoryBucket[]; before: readonly HistoryBucket[] | null; season: number; live: ResortLive | null; height: number;
  onOpen: () => void; t: Translate;
}): JSX.Element {
  const [hover, setHover] = useState(-1);
  let up = 0, down = 0;
  for (const x of before ? [...now, ...before] : now) {
    if (x.none) continue;
    up = Math.max(up, x.net);
    down = Math.max(down, -x.net);
  }
  const top = up > 0 ? niceMax(up, true) : 0, bottom = down > 0 ? niceMax(down, true) : 0;
  const topLabel = <Num value={top} unit={Unit.Money} />, bottomLabel = <SignedNum value={-bottom} unit={Unit.Money} />;
  const ski = skiMonthsOf(live, monthOfKey(now[0].key));
  const sale = live && live.passSaleMask > 0 ? live.passSaleMask : 0;
  const h = hover >= 0 && hover < now.length ? now[hover] : null, prev = before && h ? before[hover] : null;
  const last = prev && !prev.none && <LocText key="ls" entry={HUB_FMT.historyTipBefore} args={{
    MONTH: monthName(monthOfKey(prev.key), t), YEAR: String(yearOfKey(prev.key)), N: numArg(Math.round(prev.net), Unit.Money, true) }} />;
  const tip = !h ? t(HUB_LOC.historyTipChart) : <TipLines lines={[
    bucketTitle(h, t),
    (!h.none || h.gap || h.current) && stateLine(h, t),
    !h.none && { label: t(HUB_LOC.historyNet), value: <SignedNum value={Math.round(h.net)} unit={Unit.Money} /> },
    !h.none && { label: t(HUB_LOC.historyGuests), value: <Num value={Math.round(h.guests)} unit={Unit.Integer} /> },
    last,
    (sale & (1 << hover)) !== 0 && t(HUB_LOC.ovOnSale),
  ]} />;
  return (
    <div className={styles.seasonNet} onClick={onOpen}>
      <BarChart slots={slotsOf(now)} height={height} hover={hover} onHover={setHover} tip={tip} axis={axisLabels(now, t)}
        up={[{ key: "u", color: HISTORY_COLOR.income, value: (i) => pos(now[i].net) }]}
        down={[{ key: "d", color: HISTORY_COLOR.costs, value: (i) => pos(-now[i].net) }]}
        behind={before ? { up: before.map((x) => (x.none ? NaN : pos(x.net))), down: before.map((x) => (x.none ? NaN : pos(-x.net))), line: null } : null}
        line={null} scale={{ top, bottom }} topLabel={topLabel} bottomLabel={bottomLabel} sizers={[topLabel, bottomLabel, "0"]}
        shade={ski} focus={now.findIndex((x) => x.current)}
        foot={sale > 0 ? <div className={styles.saleStrip}>{now.map((x, i) => <div key={x.key} className={cx(styles.saleCell, (sale & (1 << i)) !== 0 && styles.saleCellOn)} />)}</div> : null} />
      <Legend items={[
        ...(ski ? [{ key: "s", color: HISTORY_COLOR.skiMonthsKey, label: t(HUB_LOC.ovSkiMonths) }] : []),
        ...(before ? [{ key: "l", color: HISTORY_COLOR.lastSeasonBar, label: seasonShort(season - 1) }] : []),
        ...(sale > 0 ? [{ key: "p", color: HISTORY_COLOR.passSale, label: t(HUB_LOC.ovOnSale), line: true }] : []),
      ]} />
    </div>
  );
}
