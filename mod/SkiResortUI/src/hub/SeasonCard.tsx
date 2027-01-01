/*
 * src/hub/SeasonCard.tsx - the result of one ski season on one card: its guests, net, lift rides and best month beside the season before, the
 * guests by month, the resort stars, and a stamp on a record. It takes the place of the season page (SeasonView.tsx). Nothing opens it by itself over
 * the game: the player gets here from the Overview's row or the season page.
 * Panel file (gate R11): subscribes resortStars$.
 */
import { useState } from "react";
import type { ReactNode } from "react";
import { useValue } from "cs2/api";
import { Unit } from "cs2/l10n";
import type { Entity } from "cs2/utils";
import { resortStars$ } from "../bindings";
import type { SeasonWatchMonth } from "../bindings";
import type { Translate } from "../l10n";
import { BarChart, HISTORY_COLOR, Legend } from "./HistoryChart";
import type { ChartSeries } from "./HistoryChart";
import { axisLabels, bucketTitle, slotsOf } from "./HistoryView";
import { monthOfKey, niceMax } from "./historyRules";
import { HUB_FMT, HUB_LOC, monthName } from "./hubText";
import { Act, AssetIcon, LocText, NetNum, Num, PagePart, SignedNum, TipLines, cx, numArg } from "./parts";
import { SeasonName } from "./SeasonLink";
import { StarMarks } from "./ResortStars";
import { CardGoals } from "./SeasonGoals";
import { starsOf } from "./starRules";
import type { SeasonCard as Card } from "./starRules";
import styles from "./hub.module.scss";

/** The plot height of the months in rem */
const CARD_CHART_H = 96;

/** One value, large, and what it was the season before. A row of its own for the pager, like every part of the card: at the largest text the card takes two pages. */
function CardRow({ name, value, before }: { name: string; value: ReactNode; before: ReactNode }): JSX.Element {
  return (
    <div className={cx(styles.cardPart, styles.cardRow)}>
      <div className={styles.cardName}>{name}</div>
      <div className={styles.cardValue}>{value}</div>
      <div className={styles.cardBefore}>{before}</div>
    </div>
  );
}

export function SeasonCard({ sign, name, card, watch, onClose, t }: { sign: Entity; name: string; card: Card; watch: readonly SeasonWatchMonth[]; onClose: () => void; t: Translate }): JSX.Element {
  const [hover, setHover] = useState(-1);
  const stars = starsOf(useValue(resortStars$), sign);
  const round = Math.round, b = card.before;
  const before = (v: number, unit: Unit): ReactNode => <LocText entry={HUB_FMT.cardBefore} args={{ N: numArg(round(v), unit, unit === Unit.Money) }} />;
  const top = niceMax(Math.max(1, ...card.months.map((m) => (m.none ? 0 : m.guests))));
  const topLabel = <Num value={top} unit={Unit.Integer} />;
  const up: ChartSeries[] = [
    { key: "t", color: HISTORY_COLOR.tourists, value: (i) => (card.months[i].none ? 0 : card.months[i].tourists) },
    { key: "r", color: HISTORY_COLOR.residents, value: (i) => (card.months[i].none ? 0 : card.months[i].residents) },
  ];
  const h = hover >= 0 && hover < card.months.length ? card.months[hover] : null;
  return (
    <>
      <PagePart name={t(HUB_LOC.cardTitle)} />
      <div className={cx(styles.cardPart, styles.cardTop)}>
        <div className={styles.cardHead}>
          <div className={styles.cardHeadText}>
            <div className={styles.cardArea}>{name}</div>
            <div className={styles.cardSeason}><SeasonName season={card.season} /></div>
          </div>
          {stars && <StarMarks stars={stars.stars} large />}
        </div>
        {card.record > 0 && (
          <div className={styles.cardStamp}>
            <AssetIcon src="Media/Game/Icons/Trophy.svg" className={styles.cardStampGlyph} />
            <div>
              <div className={styles.cardStampTitle}>{t(HUB_LOC.cardRecord)}</div>
              <div className={styles.cardStampText}><LocText entry={HUB_FMT.cardMore} args={{ N: numArg(round(card.record), Unit.Integer) }} /></div>
            </div>
          </div>
        )}
      </div>
      <CardRow name={t(HUB_LOC.historyGuests)} value={<Num value={round(card.guests)} unit={Unit.Integer} />} before={b && before(b.guests, Unit.Integer)} />
      <CardRow name={t(HUB_LOC.historyNet)} value={<NetNum value={card.net} />} before={b && before(b.net, Unit.Money)} />
      {card.rides >= 0 && <CardRow name={t(HUB_LOC.cardRides)} value={<Num value={card.rides} unit={Unit.Integer} />} before={b && b.rides >= 0 && before(b.rides, Unit.Integer)} />}
      {card.best && <CardRow name={t(HUB_LOC.historyBestMonth)} value={monthName(monthOfKey(card.best.key), t)}
          before={<LocText entry={HUB_FMT.cardGuests} args={{ N: numArg(round(card.best.guests), Unit.Integer) }} />} />}
      <CardGoals sign={sign} season={card.season} watch={watch} t={t} />
      <div className={cx(styles.cardPart, styles.cardEnd)}>
        <BarChart slots={slotsOf(card.months)} up={up} down={[]}
          line={null} behind={null} scale={{ top, bottom: 0 }} height={CARD_CHART_H} hover={hover} onHover={setHover} topLabel={topLabel} bottomLabel={null} sizers={[topLabel, "0"]}
          axis={axisLabels(card.months, t)}
          tip={h && !h.none ? <TipLines lines={[bucketTitle(h, t), { label: t(HUB_LOC.historyGuests), value: <Num value={round(h.guests)} unit={Unit.Integer} /> },
            { label: t(HUB_LOC.historyTourists), value: <Num value={round(h.tourists)} unit={Unit.Integer} /> }, { label: t(HUB_LOC.historyResidents), value: <Num value={round(h.residents)} unit={Unit.Integer} /> },
            { label: t(HUB_LOC.historyNet), value: <SignedNum value={round(h.net)} unit={Unit.Money} /> }]} /> : null} />
        <Legend items={up.map((s) => ({ key: s.key, color: s.color, label: t(s.key === "t" ? HUB_LOC.historyTourists : HUB_LOC.historyResidents) }))} />
        {card.noLoss && <div className={styles.cardNote}>{t(HUB_LOC.cardNoLoss)}</div>}
        <div className={styles.cardWays}><Act label={t(HUB_LOC.cardClose)} onSelect={onClose} /></div>
      </div>
    </>
  );
}
