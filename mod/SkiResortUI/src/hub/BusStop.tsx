/*
 * src/hub/BusStop.tsx - a Ski Bus Stop's card, in the Buildings view and beside the game's panel: a picture of the way with its buses, the departure
 * board with one row per bus, the next star, and every figure behind a fold. And the reason line under a closed row of the Buildings view.
 * Every number is C#'s (BusStopRow, SkiBusCardRules); one below 0 is not known and draws no line.
 * The views subscribe the bindings and pass them down; nothing here subscribes one.
 */
import { Fragment, useState } from "react";
import { Unit } from "cs2/l10n";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import type { Entity } from "cs2/utils";
import { BUS_DAY, BUS_JOIN, BUS_TRIP, BUS_WHY_NOT, NULL_ENTITY, entityId, hubTriggers, isNullEntity } from "../bindings";
import type { BusChoice, BusSpot, BusStopRow, BusTrip } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry, Translate } from "../l10n";
import { boardRows, busGain, busesForAll, homeLine } from "./buildingRules";
import { FiguresFold, IconLine, Lever, Meter, MeterFill, MeterOver, Problem, StarRow } from "./cardParts";
import { GLYPH_FOLD_CLOSED } from "./fit";
import { PIC_GLYPH } from "./hubIcons";
import { RULE_DIST_M } from "./hubRules";
import { textScale } from "./iconKey";
import { BUILD_LABEL, HUB_FMT, HUB_LOC, monthName } from "./hubText";
import { Caption, Glyph, InfoLine, LocText, Tip, TipLines, cx, numArg, useResetAfter, useTwelveHour } from "./parts";
import type { StarGain } from "./starRules";
import { clockText } from "./trailMapRules";
import styles from "./hub.module.scss";

const WHY: Readonly<Record<number, LocEntry>> = {
  [BUS_WHY_NOT.StopNoRoad]: HUB_LOC.busWhyStopNoRoad,
  [BUS_WHY_NOT.NoLodge]: HUB_LOC.busWhyNoLodge,
  [BUS_WHY_NOT.LodgeNoRoad]: HUB_LOC.busWhyLodgeNoRoad,
  [BUS_WHY_NOT.NoWay]: HUB_LOC.busWhyNoWay,
  [BUS_WHY_NOT.AreaClosed]: HUB_LOC.busWhyAreaClosed,
  [BUS_WHY_NOT.NoOpenTrail]: HUB_LOC.busWhyNoOpenTrail,
  [BUS_WHY_NOT.TooLong]: HUB_LOC.busWhyTooLong,
  [BUS_WHY_NOT.NoStop]: HUB_LOC.busWhyNoStop,
  [BUS_WHY_NOT.Traffic]: HUB_LOC.busWhyTraffic,
};

/** Why no bus drives today. month: 0..11 when the ski area opens, else -1. */
export function BusWhy({ why, month }: { why: number; month: number }): JSX.Element | null {
  const t = useT();
  if (why === BUS_WHY_NOT.AreaClosed && month >= 0) return <LocText entry={HUB_FMT.busWhyClosedUntil} args={{ MONTH: monthName(month, t) }} />;
  return WHY[why] ? <>{t(WHY[why])}</> : null;
}

export function BusClock({ min }: { min: number }): JSX.Element {
  return <>{clockText(min, useTwelveHour())}</>;
}

/** The next bus up, or home from a drop-off, true also with a bus at the stop: when it leaves, that its time has come, or that it waits for guests. */
export function NextBus({ min, day }: { min: number; day: number }): JSX.Element {
  const t = useT();
  const TIME = clockText(min, useTwelveHour()) ?? "";
  if (day === BUS_DAY.Now) return <>{t(HUB_LOC.busNow)}</>;
  if (day === BUS_DAY.WithGuests) return <>{t(HUB_LOC.busWithGuests)}</>;
  if (day === BUS_DAY.Powder) return <LocText entry={HUB_FMT.busPowder} args={{ TIME }} />;
  return day === BUS_DAY.Tomorrow ? <LocText entry={HUB_FMT.busTomorrow} args={{ TIME }} /> : <LocText entry={HUB_FMT.busToday} args={{ TIME }} />;
}

/** So many buses of the stop are in a traffic jam. of: how many it has, below 0 = they are another stop's. */
export function BusStuck({ n, of }: { n: number; of: number }): JSX.Element {
  const t = useT();
  return of > 1 ? <LocText entry={HUB_FMT.busStuckOf} args={{ N: numArg(n, Unit.Integer), MAX: numArg(of, Unit.Integer) }} /> : <>{t(HUB_LOC.busStuck)}</>;
}

/** The ride home is so long that few people come. */
export function BusSlowHome({ hours }: { hours: number }): JSX.Element {
  return <LocText entry={HUB_FMT.busSlowHome} args={{ N: numArg(hours, Unit.Integer) }} />;
}

/** Why no bus runs, that one is in a traffic jam, or why few people come. Null: nothing is wrong. */
function busProblem(s: BusStopRow): JSX.Element | null {
  return s.why !== BUS_WHY_NOT.None ? <BusWhy why={s.why} month={s.openMonth} /> : s.stuck > 0 ? <BusStuck n={s.stuck} of={s.buses} /> : s.slowHome > 0 ? <BusSlowHome hours={s.slowHome} /> : null;
}

/** Under a stop's closed row: its problem. An open one has it on its card. */
export function BusWhyLine({ s }: { s: BusStopRow | undefined }): JSX.Element | null {
  const text = s ? busProblem(s) : null;
  return text && <Problem sub>{text}</Problem>;
}

/** SkiBusFleetRules.MaxBuses. A stop with a lower maximum has a short curb. */
const MOST_BUSES = 4;
/** So many houses fit before a number tells how many stops there are. */
const MOST_HOUSES = 4;
const NO_HOUR = "--:--";

const NO_JOIN: Readonly<Record<number, LocEntry>> = {
  [BUS_JOIN.Unknown]: HUB_LOC.busJoinUnknown,
  [BUS_JOIN.Full]: HUB_LOC.busJoinFull,
  [BUS_JOIN.NoDay]: HUB_LOC.busJoinNoDay,
};

/** BUS_TRIP of a bus that is not about to leave. */
const PLACE: Readonly<Record<number, LocEntry>> = {
  [BUS_TRIP.WithGuests]: HUB_LOC.busLeavesWithGuests,
  [BUS_TRIP.InTown]: HUB_LOC.busInTown,
  [BUS_TRIP.ToHill]: HUB_LOC.busToHill,
  [BUS_TRIP.AtHill]: HUB_LOC.busAtHill,
  [BUS_TRIP.ToTown]: HUB_LOC.busToTown,
};

/** The places along the picture's road, from the town to the hill. */
const ROAD: readonly number[] = [BUS_TRIP.InTown, BUS_TRIP.ToHill, BUS_TRIP.ToTown, BUS_TRIP.AtHill];
const DASHES: readonly number[] = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10];

type NameOf = (e: Entity) => JSX.Element | string;

const int = (v: number): JSX.Element | string => numArg(v, Unit.Integer);
const money = (v: number): JSX.Element | string => numArg(v, Unit.Money);
const monthly = (v: number): JSX.Element | string => numArg(v, Unit.MoneyPerMonth);
const ofMax = (a: number, b: number): JSX.Element => <LocText entry={HUB_FMT.opsCount} args={{ N: int(a), MAX: int(b) }} />;

/** The people on a bus. */
function Aboard({ n }: { n: number }): JSX.Element | null {
  if (n <= 0) return null;
  return <><Glyph src={PIC_GLYPH.guests} className={styles.picIconSmall} />{int(n)}</>;
}

/** The buses at one place of the road, with an arrow for those that drive. */
function RoadSpot({ spot, at }: { spot: BusSpot | undefined; at: number }): JSX.Element {
  return (
    <div className={styles.tripSpot}>
      {spot && <div className={styles.tripPeople}>{spot.stuck ? <Glyph src={PIC_GLYPH.warning} className={cx(styles.picIconSmall, styles.glyphWarnTone)} /> : null}<Aboard n={spot.aboard} /></div>}
      {spot && (
        <div className={styles.tripBus}>
          {at === BUS_TRIP.ToTown && <div className={styles.tripArrow}>{"←"}</div>}
          <Glyph src={PIC_GLYPH.bus} className={styles.tripBusIcon} />
          {at === BUS_TRIP.ToHill && <div className={styles.tripArrow}>{"→"}</div>}
          {spot.buses > 1 && <div className={styles.tripTimes}>{"×"}{int(spot.buses)}</div>}
        </div>
      )}
    </div>
  );
}

/** The way from the town to the hill, with the stop's buses where they are. */
function TripPicture({ s, sub, t }: { s: BusStopRow; sub: boolean; t: Translate }): JSX.Element {
  const at = (place: number): BusSpot | undefined => s.spots.find((x) => x.at === place);
  const ride = s.rideMin >= 0 ? <LocText entry={HUB_FMT.liftRideMin} args={{ MIN: int(s.rideMin) }} /> : null;
  return (
    <Tip tip={<TipLines lines={[
      ...ROAD.map((p) => { const x = at(p); return x && { label: t(PLACE[p]), value: x.aboard > 0 ? <LocText entry={HUB_FMT.busAboard} args={{ N: int(x.aboard) }} /> : int(x.buses) }; }),
      ride && { label: t(HUB_LOC.busRide), value: ride },
      ride && t(HUB_LOC.busRideTip),
    ]} />}>
      <div className={cx(styles.trip, sub && styles.meterSub)}>
        <Glyph src={PIC_GLYPH.town} className={styles.tripEnd} />
        <div className={styles.tripRoad}>
          <div className={styles.tripSpots}>{ROAD.map((p) => <RoadSpot key={p} spot={at(p)} at={p} />)}</div>
          <div className={styles.tripDashes}>{DASHES.map((i) => <div key={i} className={styles.tripDash} />)}</div>
          <div className={styles.tripRide}>{ride && <><Glyph src={PIC_GLYPH.clock} className={cx(styles.picIconSmall, styles.glyphDimTone)} />{ride}</>}</div>
        </div>
        <Glyph src={PIC_GLYPH.hill} className={styles.tripEnd} />
      </div>
    </Tip>
  );
}

/** One bus on the board: its hour and its seats, or the symbol of a bus that is out, where it is and who is aboard. */
function BoardRow({ b, seats, first, t }: { b: BusTrip; seats: number; first: boolean; t: Translate }): JSX.Element {
  const clock = clockText(b.min, useTwelveHour());
  const leaves = b.state === BUS_TRIP.Leaves && !!clock;
  const time = <div className={cx(styles.boardTime, !leaves && styles.boardPlace)}>{!leaves ? <Glyph src={PIC_GLYPH.bus} className={styles.boardBus} /> : b.day === BUS_DAY.Now ? t(HUB_LOC.busDueWord) : clock}</div>;
  if (!leaves) {
    return (
      <div className={styles.boardRow}>
        {time}
        <div className={styles.boardText}>{b.stuck && <Glyph src={PIC_GLYPH.warning} className={cx(styles.picIcon, styles.glyphWarnTone)} />}{t(PLACE[b.state] ?? HUB_LOC.busInTown)}</div>
        <div className={styles.meterValue}><Aboard n={b.aboard} /></div>
      </div>
    );
  }
  const powder = b.day === BUS_DAY.Powder;
  return (
    <div className={styles.boardRow}>
      {time}
      {powder && <Glyph src={PIC_GLYPH.snow} className={styles.picIcon} />}
      <Meter glyph={PIC_GLYPH.seat} warn={b.stuck} value={b.free > 0 ? <LocText entry={HUB_FMT.busFreeN} args={{ N: int(b.free) }} /> : t(HUB_LOC.busFullWord)}
        tip={<TipLines lines={[
          powder ? <LocText key="powder" entry={HUB_FMT.busPowder} args={{ TIME: clock }} /> : b.day === BUS_DAY.Tomorrow ? <LocText key="tomorrow" entry={HUB_FMT.busTomorrow} args={{ TIME: clock }} /> : <LocText key="today" entry={HUB_FMT.busToday} args={{ TIME: clock }} />,
          { label: t(HUB_LOC.busFree), value: int(b.free) },
          t(!first ? HUB_LOC.busLaterTip : powder ? HUB_LOC.busPowderTip : HUB_LOC.busNextTip),
        ]} />}>
        <MeterFill share={seats > 0 ? 1 - b.free / seats : 0} />
      </Meter>
    </div>
  );
}

/** What one more bus brings, and its price: the last row of the board, and a line of the figures while no bus runs (trips 0). Large text needs the room of the dashes. The first click arms it, the second one buys. */
function BuyRow({ s, trips, t }: { s: BusStopRow; trips: number; t: Translate }): JSX.Element {
  const [armed, setArmed] = useState(false);
  useResetAfter(armed, () => setArmed(false), 4000);
  return (
    <Tip tip={<TipLines lines={[
      <LocText key="what" entry={HUB_FMT.busBuyTip} args={{ PRICE: money(s.buyPrice), SEATS: int(s.seats), COST: monthly(Math.max(0, s.oneBusMonthly)) }} />,
      t(HUB_LOC.busMoreTip),
    ]} />}>
      <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.boardRow, styles.boardBuy, armed && styles.boardBuyArmed) }} disabled={!s.canBuy}
        onSelect={() => {
          setArmed(!armed);
          if (armed) hubTriggers.busUnits(s.stop, true);
        }}>
        {s.trips.length > 0 && textScale() < 1.4 && <div className={cx(styles.boardTime, styles.boardTimeNone)}>{NO_HOUR}</div>}
        <div className={styles.boardText}>{armed ? <LocText entry={HUB_FMT.opsConfirm} args={{ COST: money(s.buyPrice) }} />
          : trips > 1 ? <LocText entry={HUB_FMT.busMoreTrips} args={{ N: int(trips) }} /> : t(trips === 1 ? HUB_LOC.busMoreTrip : HUB_LOC.busMoreBus)}</div>
        {!armed && <div className={styles.meterValue}>{money(s.buyPrice)}</div>}
      </Button>
    </Tip>
  );
}

/** The departure board: one row per bus, and one for the next bus to buy. */
function Board({ s, sub, t }: { s: BusStopRow; sub: boolean; t: Translate }): JSX.Element | null {
  const rows = boardRows(s.trips), trips = busGain(s);
  if (rows.length === 0) return null;
  return (
    <div className={cx(styles.board, sub && styles.boardSub)}>
      {rows.map(({ trip, tomorrow }, i) => (
        <Fragment key={i}>
          {tomorrow && <div className={styles.boardDay}>{t(HUB_LOC.busTomorrowWord)}</div>}
          <BoardRow b={trip} seats={s.seats} first={i === 0} t={t} />
        </Fragment>
      ))}
      {trips !== null && <BuyRow s={s} trips={trips} t={t} />}
    </div>
  );
}

/** Today's people, those without a seat in stripes, and how many buses would take them. */
function LeftBehind({ s, sub, t }: { s: BusStopRow; sub: boolean; t: Translate }): JSX.Element | null {
  if (!(s.left > 0)) return null;
  const all = s.left + Math.max(0, s.brought), help = busesForAll(s);
  return (
    <>
      <Meter glyph={PIC_GLYPH.guests} sub={sub}
        tip={<TipLines lines={[{ label: t(HUB_LOC.busBrought), value: int(Math.max(0, s.brought)) }, { label: t(HUB_LOC.busNoSeat), value: int(s.left) }]} />}>
        <MeterFill share={1 - s.left / all} /><MeterOver share={s.left / all} />
      </Meter>
      <Problem sub={sub}>{s.left === 1 ? t(HUB_LOC.busNoSeatOne) : <LocText entry={HUB_FMT.busNoSeatN} args={{ N: int(s.left) }} />}</Problem>
      {help && (
        <Lever sub={sub}>{help.n === 1 ? t(help.all ? HUB_LOC.busNoSeatTip : HUB_LOC.busMoreOfThem)
          : help.all ? <LocText entry={HUB_FMT.busTakeAll} args={{ N: int(help.n) }} /> : <LocText entry={HUB_FMT.busTakeMore} args={{ N: int(help.n) }} />}</Lever>
      )}
    </>
  );
}

/** One of several answers, only one of them on. */
function RouteChoice({ label, value, on, disabled, tip, onSelect }: {
  label: JSX.Element | string; value?: JSX.Element; on: boolean; disabled?: boolean; tip: JSX.Element | string; onSelect: () => void;
}): JSX.Element {
  return (
    <Tip tip={tip}>
      <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.infoLine, styles.foldRow, styles.lodgeRow) }} disabled={!!disabled} selected={on} onSelect={onSelect}>
        <div className={cx(styles.radio, on && styles.radioOn)}>{on && <div className={styles.radioDot} />}</div>
        <div className={styles.lodgeNameLabel}>{label}</div>
        <div className={styles.infoValue}>{value}</div>
      </Button>
    </Tip>
  );
}

/** Whose buses serve the stop: its own, or those of another one. Nothing while it has no choice. */
function BusRoute({ s, nameOf, t }: { s: BusStopRow; nameOf: NameOf; t: Translate }): JSX.Element | null {
  const own = isNullEntity(s.home);
  if (own && s.choices.length === 0) return null;
  const choice = (c: BusChoice): JSX.Element => {
    const NAME = c.name || nameOf(c.home);
    const MIN = numArg(c.addMin, Unit.Integer);
    return (
      <RouteChoice key={entityId(c.home)} on={false} disabled={c.can !== BUS_JOIN.Can} label={<LocText entry={HUB_FMT.busShares} args={{ NAME }} />}
        value={c.addMin >= 0 ? <LocText entry={HUB_FMT.busAdds} args={{ MIN }} /> : undefined}
        tip={NO_JOIN[c.can] ? t(NO_JOIN[c.can]) : <LocText entry={HUB_FMT.busAddsTip} args={{ MIN, NAME }} />}
        onSelect={() => hubTriggers.busRoute(s.stop, c.home)} />
    );
  };
  const HOME = s.homeName || nameOf(s.home);
  return (
    <>
      <Caption text={t(HUB_LOC.busService)} />
      <RouteChoice on={own} label={t(HUB_LOC.busOwn)} tip={own && s.station ? <TipLines lines={[t(HUB_LOC.busOwnTip), t(HUB_LOC.busStationTip)]} /> : t(HUB_LOC.busOwnTip)} onSelect={() => { if (!own) hubTriggers.busRoute(s.stop, NULL_ENTITY); }} />
      {!own && (
        <RouteChoice on label={<LocText entry={HUB_FMT.busShares} args={{ NAME: HOME }} />} onSelect={() => undefined}
          tip={<TipLines lines={[
            <LocText key="shares" entry={HUB_FMT.busSharesTip} args={{ NAME: HOME }} />,
            s.kept > 0 && <LocText key="kept" entry={HUB_FMT.busKeptTip} args={{ N: numArg(s.kept, Unit.Integer) }} />,
          ]} />} />
      )}
      {s.choices.filter((c) => entityId(c.home) !== entityId(s.home)).map(choice)}
    </>
  );
}

/** The facts of a drop-off: the buses home, the stops that send them, and the cost of the building. */
function DropOffFold({ s, t }: { s: BusStopRow; t: Translate }): JSX.Element {
  return (
    <>
      {(s.nextMin >= 0 || s.nextDay === BUS_DAY.WithGuests) && <InfoLine sub label={t(HUB_LOC.busNextHome)} value={<NextBus min={s.nextMin} day={s.nextDay} />} tip={s.nextMin >= 0 ? t(HUB_LOC.busNextHomeTip) : undefined} />}
      {s.free >= 0 && <InfoLine sub label={t(HUB_LOC.busFree)} value={int(s.free)} tip={t(HUB_LOC.busFreeHomeTip)} />}
      {s.lastMin >= 0 && <InfoLine sub label={t(HUB_LOC.busLast)} value={<BusClock min={s.lastMin} />} tip={t(HUB_LOC.busLastHereTip)} />}
      {s.fromStops > 0 && <InfoLine sub label={t(HUB_LOC.busFromStops)} value={int(s.fromStops)} tip={t(HUB_LOC.busFromStopsTip)} />}
      {s.stopMonthly >= 0 && <InfoLine sub label={t(HUB_LOC.cardUpkeep)} value={monthly(s.stopMonthly)} tip={t(HUB_LOC.busNoBillTip)} />}
    </>
  );
}

/** The stops that send their buses to a station at the hill. */
function FromStopsPicture({ s, sub, t }: { s: BusStopRow; sub: boolean; t: Translate }): JSX.Element {
  return (
    <Tip tip={<TipLines lines={[{ label: t(HUB_LOC.busFromStops), value: int(s.fromStops) }, t(HUB_LOC.busFromStopsTip)]} />}>
      <div className={cx(styles.trip, styles.tripIn, sub && styles.meterSub)}>
        {DASHES.slice(0, Math.min(s.fromStops, MOST_HOUSES)).map((i) => <Glyph key={i} src={PIC_GLYPH.town} className={styles.tripHouse} />)}
        {s.fromStops > MOST_HOUSES && <div className={styles.tripTimes}>{"×"}{int(s.fromStops)}</div>}
        <div className={styles.tripLine} />
        <Glyph src={PIC_GLYPH.bus} className={cx(styles.tripBusIcon, styles.tripBusOn)} />
        <div className={styles.tripLine} />
        <Glyph src={GLYPH_FOLD_CLOSED} className={styles.tripHead} />
        <Glyph src={PIC_GLYPH.hill} className={styles.tripHill} />
      </div>
    </Tip>
  );
}

/** The day at a station at the hill: now, the next and the last bus home. */
function HomeDay({ s, sub, t }: { s: BusStopRow; sub: boolean; t: Translate }): JSX.Element | null {
  const line = homeLine(s), twelve = useTwelveHour();
  if (!line) return null;
  const left = (x: number): { left: string } => ({ left: `${x * 100}%` });
  return (
    <Tip tip={<TipLines lines={[
      s.nextMin >= 0 && { label: t(HUB_LOC.busNextHome), value: <NextBus min={s.nextMin} day={s.nextDay} /> },
      s.nextMin >= 0 && t(HUB_LOC.busNextHomeTip),
      s.lastMin >= 0 && { label: t(HUB_LOC.busLast), value: <BusClock min={s.lastMin} /> },
      s.lastMin >= 0 && t(HUB_LOC.busLastHereTip),
    ]} />}>
      <div className={cx(styles.day, sub && styles.daySub)}>
        <div className={styles.dayTrack} />
        {line.now >= 0 && <div className={styles.dayGone} style={{ width: `${line.now * 100}%` }} />}
        {line.now >= 0 && <div className={styles.dayNow} style={left(line.now)} />}
        {line.points.map((p) => (
          <div key={p.min} className={styles.dayPoint} style={left(p.x)}>
            <div className={styles.dayIcons}><Glyph src={PIC_GLYPH.bus} className={styles.dayIcon} /><Glyph src={PIC_GLYPH.town} className={styles.dayIcon} /></div>
            <div className={styles.dayDot} />
            <div className={styles.dayTime}>{!p.last && s.nextDay === BUS_DAY.Now ? t(HUB_LOC.busDueWord) : clockText(p.min, twelve)}</div>
            <div className={styles.dayWord}>{t(line.tomorrow ? HUB_LOC.busTomorrowWord : p.last ? HUB_LOC.busLastWord : HUB_LOC.busNextWord)}</div>
          </div>
        ))}
      </div>
    </Tip>
  );
}

/** A station at the hill: where its buses come from, the day's buses home, and the seats on the next one. */
function HillPicture({ s, sub, t }: { s: BusStopRow; sub: boolean; t: Translate }): JSX.Element {
  return (
    <>
      {s.fromStops > 0 && s.why === BUS_WHY_NOT.None && <FromStopsPicture s={s} sub={sub} t={t} />}
      <HomeDay s={s} sub={sub} t={t} />
      {s.nextDay === BUS_DAY.WithGuests && <IconLine sub={sub} glyph={[PIC_GLYPH.bus, PIC_GLYPH.town]} label={t(HUB_LOC.busNextHome)} value={<NextBus min={s.nextMin} day={s.nextDay} />} />}
      {s.free >= 0 && s.seats > 0 && (
        <Meter glyph={PIC_GLYPH.seat} sub={sub} tip={<TipLines lines={[{ label: t(HUB_LOC.busFree), value: int(s.free) }, t(HUB_LOC.busFreeHomeTip)]} />}
          value={s.free > 0 ? <LocText entry={HUB_FMT.busFreeN} args={{ N: int(s.free) }} /> : t(HUB_LOC.busFullWord)}>
          <MeterFill share={1 - s.free / s.seats} />
        </Meter>
      )}
    </>
  );
}

/** Every figure of a stop with buses, in the order of the day. */
function StopFigures({ s, nameOf, t }: { s: BusStopRow; nameOf: NameOf; t: Translate }): JSX.Element {
  return (
    <>
      {s.buses >= 0 && (
        <InfoLine sub label={t(HUB_LOC.busCount)} value={ofMax(s.buses, s.maxBuses)}
          tip={<TipLines lines={[
            s.seats >= 0 && <LocText key="seats" entry={HUB_FMT.busSeatsTip} args={{ SEATS: int(s.seats) }} />,
            s.oneBusMonthly >= 0 && <LocText key="cost" entry={HUB_FMT.busCostTip} args={{ COST: monthly(s.oneBusMonthly) }} />,
            s.maxBuses < MOST_BUSES && <LocText key="room" entry={HUB_FMT.busRoomTip} args={{ N: int(s.maxBuses) }} />,
            t(HUB_LOC.busNightTip),
          ]} />} />
      )}
      {(s.nextMin >= 0 || s.nextDay === BUS_DAY.WithGuests) && <InfoLine sub label={t(HUB_LOC.busNext)} value={<NextBus min={s.nextMin} day={s.nextDay} />} tip={t(s.nextDay === BUS_DAY.Powder ? HUB_LOC.busPowderTip : HUB_LOC.busNextTip)} />}
      {s.free >= 0 && <InfoLine sub label={t(HUB_LOC.busFree)} value={int(s.free)} tip={t(HUB_LOC.busFreeTip)} />}
      {s.lastMin >= 0 && <InfoLine sub label={t(HUB_LOC.busLast)} value={<BusClock min={s.lastMin} />} tip={t(HUB_LOC.busLastTip)} />}
      {s.onBoard >= 0 && <InfoLine sub label={t(HUB_LOC.busOnBoard)} value={ofMax(s.onBoard, s.allSeats)} />}
      {s.brought >= 0 && <InfoLine sub label={t(HUB_LOC.busBrought)} value={int(s.brought)} tip={t(HUB_LOC.busBroughtTip)} />}
      {s.left > 0 && <InfoLine sub label={t(HUB_LOC.busNoSeat)} value={int(s.left)} />}
      {(s.cars > 0 || (s.cars === 0 && s.spaces > 0)) && <InfoLine sub label={t(HUB_LOC.busCars)} value={int(s.cars)} tip={t(HUB_LOC.busCarsTip)} />}
      {s.spaces >= 0 && (
        <InfoLine sub label={t(HUB_LOC.busSpaces)} value={int(s.spaces)}
          tip={<TipLines lines={[
            <LocText key="spaces" entry={HUB_FMT.busSpacesTip} args={{ DIST: numArg(RULE_DIST_M.busParking, Unit.Length) }} />,
            s.spaces === 0 && <LocText key="build" entry={HUB_FMT.busParkingTip} args={{ DIST: numArg(RULE_DIST_M.busParking, Unit.Length) }} />,
          ]} />} />
      )}
      {s.rideMin >= 0 && <InfoLine sub label={t(HUB_LOC.busRide)} value={<LocText entry={HUB_FMT.liftRideMin} args={{ MIN: int(s.rideMin) }} />} tip={t(HUB_LOC.busRideTip)} />}
      {s.dayTrips > 0 && <InfoLine sub label={t(HUB_LOC.busDayTrips)} value={int(s.dayTrips)} tip={t(HUB_LOC.busDayTripsTip)} />}
      {s.routeStops > 0 && <InfoLine sub label={t(HUB_LOC.busRouteStops)} value={int(s.routeStops)} tip={t(HUB_LOC.busRouteStopsTip)} />}
      {s.stopMonthly >= 0 && <InfoLine sub label={t(HUB_LOC.cardUpkeep)} value={monthly(s.stopMonthly)} />}
      {s.busesMonthly >= 0 && isNullEntity(s.home) && <InfoLine sub label={t(HUB_LOC.busUpkeep)} value={monthly(s.busesMonthly)} tip={s.oneBusMonthly >= 0 ? <LocText entry={HUB_FMT.busCostTip} args={{ COST: monthly(s.oneBusMonthly) }} /> : undefined} />}
      {s.trips.length === 0 && busGain(s) !== null && <div className={cx(styles.board, styles.boardSub)}><BuyRow s={s} trips={0} t={t} /></div>}
      {s.sellPrice >= 0 && s.buses >= 0 && (
        <InfoLine sub label={t(HUB_LOC.busSellOne)} value={
          <Button focusKey={FOCUS_DISABLED} variant="flat" className={styles.segButton} disabled={!s.canSell} onSelect={() => hubTriggers.busUnits(s.stop, false)}>
            <LocText entry={HUB_FMT.opsSell} args={{ COST: money(s.sellPrice) }} />
          </Button>
        } />
      )}
      <BusRoute s={s} nameOf={nameOf} t={t} />
    </>
  );
}

/** A Ski Bus Stop or a Ski Bus Station: the same card in the hub and beside the game's panel. nameOf: a name for a stop without a street. purpose: what
 *  the building does. gain: the next star. */
export function BusStopCard({ s, place, nameOf, gain, purpose, t }: {
  s: BusStopRow; place: "hub" | "card"; nameOf?: NameOf; gain: StarGain | null; purpose: string | null; t: Translate;
}): JSX.Element {
  const sub = place === "hub", problem = busProblem(s), own = isNullEntity(s.home);
  const named: NameOf = nameOf ?? (() => t(BUILD_LABEL.depot));
  const cost = s.stopMonthly < 0 ? undefined : s.stopMonthly + Math.max(0, s.busesMonthly);
  return (
    <>
      {problem && <Problem sub={sub}>{problem}</Problem>}
      {!s.dropOff && s.trips.length > 0 && <TripPicture s={s} sub={sub} t={t} />}
      {s.dropOff ? <HillPicture s={s} sub={sub} t={t} /> : <Board s={s} sub={sub} t={t} />}
      <LeftBehind s={s} sub={sub} t={t} />
      {!own && <IconLine sub={sub} glyph={[PIC_GLYPH.bus]} label={<LocText entry={HUB_FMT.busSharedLine} args={{ NAME: s.homeName || named(s.home) }} />} />}
      {!s.dropOff && s.lastMin >= 0 && <IconLine sub={sub} glyph={[PIC_GLYPH.bus, PIC_GLYPH.town]} label={t(HUB_LOC.busLast)} value={<BusClock min={s.lastMin} />} tip={t(HUB_LOC.busLastTip)} />}
      {s.spaces === 0 && s.why === BUS_WHY_NOT.None && <Lever sub={sub}><LocText entry={HUB_FMT.busParkLever} args={{ DIST: numArg(RULE_DIST_M.busParking, Unit.Length) }} /></Lever>}
      <StarRow gain={gain} sub={sub} />
      <FiguresFold sub={sub} view={sub ? "figures" : "cardFigures"} id={entityId(s.stop)} value={cost === undefined ? "" : monthly(cost)}>
        {s.dropOff ? <DropOffFold s={s} t={t} /> : <StopFigures s={s} nameOf={named} t={t} />}
        {purpose && <div className={cx(styles.dimLine, styles.meterSub)}>{purpose}</div>}
      </FiguresFold>
    </>
  );
}
