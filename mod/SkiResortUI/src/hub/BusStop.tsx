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
import { BUS_DAY, BUS_WHY_NOT, hubTriggers } from "../bindings";
import type { BusStopRow } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry, Translate } from "../l10n";
import { HUB_FMT, HUB_LOC, monthName } from "./hubText";
import { InfoLine, LocText, TipLines, cx, numArg, useResetAfter, useTwelveHour } from "./parts";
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

/** The next bus up, true also with a bus at the stop: when it leaves, or that its time has come. */
export function NextBus({ min, day }: { min: number; day: number }): JSX.Element {
  const t = useT();
  const TIME = clockText(min, useTwelveHour()) ?? "";
  if (day === BUS_DAY.Now) return <>{t(HUB_LOC.busNow)}</>;
  if (day === BUS_DAY.Powder) return <LocText entry={HUB_FMT.busPowder} args={{ TIME }} />;
  return day === BUS_DAY.Tomorrow ? <LocText entry={HUB_FMT.busTomorrow} args={{ TIME }} /> : <LocText entry={HUB_FMT.busToday} args={{ TIME }} />;
}

/** Under a stop's row, open or not: why no bus runs. */
export function BusWhyLine({ s }: { s: BusStopRow | undefined }): JSX.Element | null {
  if (!s || s.why === BUS_WHY_NOT.None) return null;
  return <div className={styles.opsNote}><BusWhy why={s.why} month={s.openMonth} /></div>;
}

/** SkiBusFleetRules.MaxBuses. A stop with a lower maximum has a short curb. */
const MOST_BUSES = 4;

/** The facts of a Ski Bus Stop, while its row's fold is open. */
export function BusStopFold({ s, t }: { s: BusStopRow; t: Translate }): JSX.Element {
  const [armed, setArmed] = useState(false);
  useResetAfter(armed, () => setArmed(false), 4000);
  const n = (v: number): JSX.Element | string => numArg(v, Unit.Integer);
  const money = (v: number): JSX.Element | string => numArg(v, Unit.Money);
  const monthly = (v: number): JSX.Element | string => numArg(v, Unit.MoneyPerMonth);
  const ofMax = (a: number, b: number): JSX.Element => <LocText entry={HUB_FMT.opsCount} args={{ N: n(a), MAX: n(b) }} />;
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
      {s.nextMin >= 0 && <InfoLine sub label={t(HUB_LOC.busNext)} value={<NextBus min={s.nextMin} day={s.nextDay} />} tip={t(s.nextDay === BUS_DAY.Powder ? HUB_LOC.busPowderTip : HUB_LOC.busNextTip)} />}
      {s.lastMin >= 0 && <InfoLine sub label={t(HUB_LOC.busLast)} value={<BusClock min={s.lastMin} />} tip={t(HUB_LOC.busLastTip)} />}
      {s.onBoard >= 0 && <InfoLine sub label={t(HUB_LOC.busOnBoard)} value={ofMax(s.onBoard, s.allSeats)} />}
      {s.brought >= 0 && <InfoLine sub label={t(HUB_LOC.busBrought)} value={n(s.brought)} tip={t(HUB_LOC.busBroughtTip)} />}
      {s.left > 0 && <InfoLine sub label={t(HUB_LOC.busNoSeat)} value={n(s.left)} tip={s.buses < s.maxBuses ? t(HUB_LOC.busNoSeatTip) : undefined} />}
      {s.stopMonthly >= 0 && s.busesMonthly >= 0 && (
        <InfoLine sub label={t(HUB_LOC.liftCost)} value={monthly(s.stopMonthly + s.busesMonthly)}
          tip={<LocText entry={HUB_FMT.busUpkeepTip} args={{ STOP: monthly(s.stopMonthly), BUSES: monthly(s.busesMonthly) }} />} />
      )}
    </>
  );
}
