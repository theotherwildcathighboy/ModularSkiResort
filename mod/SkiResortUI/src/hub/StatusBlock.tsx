/*
 * src/hub/StatusBlock.tsx - the status line and the problems band of the shown ski area (on the Overview the reason line in its place).
 * Both have fixed heights (the line 1.6 em; the band always ONE 1.45 em slot row with "+N"), so a value change never moves the layout.
 * Each row is ONE text node (one <LocText> per branch, gate R13); the row text is the tooltip's first line, so the ellipsis is the net.
 * The line never says "Open" while no lift runs, and says "Limited" in the warning color while a lift is out for a fault or the weather
 * (hubRules.liftsLimited). This leaf reads the live row, so HubPanel subscribes none.
 * Panel file (gate R11): subscribes resorts$, selectedResort$, resortLive$, problems$, city$, view$, lifts$, liftRiders$, convert$ (the
 * closed-season line names the old runs waiting for the conversion, hubRules.closedSeasonLine).
 * Engine notes: EngineNotes/StatusBlock.tsx.md
 */
import { useEffect, useLayoutEffect, useState } from "react";
import type { RefObject } from "react";
import { useValue } from "cs2/api";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import { POWER_CAUSE, PROBLEM, REACH_CAUSE, SEASON_HINT, SNOW_NOW, buildings$, city$, convert$, entityId, hubTriggers, isNullEntity, liftRiders$, lifts$, lodgeParking$, problems$, resortLive$, resorts$, runs$, sameEntity, selectedResort$ } from "../bindings";
import type { BuildItemId, CityStats, ProblemRow, ResortLive, ResortRow } from "../bindings";
import { ownWord } from "./BuildingsView";
import { useT } from "../l10n";
import type { LocEntry, Translate } from "../l10n";
import {
  BAND_SLOTS, LIFTS_OPEN_MIN, areaLifts, bandRowsListed, liftReasons, liftsIdleNow, liftsLimited, nightLiftIds, closedSeasonLine, convertWaiting, bandRowsOf, bandSlots, closedRuns, factorRowsOf, foldBandRows, gainShown, liftNameList, liveOf, nextLooseTrail, noLiftRuns,
  problemClick, problemIcon, problemVariant, RULE_DIST_M, SLOPESIDE_M, seasonOpenMonth, seasonOverNight, seasonOwnOver, statusCondition, statusHint, statusSnowShown, statusVariant,
  statusWord, todayAvailable, todaySummer, trailListOrder, trailsNightClosed, trailsOpenNow, trailsBySnow, trailsOf,
} from "./hubRules";
import type { BandRow, ProblemClick, ProblemVariant, TodayLifts } from "./hubRules";
import { historyBack$, historyToday$, openTrail, problemsOpen$, view$ } from "./hubState";
import { Mountain } from "./Mountain";
import { mountainOn, mountainStorm } from "./mountainRules";
import { OverviewReason } from "./OverviewReason";
import { HUB_FMT, HUB_LOC, LODGE_BUILDING, SEASON_HINT_TEXT, SEASON_TIP_TEXT, STATUS_WORD, factorEntry, monthName } from "./hubText";
import { Glyph, LocText, NotifIcon, Tip, TipLines, cx, depthValue, numArg, useTwelveHour, useUnits } from "./parts";
import { clockText } from "./trailMapRules";
import { IconText } from "./iconText";
import { currentResort, liftsOf, resortEntries, runsOf } from "./resortData";
import styles from "./hub.module.scss";

export function StatusSentence({ row, live, lifts, limited, waiting, t }: {
  row: ResortRow | null; live: ResortLive | null; lifts: TodayLifts; limited: boolean; waiting: boolean; t: Translate;
}): JSX.Element {
  const twelve = useTwelveHour();   // a hook: called on every render (React #300)
  const v = statusVariant(row, live);
  if (v === "unlinked") return <>{t(HUB_LOC.statusUnlinked)}</>;
  if (v === "noRuns") return <>{t(HUB_LOC.statusNoRuns)}</>;
  if (v === "settling") return <>{t(HUB_LOC.statusSettling)}</>;
  if (v === "unknown" || !row || !live) return <>{"–"}</>;
  // Closed for the night (the area's lift hours, whatever the lifts say) before the closed-season lines: ResortLive.summer is set
  // whenever no trail counts open, so a winter night read plain "Closed" (r229). trailsNightClosed is never true out of the season.
  if (trailsNightClosed(live, lifts)) return <LocText entry={HUB_FMT.statusLineNight} args={{ TIME: clockText(LIFTS_OPEN_MIN, twelve) ?? "–" }} />;
  // Never "Closed" with "Closed for the summer" beside it: the summer says itself here, the hint slot stays empty (statusHint)
  // with the season's first month known it says when skiing returns (hubRules.seasonOpenMonth, the Today card's month)
  if (todaySummer(live) || seasonOverNight(live, lifts)) {
    const month = seasonOpenMonth(live);
    // which closed season (hubRules.closedSeasonLine): the old runs waiting for the conversion (February at -15 C
    // read "Closed for the summer"), the open season with no open trail (it waits for snow, never the summer word), one or two months before the open season (October
    // at -8 C read "Closed for the summer"), else the summer
    const kind = closedSeasonLine(live, waiting);
    if (kind === "convert") return <>{t(HUB_LOC.statusLineConvert)}</>;
    if (kind === "snow") return live.topTempKnown
      ? <LocText entry={HUB_FMT.statusLineSnowTemp} args={{ TEMP: numArg(live.topTempC, Unit.Temperature, false, false) }} />
      : <>{t(HUB_LOC.statusLineSnow)}</>;
    if (month >= 0 && kind === "autumn") return <LocText entry={HUB_FMT.statusLineOffSeason} args={{ MONTH: monthName(month, t) }} />;
    return month >= 0 ? <LocText entry={HUB_FMT.statusLineSummer} args={{ MONTH: monthName(month, t) }} />
      : <>{t(SEASON_HINT_TEXT[SEASON_HINT.ClosedForSummer] ?? STATUS_WORD.closed)}</>;
  }
  // The Today card's lift state, one answer for both. No lift runs: never "Open". Closed for the night says when the first chair
  // goes; no lift running for any other reason reads Closed (a stopped lift stays a problem in the band).
  if (lifts.kind === "night") return <LocText entry={HUB_FMT.statusLineNight} args={{ TIME: clockText(LIFTS_OPEN_MIN, twelve) ?? "–" }} />;
  if (lifts.kind === "closed") return <>{t(STATUS_WORD.closed)}</>;
  // a lift out for a fault or the weather while others run: "Limited", never the calm "Open" (the Today card names each reason)
  const STATE = limited ? t(HUB_LOC.statusLimited) : t(STATUS_WORD[statusWord(live.status)]);
  const now = trailsBySnow(live);
  const OPEN = numArg(now.open, Unit.Integer);
  const TOTAL = numArg(trailsOf(row), Unit.Integer);
  const PARTLY = numArg(now.partly, Unit.Integer);
  switch (v) {
    case "partly": return <LocText entry={HUB_FMT.statusLinePartly} args={{ STATE, PARTLY, TOTAL }} />;
    case "partlyEst": return <LocText entry={HUB_FMT.statusLinePartlyEst} args={{ STATE, PARTLY, TOTAL }} />;
    case "partlyOne": return <LocText entry={HUB_FMT.statusLinePartlyOne} args={{ STATE, PARTLY }} />;
    case "partlyOneEst": return <LocText entry={HUB_FMT.statusLinePartlyOneEst} args={{ STATE, PARTLY }} />;
    case "one": return <LocText entry={HUB_FMT.statusLineOne} args={{ STATE, OPEN }} />;
    case "oneEst": return <LocText entry={HUB_FMT.statusLineOneEst} args={{ STATE, OPEN }} />;
    case "lineEst": return <LocText entry={HUB_FMT.statusLineEst} args={{ STATE, OPEN, TOTAL }} />;
    default: return <LocText entry={HUB_FMT.statusLine} args={{ STATE, OPEN, TOTAL }} />;
  }
}

export function StatusMark({ row, live, liftsOff }: { row: ResortRow | null; live: ResortLive | null; liftsOff: boolean }): JSX.Element {
  if (row && row.kind === 1) return <Glyph src="Media/Glyphs/Warning.svg" className={cx(styles.statusMark, styles.glyphWarnTone)} />;
  const s = !live ? -1 : liftsOff && live.status > 0 ? 1 : live.status;   // No lift runs (night or closed): the closed mark
  const shape = s === 3 ? styles.openFull : s === 2 ? styles.openPartly : s >= 0 ? styles.openClosed : null;
  return (
    <div className={styles.statusMark}>
      {shape && <div className={cx(styles.openMark, shape, live && live.snowEstimated && styles.openEstimated)} />}
    </div>
  );
}

function statusTip(row: ResortRow | null, live: ResortLive | null, city: CityStats, t: Translate, inches: boolean): JSX.Element | undefined {
  if (!row || row.kind === 1 || !live || live.runsOpen < 0 || trailsOf(row) <= 0) return undefined;
  // The summer's tip names the month the season opens in; without that month it reads as any warm spell does.
  const opens = seasonOpenMonth(live), MONTH = monthName(opens, t), summerTip = live.seasonHint === SEASON_HINT.ClosedForSummer;
  const plainTip = SEASON_TIP_TEXT[summerTip ? SEASON_HINT.TooWarm : live.seasonHint];
  const seasonTip = opens >= 0 && seasonOwnOver(live) ? <LocText key="s" entry={HUB_FMT.seasonOwnOver} args={{ MONTH }} />
    : opens >= 0 && summerTip ? <LocText key="s" entry={HUB_FMT.seasonSummerTip} args={{ MONTH }} /> : plainTip ? t(plainTip) : null;
  // The hint word one layer down when the slot shows the snow. The snow pair here when the slot shows a word instead
  const hint = statusHint(row, live);
  const seasonWord = statusCondition(row, live) !== "warn" && hint !== "season" && !todaySummer(live) && seasonTip ? SEASON_HINT_TEXT[live.seasonHint] ?? null : null;
  const open = trailsOpenNow(row, live), now = trailsBySnow(live);   // open = the Trails tile's number
  const snowHere = statusSnowShown(row, live);   // the pair always shows; its two numbers named here
  return (
    <TipLines
      lines={[
        <LocText key="c" entry={HUB_FMT.statusTipCounts} args={{
          OPEN: numArg(open, Unit.Integer), PARTLY: numArg(now.partly, Unit.Integer),
          CLOSED: numArg(closedRuns(row, live) + now.open - open, Unit.Integer),
        }} />,
        <IconText key="r" entry={HUB_LOC.statusTipRule} />,
        // Measured snow is the default and gets no line. Only the exceptions say how the snow is read.
        !city.snowGating ? t(HUB_LOC.statusTipGating) : live.snowEstimated && t(HUB_LOC.statusTipEstimated),
        seasonWord && t(seasonWord),
        seasonTip,
        // The reading the season tip is about, right under it.
        live.topTempKnown && <LocText key="t" entry={HUB_FMT.statusTipTemp} args={{ TEMP: numArg(live.topTempC, Unit.Temperature, false, false) }} />,
        snowHere && live.snowDepthCm >= 0 && { label: t(HUB_LOC.mountainSnowDepth), value: inches
          ? <LocText entry={HUB_FMT.snowDepthIn} args={{ DEPTH: numArg(depthValue(live.snowDepthCm, true), Unit.Integer) }} />
          : <LocText entry={HUB_FMT.snowDepth} args={{ DEPTH: numArg(live.snowDepthCm, Unit.Integer) }} /> },
        snowHere && live.snowPct >= 0 && { label: t(HUB_LOC.mountainSnowCover), value: numArg(live.snowPct, Unit.Percentage) },
        // The powder now (0-100, -1 unknown, 0 none: no line)
        live.skiDaysPowderPct > 0 && <LocText key="p" entry={HUB_FMT.statusTipPowder} args={{ PCT: numArg(live.skiDaysPowderPct, Unit.Percentage) }} />,
        city.snowVisualsOff && t(HUB_LOC.statusTipVisuals),
      ]}
    />
  );
}

/** One band row as ONE text node (one <LocText> per branch: gate R13). */
export function ProblemText({ p, t }: { p: ProblemRow; t: Translate }): JSX.Element {
  const NAME = p.name || "–";
  const N = numArg(p.count, Unit.Integer);
  const PCT = numArg(p.pct, Unit.Percentage);
  const REASON = t(factorEntry(p.factor));
  switch (problemVariant(p)) {
    case "unlinked": return <>{t(HUB_LOC.problemUnlinked)}</>;
    case "noLodge": return <>{t(HUB_LOC.problemNoLodge)}</>;
    case "lodgesAllOff": return <>{t(HUB_LOC.problemLodgesAllOff)}</>;
    case "lodgesSomeOff": return <LocText entry={HUB_FMT.problemLodgesSomeOff} args={{ N }} />;
    // The other factors live in the tooltip (problemTip lists every one). A "+N" here read like the band's own "+N" beside it
    // ("... Not Enough Employees +3" next to "+3" would read twice).
    // No factor below 1 to name (the loss can come from the folded lodge staffing, SkiResortAttractivenessSystem.FoldLodgeEfficiency):
    // the bare line, never "Efficiency 82 %:" with nothing after the colon.
    case "efficiency": case "efficiencyMore": return p.factor
      ? <LocText entry={HUB_FMT.problemEfficiency} args={{ PCT, REASON }} />
      : <LocText entry={HUB_FMT.problemEfficiencyBare} args={{ PCT }} />;
    // Same rule as the efficiency row: no factor from C# (a closed lodge's lack of goods, off season) means the bare line, never
    // "Welcome Sign stopped:" with nothing after the colon.
    case "notRunning": case "notRunningMore": return p.factor
      ? <LocText entry={HUB_FMT.problemNotRunning} args={{ REASON }} />
      : <LocText entry={HUB_FMT.problemNotRunningBare} args={{}} />;
    case "liftNoPower": return <LocText entry={HUB_FMT.problemLiftNoPower} args={{ NAME }} />;
    case "liftSectionMissing": return <LocText entry={HUB_FMT.problemLiftSectionMissing} args={{ NAME }} />;
    case "liftUnfinished": return <LocText entry={HUB_FMT.problemLiftUnfinished} args={{ NAME }} />;
    case "noLift": return <>{t(HUB_LOC.problemNoLift)}</>;   // no {PCT} on the line (the tooltip says it)
    case "noRuns": return <>{t(HUB_LOC.problemNoRuns)}</>;
    case "stationsPair": return <LocText entry={HUB_FMT.problemStationsPair} args={{ NAME }} />;
    case "stationsBaseOnly": return <LocText entry={HUB_FMT.problemStationsBaseOnly} args={{ NAME }} />;
    case "stationsTopOnly": return <LocText entry={HUB_FMT.problemStationsTopOnly} args={{ NAME }} />;
    case "liftChairsStopped": return <LocText entry={HUB_FMT.problemLiftChairsStopped} args={{ NAME }} />;
    case "liftNoRidersWay": return <LocText entry={HUB_FMT.problemLiftNoRidersWay} args={{ NAME }} />;
    case "liftNoRidersUnfed": return <LocText entry={HUB_FMT.problemLiftNoRidersUnfed} args={{ NAME }} />;
    case "liftLongLine": return <LocText entry={HUB_FMT.problemLiftLongLine} args={{ NAME, N: numArg(p.detail, Unit.Integer) }} />;   // detail = the people in line
    case "liftRuin": return <LocText entry={HUB_FMT.problemLiftRuin} args={{ NAME }} />;
    case "liftOut": return <LocText entry={HUB_FMT.problemLiftOut} args={{ NAME }} />;
    case "skiingOffForNow": return <>{t(HUB_LOC.problemSkiingOffForNow)}</>;
    case "skiingOff": return <>{t(HUB_LOC.problemSkiingOff)}</>;
    case "trailsOffForNow": return <>{t(HUB_LOC.problemTrailsOffForNow)}</>;
    case "trailsOff": return <>{t(HUB_LOC.problemTrailsOff)}</>;
    case "runsUnserved": return <LocText entry={HUB_FMT.problemRunsUnserved} args={{ N }} />;
    case "runsUnrateable": return <LocText entry={HUB_FMT.problemRunsUnrateable} args={{ N }} />;
    case "runsRating": return <LocText entry={HUB_FMT.problemRunsRating} args={{ N }} />;
    case "freeLodges": return <LocText entry={HUB_FMT.problemFreeLodges} args={{ N }} />;
    case "runsFlat": return <LocText entry={HUB_FMT.problemRunsFlat} args={{ N }} />;
    case "hazardClosed": return <LocText entry={HUB_FMT.problemHazardClosed} args={{ N }} />;
    case "hazardDebris": return <LocText entry={HUB_FMT.problemHazardDebris} args={{ N }} />;
    case "signNoRoad": return <>{t(HUB_LOC.problemSignNoRoad)}</>;
    case "lodgeNoRoad": return <NoRoadProblemText p={p} t={t} />;
    case "skiDaysOutOfTime": return <>{t(HUB_LOC.problemSkiDaysOutOfTime)}</>;
    case "skiDaysCannotReach": return <>{t(HUB_LOC.problemSkiDaysCannotReach)}</>;
    case "skiDaysNoGuestsNear": return <LocText entry={HUB_FMT.problemSkiDaysNoGuestsNear} args={{ KM: numArg(p.detail * 100, Unit.Length) }} />;
    case "noParkingNearLodge": return <ParkingProblemText p={p} t={t} />;
    case "lodgeNotSlopeside": return <>{t(HUB_LOC.problemLodgeNotSlopeside)}</>;
    case "depotNoRoad": return <>{t(HUB_LOC.problemDepotNoRoad)}</>;
    case "busLodgeNoRoad": return <>{t(HUB_LOC.problemBusLodgeNoRoad)}</>;
    case "busNoWay": return <>{t(HUB_LOC.problemBusNoWay)}</>;
    case "busTooLong": return <>{t(HUB_LOC.problemBusTooLong)}</>;
    case "busTraffic": return <>{t(HUB_LOC.problemBusTraffic)}</>;
    case "busTrafficStuck": return <>{t(HUB_LOC.problemBusTrafficStuck)}</>;
    case "busTrafficAllStuck": return <>{t(HUB_LOC.problemBusTrafficAllStuck)}</>;
    // Codes 23-25
    case "mixedLiftTypes": return <LocText entry={HUB_FMT.problemMixedLiftTypes} args={{ NAME }} />;
    case "liftBend": return <LocText entry={HUB_FMT.problemLiftBend} args={{ NAME, DEG: numArg(p.detail / 10, Unit.Angle), N }} />;
    case "liftTrainLimit": return <LocText entry={HUB_FMT.problemLiftTrainLimit} args={{ NAME, N }} />;
    case "liftLowSpan": return <LowSpanText p={p} t={t} NAME={NAME} />;
    case "trailLooseEnd": return p.count === 1 ? <>{t(HUB_LOC.problemTrailLooseEndOne)}</> : <LocText entry={HUB_FMT.problemTrailLooseEnd} args={{ N }} />;
    case "summitLodgeNotLiftServed": return <LocText entry={HUB_FMT.problemSummitLodgeNotLiftServed} args={{ N }} />;
    case "schoolNoGreenRun": return <>{t(p.detail === 1 ? HUB_LOC.problemSchoolNoOpenRun : HUB_LOC.problemSchoolNoGreenRun)}</>;
    case "schoolsNotLinked": return <LocText entry={HUB_FMT.problemSchoolsNotLinked} args={{ N }} />;
    default: return <>{"–"}</>;
  }
}

/** The LiftLowSpan row: "Lift 1: chairs pass 1.2 m above the ground". detail is the height in tenths (0 = the carriers touch the
 *  ground). pct 1 = cabins, 2 = a T-bar's bars. The tip names the span (LowSpanTip). */
function LowSpanText({ p, t, NAME }: { p: ProblemRow; t: Translate; NAME: string }): JSX.Element {
  const CARRIERS = t(p.pct === 1 ? HUB_LOC.carriersCabins : p.pct === 2 ? HUB_LOC.carriersBars : HUB_LOC.carriersChairs);
  return p.detail > 0
    ? <LocText entry={HUB_FMT.problemLiftLowSpan} args={{ NAME, CARRIERS, M: numArg(p.detail / 10, Unit.Height) }} />
    : <LocText entry={HUB_FMT.problemLiftLowSpanGround} args={{ NAME, CARRIERS }} />;
}

/** The LiftLowSpan tip: the span (count / more = its tower numbers, 0 = a station), then the planner's floor. */
function LowSpanTip({ p, t }: { p: ProblemRow; t: Translate }): JSX.Element {
  const WHERE = p.count > 0 && p.more > 0
    ? <LocText entry={HUB_FMT.lowSpanTowers} args={{ A: numArg(p.count, Unit.Integer), B: numArg(p.more, Unit.Integer) }} />
    : p.count > 0 || p.more > 0
      ? <LocText entry={HUB_FMT.lowSpanStation} args={{ N: numArg(Math.max(p.count, p.more), Unit.Integer) }} />
      : t(HUB_LOC.lowSpanStations);
  if (p.pct === 2) return <LocText entry={HUB_FMT.problemTipLiftLowSpanTBar} args={{ WHERE }} />;
  /* the planner floors (C# LiftTowerPlanConstants): 3 m chairs and cabins, 5 m tram cabins */
  return <LocText entry={HUB_FMT.problemTipLiftLowSpan} args={{ WHERE, CHAIR: numArg(3, Unit.Height), TRAM: numArg(5, Unit.Height) }} />;
}

/** The parking row names its lodge (C#'s subject, found in the lodgeParking rows). It reads "No parking: Chalet 2", and "and {N} more"
 *  for the other lodges without parking. Until the rows arrive, the row shows the plain text. */
function ParkingProblemText({ p, t }: { p: ProblemRow; t: Translate }): JSX.Element {
  const rows = useValue(lodgeParking$);
  const r = rows.find((x) => sameEntity(x.lodge, p.subject));
  if (!r) return <>{t(HUB_LOC.problemNoParkingNearLodge)}</>;
  const building = LODGE_BUILDING[r.item as BuildItemId];
  // GuestsView's lodge name, inline so gate R19 sees every {NAME} branch
  const NAME = r.name !== "" ? r.name
    : !building ? "–"
      : r.number > 0 ? <LocText entry={HUB_FMT.lodgeBuildingNumbered} args={{ NAME: t(building), N: numArg(r.number, Unit.Integer) }} />
        : t(building);
  return p.count > 1
    ? <LocText entry={HUB_FMT.problemNoParkingAtMore} args={{ NAME, N: numArg(p.count - 1, Unit.Integer) }} />
    : <LocText entry={HUB_FMT.problemNoParkingAt} args={{ NAME }} />;
}

/** The road row names its building the same way, a ski school too (C#'s subject, found in the buildings rows): "Not connected: Chalet 2". */
function NoRoadProblemText({ p, t }: { p: ProblemRow; t: Translate }): JSX.Element {
  const rows = useValue(buildings$);
  const r = (rows ?? []).find((x) => x && sameEntity(x.building, p.subject));
  if (!r) return <>{t(HUB_LOC.problemLodgeNoRoad)}</>;
  const NAME = r.name !== "" ? r.name : ownWord(r, t);
  return p.count > 1
    ? <LocText entry={HUB_FMT.problemLodgeNoRoadAtMore} args={{ NAME, N: numArg(p.count - 1, Unit.Integer) }} />
    : p.detail > 0
      ? <LocText entry={HUB_FMT.problemLodgeTrackShort} args={{ NAME }} />
      : <LocText entry={HUB_FMT.problemLodgeNoRoadAt} args={{ NAME }} />;
}

/** The road row's tooltip. A lodge whose cat track stops short (detail = the meters it lacks) first reads how much it lacks to a road lodge or
 *  Ski Bus Stop (subjectTop). Else a linked cat track lacks that much to the lodge (subjectTop = subject) or to the lodge's own track (Null). */
function NoRoadTip({ p, t }: { p: ProblemRow; t: Translate }): JSX.Element {
  const rows = useValue(buildings$);
  const rule = t(HUB_LOC.problemTipLodgeNoRoad);
  if (p.detail <= 0) return <>{rule}</>;
  const dist = { GAP: numArg(p.detail, Unit.Length) };
  const host = (rows ?? []).find((x) => x && sameEntity(x.building, p.subjectTop));
  const gap = host && !sameEntity(p.subjectTop, p.subject)
    ? <LocText key="g" entry={HUB_FMT.problemTipLodgeTrackShortHost} args={{ ...dist, HOST: host.name !== "" ? host.name : ownWord(host, t) }} />
    : <LocText key="g" entry={HUB_FMT.problemTipLodgeTrackShort} args={dist} />;
  return <TipLines lines={[gap, rule]} />;
}

/** A folded band row's ONE text node ("3 lifts unfinished: Lift 3, 4, 5"). A plain row is ProblemText. */
export function BandText({ b, t }: { b: BandRow; t: Translate }): JSX.Element {
  if (b.group.length < 2) return <ProblemText p={b.row} t={t} />;
  const N = numArg(b.group.length, Unit.Integer);
  const NAMES = liftNameList(b.group.map((p) => p.name));
  switch (b.row.code) {
    case PROBLEM.LiftUnfinished: return <LocText entry={HUB_FMT.problemGroupLiftUnfinished} args={{ N, NAMES }} />;
    case PROBLEM.LiftNoPower: return <LocText entry={HUB_FMT.problemGroupLiftNoPower} args={{ N, NAMES }} />;
    default: return <LocText entry={HUB_FMT.problemGroupLiftSectionMissing} args={{ N, NAMES }} />;
  }
}

/** A folded row opens the Lifts view (only lift codes fold here). A plain row clicks as before. */
export function bandClick(b: BandRow): ProblemClick {
  return b.group.length >= 2 ? "liftsView" : problemClick(b.row);
}

/** The trail the loose-end row went to last (its entityId): the next click goes on from there. */
let looseAt = "";

function toLooseTrail(p: ProblemRow): void {
  const next = nextLooseTrail(trailListOrder(runsOf(runs$.value, selectedResort$.value)), looseAt);
  const entity = next ? next.entity : p.subject;
  if (isNullEntity(entity)) return;
  looseAt = entityId(entity);
  openTrail(entity);
}

export function runClick(click: ProblemClick, p: ProblemRow): void {
  if (click === "sign") hubTriggers.focusBuilding(p.subject);
  else if (click === "lift") hubTriggers.focusLift(p.subject, p.subjectTop);
  else if (click === "liftsView") view$.update("lifts");
  else if (click === "runsView") view$.update("runs");
  else if (click === "looseTrail") toLooseTrail(p);
}

/** The single band rows whose row says it all: problemTip has no body for them, so a tooltip would only repeat the title. */
const TITLE_ONLY_TIP: ReadonlySet<ProblemVariant> = new Set<ProblemVariant>(["unlinked", "noRuns", "runsFlat"]);

/** The tooltip of a band row. A folded row lists its lifts, one line each. A TITLE_ONLY_TIP row has none (null: Tip draws no
 *  balloon). */
export function bandTip(b: BandRow, factors: readonly ProblemRow[], live: ResortLive | null, t: Translate): JSX.Element | null {
  if (b.group.length < 2) {
    const v = problemVariant(b.row);
    return v !== null && TITLE_ONLY_TIP.has(v) ? null : problemTip(b.row, factors, live, t);
  }
  // Folded no-power rows carry the area's "all powered" attraction (C# SkiResortStatsSystem: the same number on every row)
  const all = b.row.code === PROBLEM.LiftNoPower && gainShown(b.row.ifFixed, live ? live.attraction : null)
    ? <LocText key="g" entry={HUB_FMT.problemGainLiftsPower} args={{ A: numArg(b.row.ifFixed, Unit.Integer) }} /> : null;
  return (
    <TipLines
      lines={[
        <BandText key="h" b={b} t={t} />,
        ...b.group.map((p, i) => <ProblemText key={i} p={p} t={t} />),
        all,
      ]}
    />
  );
}

/** The cannot-reach tip names the dominant failure cause, the row's `detail` (C# SkiDayRules.ReachCause). 0 or unknown: the plain tip. */
function reachTip(cause: number): LocEntry {
  switch (cause) {
    case REACH_CAUSE.NoRoute: return HUB_LOC.problemTipSkiDaysCannotReachNoRoute;
    case REACH_CAUSE.Stuck: return HUB_LOC.problemTipSkiDaysCannotReachStuck;
    case REACH_CAUSE.NeverLeft: return HUB_LOC.problemTipSkiDaysCannotReachNeverLeft;
    case REACH_CAUSE.OutOfTime: return HUB_LOC.problemTipSkiDaysCannotReachOutOfTime;
    default: return HUB_LOC.problemTipSkiDaysCannotReach;
  }
}

/** The second line of the no-power tip: what the base station lacks, the row's `detail` (C# LiftPowerCause). 0 or unknown: no line. */
function powerCause(cause: number): LocEntry | null {
  switch (cause) {
    case POWER_CAUSE.RoadDead: return HUB_LOC.problemTipLiftNoPowerRoad;
    case POWER_CAUSE.WireDead: return HUB_LOC.problemTipLiftNoPowerWire;
    case POWER_CAUSE.NoSupply: return HUB_LOC.problemTipLiftNoPowerNone;
    case POWER_CAUSE.LowerLift: return HUB_LOC.problemTipLiftNoPowerLower;
    default: return null;
  }
}

function problemTip(p: ProblemRow, factors: readonly ProblemRow[], live: ResortLive | null, t: Translate): JSX.Element {
  const PCT = numArg(p.pct, Unit.Percentage);
  // the lift reach (along the line) and its top margin (a height), in the player's units (hubRules RULE_DIST_M)
  const LIFT_SERVE = numArg(RULE_DIST_M.liftServe, Unit.Length), LIFT_RISE = numArg(RULE_DIST_M.liftTopMargin, Unit.Height);
  const v = problemVariant(p);
  let body: string | JSX.Element | null = null;
  switch (v) {
    case "noLodge": body = <LocText entry={HUB_FMT.problemTipNoLodge} args={{ DIST: numArg(SLOPESIDE_M, Unit.Length) }} />; break;
    case "lodgesAllOff": body = t(HUB_LOC.problemTipLodgesAllOff); break;
    case "lodgesSomeOff": body = t(HUB_LOC.problemTipLodgesSomeOff); break;
    case "efficiency": case "efficiencyMore": case "notRunning": case "notRunningMore": body = t(HUB_LOC.problemTipEfficiency); break;
    case "liftNoPower": {
      const cause = powerCause(p.detail);
      body = <TipLines lines={[t(HUB_LOC.problemTipLiftNoPower), cause !== null ? t(cause) : null]} />;
      break;
    }
    case "liftSectionMissing": body = t(HUB_LOC.problemTipLiftSectionMissing); break;
    case "liftUnfinished": body = t(HUB_LOC.problemTipLiftUnfinished); break;
    case "noLift": body = <LocText entry={HUB_FMT.problemTipNoLift} args={{ PCT, DIST: LIFT_SERVE, RISE: LIFT_RISE }} />; break;
    case "stationsPair": case "stationsBaseOnly": case "stationsTopOnly": body = t(HUB_LOC.problemTipStations); break;
    case "liftChairsStopped": body = t(HUB_LOC.problemTipLiftChairsStopped); break;
    case "liftNoRidersWay": case "liftNoRidersUnfed": body = t(HUB_LOC.problemTipLiftNoRiders); break;
    case "liftLongLine": body = <TipLines lines={[t(HUB_LOC.problemTipLiftLongLine), t(HUB_LOC.problemTipLiftLongLineLever)]} />; break;
    case "liftRuin": body = t(HUB_LOC.problemTipLiftRuin); break;
    case "liftOut": body = t(HUB_LOC.problemTipLiftOut); break;
    case "skiingOffForNow": case "skiingOff": body = t(HUB_LOC.problemTipSkiingOff); break;
    case "trailsOffForNow": case "trailsOff": body = t(HUB_LOC.problemTipTrailsOff); break;
    case "runsUnserved": body = <LocText entry={HUB_FMT.problemTipRunsUnserved} args={{ PCT, DIST: LIFT_SERVE, RISE: LIFT_RISE }} />; break;
    case "runsUnrateable": body = t(HUB_LOC.problemTipRunsUnrateable); break;
    case "runsRating": body = t(HUB_LOC.problemTipRunsRating); break;
    case "freeLodges": body = t(HUB_LOC.problemTipFreeLodges); break;
    case "hazardClosed": body = t(HUB_LOC.problemTipHazardClosed); break;
    case "hazardDebris": body = t(HUB_LOC.problemTipHazardDebris); break;
    case "skiDaysOutOfTime": body = t(HUB_LOC.problemTipSkiDaysOutOfTime); break;
    case "skiDaysCannotReach": body = t(reachTip(p.detail)); break;
    case "skiDaysNoGuestsNear": body = t(HUB_LOC.problemTipSkiDaysNoGuestsNear); break;
    case "noParkingNearLodge":
      body = <LocText entry={HUB_FMT.problemTipNoParkingNearLodge} args={{ PARK: numArg(RULE_DIST_M.parking, Unit.Length), WALK: numArg(RULE_DIST_M.walk, Unit.Length) }} />;
      break;
    case "lodgeNotSlopeside": body = <LocText entry={HUB_FMT.problemTipLodgeNotSlopeside} args={{ DIST: numArg(SLOPESIDE_M, Unit.Length) }} />; break;
    case "depotNoRoad": body = t(HUB_LOC.problemTipDepotNoRoad); break;
    case "busLodgeNoRoad": body = t(HUB_LOC.problemTipBusLodgeNoRoad); break;
    case "busNoWay": body = t(HUB_LOC.problemTipBusNoWay); break;
    case "busTooLong": body = t(HUB_LOC.problemTipBusTooLong); break;
    case "busTraffic": case "busTrafficStuck": case "busTrafficAllStuck": body = t(HUB_LOC.problemTipBusTraffic); break;
    case "signNoRoad": body = t(HUB_LOC.problemTipSignNoRoad); break;
    case "lodgeNoRoad": body = <NoRoadTip p={p} t={t} />; break;
    case "mixedLiftTypes": body = t(HUB_LOC.problemTipMixedLiftTypes); break;
    case "liftBend": body = t(HUB_LOC.problemTipLiftBend); break;
    case "liftTrainLimit": body = t(HUB_LOC.problemTipLiftTrainLimit); break;
    case "liftLowSpan": body = <LowSpanTip p={p} t={t} />; break;
    case "trailLooseEnd": body = t(HUB_LOC.trailJoinEndWhy); break;
    case "summitLodgeNotLiftServed":
      body = <LocText entry={HUB_FMT.problemTipSummitLodgeNotLiftServed}
        args={{ LIFT: numArg(RULE_DIST_M.summitLift, Unit.Length), TRAIL: numArg(RULE_DIST_M.summitTrail, Unit.Length) }} />;
      break;
    case "schoolNoGreenRun": body = <IconText entry={HUB_LOC.problemTipSchoolNoGreenRun} />; break;
    case "schoolsNotLinked": body = t(HUB_LOC.problemTipSchoolsNotLinked); break;
    default: body = null;
  }
  const isEff = p.code === PROBLEM.Efficiency;
  const gain = gainShown(p.ifFixed, live ? live.attraction : null)
    ? (isEff ? <LocText key="g" entry={HUB_FMT.problemGainEfficiency} args={{ FULL: numArg(p.ifFixed, Unit.Integer) }} />
      : p.code === PROBLEM.NoLodge ? <LocText key="g" entry={HUB_FMT.problemGainLodge} args={{ A: numArg(p.ifFixed, Unit.Integer) }} />
        : p.code === PROBLEM.LodgesAllOff ? <LocText key="g" entry={HUB_FMT.problemGainLodgesOn} args={{ A: numArg(p.ifFixed, Unit.Integer) }} />
          : p.code === PROBLEM.SummitLodgeNotLiftServed ? <LocText key="g" entry={HUB_FMT.problemGainSummitServed} args={{ A: numArg(p.ifFixed, Unit.Integer) }} />
            : p.code === PROBLEM.LiftNoPower ? <LocText key="g" entry={HUB_FMT.problemGainLiftPower} args={{ A: numArg(p.ifFixed, Unit.Integer) }} />
              : null)
    : null;
  return (
    <TipLines
      lines={[
        <ProblemText key="h" p={p} t={t} />,
        body,
        ...(isEff ? factors.map((f) => ({ label: t(factorEntry(f.factor)), value: numArg(f.pct, Unit.Percentage, true, false) })) : []),
        // The staff numbers next to the game's reasons (ResortLive jobs / jobsFilled, -1 = unknown)
        isEff && live && live.jobs >= 0 && <LocText key="s" entry={HUB_FMT.staffLine} args={{ FILLED: numArg(live.jobsFilled, Unit.Integer), JOBS: numArg(live.jobs, Unit.Integer) }} />,
        gain,
      ]}
    />
  );
}

export function ProblemIconEl({ p, className = styles.problemIcon }: { p: ProblemRow | null; className?: string }): JSX.Element {
  const icon = problemIcon(p);
  if (icon.kind === "img") return <NotifIcon src={icon.src} className={className} />;
  const tone = icon.tone === "warn" ? styles.glyphWarnTone : icon.tone === "info" ? styles.glyphDimTone : styles.glyphDimmerTone;
  return <Glyph src={icon.src} className={cx(className, tone)} />;
}

/** A band slot: always a `.problemSlotRow` (1.45 em). The last slot carries the "+N" cell. */
function ProblemSlot({ b, slot, more, factors, live, t, noneLine, popOpen }: {
  b: BandRow | null; slot: number; more: number; factors: readonly ProblemRow[];
  live: ResortLive | null; t: Translate; noneLine: boolean; popOpen: boolean;
}): JSX.Element {
  // "+N" is a button that opens the popover under the band (no hover list: the click shows the same rows)
  const moreCell = slot !== BAND_SLOTS - 1 ? null : more > 0 ? (
    <div className={styles.problemMore}>
      <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.problemMoreButton, popOpen && styles.problemMoreOn) }}
        onSelect={() => problemsOpen$.update(!problemsOpen$.value)}>
        {more === 1 ? <LocText entry={HUB_FMT.problemMoreOne} args={{}} /> : <LocText entry={HUB_FMT.problemMore} args={{ N: numArg(more, Unit.Integer) }} />}
      </Button>
    </div>
  ) : <div className={styles.problemMore} />;
  const p = b ? b.row : null;
  if (!b || !p) {
    // An empty slot, or the None line in slot 1 (inert, dimmer check mark).
    return (
      <div className={styles.problemSlotRow}>
        <div className={cx(styles.problemSlot, styles.problemDim)}>
          {noneLine && <ProblemIconEl p={null} />}
          <div className={styles.problemText}>{noneLine ? t(HUB_LOC.problemNone) : ""}</div>
        </div>
        {moreCell}
      </div>
    );
  }
  const click = bandClick(b);
  // a row that shows its subject on the map (a lift, the sign) carries the header's map marker at its end, so the
  // "Show me" is visible before the hover; the hover tone stays the click's own cue.
  const shows = click === "lift" || click === "sign";
  const content = (
    <>
      <ProblemIconEl p={p} />
      <div className={styles.problemText}><BandText b={b} t={t} /></div>
      {shows && <Glyph src="Media/Game/Icons/MapMarker.svg" className={cx(styles.problemShow, styles.glyphDimTone)} />}
    </>
  );
  const onSelect = (): void => runClick(click, p);
  return (
    <div className={cx(styles.problemSlotRow, styles.problemRowOn)}>
      <Tip tip={bandTip(b, factors, live, t)}>
        {click ? (
          <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.problemSlot, styles.problemClickable, p.severity <= 1 && styles.problemDim) }} onSelect={onSelect}>
            {content}
          </Button>
        ) : (
          <div className={cx(styles.problemSlot, p.severity <= 1 && styles.problemDim)}>{content}</div>
        )}
      </Tip>
      {moreCell}
    </div>
  );
}

/** How many of the status line's lesser facts to drop so the sentence is never cut: 0 all, 1 without the condition word (Powder day),
 *  2 without the snow pair too. The sentence is the line's answer and keeps its place. Measured two drawn frames after a render (Gameface
 *  size reads lag one frame): a text box whose content is wider than the box (an ellipsis) takes the next level. A new `key` (the line's
 *  texts) or a new line width (the text scale) measures again from 0; the level only grows between two of them, so it cannot flip back and forth. */
function useStatusDrop(rowRef: RefObject<HTMLDivElement>, key: string): number {
  const [width, setWidth] = useState(-1);
  const sig = `${key}|${width}`;
  const [state, setState] = useState({ sig, drop: 0 });
  const drop = state.sig === sig ? state.drop : 0;
  useEffect(() => {
    const read = () => { const row = rowRef.current; if (row && Math.round(row.clientWidth) !== width) setWidth(Math.round(row.clientWidth)); };
    read();
    const id = window.setInterval(read, 500);
    return () => window.clearInterval(id);
  }, [width]);
  useLayoutEffect(() => {
    if (drop >= 2 || width < 0) return;
    let live = true;
    const measure = () => {
      const row = rowRef.current;
      if (!live || !row) return;
      const boxes = row.querySelectorAll("[data-fit]");
      for (let i = 0; i < boxes.length; i++) {
        const b = boxes[i] as HTMLElement;
        if (b.scrollWidth > b.clientWidth + 1) { setState({ sig, drop: drop + 1 }); return; }
      }
    };
    let t = 0;
    try { t = window.requestAnimationFrame(() => { t = window.requestAnimationFrame(measure); }); } catch { measure(); }
    return () => { live = false; try { window.cancelAnimationFrame(t); } catch { /* the frame is gone */ } };
  }, [sig, drop]);
  return drop;
}

export function StatusBlock({ statusRef, problemsRef, card }: {
  statusRef: RefObject<HTMLDivElement>; problemsRef: RefObject<HTMLDivElement>; card: boolean;
}): JSX.Element {
  const t = useT();
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);
  const live = useValue(resortLive$);
  const problems = useValue(problems$);
  const city = useValue(city$);
  const allLifts = useValue(lifts$);
  const riders = useValue(liftRiders$);
  const waiting = convertWaiting(useValue(convert$));   // the old runs wait for the conversion (the closed-season line)
  const inches = useUnits().depthImperial;   // snow depth in cm or inches (Options > Weather); the temperature follows unitLoc

  const cur = currentResort(resortEntries(resorts), selected);
  const row = cur.row;
  const sign = row && row.kind === 1 ? null : row ? row.sign : null;
  const l = row ? liveOf(live, sign) : null;
  // The riders snapshot is of the shown area; another area's (just switched) or a not-ready one reads every Running lift as running
  const counts = riders && riders.ready && sameEntity(riders.sign, sign) ? riders.lifts : null;
  const areaLiftRows = sign ? liftsOf(allLifts, sign) : [];
  const liftState: TodayLifts = !sign ? { kind: "none" } : areaLifts(areaLiftRows, counts);
  const liftsOff = noLiftRuns(liftState);
  const limited = !!sign && !!l && l.runsOpen >= 0 && !todaySummer(l) && liftsLimited(liftReasons(areaLiftRows, counts), liftState);
  // per-lift rows of one code fold into one; the power of a lift idle for the night or the season is a hint (hubRules.bandRowsListed)
  const band = foldBandRows(bandRowsListed(bandRowsOf(problems, sign), liftsIdleNow(areaLiftRows, nightLiftIds(counts), todaySummer(l))));
  const factors = factorRowsOf(problems, sign);
  const { slots, more } = bandSlots(band);
  const reason = useValue(view$) === "overview" && !!sign;   // the Overview's own list has the problems
  const fault = reason ? band.find((b) => b.row.severity >= 2) : undefined;
  const popOpen = useValue(problemsOpen$) && more > 0 && !reason;
  // the condition word (Powder day, Thawing, Waiting for snow, Too warm) has its own fixed place before the snow pair; the
  // pair shows whenever known ("64 cm · 88% covered"), so the slot never changes meaning. With no number known the slot keeps the
  // season word (statusHint "season").
  const cond = statusCondition(row, l);
  const powder = cond === "powder";
  const warn = cond === "warn";
  const condWord = !l ? null : powder ? HUB_LOC.powderDay : warn ? SEASON_HINT_TEXT[l.seasonHint] ?? null : null;
  const seasonHint = statusHint(row, l) === "season" && l ? SEASON_HINT_TEXT[l.seasonHint] ?? null : null;
  // The snow, depth cm · coverage % (always the two numbers), "≈" before it while estimated
  const snow = statusSnowShown(row, l) && l;
  // the status line opens the Today card only while there is a day to show; when that ends, an open card closes.
  const todayOk = todayAvailable(row, l);
  const view = useValue(view$);
  const dayFirst = useValue(historyToday$);
  const todayOpen = todayOk && view === "history" && dayFirst;
  // The lesser facts give way before the sentence is cut (useStatusDrop): the key is everything the line draws
  const drop = useStatusDrop(statusRef, [liftState.kind, limited, l ? l.runsOpen : "", l ? l.runsPartly : "", row ? row.runs : "", l ? l.status : "", condWord ? condWord[1] : "",
    snow && l ? `${l.snowDepthCm}|${l.snowPct}|${l.snowEstimated}` : "", seasonHint ? seasonHint[1] : "", inches, waiting].join("|"));
  const statusInner = (
    <>
      <StatusMark row={row} live={l} liftsOff={liftsOff} />
      {/* on the lit (blue) button the warning word takes the button's text color (.statusButton.buttonOn .statusHintWarn) */}
      <div data-fit="1" className={cx(styles.statusText, limited && styles.statusHintWarn)}>
        <StatusSentence row={row} live={l} lifts={liftState} limited={limited} waiting={waiting} t={t} />
      </div>
      <div className={styles.statusSpacer} />
      {/* the condition word, its own place; on the lit (blue) button a warning reads in the button's text color (contrast) */}
      {condWord && drop < 1 && <div data-fit="1" className={cx(styles.statusCond, warn && styles.statusHintWarn)}>{t(condWord)}</div>}
      {/* hubui round 2: the snow pair's mark (the hub's snow icon as a glyph), so "64 cm · 88% covered" names itself */}
      {snow && drop < 2 && <Glyph src="Media/Game/Climate/Snow.svg" className={styles.statusSnowGlyph} />}
      {snow && drop < 2 && l.snowEstimated && <div className={styles.statusSnowMark}>{"≈"}</div>}
      {drop < 2 && <div data-fit="1" className={cx(styles.statusHint, snow && styles.statusHintOn)}>
        {snow
          ? (inches
            ? <LocText entry={HUB_FMT.statusSnowIn} args={{ DEPTH: numArg(depthValue(l.snowDepthCm, true), Unit.Integer), PCT: numArg(l.snowPct, Unit.Percentage) }} />
            : <LocText entry={HUB_FMT.statusSnow} args={{ DEPTH: numArg(l.snowDepthCm, Unit.Integer), PCT: numArg(l.snowPct, Unit.Percentage) }} />)
          : seasonHint ? t(seasonHint) : ""}
      </div>}
    </>
  );

  return (
    <Mountain on={reason && !card && mountainOn(l, row ? row.runs : 0, areaLiftRows.length)} sign={sign} lifts={areaLiftRows} whys={counts} storm={mountainStorm(l, counts ?? [])} snow={l && l.snowReport ? l.snowReport.summitSnowNow : SNOW_NOW.None}>
      <Tip tip={statusTip(row, l, city, t, inches)}>
        <div ref={statusRef} className={cx(styles.statusRow, todayOk && styles.statusRowButton)}>
          {todayOk ? (
            <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.statusButton, todayOpen && styles.buttonOn) }}
              onSelect={() => {
                if (view === "history" && dayFirst) { view$.update(historyBack$.value); return; }
                if (view !== "season" && view !== "history") historyBack$.update(view);
                historyToday$.update(true);
                view$.update("history");
              }}>
              {statusInner}
              <Glyph src={todayOpen ? "Media/Glyphs/ThickStrokeArrowUp.svg" : "Media/Glyphs/ThickStrokeArrowDown.svg"} className={styles.statusChevron} />
            </Button>
          ) : statusInner}
        </div>
      </Tip>
      <div ref={problemsRef} className={cx(styles.problems, styles.problemsAnchor)}>
        {reason && row && (
          <div className={styles.reasonRow}>
            <div className={styles.reasonText}><OverviewReason row={row} l={l} fault={fault ? <BandText b={fault} t={t} /> : null} lifts={areaLiftRows} t={t} /></div>
          </div>
        )}
        {!reason && slots.map((b, i) => (
          <ProblemSlot key={i} b={b} slot={i} more={i === BAND_SLOTS - 1 ? more : 0} factors={factors} live={l} t={t}
            noneLine={i === 0 && band.length === 0 && !(l && (statusVariant(row, l) === "unknown" || statusVariant(row, l) === "settling"))} popOpen={popOpen} />
        ))}
        {popOpen && (
          <div className={styles.problemList}>
            {band.slice(BAND_SLOTS).map((b, i) => {
              const click = bandClick(b);
              const row = (
                <>
                  <ProblemIconEl p={b.row} />
                  <div className={styles.problemText}><BandText b={b} t={t} /></div>
                  {(click === "lift" || click === "sign") && <Glyph src="Media/Game/Icons/MapMarker.svg" className={cx(styles.problemShow, styles.glyphDimTone)} />}
                </>
              );
              return (
                <Tip key={i} tip={bandTip(b, factors, l, t)}>
                  {click ? (
                    <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.popoverRow, b.row.severity <= 1 && styles.problemDim) }}
                      onSelect={() => { problemsOpen$.update(false); runClick(click, b.row); }}>
                      {row}
                    </Button>
                  ) : (
                    <div className={cx(styles.popoverRow, b.row.severity <= 1 && styles.problemDim)}>{row}</div>
                  )}
                </Tip>
              );
            })}
          </div>
        )}
      </div>
    </Mountain>
  );
}
