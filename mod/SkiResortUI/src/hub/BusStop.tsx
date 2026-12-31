/*
 * src/hub/BusStop.tsx - a Ski Bus Stop's buses: the fold and the reason line of the Buildings view, and the words that the building card shares
 * with them (the next bus, a time, why no bus runs).
 * Every number is C#'s (BusStopRow, SkiBusCardRules); one below 0 is not known and draws no line.
 * The views subscribe the bindings and pass them down; nothing here subscribes one.
 */
import { useState } from "react";
import { Unit } from "cs2/l10n";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import type { Entity } from "cs2/utils";
import { BUS_DAY, BUS_JOIN, BUS_WHY_NOT, NULL_ENTITY, entityId, hubTriggers, isNullEntity } from "../bindings";
import type { BusChoice, BusStopRow } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry, Translate } from "../l10n";
import { RULE_DIST_M } from "./hubRules";
import { HUB_FMT, HUB_LOC, monthName } from "./hubText";
import { Caption, CheckBox, InfoLine, LocText, Tip, TipLines, cx, numArg, useResetAfter, useTwelveHour } from "./parts";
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

/** Under a stop's row, open or not: why no bus runs, that one is in a traffic jam, or why few people come. */
export function BusWhyLine({ s }: { s: BusStopRow | undefined }): JSX.Element | null {
  if (!s || (s.why === BUS_WHY_NOT.None && !(s.stuck > 0) && !(s.slowHome > 0))) return null;
  return <div className={styles.opsNote}>{s.why !== BUS_WHY_NOT.None ? <BusWhy why={s.why} month={s.openMonth} /> : s.stuck > 0 ? <BusStuck n={s.stuck} of={s.buses} /> : <BusSlowHome hours={s.slowHome} />}</div>;
}

/** SkiBusFleetRules.MaxBuses. A stop with a lower maximum has a short curb. */
const MOST_BUSES = 4;

const NO_JOIN: Readonly<Record<number, LocEntry>> = {
  [BUS_JOIN.Unknown]: HUB_LOC.busJoinUnknown,
  [BUS_JOIN.Full]: HUB_LOC.busJoinFull,
  [BUS_JOIN.NoDay]: HUB_LOC.busJoinNoDay,
};

type NameOf = (e: Entity) => JSX.Element | string;

/** One choice of whose buses serve the stop. */
function RouteChoice({ label, value, on, disabled, tip, onSelect }: {
  label: JSX.Element | string; value?: JSX.Element; on: boolean; disabled?: boolean; tip: JSX.Element | string; onSelect: () => void;
}): JSX.Element {
  return (
    <Tip tip={tip}>
      <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.infoLine, styles.foldRow, styles.lodgeRow) }} disabled={!!disabled} selected={on} onSelect={onSelect}>
        <CheckBox on={on} />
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
    const NAME = nameOf(c.home);
    const MIN = numArg(c.addMin, Unit.Integer);
    return (
      <RouteChoice key={entityId(c.home)} on={false} disabled={c.can !== BUS_JOIN.Can} label={<LocText entry={HUB_FMT.busShares} args={{ NAME }} />}
        value={c.addMin >= 0 ? <LocText entry={HUB_FMT.busAdds} args={{ MIN }} /> : undefined}
        tip={NO_JOIN[c.can] ? t(NO_JOIN[c.can]) : <LocText entry={HUB_FMT.busAddsTip} args={{ MIN, NAME }} />}
        onSelect={() => hubTriggers.busRoute(s.stop, c.home)} />
    );
  };
  return (
    <>
      <Caption text={t(HUB_LOC.busService)} />
      <RouteChoice on={own} label={t(HUB_LOC.busOwn)} tip={own && s.station ? <TipLines lines={[t(HUB_LOC.busOwnTip), t(HUB_LOC.busStationTip)]} /> : t(HUB_LOC.busOwnTip)} onSelect={() => { if (!own) hubTriggers.busRoute(s.stop, NULL_ENTITY); }} />
      {!own && (
        <RouteChoice on label={<LocText entry={HUB_FMT.busShares} args={{ NAME: nameOf(s.home) }} />} onSelect={() => undefined}
          tip={<TipLines lines={[
            <LocText key="shares" entry={HUB_FMT.busSharesTip} args={{ NAME: nameOf(s.home) }} />,
            s.kept > 0 && <LocText key="kept" entry={HUB_FMT.busKeptTip} args={{ N: numArg(s.kept, Unit.Integer) }} />,
          ]} />} />
      )}
      {s.choices.filter((c) => entityId(c.home) !== entityId(s.home)).map(choice)}
    </>
  );
}

/** The facts of a drop-off: the buses home, the stops that send them, and the cost of the building. */
function DropOffFold({ s, t }: { s: BusStopRow; t: Translate }): JSX.Element {
  const n = (v: number): JSX.Element | string => numArg(v, Unit.Integer);
  return (
    <>
      {(s.nextMin >= 0 || s.nextDay === BUS_DAY.WithGuests) && <InfoLine sub label={t(HUB_LOC.busNextHome)} value={<NextBus min={s.nextMin} day={s.nextDay} />} tip={s.nextMin >= 0 ? t(HUB_LOC.busNextHomeTip) : undefined} />}
      {s.free >= 0 && <InfoLine sub label={t(HUB_LOC.busFree)} value={n(s.free)} tip={t(HUB_LOC.busFreeHomeTip)} />}
      {s.lastMin >= 0 && <InfoLine sub label={t(HUB_LOC.busLast)} value={<BusClock min={s.lastMin} />} tip={t(HUB_LOC.busLastHereTip)} />}
      {s.fromStops > 0 && <InfoLine sub label={t(HUB_LOC.busFromStops)} value={n(s.fromStops)} tip={t(HUB_LOC.busFromStopsTip)} />}
      {s.stopMonthly >= 0 && <InfoLine sub label={t(HUB_LOC.liftCost)} value={numArg(s.stopMonthly, Unit.MoneyPerMonth)} tip={t(HUB_LOC.busNoBillTip)} />}
    </>
  );
}

/** The facts of a Ski Bus Stop, while its row's fold is open. nameOf: the name of another stop of the ski area. */
export function BusStopFold({ s, nameOf, t }: { s: BusStopRow; nameOf: NameOf; t: Translate }): JSX.Element {
  const [armed, setArmed] = useState(false);
  useResetAfter(armed, () => setArmed(false), 4000);
  const n = (v: number): JSX.Element | string => numArg(v, Unit.Integer);
  const money = (v: number): JSX.Element | string => numArg(v, Unit.Money);
  const monthly = (v: number): JSX.Element | string => numArg(v, Unit.MoneyPerMonth);
  const ofMax = (a: number, b: number): JSX.Element => <LocText entry={HUB_FMT.opsCount} args={{ N: n(a), MAX: n(b) }} />;
  if (s.dropOff) return <DropOffFold s={s} t={t} />;
  return (
    <>
      {s.buses >= 0 && (
        <InfoLine sub label={t(HUB_LOC.busCount)} value={ofMax(s.buses, s.maxBuses)}
          tip={<TipLines lines={[
            s.seats >= 0 && <LocText key="seats" entry={HUB_FMT.busSeatsTip} args={{ SEATS: n(s.seats) }} />,
            s.oneBusMonthly >= 0 && <LocText key="cost" entry={HUB_FMT.busCostTip} args={{ COST: monthly(s.oneBusMonthly) }} />,
            s.maxBuses < MOST_BUSES && <LocText key="room" entry={HUB_FMT.busRoomTip} args={{ N: n(s.maxBuses) }} />,
            t(HUB_LOC.busNightTip),
          ]} />} />
      )}
      {s.buses >= 0 && (s.buyPrice >= 0 || s.sellPrice >= 0) && (
        <div className={styles.opsActions}>
          {s.buyPrice >= 0 && (
            <Button focusKey={FOCUS_DISABLED} variant="flat" className={cx(styles.segButton, armed && styles.buttonOn)} disabled={!s.canBuy}
              onSelect={() => {
                setArmed(!armed);
                if (armed) hubTriggers.busUnits(s.stop, true);
              }}>
              {armed ? <LocText entry={HUB_FMT.opsConfirm} args={{ COST: money(s.buyPrice) }} /> : <LocText entry={HUB_FMT.opsBuy} args={{ COST: money(s.buyPrice) }} />}
            </Button>
          )}
          {s.sellPrice >= 0 && (
            <Button focusKey={FOCUS_DISABLED} variant="flat" className={cx(styles.segButton, s.buyPrice >= 0 && styles.segButtonNext)} disabled={!s.canSell}
              onSelect={() => hubTriggers.busUnits(s.stop, false)}>
              <LocText entry={HUB_FMT.opsSell} args={{ COST: money(s.sellPrice) }} />
            </Button>
          )}
        </div>
      )}
      <BusRoute s={s} nameOf={nameOf} t={t} />
      {s.routeStops > 0 && <InfoLine sub label={t(HUB_LOC.busRouteStops)} value={n(s.routeStops)} tip={t(HUB_LOC.busRouteStopsTip)} />}
      {s.rideMin >= 0 && <InfoLine sub label={t(HUB_LOC.busRide)} value={<LocText entry={HUB_FMT.liftRideMin} args={{ MIN: n(s.rideMin) }} />} tip={t(HUB_LOC.busRideTip)} />}
      {(s.nextMin >= 0 || s.nextDay === BUS_DAY.WithGuests) && <InfoLine sub label={t(HUB_LOC.busNext)} value={<NextBus min={s.nextMin} day={s.nextDay} />} tip={t(s.nextDay === BUS_DAY.Powder ? HUB_LOC.busPowderTip : HUB_LOC.busNextTip)} />}
      {s.free >= 0 && <InfoLine sub label={t(HUB_LOC.busFree)} value={n(s.free)} tip={t(HUB_LOC.busFreeTip)} />}
      {s.lastMin >= 0 && <InfoLine sub label={t(HUB_LOC.busLast)} value={<BusClock min={s.lastMin} />} tip={t(HUB_LOC.busLastTip)} />}
      {s.onBoard >= 0 && <InfoLine sub label={t(HUB_LOC.busOnBoard)} value={ofMax(s.onBoard, s.allSeats)} />}
      {s.brought >= 0 && <InfoLine sub label={t(HUB_LOC.busBrought)} value={n(s.brought)} tip={t(HUB_LOC.busBroughtTip)} />}
      {s.cars >= 0 && <InfoLine sub label={t(HUB_LOC.busCars)} value={n(s.cars)} tip={t(HUB_LOC.busCarsTip)} />}
      {s.spaces >= 0 && (
        <InfoLine sub label={t(HUB_LOC.busSpaces)} value={n(s.spaces)}
          tip={<TipLines lines={[
            <LocText key="spaces" entry={HUB_FMT.busSpacesTip} args={{ DIST: numArg(RULE_DIST_M.busParking, Unit.Length) }} />,
            s.spaces === 0 && <LocText key="build" entry={HUB_FMT.busParkingTip} args={{ DIST: numArg(RULE_DIST_M.busParking, Unit.Length) }} />,
          ]} />} />
      )}
      {s.left > 0 && <InfoLine sub label={t(HUB_LOC.busNoSeat)} value={n(s.left)} tip={s.buses < s.maxBuses ? t(HUB_LOC.busNoSeatTip) : undefined} />}
      {s.stopMonthly >= 0 && s.busesMonthly >= 0 && (
        <InfoLine sub label={t(HUB_LOC.liftCost)} value={monthly(s.stopMonthly + s.busesMonthly)}
          tip={<LocText entry={HUB_FMT.busUpkeepTip} args={{ STOP: monthly(s.stopMonthly), BUSES: monthly(s.busesMonthly) }} />} />
      )}
    </>
  );
}
