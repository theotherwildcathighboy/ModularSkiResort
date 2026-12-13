/*
 * src/hub/TodayCard.tsx - 1.1 hub life, round H-C: "Today on the mountain" (DESIGN-HUB-LIFE.md section 2). The status line is the day's
 * state at a glance; a click on it opens the History view, whose first page is this card (the header's
 * History button opens it too). HistoryView mounts it first, then a page break (styles.pageBreak), inside the paged view slot, so
 * the pager keeps "never a scrollbar" at every window size. No Close button: the view tiles and the History button leave it. The card is flat rows of the view slot (no wrapper), with two named parts
 * (Today, Events), so a small window pages it like a view.
 * Rows (InfoLine, values in the value column): Lifts, the clock row (Last ride / Lifts open, hubRules.todayClock),
 * New snow, Groomed last night, Skiers today, Lift rides, Vertical skied (feet or meters, the lifts' rise per ride),
 * Lessons (only while the area sold lessons this month or last), Lunches (contract 82: once a lunch was served today or yesterday;
 * the tip names the busiest lodge by its Lodge seats row), Busiest lift, Longest line; then the EVENTS lead and at most three events,
 * newest first, with the count of the rest. Summer: one note in place of the day rows (the events stay; New snow only above 0), and no
 * page break after the card (the summer card is three rows; History's charts follow on its page instead of an empty page).
 * The ledger day rolls at 05:00 (C# SkiResortDayRules), so at night the card shows the ski day that just ended. Data: the day ledger
 * `skiDay` (contract 76, memory only), the lift rows (status, lastRideMin), the riders' Close lift flag, the snow report.
 * Not shown on purpose: open trails and the snow pair (the status line stays above the card), guests this month (the Guests view).
 * Panel file (gate R11): subscribes resorts$, selectedResort$, resortLive$, lifts$, runs$, skiDay$, liftRiders$, lodgeSeats$, convert$ (r157: the
 * closed-season note, hubRules.closedSeasonLine: the old runs waiting for the conversion, a closed winter, the fall, the summer).
 */
import { useMemo } from "react";
import { useValue } from "cs2/api";
import { LocalizedEntityName, Unit, useLocalization } from "cs2/l10n";
import { SKI_DAY_EVENT, convert$, entityId, isNullEntity, liftRiders$, lifts$, lodgeSeats$, resortLive$, resorts$, runs$, sameEntity, selectedResort$, skiDay$ } from "../bindings";
import type { LiftRow, LodgeSeatRow, ResortLive, RunRow, SkiDayArea, SkiDayEvent } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry, Translate } from "../l10n";
import { DANGER_WORDS, closedLiftIds, closedSeasonLine, convertWaiting, dangerTone, groomTonight, liftsTile, lineLongerThanRide, liftsWithoutRiders, nightLiftIds, dangerShown, entityNameText, lessonsShown, liveOf, lunchesShown, rodeToday, runningLiftIds, skiDayOf, sweepLine, todayAvailable, todayClock, todayEvents, todayLifts, todayStoppedNoPower, todayNewSnowCm, todaySummer, seasonOpenMonth } from "./hubRules";
import { HUB_FMT, HUB_LOC, monthName } from "./hubText";
import { Divider, InfoLine, LocText, Num, PagePart, StableWidth, Tip, TipLines, cx, depthValue, numArg, twelveHour, useUnits } from "./parts";
import { currentResort, liftsOf, resortEntries } from "./resortData";
import { rowName } from "./LodgeSeats";
import { clockText } from "./trailMapRules";
import styles from "./hub.module.scss";

const DASH = "–";
/** The ledger day's roll (C# SkiResortDayRules.RollHour = 5.0): minutes after midnight, for the day tooltip. */
const DAY_ROLL_MIN = 5 * 60;

/** The text of a plain event kind (no name in the sentence). */
const PLAIN_EVENT: Readonly<Record<number, LocEntry>> = {
  [SKI_DAY_EVENT.Powder]: HUB_LOC.todayEventPowder,
  [SKI_DAY_EVENT.SeasonOpen]: HUB_LOC.todayEventSeasonOpen,
  [SKI_DAY_EVENT.Record]: HUB_LOC.todayEventRecord,
  [SKI_DAY_EVENT.LocalUp]: HUB_LOC.todayEventLocalUp,
};

/** A lift's own row name by its base station (LiftRow.entity), or null. */
function liftName(lifts: readonly LiftRow[], e: SkiDayEvent["subject"]): string | null {
  const id = entityId(e);
  const r = lifts.find((x) => entityId(x.entity) === id);
  return r ? r.name : null;
}

/** A trail's own row name, or null. */
function trailName(runs: readonly RunRow[], e: SkiDayEvent["subject"]): string | null {
  const r = runs.find((x) => sameEntity(x.entity, e));
  return r ? r.name : null;
}

/** One event as ONE text node (one <LocText> per branch). The hub's own lift and trail names first (C# sends the vanilla name, which
 *  the hub's rename does not change); a subject that is gone reads "A lift" / "A trail". A street is the vanilla name's text
 *  (hubRules.entityNameText), "a road" when C# sent no street (gone). */
function EventText({ e, lifts, runs, t, translate }: {
  e: SkiDayEvent; lifts: readonly LiftRow[]; runs: readonly RunRow[]; t: Translate; translate: (id: string) => string | null;
}): JSX.Element {
  const plain = PLAIN_EVENT[e.kind];
  if (plain) return <>{t(plain)}</>;
  const lift = (): string => liftName(lifts, e.subject) ?? t(HUB_LOC.todaySomeLift);
  const trail = (): string => trailName(runs, e.subject) ?? t(HUB_LOC.todaySomeTrail);
  const road = (): string => (!isNullEntity(e.subject) && entityNameText(e.name, translate)) || t(HUB_LOC.todaySomeRoad);
  switch (e.kind) {
    case SKI_DAY_EVENT.NoPower: return <LocText entry={HUB_FMT.todayEventNoPower} args={{ NAME: lift() }} />;
    case SKI_DAY_EVENT.PowerBack: return <LocText entry={HUB_FMT.todayEventPowerBack} args={{ NAME: lift() }} />;
    case SKI_DAY_EVENT.NewLift: return <LocText entry={HUB_FMT.todayEventNewLift} args={{ NAME: lift() }} />;
    case SKI_DAY_EVENT.TrailThin: return <LocText entry={HUB_FMT.todayEventTrailThin} args={{ NAME: trail() }} />;
    case SKI_DAY_EVENT.TrailBack: return <LocText entry={HUB_FMT.todayEventTrailBack} args={{ NAME: trail() }} />;
    // The powder rush and the mountain hazards. `count` is the event's number N.
    case SKI_DAY_EVENT.PowderRush: return <LocText entry={HUB_FMT.todayEventPowderRush} args={{ N: numArg(e.count, Unit.Integer), NAME: lift() }} />;
    case SKI_DAY_EVENT.AvalancheControl: return e.count === 1 ? <>{t(HUB_LOC.todayEventControlOne)}</>
      : <LocText entry={HUB_FMT.todayEventControl} args={{ N: numArg(e.count, Unit.Integer) }} />;
    case SKI_DAY_EVENT.HazardClosed: return <LocText entry={HUB_FMT.todayEventHazardClosed} args={{ NAME: trail() }} />;
    // count = the skiers a daytime slide injured (0: a morning slide, the plain line)
    case SKI_DAY_EVENT.Avalanche: return e.count <= 0 ? <LocText entry={HUB_FMT.todayEventAvalanche} args={{ NAME: trail() }} />
      : e.count === 1 ? <LocText entry={HUB_FMT.todayEventAvalancheHurtOne} args={{ NAME: trail() }} />
      : <LocText entry={HUB_FMT.todayEventAvalancheHurt} args={{ NAME: trail(), N: numArg(e.count, Unit.Integer) }} />;
    case SKI_DAY_EVENT.LiftDebris: return <LocText entry={HUB_FMT.todayEventLiftDebris} args={{ NAME: lift() }} />;
    case SKI_DAY_EVENT.StormStop: return <LocText entry={HUB_FMT.todayEventStormStop} args={{ NAME: lift() }} />;
    case SKI_DAY_EVENT.StormOver: return <LocText entry={HUB_FMT.todayEventStormOver} args={{ NAME: lift() }} />;
    case SKI_DAY_EVENT.BuildingsLost: return e.count === 1
      ? <LocText entry={HUB_FMT.todayEventBuildingsLostOne} args={{ NAME: trail() }} />
      : <LocText entry={HUB_FMT.todayEventBuildingsLost} args={{ NAME: trail(), N: numArg(e.count, Unit.Integer) }} />;
    // Contract 92: the slide's roads (one street: its name; more: the count of streets) and the evening sweep (count of total)
    case SKI_DAY_EVENT.RoadDebris: return e.count > 1 ? <LocText entry={HUB_FMT.todayEventRoadDebrisMore} args={{ N: numArg(e.count, Unit.Integer) }} />
      : <LocText entry={HUB_FMT.todayEventRoadDebris} args={{ NAME: road() }} />;
    case SKI_DAY_EVENT.RoadClear: return e.count > 1 ? <LocText entry={HUB_FMT.todayEventRoadClearMore} args={{ N: numArg(e.count, Unit.Integer) }} />
      : <LocText entry={HUB_FMT.todayEventRoadClear} args={{ NAME: road() }} />;
    // the area's danger word moved (count = the new level, total = the old one)
    case SKI_DAY_EVENT.DangerChange: {
      const word = e.count >= 0 && e.count < DANGER_WORDS.length ? t(HUB_LOC[DANGER_WORDS[e.count]]) : DASH;
      const was = typeof e.total === "number" ? e.total : -1;
      return e.count > was ? <LocText entry={HUB_FMT.todayEventDangerUp} args={{ WORD: word }} />
        : <LocText entry={HUB_FMT.todayEventDangerDown} args={{ WORD: word }} />;
    }
    case SKI_DAY_EVENT.PatrolSweep: {
      const form = sweepLine(e.count, e.total);
      return form === "one" ? <>{t(HUB_LOC.todayEventSweepOne)}</> : form === "none" ? <>{t(HUB_LOC.todayEventSweepNone)}</>
        : <LocText entry={HUB_FMT.todayEventSweep} args={{ N: numArg(e.count, Unit.Integer), TOTAL: numArg(e.total, Unit.Integer) }} />;
    }
    default: return <>{DASH}</>;
  }
}

/** The day ledger rows: the counts, with yesterday's number and the since-load note in each tooltip. */
function DayRows({ a, l, lifts, lodges, twelve, t }: {
  a: SkiDayArea | null; l: ResortLive | null; lifts: readonly LiftRow[]; lodges: readonly LodgeSeatRow[]; twelve: boolean; t: Translate;
}): JSX.Element {
  const y = a && a.yesterday && a.yesterday.known ? a.yesterday : null;
  const since = !!a && a.sinceLoad && t(HUB_LOC.skiersNoteSinceLoad);
  const yesterday = (v: number | undefined): JSX.Element | false =>
    !!y && typeof v === "number" && <LocText key="y" entry={HUB_FMT.todayYesterday} args={{ N: numArg(v, Unit.Integer) }} />;
  const busiest = a ? liftName(lifts, a.busiestLift) : null;
  const lined = a ? liftName(lifts, a.lineLift) : null;
  // The busiest lodge by its Lodge seats row (name rules of that fold); a lodge gone or not listed reads no tip.
  const lodgeRow = a && a.lunches > 0 ? lodges.find((r) => sameEntity(r.lodge, a.busiestLodge)) : undefined;
  const danger = dangerShown(l);   // -1 = the Mountain hazards switch is off, or nothing here can slide
  const lineLong = !!a && a.lineN > 0 && lifts.some((r) => sameEntity(r.entity, a.lineLift) && lineLongerThanRide(a.lineN, r.capacityPerHour, r.rideTimeS));
  return (
    <>
      <InfoLine label={t(HUB_LOC.guestsGroupSkiers)} value={numArg(a ? a.skiers : -1, Unit.Integer)}
        tip={<TipLines lines={[t(HUB_LOC.skiersTipHeader), t(HUB_LOC.skiersTipGuests), yesterday(y?.skiers), since]} />} />
      <InfoLine label={t(HUB_LOC.todayRides)} value={numArg(a ? a.rides : -1, Unit.Integer)}
        tip={<TipLines lines={[t(HUB_LOC.todayTipRides), yesterday(y?.rides), since]} />} />
      {/* Vertical in feet (or meters) like a resort's own count ("37,500 ft"), never miles (Unit.Height) */}
      <InfoLine label={t(HUB_LOC.todayVertical)} value={a && a.verticalM >= 0 ? <Num value={Math.round(a.verticalM)} unit={Unit.Height} /> : DASH}
        tip={<TipLines lines={[
          t(HUB_LOC.todayTipVertical),
          !!y && <LocText key="y" entry={HUB_FMT.todayYesterday} args={{ N: numArg(Math.round(y.verticalM), Unit.Height) }} />,
          since,
        ]} />} />
      {lessonsShown(l) && (
        // booked at the gate on arrival, while Skiers today counts at the first lift top: the label and tip say so,
        // because in the morning (and on a short day) the lessons outnumber the skiers. The day's end has lessons well under skiers.
        <InfoLine label={t(HUB_LOC.todayLessons)} value={numArg(a ? a.lessons : -1, Unit.Integer)}
          tip={<TipLines lines={[t(HUB_LOC.todayTipLessons), yesterday(y?.lessons), since]} />} />
      )}
      {lunchesShown(a) && (
        <InfoLine label={t(HUB_LOC.todayLunches)} value={numArg(a ? a.lunches : -1, Unit.Integer)}
          tip={<TipLines lines={[
            t(HUB_LOC.todayTipLunches),
            !!a && !!lodgeRow && a.busiestLodgePeak > 0 && <LocText key="b" entry={HUB_FMT.todayLunchesTip}
              args={{ NAME: rowName(lodgeRow, t), N: numArg(a.busiestLodgePeak, Unit.Integer), TIME: clockText(a.busiestLodgeMin, twelve) ?? DASH }} />,
            yesterday(y?.lunches),
            since,
          ]} />} />
      )}
      <InfoLine label={t(HUB_LOC.todayBusiest)}
        value={<div className={styles.todayName}>{busiest ?? DASH}</div>}
        tip={busiest && a ? <LocText entry={HUB_FMT.todayBusiestTip} args={{ NAME: busiest, N: numArg(a.busiestRides, Unit.Integer) }} /> : undefined} />
      <InfoLine label={t(HUB_LOC.todayLine)}
        value={<div className={styles.todayName}>{a && a.lineN > 0 ? lined ?? DASH : DASH}</div>}
        tip={lined && a && a.lineN > 0 ? <TipLines lines={[
          <LocText key="l" entry={HUB_FMT.todayLineTip} args={{ N: numArg(a.lineN, Unit.Integer), TIME: clockText(a.lineMinute, twelve) ?? DASH }} />,
          lineLong && t(HUB_LOC.liftWaitLongTip),
        ]} /> : undefined} />
      {danger >= 0 && (
        <InfoLine label={t(HUB_LOC.todayDanger)} tip={t(HUB_LOC.todayTipDanger)}
          value={<div className={cx(dangerTone(danger) === "warn" && styles.warnText)}>{t(HUB_LOC[DANGER_WORDS[danger]])}</div>} />
      )}
    </>
  );
}

/** History's page break after this card (HistoryView): not in summer, when the card is short and the charts follow on its page. */
export function useTodayPageBreak(): boolean {
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);
  const live = useValue(resortLive$);
  const cur = currentResort(resortEntries(resorts), selected);
  return !todaySummer(liveOf(live, cur.row && !cur.isUnlinked ? cur.row.sign : null));
}

/** The card for the shown ski area, the History view's first page. Nothing while the status line offers no day (hubRules.todayAvailable). */
export function TodayCard(): JSX.Element {
  const t = useT();
  const loc = useLocalization();
  const twelve = twelveHour(loc);
  const inches = useUnits().depthImperial;
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);
  const live = useValue(resortLive$);
  const allLifts = useValue(lifts$);
  const allRuns = useValue(runs$);
  const day = useValue(skiDay$);
  const seatRows = useValue(lodgeSeats$);
  const riders = useValue(liftRiders$);
  const waiting = convertWaiting(useValue(convert$));   // the old runs wait for the conversion (the closed-season note)

  const cur = currentResort(resortEntries(resorts), selected);
  const sign = cur.row && !cur.isUnlinked ? cur.row.sign : null;
  const l = liveOf(live, sign);
  const lifts = liftsOf(allLifts, sign);
  const a = skiDayOf(day, sign);
  // The lifts that take no riders now, by base station (hubRules.closedLiftIds): the player's Close (LiftRiderCount.closed) and,
  // any closedWhy (a storm hold, debris, a blocked top): closed, never stopped, never "All running".
  const closedIds = useMemo(() => closedLiftIds(riders && riders.ready ? riders.lifts : null), [riders]);
  const nightIds = useMemo(() => nightLiftIds(riders && riders.ready ? riders.lifts : null), [riders]);   // Outside the lift hours
  const summer = todaySummer(l);
  // which closed season (hubRules.closedSeasonLine): the old runs waiting for the conversion, a closed winter (never the summer word),
  // one or two months before the open season (the note says the season comes), else the summer
  const seasonNote = summer ? closedSeasonLine(l, waiting) : "summer";
  const autumn = seasonNote === "autumn";
  const liftsNowTile = cur.row && !cur.isUnlinked ? liftsTile(cur.row, l) : null;
  const tramRuns = summer && !!liftsNowTile && liftsNowTile.open > 0;   // Only a Shuttle runs in summer (LiftClosedRule.ClosedForLift)
  const liftsNow = todayLifts(lifts, closedIds, nightIds);
  const clock = todayClock(lifts, liftsNow, runningLiftIds(lifts, closedIds), rodeToday(a));
  const lastRide = clock ? clockText(clock.min, twelve) : null;
  const events = todayEvents(a);
  const report = l ? l.snowReport : null;
  const newSnow = todayNewSnowCm(a, report);   // held back with the ledger
  const translate = (id: string): string | null => (loc ? loc.translate(id) : null);

  // One value per hubRules.todayLifts kind, the status line's own state (never "1 stopped" under nothing running). When every
  // stopped lift has no power, the Lifts list's own word ("No power: 2", hubRules.todayStoppedNoPower), never a second word for it.
  const noPower = todayStoppedNoPower(lifts);
  // "All open" beside a lift that gets no skiers carries the count (hubRules.liftsWithoutRiders, the band's LiftNoRiders)
  const noRiders = liftsNow.kind === "all" ? liftsWithoutRiders(riders && riders.ready ? riders.lifts : null, runningLiftIds(lifts, closedIds)) : 0;
  let liftsValue: JSX.Element | string;
  switch (liftsNow.kind) {
    case "all": liftsValue = noRiders > 0
      ? <LocText entry={HUB_FMT.todayAllOpenNoRiders} args={{ N: numArg(noRiders, Unit.Integer) }} /> : t(HUB_LOC.todayAllRunning); break;
    case "closed": {
      const n = { N: numArg(liftsNow.stopped, Unit.Integer) };
      liftsValue = liftsNow.stopped <= 0 ? t(HUB_LOC.todayLiftsClosed)
        : noPower ? <LocText entry={HUB_FMT.todayAllClosedNoPower} args={n} /> : <LocText entry={HUB_FMT.todayAllClosedStopped} args={n} />;
      break;
    }
    case "night": {
      const n = { N: numArg(liftsNow.stopped, Unit.Integer) };
      liftsValue = liftsNow.stopped <= 0 ? t(HUB_LOC.todayLiftsNight)
        : noPower ? <LocText entry={HUB_FMT.todayNightNoPower} args={n} /> : <LocText entry={HUB_FMT.todayNightStopped} args={n} />;
      break;
    }
    case "stopped": {
      const n = { N: numArg(liftsNow.n, Unit.Integer) };
      liftsValue = noPower ? <LocText entry={HUB_FMT.todayNoPower} args={n} /> : <LocText entry={HUB_FMT.todayStopped} args={n} />;
      break;
    }
    case "closedSome": liftsValue = <LocText entry={HUB_FMT.todayClosedSome} args={{ N: numArg(liftsNow.n, Unit.Integer) }} />; break;
    case "closedStopped": {
      const nm = { N: numArg(liftsNow.closed, Unit.Integer), M: numArg(liftsNow.stopped, Unit.Integer) };
      liftsValue = noPower ? <LocText entry={HUB_FMT.todayClosedNoPower} args={nm} /> : <LocText entry={HUB_FMT.todayClosedStopped} args={nm} />;
      break;
    }
    default: liftsValue = DASH;
  }
  // The clock row says what the time is (the rows' own rule, hubRules.todayClock): the posted last ride while a lift runs, "Last ride"
  // once none runs after rides today, "Lifts open" before any ride; a past "Last ride" beside Running at noon read as yesterday's.
  // one word for the last chair across the hub and the boards: "Last ride" while the lifts run too
  const clockLabel = clock && clock.kind === "open" ? HUB_LOC.todayLiftsOpen : HUB_LOC.todayLastRide;
  const clockTip = !clock ? undefined : clock.kind === "close" ? t(HUB_LOC.todayTipLiftsClose)
    : clock.kind === "open" ? t(HUB_LOC.todayTipLiftsOpen) : t(HUB_LOC.todayTipLastRide);
  // "4 of 4" named its noun: of the trails the groomers can groom (natural trails and bowls are not groomed)
  const groomed = a && a.groomable > 0 && a.groomed >= 0
    ? <LocText entry={HUB_FMT.todayGroomedOf} args={{ N: numArg(a.groomed, Unit.Integer), TOTAL: numArg(a.groomable, Unit.Integer) }} /> : DASH;
  // The calendar month a trail may first open in (hubRules.seasonOpenMonth, the status line's month too). Not the season's first
  // month itself: that is the pass sale's July, and the lifts do not open then. "–" while unknown.
  const openMonthIndex = seasonOpenMonth(l);
  const openMonth = openMonthIndex >= 0 ? monthName(openMonthIndex, t) : DASH;
  const timeSamples = useMemo(() => [clockText(1439, twelve) ?? "", clockText(599, twelve) ?? ""].map((s) => s.replace(/[0-9]/g, "0")), [twelve]);
  if (!todayAvailable(cur.row, l)) return <></>;

  return (
    <>
      <PagePart name={t(HUB_LOC.pageToday)} />
      {/* The card's lead: the title (uppercase, like every lead). */}
      <Tip tip={<LocText entry={HUB_FMT.todayDayTip} args={{ TIME: clockText(DAY_ROLL_MIN, twelve) ?? DASH }} />}>
        <div className={cx(styles.infoLine, styles.infoHeader, styles.todayLead)}>
          <div className={styles.infoLabel}>{t(HUB_LOC.todayTitle)}</div>
        </div>
      </Tip>
      {!summer && (
        <>
          <InfoLine label={t(HUB_LOC.todayLifts)} value={liftsValue} tip={t(HUB_LOC.todayTipLifts)} />
          <InfoLine label={t(clockLabel)} value={lastRide ?? DASH} tip={lastRide ? clockTip : undefined} />
        </>
      )}
      {(!summer || newSnow > 0) && <InfoLine label={t(HUB_LOC.snowReportNew24)}
        value={newSnow < 0 ? DASH : inches
          ? <LocText entry={HUB_FMT.snowDepthIn} args={{ DEPTH: numArg(depthValue(newSnow, true), Unit.Integer) }} />
          : <LocText entry={HUB_FMT.snowDepth} args={{ DEPTH: numArg(newSnow, Unit.Integer) }} />}
        tip={t(HUB_LOC.todayTipNewSnow)} />}
      {summer ? (
        <div className={styles.noteArea}>
          {/* A running tram (the Lifts tile counts it open) is said, never "the lifts are closed" under "1 / 5" */}
          <div className={styles.note2}>{seasonNote === "convert" ? t(HUB_LOC.todayConvert)
            : seasonNote === "winter" ? t(HUB_LOC.todayWinterClosed)
            : autumn
            ? (tramRuns
              ? <LocText entry={HUB_FMT.todayAutumnTram} args={{ MONTH: openMonth }} />
              : <LocText entry={HUB_FMT.todayAutumn} args={{ MONTH: openMonth }} />)
            : tramRuns
              ? <LocText entry={HUB_FMT.todaySummerTram} args={{ MONTH: openMonth }} />
              : <LocText entry={HUB_FMT.todaySummer} args={{ MONTH: openMonth }} />}</div>
        </div>
      ) : (
        <>
          {/* after the close on a day with rides the row reads tonight's shift (C# counts from the close then) */}
          {groomTonight(liftsNow, rodeToday(a))
            ? <InfoLine label={t(HUB_LOC.todayGroomingTonight)} value={groomed} tip={t(HUB_LOC.todayTipGroomingTonight)} />
            : <InfoLine label={t(HUB_LOC.todayGroomed)} value={groomed} tip={t(HUB_LOC.todayTipGroomed)} />}
          <DayRows a={a} l={l} lifts={lifts} lodges={seatRows ?? []} twelve={twelve} t={t} />
        </>
      )}
      <PagePart name={t(HUB_LOC.pageTodayEvents)} />
      <Divider />
      <InfoLine header label={t(HUB_LOC.todayEvents)} />
      {/* the events are the ledger's: with no ledger row they read a dash, never "Nothing unusual today." */}
      {!a && <div className={styles.todayEvent}><div className={styles.todayEventDim}>{DASH}</div></div>}
      {!!a && events.rows.length === 0 && <div className={styles.todayEvent}><div className={styles.todayEventDim}>{t(HUB_LOC.todayNoEvents)}</div></div>}
      {events.rows.map((e, i) => {
        const local = e.kind === SKI_DAY_EVENT.LocalUp;
        // The facts behind the injury, road and sweep lines (what happens next, never a promise)
        // The sweep's tooltip leads with the patrol staff called in from home for it (extra; 0 shows nothing)
        const fact = e.kind === SKI_DAY_EVENT.Avalanche && e.count > 0 ? t(HUB_LOC.todayTipAvalancheHurt)
          : e.kind === SKI_DAY_EVENT.RoadDebris ? t(HUB_LOC.todayTipRoadDebris)
          : e.kind === SKI_DAY_EVENT.PatrolSweep ? <TipLines lines={[
            (e.extra ?? 0) > 0 && <LocText key="ci" entry={HUB_FMT.todaySweepCalledIn} args={{ N: numArg(e.extra, Unit.Integer) }} />,
            t(HUB_LOC.todayTipPatrolSweep),
          ]} /> : undefined;
        return (
          <Tip key={i} tip={local ? <TipLines lines={[<LocalizedEntityName key="n" value={e.name} />, t(HUB_LOC.todayTipLocalUp)]} /> : fact}>
            <div className={styles.todayEvent}>
              <StableWidth samples={timeSamples} align="end" className={styles.todayTime}>{clockText(e.minute, twelve) ?? DASH}</StableWidth>
              <div className={styles.todayEventText}><EventText e={e} lifts={allLifts ?? []} runs={allRuns ?? []} t={t} translate={translate} /></div>
            </div>
          </Tip>
        );
      })}
      {events.more > 0 && (
        <div className={styles.todayEvent}>
          <div className={styles.todayEventDim}>
            {events.more === 1 ? t(HUB_LOC.todayMoreEventOne)
              : <LocText entry={HUB_FMT.todayMoreEvents} args={{ N: numArg(events.more, Unit.Integer) }} />}
          </div>
        </div>
      )}
    </>
  );
}
