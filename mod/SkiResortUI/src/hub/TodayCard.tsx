/*
 * src/hub/TodayCard.tsx - "Today on the mountain": the first page of the History view while the area has a day to show.
 * Flat rows of the paged view slot (no wrapper; named parts Today, Snow report and Events), so a small window pages the card like a view.
 * The ledger day rolls at 05:00 (C# SkiResortDayRules), so at night the card shows the ski day that just ended.
 * Panel file (gate R11): subscribes resorts$, selectedResort$, resortLive$, lifts$, runs$, skiDay$, liftRiders$, lodgeSeats$, build$ (a ski
 * school stands), convert$ (the closed-season note, hubRules.closedSeasonLine), operations$ (its snowmaking line) and problems$ (the empty Events line, hubRules.noEventsWord).
 * Engine notes: EngineNotes/TodayCard.tsx.md
 */
import { useMemo } from "react";
import { useValue } from "cs2/api";
import { LocalizedEntityName, Unit, useLocalization } from "cs2/l10n";
import { SKI_DAY_EVENT, build$, convert$, entityId, isNullEntity, liftRiders$, lifts$, lodgeSeats$, operations$, problems$, resortLive$, resorts$, runs$, sameEntity, selectedResort$, skiDay$ } from "../bindings";
import type { LiftRow, LodgeSeatRow, ResortLive, RunRow, SkiDayArea, SkiDayEvent } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry, Translate } from "../l10n";
import type { LiftReason } from "./hubRules";
import { snowmakingMisses } from "./buildingRules";
import { DANGER_WORDS, NIGHT_CLOSE_MIN, DAY_SAMPLE_MIN_RIDES, SKI_DAY_EVENTS_FIRST_PAGE, bandRowsOf, bandRowsShown, liftReasons, liftsIdleNow, noEventsWord, closedLiftIds, closedSeasonLine, convertWaiting, dangerTone, groomTonight, liftsTile, lineLongerThanRide, liftsWithoutRiders, nightLiftIds, dangerCause, dangerShown, entityNameText, liveOf, lunchesShown, rodeToday, runningLiftIds, schoolBuiltOf, skiDayOf, sweepLine, todayAvailable, todayClock, todayEvents, todayLifts, todayStoppedNoPower, todayNewSnowCm, todaySummer, seasonOpenMonth } from "./hubRules";
import { HUB_FMT, HUB_LOC, monthName } from "./hubText";
import { Divider, InfoLine, LocText, Num, PagePart, StableWidth, Tip, TipLines, cx, depthValue, numArg, twelveHour, useUnits } from "./parts";
import { currentResort, liftsOf, resortEntries } from "./resortData";
import { rowName } from "./LodgeSeats";
import { SnowReportBoard } from "./SnowReport";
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
  const trail = (gone: LocEntry = HUB_LOC.todaySomeTrail): string => trailName(runs, e.subject) ?? t(gone);   // newsSomeTrail within a sentence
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
    case SKI_DAY_EVENT.AvalancheBlast: return e.count === 1 ? <>{t(HUB_LOC.todayEventBlastOne)}</>
      : <LocText entry={HUB_FMT.todayEventBlast} args={{ N: numArg(e.count, Unit.Integer) }} />;
    case SKI_DAY_EVENT.AvalancheCannon: return e.count === 1 ? <>{t(HUB_LOC.todayEventCannonOne)}</>
      : <LocText entry={HUB_FMT.todayEventCannon} args={{ N: numArg(e.count, Unit.Integer) }} />;
    case SKI_DAY_EVENT.HazardClosed: return <LocText entry={HUB_FMT.todayEventHazardClosed} args={{ NAME: trail() }} />;
    // count = the skiers a daytime slide injured (0: a morning slide, the plain line)
    case SKI_DAY_EVENT.Avalanche: return e.count <= 0 ? <LocText entry={HUB_FMT.todayEventAvalanche} args={{ NAME: trail(HUB_LOC.newsSomeTrail) }} />
      : e.count === 1 ? <LocText entry={HUB_FMT.todayEventAvalancheHurtOne} args={{ NAME: trail(HUB_LOC.newsSomeTrail) }} />
      : <LocText entry={HUB_FMT.todayEventAvalancheHurt} args={{ NAME: trail(HUB_LOC.newsSomeTrail), N: numArg(e.count, Unit.Integer) }} />;
    case SKI_DAY_EVENT.LiftDebris: return <LocText entry={HUB_FMT.todayEventLiftDebris} args={{ NAME: lift() }} />;
    case SKI_DAY_EVENT.StormStop: return <LocText entry={HUB_FMT.todayEventStormStop} args={{ NAME: lift() }} />;
    // count = the storm level left: above 0 the storm still holds the weaker lifts ("storm easing"), 0 = over
    case SKI_DAY_EVENT.StormOver: return e.count > 0 ? <LocText entry={HUB_FMT.todayEventStormEasing} args={{ NAME: lift() }} />
      : <LocText entry={HUB_FMT.todayEventStormOver} args={{ NAME: lift() }} />;
    // a lift held past the custody hold let its riders off (count = the riders)
    case SKI_DAY_EVENT.RidersReleased: return e.count === 1 ? <LocText entry={HUB_FMT.todayEventRidersReleasedOne} args={{ NAME: lift() }} />
      : <LocText entry={HUB_FMT.todayEventRidersReleased} args={{ NAME: lift(), N: numArg(e.count, Unit.Integer) }} />;
    // the evening sweep began (count = the open trails to sweep); its end is the PatrolSweep line
    case SKI_DAY_EVENT.PatrolSweepStart: return e.count === 1 ? <>{t(HUB_LOC.todayEventSweepStartOne)}</>
      : <LocText entry={HUB_FMT.todayEventSweepStart} args={{ N: numArg(e.count, Unit.Integer) }} />;
    case SKI_DAY_EVENT.BuildingsLost: return e.count === 1
      ? <LocText entry={HUB_FMT.todayEventBuildingsLostOne} args={{ NAME: trail(HUB_LOC.newsSomeTrail) }} />
      : <LocText entry={HUB_FMT.todayEventBuildingsLost} args={{ NAME: trail(HUB_LOC.newsSomeTrail), N: numArg(e.count, Unit.Integer) }} />;
    // An avalanche outside the ski areas (count destroyed, total damaged). The name is the district or the street, in the vanilla's text
    case SKI_DAY_EVENT.MapSlide: return e.count <= 0 ? <LocText entry={HUB_FMT.todayEventMapSlideDamage} args={{ NAME: road() }} />
      : e.count === 1 ? <LocText entry={HUB_FMT.todayEventMapSlideOne} args={{ NAME: road() }} />
      : <LocText entry={HUB_FMT.todayEventMapSlide} args={{ NAME: road(), N: numArg(e.count, Unit.Integer) }} />;
    // The slide's roads (one street: its name; more: the count of streets) and the evening sweep (count of total)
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

/** One reason of the Lifts row ("3 storm hold"), a <LocText> the row's own text takes as an argument. */
function reasonPart(kind: LiftReason, n: number): JSX.Element {
  const N = { N: numArg(n, Unit.Integer) };
  switch (kind) {
    case "storm": return <LocText entry={HUB_FMT.todayReasonStorm} args={N} />;
    case "noPower": return <LocText entry={HUB_FMT.todayReasonNoPower} args={N} />;
    case "debris": return <LocText entry={HUB_FMT.todayReasonDebris} args={N} />;
    case "stopped": return <LocText entry={HUB_FMT.todayReasonStopped} args={N} />;
    case "closed": return <LocText entry={HUB_FMT.todayReasonClosed} args={N} />;
    default: return <LocText entry={HUB_FMT.todayReasonOther} args={N} />;
  }
}

/** The Lifts row while some lifts run and some do not: "2 of 7 running · 3 storm hold · 2 no power" (hubRules.liftReasons), ONE text
 *  node per branch; each reason is an argument. */
function LiftsRunningText({ r }: { r: ReturnType<typeof liftReasons> }): JSX.Element {
  const RUN = numArg(r.running, Unit.Integer), ALL = numArg(r.counted, Unit.Integer);
  const p = r.parts;
  switch (p.length) {
    case 0: return <LocText entry={HUB_FMT.todayLiftsRunning} args={{ RUN, ALL }} />;
    case 1: return <LocText entry={HUB_FMT.todayLiftsRunningOne} args={{ RUN, ALL, A: reasonPart(p[0].kind, p[0].n) }} />;
    case 2: return <LocText entry={HUB_FMT.todayLiftsRunningTwo} args={{ RUN, ALL, A: reasonPart(p[0].kind, p[0].n), B: reasonPart(p[1].kind, p[1].n) }} />;
    default: return <LocText entry={HUB_FMT.todayLiftsRunningThree} args={{
      RUN, ALL, A: reasonPart(p[0].kind, p[0].n), B: reasonPart(p[1].kind, p[1].n), C: reasonPart(p[2].kind, p[2].n),
    }} />;
  }
}

/** The danger word with its cause ("Considerable: new snow"), or the word alone at Low. A dash without a word. */
function DangerText({ l, danger, t }: { l: ResortLive | null; danger: number; t: Translate }): JSX.Element {
  if (danger < 0) return <>{DASH}</>;
  const word = t(HUB_LOC[DANGER_WORDS[danger]]);
  switch (dangerCause(l)) {
    case "snow": return <LocText entry={HUB_FMT.todayDangerSnow} args={{ WORD: word }} />;
    case "warm": return <LocText entry={HUB_FMT.todayDangerWarm} args={{ WORD: word }} />;
    default: return <>{word}</>;
  }
}

/** The day ledger rows: the counts, with yesterday's number and the since-load note in each tooltip. Which rows show depends on what the
 *  resort has (a ski school, a lodge, the hazards switch), never on the day's count: a row that comes and goes moves the others. */
function DayRows({ a, l, lifts, lodges, school, lunches, twelve, t }: {
  a: SkiDayArea | null; l: ResortLive | null; lifts: readonly LiftRow[]; lodges: readonly LodgeSeatRow[];
  school: boolean; lunches: boolean; twelve: boolean; t: Translate;
}): JSX.Element {
  const y = a && a.yesterday && a.yesterday.known ? a.yesterday : null;
  const since = !!a && a.sinceLoad && t(HUB_LOC.skiersNoteSinceLoad);
  const yesterday = (v: number | undefined): JSX.Element | false =>
    !!y && typeof v === "number" && <LocText key="y" entry={HUB_FMT.todayYesterday} args={{ N: numArg(v, Unit.Integer) }} />;
  // the busiest lift and the longest line need a few rides first: from one or two rides they named a lift at random
  const sample = !!a && a.rides >= DAY_SAMPLE_MIN_RIDES;
  const busiest = a && sample ? liftName(lifts, a.busiestLift) : null;
  const lined = a && sample ? liftName(lifts, a.lineLift) : null;
  const fewTip = !!a && !sample ? <LocText entry={HUB_FMT.todayTipFewRides} args={{ N: numArg(DAY_SAMPLE_MIN_RIDES, Unit.Integer) }} /> : undefined;
  // The busiest lodge by its Lodge seats row (name rules of that fold); a lodge gone or not listed reads no tip.
  const lodgeRow = a && a.lunches > 0 ? lodges.find((r) => sameEntity(r.lodge, a.busiestLodge)) : undefined;
  const danger = dangerShown(l);   // -1 = no word yet, or nothing here can slide: the row reads the dash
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
      {school && (
        // booked at the gate on arrival, while Skiers today counts at the first lift top: the label and tip say so,
        // because in the morning (and on a short day) the lessons outnumber the skiers. The day's end has lessons well under skiers.
        <InfoLine label={t(HUB_LOC.todayLessons)} value={numArg(a ? a.lessons : -1, Unit.Integer)}
          tip={<TipLines lines={[t(HUB_LOC.todayTipLessons), yesterday(y?.lessons), since]} />} />
      )}
      {lunches && (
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
        tip={busiest && a ? <LocText entry={HUB_FMT.todayBusiestTip} args={{ NAME: busiest, N: numArg(a.busiestRides, Unit.Integer) }} /> : fewTip} />
      <InfoLine label={t(HUB_LOC.todayLine)}
        value={<div className={styles.todayName}>{a && a.lineN > 0 ? lined ?? DASH : DASH}</div>}
        tip={lined && a && a.lineN > 0 ? <TipLines lines={[
          <LocText key="l" entry={HUB_FMT.todayLineTip} args={{ N: numArg(a.lineN, Unit.Integer), TIME: clockText(a.lineMinute, twelve) ?? DASH }} />,
          lineLong && t(HUB_LOC.liftWaitLongTip),
        ]} /> : fewTip} />
      {!!l && l.hazardsOn && (
        <InfoLine label={t(HUB_LOC.todayDanger)} tip={t(HUB_LOC.todayTipDanger)}
          value={<div className={cx(dangerTone(danger) === "warn" && styles.warnText)}><DangerText l={l} danger={danger} t={t} /></div>} />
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
  const problems = useValue(problems$);
  const operations = useValue(operations$);   // the snow note names what snowmaking misses
  const school = schoolBuiltOf(useValue(build$));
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
  // which closed season (hubRules.closedSeasonLine): the old runs waiting for the conversion, the open season waiting for snow,
  // one or two months before the open season (the note says the season comes), else the summer
  const seasonNote = summer ? closedSeasonLine(l, waiting) : "summer";
  const autumn = seasonNote === "autumn";
  const snowLever = snowmakingMisses(operations, sign);
  const liftsNowTile = cur.row && !cur.isUnlinked ? liftsTile(cur.row, l) : null;
  const tramRuns = summer && !!liftsNowTile && liftsNowTile.open > 0;   // Only a Shuttle runs in summer (LiftClosedRule.ClosedForLift)
  const liftsNow = todayLifts(lifts, closedIds, nightIds);
  const clock = todayClock(lifts, liftsNow, runningLiftIds(lifts, closedIds), rodeToday(a), !!l && l.seasonOver === true, nightIds);
  const lastRide = clock ? clockText(clock.min, twelve) : null;
  const events = todayEvents(a);
  const report = l ? l.snowReport : null;
  const newSnow = todayNewSnowCm(a, report);   // held back with the ledger
  const reportShown = !!report && report.known;
  const translate = (id: string): string | null => (loc ? loc.translate(id) : null);

  // One value per hubRules.todayLifts kind, the status line's own state (never "1 stopped" under nothing running). When every
  // stopped lift has no power, the Lifts list's own word ("No power: 2", hubRules.todayStoppedNoPower), never a second word for it.
  const noPower = todayStoppedNoPower(lifts, nightIds);
  // "All open" beside a lift that gets no skiers carries the count (hubRules.liftsWithoutRiders, the band's LiftNoRiders)
  const noRiders = liftsNow.kind === "all" ? liftsWithoutRiders(riders && riders.ready ? riders.lifts : null, runningLiftIds(lifts, closedIds)) : 0;
  // some run, some do not: "2 of 7 running · 3 storm hold · 2 no power", each reason named (never "3 closed · no power: 2", which read as nested)
  const reasons = liftReasons(lifts, riders && riders.ready ? riders.lifts : null);
  // the band's faults (the missing power of a lift idle for the night or the season is only a hint there): the empty Events line is
  // calm only while the band and the lifts show nothing wrong
  const bandNow = bandRowsShown(bandRowsOf(problems, sign), liftsIdleNow(lifts, nightIds, summer));
  const emptyWord = noEventsWord(reasons, bandNow.length > 0);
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
    case "stopped": case "closedSome": case "closedStopped": liftsValue = <LiftsRunningText r={reasons} />; break;
    default: liftsValue = DASH;
  }
  // The clock row says what the time is (the rows' own rule, hubRules.todayClock): the posted closing time while a lift runs, "Last ride"
  // once none runs after rides today, "Lifts open" before any ride; a past "Last ride" beside Running at noon read as yesterday's.
  // while a lift runs the row reads "Lifts open until" ("Last ride 19:00" at 11:39 read as past); "Last ride" once none runs, as the boards
  const clockLabel = clock && clock.kind === "open" ? HUB_LOC.todayLiftsOpen : clock && clock.kind === "close" ? HUB_LOC.todayRunsUntil : HUB_LOC.todayLastRide;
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
          <InfoLine label={t(HUB_LOC.todayUnlitClose)} value={!l ? DASH : l.unlitCloseMin < 0 ? t(HUB_LOC.todayNoDaylight) : clockText(l.unlitCloseMin, twelve) ?? DASH}
            tip={<LocText entry={HUB_FMT.todayTipUnlitClose} args={{ TIME: clockText(NIGHT_CLOSE_MIN, twelve) ?? DASH }} />} />
        </>
      )}
      {/* the 24-hour snow is the snow report's (its own part below): this row only while the report is not shown */}
      {!reportShown && !summer && <InfoLine label={t(HUB_LOC.snowReportNew24)}
        value={newSnow < 0 ? DASH : inches
          ? <LocText entry={HUB_FMT.snowDepthIn} args={{ DEPTH: numArg(depthValue(newSnow, true), Unit.Integer) }} />
          : <LocText entry={HUB_FMT.snowDepth} args={{ DEPTH: numArg(newSnow, Unit.Integer) }} />}
        tip={t(HUB_LOC.todayTipNewSnow)} />}
      {summer ? (
        <div className={styles.noteArea}>
          {/* A running tram (the Lifts tile counts it open) is said, never "the lifts are closed" under "1 / 5" */}
          <div className={styles.note2}>{seasonNote === "convert" ? t(HUB_LOC.todayConvert)
            : seasonNote === "snow" ? t(tramRuns ? HUB_LOC.todayWinterTram : HUB_LOC.todayWinterClosed)
            : autumn
            ? (tramRuns
              ? <LocText entry={HUB_FMT.todayAutumnTram} args={{ MONTH: openMonth }} />
              : <LocText entry={HUB_FMT.todayAutumn} args={{ MONTH: openMonth }} />)
            : tramRuns
              ? <LocText entry={HUB_FMT.todaySummerTram} args={{ MONTH: openMonth }} />
              : <LocText entry={HUB_FMT.todaySummer} args={{ MONTH: openMonth }} />}</div>
          {seasonNote === "snow" && snowLever && <div className={styles.note2}>{t(snowLever === "pump" ? HUB_LOC.todayWinterPump : HUB_LOC.opsNoGuns)}</div>}
        </div>
      ) : (
        <>
          {/* after the close on a day with rides the row reads tonight's shift (C# counts from the close then) */}
          {groomTonight(liftsNow, rodeToday(a))
            ? <InfoLine label={t(HUB_LOC.todayGroomingTonight)} value={groomed} tip={t(HUB_LOC.todayTipGroomingTonight)} />
            : <InfoLine label={t(HUB_LOC.todayGroomed)} value={groomed} tip={t(HUB_LOC.todayTipGroomed)} />}
          <DayRows a={a} l={l} lifts={lifts} lodges={seatRows ?? []} school={school} lunches={lunchesShown(seatRows, sign)} twelve={twelve} t={t} />
        </>
      )}
      {/* the snow report of the area (the Welcome Sign card's board and stake), its own part */}
      {reportShown && report && (
        <>
          <PagePart name={t(HUB_LOC.snowReportTitle)} />
          <Divider />
          <InfoLine header label={t(HUB_LOC.snowReportTitle)} />
          <SnowReportBoard report={report} tips />
        </>
      )}
      {/* more events than the first page holds: the Events part is page 2, with its own header (no lone leftover row) */}
      {events.rows.length > SKI_DAY_EVENTS_FIRST_PAGE && <div className={styles.pageBreak} />}
      <PagePart name={t(HUB_LOC.pageTodayEvents)} />
      <Divider />
      <InfoLine header label={t(HUB_LOC.todayEvents)} />
      {/* the events are the ledger's: with no ledger row they read a dash, never "No events today." */}
      {!a && <div className={styles.todayEvent}><div className={styles.todayEventDim}>{DASH}</div></div>}
      {!!a && events.rows.length === 0 && <div className={styles.todayEvent}><div className={styles.todayEventDim}>
        {t(emptyWord === "calm" ? HUB_LOC.todayNoEvents : HUB_LOC.todayNoEventsYet)}</div></div>}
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
