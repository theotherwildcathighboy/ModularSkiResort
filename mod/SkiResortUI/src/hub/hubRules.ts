/*
 * src/hub/hubRules.ts - pure display rules of the hub: joins, the problem band, the dot, the footer, and the variants that pick
 * one localized string. No React, no bindings, no cs2 value import (values only from ../bindings, types from cs2/utils), so
 * tools/test-hub-rules.js runs it in Node with literal oracles. That tool throws on any other import. A new rule adds its rows there.
 * A function here never returns a placeholder LocEntry. It returns a variant name, and the component renders that branch's <LocText>.
 * Total: every function answers any input without throwing.
 */
import type { Entity } from "cs2/utils";
import {
  BAND, BUILD_ITEM_IDS, LIFT_TYPE_IDS, OPEN_STATE, GLADE_LEVEL_MAX, GLADE_LEVEL_MIN, LIFT_CLOSED_WHY, LIFT_FEED, LIFT_SERVICE, LIFT_STATE,QUICK_REJECT_BUCKETS, VARIETY_BAND, RUN_PROP_SPACING_OFF, RUN_HAZARD, RUN_SNOW_GAP, LIFT_STATUS, NEXT_STEP, PROBLEM, RESORT_STATUS, RUN_KIND, SEASON_HINT, SKIING_OFF, LODGE_SEASON, SKI_DAY_LIMIT, SKI_DAY_STATE,
  SHEET_NEED, TICKET_GATE, TRAIL_KIND, TRIP_PLANNER_UNKNOWN, CONVERT_PHASE, DANGER_CAUSE, entityId, isNullEntity, sameEntity,
} from "../bindings";
import type {
  BuildItem, BuildItemId, CityStats, ConvertState, LiftRow, LodgeSeatRow, ProblemRow, QuickRunsSheet, QuickRunsSheetRow, ResortLive, ResortRow, RunLive, RunRow, SkiDayArea, SkiDayState,
} from "../bindings";


/** The live row of an area (Entity.Null = Not linked). The same index first, else a scan. null = none. */
export function liveOf(live: readonly ResortLive[] | null | undefined, sign: Entity | null | undefined,
  index = -1): ResortLive | null {
  if (!live) return null;
  if (index >= 0 && index < live.length && live[index] && sameEntity(live[index].sign, sign)) return live[index];
  for (const l of live) if (l && sameEntity(l.sign, sign)) return l;
  return null;
}

/** RunLive by entityId(entity). Build once per runLive array (useMemo on the array). */
export function runLiveMap(live: readonly RunLive[] | null | undefined): ReadonlyMap<string, RunLive> {
  const m = new Map<string, RunLive>();
  for (const l of live ?? []) if (l) m.set(entityId(l.entity), l);
  return m;
}


/** Band rows of an area, in C#'s rank order. A band row has severity >= 1, is not a Factor row, and has a code that the band knows.
 *  The test is problemVariant != null, not a fixed code range: a range would drop RunsFlat = 17. */
export function bandRowsOf(problems: readonly ProblemRow[] | null | undefined, sign: Entity | null | undefined): ProblemRow[] {
  const out: ProblemRow[] = [];
  for (const p of problems ?? []) {
    if (!p || !sameEntity(p.sign, sign)) continue;
    if (p.severity >= 1 && p.code !== PROBLEM.Factor && LIFT_FACT_CODES.indexOf(p.code) < 0 && problemVariant(p) !== null) out.push(p);
  }
  return out;
}

/** The lift line's geometry facts (a sharp bend, a tower past its sheave train, a low span). C# lists them as dim rows; they cost
 *  nothing in the game (shown only), so the band leaves them out (a 7 ft span read as a standing problem on every view) and the lift's
 *  own row in the Lifts view shows them (liftFactsOf). */
export const LIFT_FACT_CODES: readonly number[] = [PROBLEM.LiftBend, PROBLEM.LiftTrainLimit, PROBLEM.LiftLowSpan];

/** The geometry facts (LIFT_FACT_CODES) of one lift row of an area, matched by the lift's row name (C# names the row `name`), in C#'s
 *  order. */
export function liftFactsOf(problems: readonly ProblemRow[] | null | undefined, sign: Entity | null | undefined, liftName: string): ProblemRow[] {
  const out: ProblemRow[] = [];
  if (!liftName) return out;
  for (const p of problems ?? []) {
    if (p && sameEntity(p.sign, sign) && LIFT_FACT_CODES.indexOf(p.code) >= 0 && p.name === liftName) out.push(p);
  }
  return out;
}

export function factorRowsOf(problems: readonly ProblemRow[] | null | undefined, sign: Entity | null | undefined): ProblemRow[] {
  const out: ProblemRow[] = [];
  for (const p of problems ?? []) if (p && sameEntity(p.sign, sign) && p.code === PROBLEM.Factor) out.push(p);
  return out;
}

export function isBuildItemId(id: string | null | undefined): id is BuildItemId {
  return !!id && (BUILD_ITEM_IDS as readonly string[]).indexOf(id) >= 0;
}

/** The one Build-strip dot: the buildItem of the first band row of the shown area that names a known item, else null. No sign in the
 *  city: null. */
export function dotItem(problems: readonly ProblemRow[] | null | undefined, sign: Entity | null | undefined,
  hasSign: boolean): BuildItemId | null {
  if (!hasSign) return null;
  for (const p of bandRowsOf(problems, sign)) if (isBuildItemId(p.buildItem)) return p.buildItem;
  return null;
}

export type ProblemVariant =
  | "unlinked" | "noLodge" | "lodgesAllOff" | "lodgesSomeOff"
  | "efficiency" | "efficiencyMore" | "notRunning" | "notRunningMore"
  | "liftNoPower" | "liftSectionMissing" | "liftUnfinished" | "noLift" | "noRuns"
  | "stationsPair" | "stationsBaseOnly" | "stationsTopOnly" | "liftChairsStopped"
  | "runsUnserved" | "runsUnrateable" | "runsRating" | "freeLodges" | "runsFlat"
  | "signNoRoad" | "lodgeNoRoad"
  | "skiDaysCannotReach" | "skiDaysOutOfTime" | "skiDaysNoGuestsNear" | "noParkingNearLodge" | "lodgeNotSlopeside"
  | "mixedLiftTypes" | "summitLodgeNotLiftServed" | "schoolNoGreenRun" | "schoolsNotLinked"
  | "depotNoRoad" | "busLodgeNoRoad" | "busNoWay" | "busTooLong" | "busTraffic" | "busTrafficStuck" | "busTrafficAllStuck" | "liftBend" | "liftTrainLimit" | "liftLowSpan" | "trailLooseEnd" | "hazardClosed" | "hazardDebris"
  | "liftNoRidersWay" | "liftNoRidersUnfed" | "liftLongLine" | "liftOut" | "liftRuin"
  | "skiingOffForNow" | "skiingOff" | "trailsOffForNow" | "trailsOff";

const SKIING_OFF_VARIANT: Readonly<Record<number, ProblemVariant>> = {
  [SKIING_OFF.AllForNow]: "skiingOffForNow", [SKIING_OFF.AllThisLoad]: "skiingOff",
  [SKIING_OFF.TrailsForNow]: "trailsOffForNow", [SKIING_OFF.TrailsThisLoad]: "trailsOff",
};

export function problemVariant(p: ProblemRow): ProblemVariant | null {
  switch (p.code) {
    case PROBLEM.Unlinked: return "unlinked";
    case PROBLEM.NoLodge: return "noLodge";
    case PROBLEM.LodgesAllOff: return "lodgesAllOff";
    case PROBLEM.LodgesSomeOff: return "lodgesSomeOff";
    case PROBLEM.Efficiency:
      if (p.pct === 0) return p.more > 0 ? "notRunningMore" : "notRunning";
      return p.more > 0 ? "efficiencyMore" : "efficiency";
    case PROBLEM.LiftNoPower: return "liftNoPower";
    case PROBLEM.LiftSectionMissing: return "liftSectionMissing";
    case PROBLEM.LiftUnfinished: return "liftUnfinished";
    case PROBLEM.NoLift: return "noLift";
    case PROBLEM.NoRuns: return "noRuns";
    case PROBLEM.StationsOnly: return p.detail === 1 ? "stationsBaseOnly" : p.detail === 2 ? "stationsTopOnly" : "stationsPair";
    case PROBLEM.LiftChairsStopped: return "liftChairsStopped";
    case PROBLEM.RunsUnserved: return "runsUnserved";
    case PROBLEM.RunsUnrateable: return "runsUnrateable";
    case PROBLEM.RunsRating: return "runsRating";
    case PROBLEM.FreeLodges: return "freeLodges";
    case PROBLEM.RunsFlat: return "runsFlat";
    case PROBLEM.SignNoRoad: return "signNoRoad";
    case PROBLEM.LodgeNoRoad: return "lodgeNoRoad";
    case PROBLEM.SkiDaysCannotReach: return "skiDaysCannotReach";
    case PROBLEM.NoParkingNearLodge: return "noParkingNearLodge";
    case PROBLEM.LodgeNotSlopeside: return "lodgeNotSlopeside";
    case PROBLEM.MixedLiftTypes: return "mixedLiftTypes";
    case PROBLEM.SummitLodgeNotLiftServed: return "summitLodgeNotLiftServed";
    case PROBLEM.SchoolNoGreenRun: return "schoolNoGreenRun";
    case PROBLEM.SchoolsNotLinked: return "schoolsNotLinked";
    case PROBLEM.SkiDaysNoGuestsNear: return "skiDaysNoGuestsNear";
    case PROBLEM.DepotNoRoad: return "depotNoRoad";
    case PROBLEM.BusLodgeNoRoad: return "busLodgeNoRoad";
    case PROBLEM.BusNoWay: return "busNoWay";
    case PROBLEM.BusTooLong: return "busTooLong";
    case PROBLEM.BusTraffic: return p.detail > 1 ? "busTrafficAllStuck" : p.detail === 1 ? "busTrafficStuck" : "busTraffic";
    case PROBLEM.LiftBend: return "liftBend";
    case PROBLEM.LiftTrainLimit: return "liftTrainLimit";
    case PROBLEM.LiftLowSpan: return "liftLowSpan";
    case PROBLEM.HazardClosed: return "hazardClosed";
    case PROBLEM.HazardDebris: return "hazardDebris";
    case PROBLEM.LiftNoRiders: return p.detail === LIFT_FEED.OnlyFromUnfed ? "liftNoRidersUnfed" : "liftNoRidersWay";
    case PROBLEM.LiftLongLine: return "liftLongLine";
    case PROBLEM.SkiDaysOutOfTime: return "skiDaysOutOfTime";
    case PROBLEM.LiftOut: return "liftOut";
    case PROBLEM.LiftRuin: return "liftRuin";
    case PROBLEM.SkiingOff: return SKIING_OFF_VARIANT[p.detail] ?? "skiingOff";
    case PROBLEM.TrailLooseEnd: return "trailLooseEnd";
    default: return null;
  }
}

export const FACTOR_ICON: Readonly<Record<string, string>> = {
  ElectricitySupply: "Media/Game/Notifications/NotEnoughElectricity.svg",
  WaterSupply: "Media/Game/Notifications/NoRunningWater.svg",
  SewageHandling: "Media/Game/Notifications/Sewage.svg",
  NotEnoughEmployees: "Media/Game/Notifications/NoWorkers.svg",
  Garbage: "Media/Game/Notifications/TooMuchGarbage.svg",
  DirtyWater: "Media/Game/Notifications/ContaminatedWater.svg",
  Disabled: "Media/Game/Notifications/TurnedOff.svg",
};

export type ProblemIcon =
  | { kind: "img"; src: string }
  | { kind: "glyph"; src: string; tone: "warn" | "info" | "ok" };

export const GLYPH_WARNING = "Media/Glyphs/Warning.svg";
export const GLYPH_INFO = "Media/Glyphs/Info.svg";
export const GLYPH_CHECK = "Media/Glyphs/Checkmark.svg";
export const ICON_NO_POWER = "Media/Game/Notifications/NotEnoughElectricity.svg";
export const ICON_DESTROYED = "Media/Game/Notifications/Destroyed.svg";
export const ICON_TURNED_OFF = "Media/Game/Notifications/TurnedOff.svg";
/* vanilla's "Road required" notification icon, its Parking info icon and its "cannot reach" icon (pathfinding failed) */
export const ICON_NO_ROAD = "Media/Game/Notifications/RoadNotConnected.svg";
export const ICON_PARKING = "Media/Game/Icons/Parking.svg";
export const ICON_CANNOT_REACH = "Media/Game/Notifications/PathfindFailed.svg";

export function problemIcon(p: ProblemRow | null): ProblemIcon {
  if (!p) return { kind: "glyph", src: GLYPH_CHECK, tone: "ok" };
  if (p.code === PROBLEM.Efficiency && FACTOR_ICON[p.factor]) return { kind: "img", src: FACTOR_ICON[p.factor] };
  if (p.code === PROBLEM.LiftNoPower) return { kind: "img", src: ICON_NO_POWER };
  if (p.code === PROBLEM.LiftRuin) return { kind: "img", src: ICON_DESTROYED };
  if (p.code === PROBLEM.LodgesAllOff || p.code === PROBLEM.LodgesSomeOff) return { kind: "img", src: ICON_TURNED_OFF };
  if (p.code === PROBLEM.SignNoRoad || p.code === PROBLEM.LodgeNoRoad || p.code === PROBLEM.DepotNoRoad || p.code === PROBLEM.BusLodgeNoRoad) return { kind: "img", src: ICON_NO_ROAD };
  if (p.code === PROBLEM.NoParkingNearLodge) return { kind: "img", src: ICON_PARKING };
  if (p.code === PROBLEM.SkiDaysCannotReach || p.code === PROBLEM.BusNoWay || p.code === PROBLEM.BusTooLong) return { kind: "img", src: ICON_CANNOT_REACH };
  if (p.severity >= 2) return { kind: "glyph", src: GLYPH_WARNING, tone: "warn" };
  return { kind: "glyph", src: GLYPH_INFO, tone: "info" };
}

export type ProblemClick = "sign" | "lift" | "liftsView" | "runsView" | "looseTrail" | null;

/** What a click on a band row does. "sign" = fly to `subject`. The subject is a building: the sign, or for
 *  LodgeNoRoad the lodge. By code:
 *  - 20-22: the lodge C# names. 20 without one: the sign.
 *  - 24: the lowest summit lodge no lift reaches.
 *  - 25: the subject C# names (the top-level school).
 *  - 26: the first school on no sign.
 *  - 19: a road-less school, when no lodge is.
 *  MixedLiftTypes (23) is a lift row. Its click flies to the lift (to its gap while a section is missing), like LiftUnfinished.
 *  LiftBend (30) sends the bent tower's node as its subject, with a null subjectTop. focusLift flies to that tower.
 *  LiftTrainLimit (31) does the same with its tower.
 *  LiftLowSpan (32) sends the low span's edge. focusLift flies to its lowest carrier point.
 *  TrailLooseEnd (37) goes to the next trail with a loose end (nextLooseTrail), one per click.
 *  SkiingOff (40) has no click: it is an error of the mod, and no place in the city can end it. */
export function problemClick(p: ProblemRow): ProblemClick {
  switch (p.code) {
    case PROBLEM.NoLodge: case PROBLEM.LodgesAllOff: case PROBLEM.LodgesSomeOff: case PROBLEM.Efficiency:
    case PROBLEM.SignNoRoad: case PROBLEM.LodgeNoRoad:
    case PROBLEM.SkiDaysCannotReach: case PROBLEM.NoParkingNearLodge: case PROBLEM.LodgeNotSlopeside:
    case PROBLEM.SummitLodgeNotLiftServed: case PROBLEM.SchoolNoGreenRun: case PROBLEM.SchoolsNotLinked:
    case PROBLEM.SkiDaysNoGuestsNear: case PROBLEM.SkiDaysOutOfTime: case PROBLEM.DepotNoRoad:
    case PROBLEM.BusLodgeNoRoad: case PROBLEM.BusNoWay: case PROBLEM.BusTooLong: case PROBLEM.BusTraffic:
      return "sign";
    case PROBLEM.LiftNoPower: case PROBLEM.LiftSectionMissing: case PROBLEM.LiftUnfinished:
    case PROBLEM.StationsOnly: case PROBLEM.LiftChairsStopped: case PROBLEM.MixedLiftTypes: case PROBLEM.LiftBend:
    case PROBLEM.LiftTrainLimit: case PROBLEM.LiftLowSpan: case PROBLEM.LiftNoRiders: case PROBLEM.LiftLongLine:
    case PROBLEM.LiftOut: case PROBLEM.LiftRuin:
      return "lift";
    case PROBLEM.NoLift: return "liftsView";
    case PROBLEM.NoRuns: case PROBLEM.RunsUnserved: case PROBLEM.RunsUnrateable: case PROBLEM.RunsRating:
    case PROBLEM.RunsFlat: case PROBLEM.HazardClosed: case PROBLEM.HazardDebris:
      return "runsView";
    case PROBLEM.TrailLooseEnd: return "looseTrail";
    default: return null;
  }
}

/** The band shows ONE row, the worst (C# ranks them). The rest open from "+N" (three fixed rows cost two
 *  lines on every view). */
export const BAND_SLOTS = 1;

export function bandSlots<T>(rows: readonly T[]): { slots: Array<T | null>; more: number } {
  const slots: Array<T | null> = [];
  for (let i = 0; i < BAND_SLOTS; i++) slots.push(rows[i] ?? null);
  return { slots, more: Math.max(0, rows.length - BAND_SLOTS) };
}


/** Codes whose rows fold into one band line, which lists the lift names (C# mirror: HubRules.FoldedCodes, the cut to MaxBandRows). */
export const FOLDED_PROBLEM_CODES: readonly number[] = [PROBLEM.LiftUnfinished, PROBLEM.LiftNoPower, PROBLEM.LiftSectionMissing];

/** The trail the loose-end row's click goes to: the first of `rows` (the Trails list's order) with a loose end after the one the last click went
 *  to (`last`, its entityId), round again at the end. null = none has one. */
export function nextLooseTrail<T extends Pick<RunRow, "entity" | "joinTop" | "joinBottom">>(rows: readonly T[], last: string): T | null {
  const loose = (r: T): boolean => !isNullEntity(r.joinTop) || !isNullEntity(r.joinBottom);
  const at = rows.findIndex((r) => entityId(r.entity) === last);
  return rows.find((r, i) => i > at && loose(r)) ?? rows.find(loose) ?? null;
}

/** One band row as drawn. `row` is the first row of its code, so the rank is C#'s. `group` holds every row it stands for, in C#'s
 *  order (length 1 for a plain row). */
export interface BandRow {
  row: ProblemRow;
  group: ProblemRow[];
}

/** Band rows after the fold. Rows of a FOLDED_PROBLEM_CODES code that occurs two or more times become ONE row at the place of the
 *  first. Every other row stays as it is. */
export function foldBandRows(rows: readonly ProblemRow[]): BandRow[] {
  const byCode = new Map<number, ProblemRow[]>();
  for (const p of rows) {
    if (FOLDED_PROBLEM_CODES.indexOf(p.code) < 0) continue;
    const g = byCode.get(p.code);
    if (g) g.push(p); else byCode.set(p.code, [p]);
  }
  const out: BandRow[] = [];
  const done = new Set<number>();
  for (const p of rows) {
    const g = byCode.get(p.code);
    if (g && g.length >= 2) {
      if (done.has(p.code)) continue;
      done.add(p.code);
      out.push({ row: p, group: g.slice() });
    } else {
      out.push({ row: p, group: [p] });
    }
  }
  return out;
}

/** a problem row's "if fixed" attraction is shown as a gain only when it is above the attraction now (C# HubRules.GainOrNone,
 *  the same bar). A row never reads "raise the attraction to" a number that is not higher. An unknown attraction (null or below 0)
 *  leaves the bar to C#. */
export function gainShown(ifFixed: number, attraction: number | null): boolean {
  return ifFixed > 0 && (attraction === null || attraction < 0 || ifFixed > attraction);
}

/** The names of a folded row as one list, each name whole as the Lifts list shows it ("Lift 6, Lift 7", "Meadow Quad, Lift 4"): "Lift 6,
 *  7" read as one lift and a number. An empty name reads "–". */
export function liftNameList(names: readonly string[]): string {
  const clean = names.map((n) => (n && n.trim() !== "" ? n.trim() : "–"));
  if (clean.length === 0) return "–";
  return clean.join(", ");
}

/** The band rows the band shows: a LiftNoPower row of a lift that would not run now anyway is left out (`idleIds`, entityId of its
 *  base station: closed for the night, or every lift but a tram in the closed season, liftsIdleNow). Every other row stays. */
export function bandRowsShown(rows: readonly ProblemRow[], idleIds: ReadonlySet<string>): ProblemRow[] {
  if (idleIds.size === 0) return rows.slice();
  return rows.filter((p) => !(p.code === PROBLEM.LiftNoPower && idleIds.has(entityId(p.subject))));
}

/** The rows the panel lists: bandRowsShown, but the power row of an idle lift stays as a hint (severity 1). Without it a lift that was never
 *  connected read "No problems" until the season opened, and only "Trails without a lift" showed. The hints stand behind the faults, and beside a
 *  running lift without power they are left out: the rows of one code fold into one, which has one severity. */
export function bandRowsListed(rows: readonly ProblemRow[], idleIds: ReadonlySet<string>): ProblemRow[] {
  const rest = bandRowsShown(rows, idleIds);
  if (rest.length === rows.length || rest.some((p) => p.code === PROBLEM.LiftNoPower)) return rest;
  const idle = rows.filter((p) => p.code === PROBLEM.LiftNoPower).map((p) => ({ ...p, severity: 1 }));
  const at = rest.findIndex((p) => p.severity < 2);
  return at < 0 ? [...rest, ...idle] : [...rest.slice(0, at), ...idle, ...rest.slice(at)];
}

/** The lift runs for sightseers while its area is closed for the season: a tram, or a gondola with a mid station (LiftRow.sights). */
export function runsInSummer(row: { type?: string | null; sights?: boolean } | null | undefined): boolean {
  return !!row && (row.type === "tram" || row.sights === true);
}

/** The base stations (entityId) of the lifts that would not run now whatever their power: closed for the night (nightIds), and in the
 *  closed season (todaySummer) every lift that does not run for sightseers. */
export function liftsIdleNow(lifts: readonly LiftRow[], nightIds: ReadonlySet<string>, closedSeason: boolean): Set<string> {
  const s = new Set<string>(nightIds);
  if (closedSeason) for (const l of lifts) if (l && !runsInSummer(l)) s.add(entityId(l.entity));
  return s;
}


/** How many trails the area has: every count shown under that word leaves the cat tracks out (they are roads for groomers, not trails). */
export function trailsOf(row: { runs: number; catTracks?: number }): number {
  return Math.max(0, (row.runs | 0) - Math.max(0, (row.catTracks ?? 0) | 0));
}

/** The trails (no cat tracks) that are open and partly open by their snow, and of the open ones those closed now by the player, a hazard or
 *  the dark. All -1 while C# does not know the counts. */
export function trailsBySnow(l: ResortLive): { open: number; partly: number; closed: number } {
  if (!(l.runsOpen >= 0)) return { open: -1, partly: -1, closed: -1 };
  const less = (n: number, tracks: number | undefined): number => Math.max(0, (n | 0) - Math.max(0, (tracks ?? 0) | 0));
  return { open: less(l.runsOpen, l.catTracksOpen), partly: less(l.runsPartly, l.catTracksPartly), closed: less(l.runsClosed, l.catTracksClosed) };
}

/** The counts an area's selector item shows: trails and lodges. `lodges` already holds the Not linked row's free lodges (C#
 *  SkiResortAggregate counts every lodge of the row in Lodges, the free ones again in FreeLodges), so they are not added twice. */
export function resortListCounts(row: ResortRow | null | undefined): { runs: number; lodges: number } {
  if (!row) return { runs: 0, lodges: 0 };
  return { runs: trailsOf(row), lodges: Math.max(0, row.lodges | 0) };
}

export type ResortCountsVariant = "many" | "runOne" | "lodgeOne" | "one";

/** Which RESORT_COUNTS text: "{RUNS} runs · {LODGES} lodges" or one of its singular forms (0 reads plural: "0 runs"). */
export function resortCountsVariant(runs: number, lodges: number): ResortCountsVariant {
  const r1 = (runs | 0) === 1, l1 = (lodges | 0) === 1;
  return r1 && l1 ? "one" : r1 ? "runOne" : l1 ? "lodgeOne" : "many";
}


export type StatusVariant = "unlinked" | "unknown" | "settling" | "noRuns" | "line" | "lineEst" | "one" | "oneEst"
  | "partly" | "partlyEst" | "partlyOne" | "partlyOneEst";

export function statusVariant(row: ResortRow | null, live: ResortLive | null): StatusVariant {
  if (row && row.kind === 1) return "unlinked";
  if (!row || !live) return "unknown";
  // runsOpen -1 on a real row: the numbers are not known yet (a city loaded paused, HubRules.LoadSettleFrames): one sentence, not dashes.
  if (live.runsOpen < 0) return "settling";
  if (trailsOf(row) <= 0 || live.status === RESORT_STATUS.NoRuns) return "noRuns";
  const one = trailsOf(row) === 1, now = trailsBySnow(live);
  // No run fully open but some partly open -> count the partly open ones. That way the word
  // ("Partly open") and the number never contradict each other ("Partly open · 0 of 7 runs open").
  if (now.open <= 0 && now.partly > 0) {
    if (live.snowEstimated) return one ? "partlyOneEst" : "partlyEst";
    return one ? "partlyOne" : "partly";
  }
  if (live.snowEstimated) return one ? "oneEst" : "lineEst";
  return one ? "one" : "line";
}

export type ResultVariant = "result" | "noLodge";

/** Overview receipt result label: no active lodge -> "Attraction (no lodge: 0)". That way the
 *  receipt says why lodge base 0 + runs and lifts gives 0. lodgesActive -1 (no result) -> "result". Lodges the resort closed for the
 *  off-season (live.lodgesOffSeason) are lodges: the area has them, so it never reads "no lodge". */
export function resultVariant(live: ResortLive | null): ResultVariant {
  return live && live.lodgesActive === 0 && !(live.lodgesOffSeason > 0) ? "noLodge" : "result";
}

export type LodgeBaseLabelKey = "receiptLodgeBaseNone" | "receiptLodgeBaseClosed" | "receiptLodgeBaseHalf" | "receiptLodgeBase" |
  "receiptLodgeBaseSpring" | "receiptLodgeBaseFall" | "receiptLodgeBaseQuiet" | "receiptLodgeBaseTrailsClosed";

/** The lodge base row's label key (HUB_LOC): none active -> "no lodge", or "lodges closed" while the resort closed them for the
 *  off-season; otherwise the lodge season C# names (lodgeSeason: the summer share, or the off-season one by its season,
 *  never "summer" in the fall). An unknown season (-1) reads the summer flag. */
export function lodgeBaseLabelKey(live: ResortLive | null): LodgeBaseLabelKey {
  if (live && live.lodgesActive === 0) return live.lodgesOffSeason > 0 ? "receiptLodgeBaseClosed" : "receiptLodgeBaseNone";
  if (!live) return "receiptLodgeBase";
  // the open season with no open trail (a tram may run): the trails are closed, whatever the calendar's season word
  if (live.openSeason && live.lodgeSeason > LODGE_SEASON.Full) return "receiptLodgeBaseTrailsClosed";
  switch (live.lodgeSeason) {
    case LODGE_SEASON.Full: return "receiptLodgeBase";
    case LODGE_SEASON.Summer: return "receiptLodgeBaseHalf";
    case LODGE_SEASON.Spring: return "receiptLodgeBaseSpring";
    case LODGE_SEASON.Autumn: return "receiptLodgeBaseFall";
    case LODGE_SEASON.SummerQuiet: return "receiptLodgeBaseQuiet";
    case LODGE_SEASON.Winter: return "receiptLodgeBaseTrailsClosed";
    default: return live.summer ? "receiptLodgeBaseHalf" : "receiptLodgeBase";
  }
}

export type StatusWord = "open" | "partly" | "closed";

export function statusWord(status: number): StatusWord {
  return status === RESORT_STATUS.Open ? "open" : status === RESORT_STATUS.Partly ? "partly" : "closed";
}

export function closedRuns(row: ResortRow, live: ResortLive): number {
  const now = trailsBySnow(live);
  return Math.max(0, trailsOf(row) - Math.max(0, now.open) - Math.max(0, now.partly));
}

/** Powder >= 0.5 = SkiDayRules.PowderMarkAt × 100. HubRulesTests tests the parity (H16). Powder takes
 *  sixths, so the rounded percent never straddles the mark. */
export const POWDER_MARK_PCT = 50;

/** The snow bars of a 1.0.x run area in cm: a closed run opens at SNOW_OPEN_CM (RunSnowRules.SkiableDepthM), an open run stays open on SNOW_KEEP_CM
 *  (RunSnowRules.KeepDepthM). The run tooltip's {OPEN} / {KEEP}. test-hub-rules T29.5 ties both to the C# constants. */
export const SNOW_OPEN_CM = 91;
export const SNOW_KEEP_CM = 30;
/** The bars of every trail, with or without snow guns (RunSnowRules.NaturalSkiableDepthM / NaturalKeepDepthM). test-hub-rules T29.5 ties both to the C# constants. */
export const SNOW_OPEN_NATURAL_CM = 50;
export const SNOW_KEEP_NATURAL_CM = 16;

/** A row's snow bars in cm (RunSnowRules.TrailOpenBarM / TrailKeepBarM): one pair for every trail (trailKind above 0); a 1.0.x run area
 *  (trailKind 0: its own rules on the map's depth as fallen) reads SNOW_OPEN_CM / SNOW_KEEP_CM. */
export function snowBarsCm(row: { trailKind: number }): { open: number; keep: number } {
  return row.trailKind > 0
    ? { open: SNOW_OPEN_NATURAL_CM, keep: SNOW_KEEP_NATURAL_CM }
    : { open: SNOW_OPEN_CM, keep: SNOW_KEEP_CM };
}

export type StatusHint = "powder" | "warn" | "snow" | "season" | "none";

/** The SEASON_HINT values that stay on the status line as a warning (runs closing or not opening). ClosedForSummer is a plain state,
 *  not a warning: it shows its word in the slot (statusHint) but does not paint it as one. Every other hint word
 *  moves into the status tooltip and the slot shows the snow. */
export const SEASON_HINT_WARN: readonly number[] = [SEASON_HINT.Thawing, SEASON_HINT.WaitingForSnow, SEASON_HINT.TooWarm];

/** The status line's hint slot. The order of choice:
 *  1. Powder ("Powder day" at the mark).
 *  2. A warning hint (SEASON_HINT_WARN: "warn", the word stays).
 *  3. The snow ("snow": depth cm · coverage %, the hint word in the tooltip), while either is known.
 *  4. The hint word ("season").
 *  Nothing for the Not linked row, a sign without runs or a missing live row (the slot then stays empty).
 *  Total also for a live row without the field (undefined >= 50 is false: "season"). */
export function statusHint(row: ResortRow | null, live: ResortLive | null): StatusHint {
  if (!row || row.kind !== 0 || (row.runs | 0) <= 0 || !live || live.runsOpen < 0) return "none";
  if (live.skiDaysPowderPct >= POWDER_MARK_PCT) return "powder";
  // Snow on the top level, "64 cm · 88 %". A warning hint keeps the slot.
  // closed for the summer is the status line's own sentence (StatusBlock), so the slot stays empty (it read "Closed" beside
  // "Closed for the summer"); never "0 cm · 0%" either
  if (todaySummer(live)) return "none";
  if (SEASON_HINT_WARN.includes(live.seasonHint)) return "warn";
  return live.snowDepthCm >= 0 || live.snowPct >= 0 ? "snow" : "season";
}


export type NextVariant = "sign" | "unlinked" | "lodge" | "lift" | "run" | "done";

/** Footer idle text: no sign anywhere -> sign. Not linked shown -> unlinked. Otherwise
 *  ResortLive.nextStep (a missing live row reads "done"). */
export function nextVariant(hasSign: boolean, unlinkedShown: boolean, live: ResortLive | null): NextVariant {
  if (!hasSign) return "sign";
  if (unlinkedShown) return "unlinked";
  switch (live ? live.nextStep : NEXT_STEP.Done) {
    case NEXT_STEP.Lodge: return "lodge";
    case NEXT_STEP.Lift: return "lift";
    case NEXT_STEP.Run: return "run";
    default: return "done";
  }
}

export type Line1Variant = "run" | "lift" | "cost" | "name";

function known(n: number | undefined): n is number {
  return typeof n === "number" && Number.isFinite(n) && n >= 0;
}

export const RUN_ITEMS: ReadonlySet<BuildItemId> = new Set<BuildItemId>(["runNatural", "runGroomed", "runSnowmaking", "runNight", "runCatTrack"]);
/** The Build items that start the lift line tool (kind "line", buildItems.ts), one per lift type. */
const BUILD_LINE_ITEMS: ReadonlySet<BuildItemId> = new Set<BuildItemId>(["lift", "liftDetachable", "liftGondola", "liftTram", "liftTbar"]);

/** The Quick runs "N lines dropped: A, B, C" line. It holds the total of QuickRunsState.rejects and its top three buckets (n > 0, most first,
 *  ties by bucket order). Fewer than 2 dropped lines say nothing worth a line: top is then empty. Any input answers (junk counts are 0). */
export function rejectSummary(rejects: readonly number[] | null | undefined): { total: number; top: Array<{ bucket: number; n: number }> } {
  const rows: Array<{ bucket: number; n: number }> = [];
  let total = 0;
  for (let i = 0; i < QUICK_REJECT_BUCKETS; i++) {
    const v = rejects ? rejects[i] : 0;
    const n = typeof v === "number" && Number.isFinite(v) && v > 0 ? Math.floor(v) : 0;
    total += n;
    if (n > 0) rows.push({ bucket: i, n });
  }
  if (total < 2) return { total, top: [] };
  rows.sort((a, b) => b.n - a.n || a.bucket - b.bucket);
  return { total, top: rows.slice(0, 3) };
}

/** The Resort Planner's steps in order. Trees come before Lifts: a lift line fells the trees in its corridor
 *  when it builds (LiftLineToolSystem.Trees.cs), and the tree filler leaves only runs free, so trees planted after the lifts grow back
 *  into the lift lines. */
export const PLANNER_STEPS = ["region", "scan", "build", "trees", "lifts"] as const;
export type PlannerStep = typeof PLANNER_STEPS[number];

/** What the step strip reads (QuickRunsState and its sheet, flattened so the rule stays pure). */
export interface PlannerStepInput {
  phase: string;
  corners: number;
  /** Runs of the planner's last build that Undo removes (QuickRunsState.batchRuns). */
  batchRuns: number;
  treesPlanted: boolean;
  treeJob: boolean;
  liftsToBuild: number;
  liftsRunning: boolean;
  liftsStarted: boolean;
}

/** The index in PLANNER_STEPS of the step to do next (the strip highlights it; the steps before it read as done).
 *  PLANNER_STEPS.length = every step done. A scan or a build in flight is its own step. In the Region phase: the lift queue running is
 *  Lifts. A region that holds the run build (its Undo is open, or the planner came back from the lift build with its region: 3 corners and
 *  a lift started; the Undo ended with that close) goes on with Trees (while a tree job runs, and until trees were planted or a lift was started), then Lifts while lifts
 *  are left to build, else done. A region without a build: under 3 corners Region, else Scan. */
export function plannerStepIndex(s: PlannerStepInput): number {
  const at = (step: PlannerStep): number => PLANNER_STEPS.indexOf(step);
  if (s.phase === "Scanning") return at("scan");
  if (s.phase === "Preview" || s.phase === "Emitted" || s.phase === "Retry") return at("build");
  if (s.liftsRunning) return at("lifts");
  if (s.batchRuns > 0 || (s.corners >= 3 && s.liftsStarted)) {
    if (s.treeJob || (!s.treesPlanted && !s.liftsStarted)) return at("trees");
    return s.liftsToBuild > 0 ? at("lifts") : PLANNER_STEPS.length;
  }
  return s.corners < 3 ? at("region") : at("scan");
}

/** WHICH tool is active: "quick" (Quick runs), "lift" (the lift line tool), else the id of the active Build item ("" = none). Quick runs
 *  and the lift tool win over a Build item. Their own tools run while the item that started them can still read active. */
export function activeToolKey(items: readonly BuildItem[] | null | undefined, quickActive: boolean | null | undefined,
  liftActive: boolean | null | undefined): string {
  if (quickActive === true) return "quick";
  if (liftActive === true) return "lift";
  for (const it of items ?? []) if (it && it.active === true && isBuildItemId(it.id)) return it.id;
  return "";
}

/** The Hub view a tool key shows its info on: run items, the cat track and Quick runs -> "runs". Lift line items and the lift tool ->
 *  "lifts". Anything else (buildings, stations, fence, none) has no view of its own (null). */
export function toolView(key: string): "runs" | "lifts" | null {
  if (key === "quick") return "runs";
  if (key === "lift") return "lifts";
  if (!isBuildItemId(key)) return null;
  if (RUN_ITEMS.has(key)) return "runs";
  return BUILD_LINE_ITEMS.has(key) ? "lifts" : null;
}

/** The tab follow selects the active tool's view only when the tool key CHANGES to one with a view. Examples: run tool -> other run tool,
 *  run tool -> lift tool. The same tool staying active selects nothing (the player may have left the view on purpose). `seen` = the key last
 *  seen. The caller keeps it.
 *  `hold` (the lift build queue runs): the queue opens the lift tool for each line itself, and the Resort Planner's lift block (progress
 *  line, Stop) is in the Runs view, so a change to the lift tool selects nothing and is NOT remembered. When the hold ends and that tool
 *  is still active (a line waits for the player), the follow runs then. A change to a tool without a view or to none is remembered as ever. */
export function toolTabFollow(seen: string, key: string, hold = false): { select: "runs" | "lifts" | null; seen: string } {
  if (hold && key !== seen && toolView(key) === "lifts") return { select: null, seen };
  return { select: key !== seen ? toolView(key) : null, seen: key };
}

/** Footer line 1 of a tile, by the item's KIND (buildItems.ts BuildItemMeta.kind). Runs with
 *  a base fee and a per-ha fee -> run. A line of any lift type with a per-km cost -> lift. Anything else with a cost
 *  (sign, lodge tiers, school, patrol huts, stations) -> cost. Otherwise the name alone (an unknown kind included). */
export function line1Variant(kind: string | undefined, item: BuildItem): Line1Variant {
  if (kind === "run") return known(item.price) && known(item.pricePerHa) ? "run" : "name";
  if (kind === "line") return known(item.costPerKm) ? "lift" : "name";
  return known(item.cost) ? "cost" : "name";
}


/** One build-table row as the family rules read it: buildItems.ts BuildItemMeta (BUILD_ITEMS) is passed in, because this
 *  file imports values only from ../bindings. */
export interface PickerMeta {
  id: string;
  kind: string;
  liftType: string;
}

function sentIdSet(items: readonly BuildItem[] | null | undefined): Set<string> {
  const s = new Set<string>();
  for (const it of items ?? []) if (it && typeof it.id === "string") s.add(it.id);
  return s;
}

function isLiftKind(kind: string): boolean {
  return kind === "station" || kind === "line";
}

/** The build half's five families, ONE labeled row in this order. The lift
 *  type is no family: Lifts holds Base / Top / Lift line, and the dock's Type row picks the type (liftTileType). Safety holds
 *  the patrol huts, the snow shed and the fence. The Welcome Sign has no tile (the area list's "New ski area" row and the Start card). */
export type BuildFamily = "lifts" | "trails" | "lodges" | "services" | "safety";
export const BUILD_FAMILIES: readonly BuildFamily[] = ["lifts", "trails", "lodges", "services", "safety"];

/** The family of an item KIND (and lift type for stations and lines): stations and lines of a known lift type -> lifts, runs -> trails, the
 *  lodge tiers -> lodges, the bus depot and the school -> services, the patrol huts, the snow sheds and the fence -> safety. Null for the
 *  sign (no tile), and for a kind or lift type this bundle does not know. */
export function familyOfKind(kind: string | undefined, liftType = ""): BuildFamily | null {
  switch (kind) {
    case "station": case "line": return LIFT_TYPE_IDS.indexOf(liftType) >= 0 ? "lifts" : null;
    case "run": return "trails";
    case "lodge": return "lodges";
    case "depot": case "school": case "operations": return "services";
    case "patrol": case "cannon": case "shed": case "fence": return "safety";
    default: return null;
  }
}

export function familyOfItem(id: string | null | undefined, meta: readonly PickerMeta[]): BuildFamily | null {
  if (!id) return null;
  for (const m of meta ?? []) if (m && m.id === id) return familyOfKind(m.kind, m.liftType);
  return null;
}

/** The lift types whose station AND line items C# all SENT. A half-imported type (stations first) is not offered, so it cannot invite a
 *  fixed-grip line between detachable stations. */
export function completeLiftTypes(items: readonly BuildItem[] | null | undefined, meta: readonly PickerMeta[]): Set<string> {
  const sent = sentIdSet(items);
  const count = new Map<string, { total: number; sent: number }>();
  for (const m of meta ?? []) {
    if (!m || !isLiftKind(m.kind) || !m.liftType) continue;
    let c = count.get(m.liftType);
    if (!c) { c = { total: 0, sent: 0 }; count.set(m.liftType, c); }
    c.total++;
    if (sent.has(m.id)) c.sent++;
  }
  const out = new Set<string>();
  count.forEach((c, t) => { if (c.total > 0 && c.sent === c.total) out.add(t); });
  return out;
}

/** The ids the build half draws: every SENT id of the table that has a family, except the station and line items of a half-imported
 *  lift type. */
export function visibleIds(items: readonly BuildItem[] | null | undefined, meta: readonly PickerMeta[]): Set<string> {
  const sent = sentIdSet(items);
  const complete = completeLiftTypes(items, meta);
  const out = new Set<string>();
  for (const m of meta ?? []) {
    if (!m || !sent.has(m.id) || !familyOfKind(m.kind, m.liftType)) continue;
    if (isLiftKind(m.kind) && !complete.has(m.liftType)) continue;
    out.add(m.id);
  }
  return out;
}

/** The families that hold at least one tile: a drawn item's family, plus `extra` (the Trails family's tool tiles on the ok panel). A family
 *  without tiles still draws in the grid (one fixed row of 5), dimmed and inert. */
export function familiesWithTiles(visible: ReadonlySet<string>, meta: readonly PickerMeta[], extra: readonly BuildFamily[] = []): Set<BuildFamily> {
  const out = new Set<BuildFamily>(extra);
  visible.forEach((id) => { const f = familyOfItem(id, meta); if (f) out.add(f); });
  return out;
}

/** The three snow shed widths draw as ONE Safety tile, and the dock's Width row switches the width. The tile stands for the
 *  running shed, else the last shed started (hubState.shedLast$), else the 16 m shed, else the first one sent. Null when none is sent. */
export const SHED_DEFAULT = "snowShed16";
export function shedTileId(ids: readonly string[], activeId: string | null, last: string | null): string | null {
  return oneTileId(ids, activeId, last, SHED_DEFAULT);
}

/** The same for the fences: the safety net and the rope line draw as ONE Safety tile, the dock's Type row switches (hubState.fenceLast$). */
export const FENCE_DEFAULT = "safetyFence";
export function fenceTileId(ids: readonly string[], activeId: string | null, last: string | null): string | null {
  return oneTileId(ids, activeId, last, FENCE_DEFAULT);
}

function oneTileId(ids: readonly string[], activeId: string | null, last: string | null, first: string): string | null {
  if (ids.length === 0) return null;
  if (activeId && ids.indexOf(activeId) >= 0) return activeId;
  if (last && ids.indexOf(last) >= 0) return last;
  return ids.indexOf(first) >= 0 ? first : ids[0];
}

/** The lift type the Lifts tiles stand for. The type of the lit lift item, else the type last started
 *  (hubState.liftTypeLast$), else the first complete type in LIFT_TYPE_IDS order. `types` = the complete types (visibleIds), in any order.
 *  Null when no type is complete. */
export function liftTileType(types: readonly string[], activeType: string | null, last: string | null): string | null {
  if (activeType && types.indexOf(activeType) >= 0) return activeType;
  if (last && types.indexOf(last) >= 0) return last;
  for (const t of LIFT_TYPE_IDS) if (types.indexOf(t) >= 0) return t;
  return null;
}

/** The Lifts tiles of one type: the lift first, then Parts, and the single stations behind it. `ids` = the type's drawn items. */
export function liftTiles<T extends string>(ids: readonly T[], open: boolean): (T | "liftParts")[] {
  const line = ids.filter((id) => BUILD_LINE_ITEMS.has(id as unknown as BuildItemId));
  const stations = ids.filter((id) => !BUILD_LINE_ITEMS.has(id as unknown as BuildItemId));
  if (stations.length === 0) return line;
  return [...line, "liftParts", ...(open ? stations : [])];
}

/** The Type row is locked while the lift tool's line has its type from a standing station, and in the build steps. On open ground another
 *  type keeps the line's ends (C# LiftLineToolSystem.ChangeType), so the player compares the types on one line. */
export function liftTypeLocked(liftToolActive: boolean, typeFree: boolean): boolean {
  return liftToolActive && !typeFree;
}

/** The lit chip of the Type row. The lit build item when there is one (a tile or a lift's Edit started the tool), else
 *  the chip of the type the lift tool reports (liftLine.type: the base station's type once a line starts; the tool opened by its key has no
 *  lit item). Null while the key-opened tool has no base yet: it takes any station, so no chip is true. `chips` = [item id, lift type]. */
export function liftTypeChip(activeId: string | null, chips: readonly (readonly [string, string])[], toolType: string): string | null {
  if (activeId) return activeId;
  if (!toolType) return null;
  for (const [id, type] of chips) if (type === toolType) return id;
  return null;
}

/** The item a Type chip starts: the lit lift item's role (base station, top station or line) in the chosen type. The ids follow
 *  baseStation{Suffix} / topStation{Suffix} / lift{Suffix} (BUILD_ITEMS). Null when that type has no such item. */
export function liftItemOfType(meta: readonly PickerMeta[], role: "base" | "top" | "line", type: string): string | null {
  for (const m of meta ?? []) {
    if (!m || m.liftType !== type) continue;
    if (role === "line" ? m.kind === "line" : m.kind === "station" && m.id.indexOf(role === "base" ? "baseStation" : "topStation") === 0) return m.id;
  }
  return null;
}

/** The family an idle NEXT line points at (null = "done" / "unlinked" / "sign": no opinion; the Start card holds the sign). */
export function familyOfNext(next: NextVariant, has?: ReadonlySet<BuildFamily>): BuildFamily | null {
  switch (next) {
    case "lodge": return "lodges";
    case "run": return "trails";
    case "lift": return "lifts";
    default: return null;
  }
}

/** The family in force: the remembered one while it has tiles, else the family the idle NEXT line points at, else the first with tiles
 *  ("" = none has tiles). */
export function effectiveFamily(stored: string | null | undefined, next: NextVariant, has: ReadonlySet<BuildFamily>): BuildFamily | "" {
  if (stored && has.has(stored as BuildFamily)) return stored as BuildFamily;
  const n = familyOfNext(next, has);
  if (n && has.has(n)) return n;
  return BUILD_FAMILIES.find((f) => has.has(f)) ?? "";
}

/** Where the ONE dot goes: its tile (when drawn) and that tile's family (the grid shows it while the family is not the one open). */
export function dotFamily(dot: string | null | undefined, visible: ReadonlySet<string>, meta: readonly PickerMeta[]): BuildFamily | null {
  return dot && visible.has(dot) ? familyOfItem(dot, meta) : null;
}

/** A family click (direction C, the vanilla asset menu's rule): a click on the family that is open closes the build half (and ends a tool it
 *  runs: closeCancel); any other click opens it on the clicked family. Another family while a tool runs shows its tiles; the tool keeps
 *  running and its family carries the live bar. */
export function familyClick(clicked: BuildFamily, open: boolean, shown: string): { open: boolean; family: BuildFamily; cancel: boolean } {
  if (open && clicked === shown) return { open: false, family: clicked, cancel: true };
  return { open: true, family: clicked, cancel: false };
}

/** The build half's open state: always open while something it started is engaged (a build tool, the tree tool, the planner, the lift
 *  tool). A footer that cannot collapse (the contract-mismatch panel) is always open. Otherwise the stored state. A tool
 *  that ends leaves the build half open on its family's tiles (BuildStrip stores open when a tool engages). */
export function footerOpen(stored: boolean, engaged: boolean, collapsible: boolean): boolean {
  return !collapsible || engaged || stored;
}

/** What is engaged right now, as the build half reads it. */
export interface EngagedModes {
  /** The id of the lit build tile (a build tool, the lift tool with a type, the trail tool), or null. */
  activeId: string | null;
  tree: boolean;
  quickRuns: boolean;
  liftTool: boolean;
  /** The merge overlay is armed (the Lodges family's Merge tile: a tool, not a view toggle). */
  merge?: boolean;
  /** The object tool places one of our signs (signTool.active). */
  sign?: boolean;
}

/** The actions a close (a click on the open family) sends to end every engaged tool: the lit tile's launch (it returns to the
 *  default tool), the tree tool's and the planner's toggles. The lift tool lights its type's tile (C#
 *  ActiveItemIndex), so their own toggles go only when no tile is lit: a toggle after the launch would open the tool again. The
 *  merge overlay is a tool (the Merge tile), so a close disarms it. */
export type CloseCancel = "launch" | "tree" | "quickRuns" | "liftTool" | "merge" | "sign";
export function closeCancel(m: EngagedModes): CloseCancel[] {
  const out: CloseCancel[] = [];
  if (m.activeId) out.push("launch");
  if (m.tree) out.push("tree");
  if (m.quickRuns) out.push("quickRuns");
  if (!m.activeId && m.liftTool) out.push("liftTool");
  if (m.merge) out.push("merge");
  if (m.sign) out.push("sign");
  return out;
}

/** The tile row's fixed slot count: the most tiles any family draws, at least 6 (Lodges holds 6 with Merge), so a tile has one
 *  width in every family and a family change moves nothing. */
export const STRIP_MIN_SLOTS = 6;
export function stripSlots(tileCounts: readonly number[]): number {
  let slots = STRIP_MIN_SLOTS;
  for (const n of tileCounts) if (n > slots) slots = n;
  return slots;
}

/** The tool whose options the dock shows. "vanilla" = a tile that starts the game's own tool (a station, a building, the fence, a
 *  shed): the dock shows its facts. "merge" = the merge overlay armed (the Lodges family's Merge tile). "signs" = the game's object tool
 *  placing one of our signs (the Safety family's Signs tile). */
export type DockTool = "trail" | "bowl" | "park" | "catTrack" | "trees" | "planner" | "liftLine" | "vanilla" | "merge" | "signs";

export interface DockInput {
  activeId: string | null;
  /** The active tile's kind (buildItems BuildItemMeta.kind), "" when none. */
  activeKind: string;
  trail: { active: boolean; bowl: boolean; park: boolean; catTrack?: boolean };
  tree: boolean;
  quickRuns: boolean;
  liftTool: boolean;
  /** The merge overlay is armed. */
  merge?: boolean;
  /** The object tool places one of our signs (signTool.active). No build item is lit then: the sign prefabs are no build items. */
  sign?: boolean;
}

/** The engaged tool, in activeToolKey's order: the planner and the tree tool win (their own tools), then the lift tool, the trail tool (its
 *  mode: Trail, Cat track, Bowl, Park), the object tool on a sign, then any other lit tile, then the merge overlay.
 *  Null = nothing engaged. */
export function dockTool(d: DockInput): DockTool | null {
  if (d.quickRuns) return "planner";
  if (d.tree) return "trees";
  if (d.liftTool || d.activeKind === "line") return "liftLine";
  if (d.trail.active) return d.trail.park ? "park" : d.trail.bowl ? "bowl" : d.trail.catTrack ? "catTrack" : "trail";
  if (d.sign) return "signs";
  if (d.activeId) return "vanilla";
  if (d.merge) return "merge";
  return null;
}

/** The family that holds the engaged tool (its live bar while another family shows). The trail (every mode), tree and planner tools are
 *  Trails'; the lift tool (with or without a lit tile) is Lifts'; the merge overlay is Lodges'; the signs are Safety's; a tile takes its tile's
 *  family (the sign: none). */
export function dockFamily(tool: DockTool | null, activeId: string | null, meta: readonly PickerMeta[], has?: ReadonlySet<BuildFamily>): BuildFamily | null {
  if (!tool) return null;
  if (tool === "trail" || tool === "bowl" || tool === "park" || tool === "catTrack" || tool === "trees" || tool === "planner") return "trails";
  if (tool === "liftLine") return "lifts";
  if (tool === "merge") return "lodges";
  if (tool === "signs") return "safety";
  return familyOfItem(activeId, meta);
}

/** The dock's option grid (owner pick: B's labeled options inside C's fixed dock): DOCK_ROWS rows of DOCK_COLUMNS cells, each cell a label
 *  on the left and its control on the right. A cell spans 1 or 2 columns. Cells fill rows in order; a cell that does not fit the rest of a
 *  row starts the next one. Rows past DOCK_ROWS go to a second page behind the "More options (n)" fold: the fold shows that page in place
 *  of the first, so the dock never grows (never a scrollbar). */
export const DOCK_ROWS = 2;
export const DOCK_COLUMNS = 2;
export interface DockLayout {
  /** The shown rows: cell indexes. */
  rows: number[][];
  /** A second page exists: draw the fold. */
  fold: boolean;
  /** The cells on the second page (the fold's count). */
  hidden: number;
  /** Fact cells past the first page that are not drawn (a fold never holds facts alone). */
  dropped: number;
}
/** `controls` (optional, parallel to `spans`): which cells hold a control. A second page of facts alone is no page: those cells are
 *  dropped (the tile's tooltip has every fact), so "More options" always opens at least one option. */
export function dockLayout(spans: readonly number[], foldOpen: boolean, controls?: readonly boolean[]): DockLayout {
  const all: number[][] = [];
  let row: number[] = [];
  let used = 0;
  spans.forEach((s, i) => {
    const w = Math.max(1, Math.min(DOCK_COLUMNS, Math.round(s) || 1));
    if (row.length > 0 && used + w > DOCK_COLUMNS) { all.push(row); row = []; used = 0; }
    row.push(i);
    used += w;
  });
  if (row.length > 0) all.push(row);
  const first = all.slice(0, DOCK_ROWS);
  const rest = all.slice(DOCK_ROWS, DOCK_ROWS * 2);
  const hidden = rest.reduce((n, r) => n + r.length, 0);
  if (hidden === 0) return { rows: first, fold: false, hidden: 0, dropped: 0 };
  if (controls && !rest.some((r) => r.some((i) => !!controls[i]))) return { rows: first, fold: false, hidden: 0, dropped: hidden };
  return { rows: foldOpen ? rest : first, fold: true, hidden, dropped: 0 };
}

/** One key hint of the status line: a key cap (the player's chord, or a fixed key), a mouse glyph, or both (Shift + left click), then one
 *  word (a hubText KEY_WORD id). */
export interface KeyHint {
  cap: string;
  mouse: "" | "LMB" | "RMB" | "wheel";
  word: string;
}

/** The player's current keys (C# keyHints): "" = unbound. */
export interface KeyChords {
  build: string; gladeDensity: string; gladeTarget: string;
}

/** The lift tool's step (LiftLineState.state) for its hints. */
export type LiftStep = "PickBase" | "PickTop" | "Edit" | string;

/** A tool's key hints, at most KEY_HINTS_MAX: the tool's own mouse and keys. A hint whose action the player unbound is left out (it never
 *  prints a default: keys can be rebound). `picked`: a built trail is picked in the trail tool. Fixed keys (the mouse, Ctrl + wheel, Ctrl+Z, Del, Esc, 1-8) are the tools' own raw input. */
export const KEY_HINTS_MAX = 4;
export function toolKeyHints(tool: DockTool | null, keys: KeyChords, opts: { liftStep?: LiftStep; picked?: boolean } = {}): KeyHint[] {
  const k = (cap: string, mouse: KeyHint["mouse"], word: string): KeyHint => ({ cap, mouse, word });
  let out: KeyHint[];
  switch (tool) {
    case "trail":
    case "catTrack": out = [k("", "LMB", "draw"), opts.picked ? k("Del", "", "delete") : k("Ctrl", "wheel", "width"), k("", "RMB", "stepBack"), k("Ctrl+Z", "", "undo")]; break;
    case "bowl": out = [k("", "LMB", "paint"), k("Shift", "LMB", "cut"), k("Ctrl", "wheel", "size"), k("Ctrl+Z", "", "undo")]; break;
    case "park": out = [k("1-8", "", "feature"), k("", "LMB", "place"), k("", "RMB", "remove"), k("Ctrl+Z", "", "undo")]; break;
    case "trees": out = [k("", "LMB", "apply"), k(keys.gladeDensity, "", "density"), k(keys.gladeTarget, "", "target")]; break;
    case "planner": out = [k("", "LMB", "corner"), k(keys.build, "", "scan"), k("", "RMB", "back")]; break;
    case "signs": out = [k("", "LMB", "place"), k("", "RMB", "rotate"), k("Esc", "", "back")]; break;
    case "vanilla": out = [k("Esc", "", "back")]; break;   // beside the line with the name and the price
    case "liftLine":
      out = opts.liftStep === "Edit" ? [k("", "LMB", "tower"), k("", "RMB", "towerOff"), k(keys.build, "", "build"), k("Esc", "", "back")]
        : [k("", "LMB", "station"), k("Esc", "", "back")];
      break;
    default: out = [];
  }
  return out.filter((h) => h.cap !== "" || h.mouse !== "").slice(0, KEY_HINTS_MAX);
}

/** The open-fold string of a view after toggling `id` (ids joined by ","): an open fold goes, a closed one is appended. Folds
 *  never close each other. */
export function toggledFolds(current: string, id: string): string {
  const ids = current === "" ? [] : current.split(",");
  const at = ids.indexOf(id);
  if (at >= 0) ids.splice(at, 1); else ids.push(id);
  return ids.join(",");
}


export type TicketNote = "open" | "off" | "noEfficiency" | "nothingOpen" | "notKnownYet";

export function ticketNote(gate: number, price: number): TicketNote {
  if (!(price > 0) || gate === TICKET_GATE.Off) return "off";
  switch (gate) {
    case TICKET_GATE.NoEfficiency: return "noEfficiency";
    case TICKET_GATE.NothingOpen: return "nothingOpen";
    case TICKET_GATE.NotKnownYet: return "notKnownYet";
    default: return "open";
  }
}

export type TicketsRow = "off" | "last" | "est" | "unknown";

export function ticketsRow(live: ResortLive, price: number): TicketsRow {
  if (!(price > 0) || live.ticketGate === TICKET_GATE.Off) return "off";
  if (live.ticketIncomeMonth < 0) return "unknown";
  return live.ticketIncomeEstimated ? "est" : "last";
}


/** The price factor (C# SkiDayRules.PriceFullAt /
 *  PriceSpan / PriceMax). Parity: tools/test-hub-rules.js T10.1 and ResortBatch HubRulesTests H17 hold the same
 *  literal table. A change of the constants fails both and points at the hub texts. */
export const PRICE_FULL_AT = 240;
export const PRICE_SPAN = 200;
export const PRICE_MAX = 500;
/** The highest price with no effect on ski days at a worth of 1 (240 − 200 = 40). The default price is 100 (C#
 *  SkiMoneyRules.TicketPriceDefault), where the factor is 0.7. */
export const PRICE_NO_EFFECT_MAX = PRICE_FULL_AT - PRICE_SPAN;

/** What a day at the area is worth to a guest, 1..DAY_WORTH_MAX (C# SkiWorthRules.DayWorth): ResortLive.dayWorthPct as a factor. 1 while unknown. */
export const DAY_WORTH_MAX = 3;   // at the highest attraction, SCORE_MAX
export function dayWorth(live: { dayWorthPct: number } | null | undefined): number {
  return worthOf(live ? live.dayWorthPct / 100 : 1);
}
function worthOf(worth: number): number {
  return Number.isFinite(worth) && worth > 0 ? worth : 1;
}

/** The ticket a lesson is judged against (C# SkiWorthRules.JudgedTicket): the ticket, at most 200 x the worth. */
export const JUDGED_TICKET_AT_PAR = 200;
export function judgedTicket(ticket: number, worth: number): number {
  return ticket > 0 ? Math.min(ticket, Math.floor(JUDGED_TICKET_AT_PAR * worthOf(worth) + 0.5)) : ticket;
}

/** The part of the area's ticket a lesson is judged against, 0..1 (C# AreaPrice.Judged / Ticket). 1 while the worth of a day is not known. */
export function judgedShare(l: { areaTicket: number; dayWorthPct: number }): number {
  return l.areaTicket > 0 && l.dayWorthPct > 0 ? judgedTicket(l.areaTicket, dayWorth(l)) / l.areaTicket : 1;
}

/** The ticket that earns the most from ski days (C# SkiWorthRules.BestTicket): half of the price that leaves no guest. */
export function bestTicket(tolerance: number, worth: number): number {
  return Math.min(PRICE_MAX, Math.floor((PRICE_FULL_AT * worthOf(worth) + toleranceOf(tolerance)) / 2 + 0.5));
}
/** The ticket a destination pass is judged against, and a season pass for the map's own season (C# SkiWorthRules.PassTicket): the ticket, at most bestTicket. */
export function passTicket(ticket: number, tolerance = 0, worth = 1): number {
  return ticket > 0 ? Math.min(ticket, bestTicket(tolerance, worth)) : 0;
}
/** The same from the live row, which counts closed lodges too. Without a row, the ticket itself. */
export function passTicketOf(l: { passTicket: number } | null | undefined, ticket: number): number {
  return l && l.passTicket >= 0 ? l.passTicket : ticket;
}

/** The ticket a season pass is judged against (C# AreaPrice.SeasonTicket: the pass ticket x the worth of the area's season). */
export function seasonPassTicketOf(l: { passTicket: number; seasonPassTicket: number } | null | undefined, ticket: number): number {
  return l && l.seasonPassTicket >= 0 ? l.seasonPassTicket : passTicketOf(l, ticket);
}

/** The price the hub shows: city.ticketPrice once C# has sent the city (known), else -1 (unknown, "–").
 *  C# sends SkiMoneyRules.ClampTicketPrice of the Options value (0-PRICE_MAX). */
export function hubPrice(city: CityStats | null | undefined): number {
  if (!city || !city.known) return -1;
  const p = city.ticketPrice;
  return typeof p === "number" && Number.isFinite(p) && p >= 0 ? p : -1;
}

/** A price tolerance as the factor reads it: max(0, t), 0 when not a finite number (C# math.max(0, tolerance)). */
function toleranceOf(tolerance: number | undefined): number {
  return typeof tolerance === "number" && Number.isFinite(tolerance) && tolerance > 0 ? tolerance : 0;
}

/** P = clamp01((240 Q + tolerance − min(price, 500)) / 200 Q): the factor on every ski-day chance (C#
 *  SkiDayRules.PriceFactor(price, tolerance, worth)), Q = `worth` (dayWorth, 1 when omitted). The tolerance is the counted lodges' price tolerance, ResortLive
 *  .priceTolerance: Luxury 40, Chalet 20, else 0. `tolerance` omitted = 0.
 *  -1 for an unknown price (negative or not finite). C# never sends one (ClampTicketPrice). C# would clamp a
 *  negative to 0 and answer 1. The difference is deliberate: the hub shows "–" instead. */
export function priceFactor(price: number, tolerance = 0, worth = 1): number {
  if (typeof price !== "number" || !Number.isFinite(price) || price < 0) return -1;
  const q = worthOf(worth);
  return Math.min(1, Math.max(0, (PRICE_FULL_AT * q + toleranceOf(tolerance) - Math.min(PRICE_MAX, price)) / (PRICE_SPAN * q)));
}

/** The factor as a whole percent for the hub (Gameface strips trailing zeros, so a percent reads cleanly). Integer
 *  math at a worth of 1: (240 + tolerance − price) × 100 / 200, rounded half up (45 → 98). −1 for an unknown price. */
export function priceFactorPct(price: number, tolerance = 0, worth = 1): number {
  if (typeof price !== "number" || !Number.isFinite(price) || price < 0) return -1;
  const q = worthOf(worth);
  return Math.round(Math.min(100, Math.max(0,
    (PRICE_FULL_AT * q + toleranceOf(tolerance) - Math.min(PRICE_MAX, price)) * 100 / (PRICE_SPAN * q))));
}

/** The highest whole price with no effect on ski days: 40 Q + tolerance. */
export function priceFullWith(tolerance: number, worth = 1): number {
  return Math.floor(PRICE_NO_EFFECT_MAX * worthOf(worth) + 1e-9) + toleranceOf(tolerance);
}

/** The guests' own budgets (C# SkiBudgetRules). A budget moves the price a guest accepts: its worth of a day is the area's x the budget, between
 *  1 and the area's worth squared. `budgets` = ResortLive.budgets: 8 steps of residents, then 8 of tourists, any scale. Empty or missing = everybody at 1. */
export const BUDGET_STEPS = 8, BUDGET_FIRST = 0.7, BUDGET_STEP = 0.1;
/** A step counts for "nobody is turned away up to" from this part of its group on. */
export const BUDGET_MIN_PART = 0.02;
export type Budgets = readonly number[] | null | undefined;
export function stepBudget(row: number): number {
  return BUDGET_FIRST + BUDGET_STEP * (row % BUDGET_STEPS);
}
export function guestWorth(worth: number, budget: number): number {
  const q = worthOf(worth);
  return Number.isFinite(budget) && budget > 0 && budget !== 1 ? Math.max(1, Math.min(q * q, q * budget)) : q;
}
/** The average of `of(budget)` over the rows [from, to), `of(1)` without any guest there. */
function overBudgets(budgets: Budgets, from: number, to: number, of: (budget: number) => number): number {
  let sum = 0, all = 0;
  for (let i = from; budgets && i < Math.min(to, budgets.length); i++) {
    all += budgets[i];
    sum += budgets[i] * of(stepBudget(i));
  }
  return all > 0 ? sum / all : of(1);
}
/** The smallest and the largest budget that a real part of the rows [from, to) has. [1, 1] without any guest there. */
export function budgetRange(budgets: Budgets, tourists: boolean): readonly [number, number] {
  const from = tourists ? BUDGET_STEPS : 0, rows = (budgets ?? []).slice(from, from + BUDGET_STEPS);
  const all = rows.reduce((s, n) => s + n, 0);
  const has = rows.map((n, i) => (all > 0 && n >= BUDGET_MIN_PART * all ? stepBudget(i) : -1)).filter((b) => b > 0);
  return has.length ? [has[0], has[has.length - 1]] : [1, 1];
}
/** The average price factor of the area's guests (C# SkiBudgetRules.MeanPriceFactor), -1 for an unknown price. */
export function guestPriceFactor(budgets: Budgets, price: number, tolerance = 0, worth = 1): number {
  return overBudgets(budgets, 0, 2 * BUDGET_STEPS, (b) => priceFactor(price, tolerance, guestWorth(worth, b)));
}
/** The highest whole price that turns no guest away: the guests with the smallest budget decide it. */
export function guestPriceFull(budgets: Budgets, tolerance: number, worth = 1): number {
  const b = Math.min(budgetRange(budgets, false)[0], budgetRange(budgets, true)[0]);
  return priceFullWith(tolerance, guestWorth(worth, b));
}
/** The same for tourist groups on an outing. */
export function guestPartyPriceFull(budgets: Budgets, tolerance: number, worth = 1): number {
  return partyPriceFullWith(tolerance, guestWorth(worth, budgetRange(budgets, true)[0]));
}
/** The ticket a household judges a season pass against (C# SkiBudgetRules.PassTicket). */
export function guestPassTicket(passTicket: number, worth: number, budget: number): number {
  const q = worthOf(worth), g = guestWorth(worth, budget);
  return g === q ? passTicket : Math.floor(passTicket * (g / q) + 0.5);
}
/** The average pass demand of the area's residents (C# SkiBudgetRules.MeanPassDemand). */
export function guestPassDemand(budgets: Budgets, passPrice: number, passTicket: number, valueLeft: number, worth = 1): number {
  return overBudgets(budgets, 0, BUDGET_STEPS, (b) => planDemand(passPrice, guestPassTicket(passTicket, worth, b), valueLeft));
}
/** A factor 0..1 as a whole percent, half up. -1 for an unknown one. */
export function factorPct(factor: number): number {
  return factor >= 0 ? Math.round(Math.round(factor * 1e6) / 1e4) : -1;
}

/** The Options slider's step for the lift ticket price (C# SkiMoneyRules.TicketPriceStep). */
export const PRICE_STEP = 5;

/** The ticket price C# stores for a sent price (C# SkiMoneyRules.SnapTicketPrice, applied to the setAreaTicket and setTicketPrice
 *  triggers): clamped to 0-PRICE_MAX and snapped to the nearest PRICE_STEP (half up). The hub sends PRICE_STOPS values, already on the
 *  step, and does not call it: it is the mirror test-hub-rules T240 checks. */
export function snapTicketPrice(price: number): number {
  const p = Math.min(PRICE_MAX, Math.max(0, Math.round(Number.isFinite(price) ? price : 0)));
  return Math.min(PRICE_MAX, Math.floor((p + PRICE_STEP / 2) / PRICE_STEP) * PRICE_STEP);
}

/** the Attraction receipt's diminishing-returns step as the factor it is (the terms' sum times this gives the group's points):
 *  terrain / terrainSum in percent, 0..100 (C#: K x sqrt(sum) / sum). -1 unless both are known and the sum is positive. */
export function diminishingPct(terrain: number, terrainSum: number): number {
  if (!(terrainSum > 0) || !(terrain >= 0) || !Number.isFinite(terrain) || !Number.isFinite(terrainSum)) return -1;
  return Math.min(100, terrain * 100 / terrainSum);
}

/** a lift that takes nobody now (Closed service, the player's Close, any closedWhy) with people still on its carriers: the
 *  Riding row says "Still riding" (they ride down or out; nobody boards). A closed gondola read "Riding 9" an hour after the close. */
export function liftStillRiding(c: { service: number; closed: boolean; closedWhy: number; chair: number } | null | undefined): boolean {
  return !!c && (c.chair | 0) > 0 && (c.service === LIFT_SERVICE.Closed || !!c.closed || c.closedWhy > LIFT_CLOSED_WHY.None);
}

/** a closed lift's walkers already out of their lodge (C# BootWalkRules.TurnsBackInLodge keeps the others inside): the On the way row
 *  says "Still on the way" (they turn back at the corral). Same closed reading as liftStillRiding. */
export function liftStillOnWay(c: { service: number; closed: boolean; closedWhy: number; way: number } | null | undefined): boolean {
  return !!c && (c.way | 0) > 0 && (c.service === LIFT_SERVICE.Closed || !!c.closed || c.closedWhy > LIFT_CLOSED_WHY.None);
}

/** Closed only for the night: outside the lift hours, or its trails have no lights and the sun is down (C# LiftClosedWhy.Dark). */
export function nightWhy(closedWhy: number): boolean {
  return closedWhy === LIFT_CLOSED_WHY.Night || closedWhy === LIFT_CLOSED_WHY.Dark;
}

/** The picked lift's In line row shows. Not on a lift closed for good today (the player's Close, its service Closing or Closed, no
 *  open trail at its top, a ruin, the night, the dark): nobody boards there and its line turns back, so a walker counted there for a moment read as
 *  a line. A lift that holds its line (a storm, debris, a timed morning opening) keeps the row: that line waits to board. */
export function liftLineRowOn(c: { service: number; closed: boolean; closedWhy: number } | null | undefined): boolean {
  if (!c) return false;
  if (c.closed || c.service === LIFT_SERVICE.Closing || c.service === LIFT_SERVICE.Closed) return false;
  return !(c.closedWhy === LIFT_CLOSED_WHY.Player || c.closedWhy === LIFT_CLOSED_WHY.NoTrail || c.closedWhy === LIFT_CLOSED_WHY.Destroyed ||
    nightWhy(c.closedWhy));
}

/** The lift row reads "Closing" (the word of its Close row) while it reads Closed and still carries riders (LiftRiderCount.service
 *  Closing), so the row and the picked lift's Close row never name two states. Storm and Debris keep their own words. */
export function liftRowClosing(shown: { status: number; word: "storm" | "debris" | null }, service: number): boolean {
  return shown.status === LIFT_STATUS.Closed && shown.word === null && service === LIFT_SERVICE.Closing;
}

/** The picked lift's riders are sightseers: a lift that runs in an area closed for the summer (the row's "sightseeing" line, liftLine2Shown).
 *  The rider rows then drop Skiing (nobody skis from it) and the foot button follows a rider. */
export function liftRidersSightseeing(summer: boolean, row: { type?: string | null; sights?: boolean } | null | undefined): boolean {
  return summer && runsInSummer(row);
}

/** the short month name rule of hubText.monthShortName. "June" -> "Jun", "Sept" -> "Sep", "Aug" stays; a name that does
 *  not start with the English three letters stays ("juin", "Mai"). A German "Juni" also reads "Jun", a short name either way. */
export function monthShortCut(name: string, english3: string): string {
  return typeof name === "string" && name.length > english3.length && name.startsWith(english3) ? english3 : name;
}

/** C# SkiMoneyRules.SightseeingFarePercent: a summer tram ride costs this share of the day ticket (test-hub-rules ties the copy). */
export const SIGHTSEEING_FARE_PERCENT = 50;

/** C# SkiMoneyRules.SightseeingFare at gate NothingOpen and a tram's lodge: half the ticket, snapped to PRICE_STEP (half up), at least
 *  one step; 0 with tickets off or unknown. */
export function sightseeingFare(ticketPrice: number): number {
  if (!(ticketPrice > 0) || !Number.isFinite(ticketPrice)) return 0;
  const p = Math.round(ticketPrice);
  const half = Math.floor((p * SIGHTSEEING_FARE_PERCENT + 50) / 100);
  return Math.max(PRICE_STEP, Math.floor((half + Math.floor(PRICE_STEP / 2)) / PRICE_STEP) * PRICE_STEP);
}

/** what the Finances price line says. "snow": as "off", in the open season: it waits for snow. "ski": the season, the demand word. "tram": summer with a tram open (only a Shuttle
 *  runs then): the ticket and the sightseeing fare. "off": summer with nothing running, nothing sells; no demand word ("some guests
 *  turned away" beside a closed hill was not true). */
export function priceLineMode(row: ResortRow | null, live: ResortLive | null): "ski" | "tram" | "off" | "snow" {
  if (!row || !todaySummer(live)) return "ski";
  const lt = liftsTile(row, live);
  return lt && lt.open > 0 ? "tram" : live && live.openSeason ? "snow" : "off";
}

/** The price slider's stops: 0 to PRICE_COARSE_FROM in PRICE_STEP, then twice that step to PRICE_MAX. 81 stops, so one stop is about 4 rem wide
 *  and the low prices stay easy to hit. A price between two stops (the Options slider has every step) keeps its place on the track (sliderPos). */
export const PRICE_COARSE_FROM = 300;
export const PRICE_STOPS: readonly number[] = stopsOf(0, PRICE_COARSE_FROM, PRICE_MAX, PRICE_STEP);

/** min to coarseFrom in steps of `step`, then in steps twice as wide to max. */
function stopsOf(min: number, coarseFrom: number, max: number, step: number): number[] {
  const out: number[] = [];
  for (let v = min; v <= max; v += v < coarseFrom ? step : 2 * step) out.push(v);
  return out;
}

/** The step and the lowest value of an area's own lesson price (C# SkiMoneyRules.LessonPriceStep). */
export const LESSON_PRICE_STEP = 5;

/** The most a lesson can cost, in default lesson prices (C# SkiMoneyRules.LessonPriceSpan). */
export const LESSON_PRICE_SPAN = 2;

/** The highest own lesson price at the area's default price (C# SkiMoneyRules.LessonPriceMax). 0 = no lessons or unknown. */
export function lessonPriceMax(normal: number): number {
  return typeof normal === "number" && Number.isFinite(normal) && normal > 0 ? LESSON_PRICE_SPAN * Math.round(normal) : 0;
}

/** The lesson slider's stops: one step to lessonPriceMax. At least two, so the dead slider still has a track. */
export function lessonPriceStops(normal: number): number[] {
  const n = Math.max(2, Math.floor(lessonPriceMax(normal) / LESSON_PRICE_STEP));
  return Array.from({ length: n }, (_, i) => (i + 1) * LESSON_PRICE_STEP);
}

/** Lesson demand, mirror of C# SkiMoneyRules.LessonFactor: (9 d - 4 p) / 5 d for the default price d, 0..1.2. Exactly 1 at the default
 *  price, 0.2 at twice it. -1 = unknown. */
export const LESSON_FACTOR_MAX = 1.2;
export function lessonFactor(price: number, normal: number): number {
  if (!(price >= 0) || !(normal >= 0) || !Number.isFinite(price) || !Number.isFinite(normal)) return -1;
  if (price === 0 || normal === 0) return 0;
  return Math.min(LESSON_FACTOR_MAX, Math.max(0, (9 * normal - 4 * price) / (5 * normal)));
}
export function lessonFactorPct(price: number, normal: number): number {
  const f = lessonFactor(price, normal);
  return f < 0 ? -1 : Math.round(f * 100);
}

/** The season pass price in money (C# SkiMoneyRules.PassPriceMin / Max / Step). 100 stops, twice the step from
 *  PASS_COARSE_FROM on (as PRICE_STOPS). */
export const PASS_PRICE_MIN = 20;
export const PASS_PRICE_MAX = 3000;
export const PASS_PRICE_STEP = 20;
/** The automatic price in day tickets and its top (C# PassAutoTickets, PassAutoMax), and what it is at the default ticket (C# PassPriceDefault). */
export const TICKET_AUTO_MIN = 100;   // the lowest automatic day ticket (C# SkiMoneyRules.AutoTicket, TicketPriceDefault)
export const PASS_AUTO_TICKETS = 6;
export const PASS_AUTO_MAX = 1200;
export const PASS_PRICE_DEFAULT = 600;
export const PASS_COARSE_FROM = 1000;
export const PASS_PRICE_STOPS: readonly number[] = stopsOf(PASS_PRICE_MIN, PASS_COARSE_FROM, PASS_PRICE_MAX, PASS_PRICE_STEP);

/** The hub's one word for a demand factor (a whole percent: priceFactorPct, passFactorPct). The exact numbers
 *  live in the docs. Bands, lowest percent of each: unaffected 100, high 85, fair 60, low 40, very low below. ("unaffected", not "full":
 *  "Demand: full" read as "the resort is full".) null = unknown (negative). */
export type DemandWord = "unaffected" | "high" | "fair" | "low" | "veryLow";
export const DEMAND_BANDS: ReadonlyArray<readonly [number, DemandWord]> = [[100, "unaffected"], [85, "high"], [60, "fair"], [40, "low"], [0, "veryLow"]];
export function demandWord(pct: number): DemandWord | null {
  if (!(pct >= 0)) return null;
  for (const [min, w] of DEMAND_BANDS) if (pct >= min) return w;
  return "veryLow";
}

/** The demand track's color at a factor percent, as [amber, red] opacities over the good green: green at 100, amber at 60
 *  (the top of "fair"), red from 20 down (a ticket of 200 at an attraction of 100 or less without a better lodge). Unknown = green. */
export function demandHeat(pct: number): readonly [number, number] {
  const drop = pct >= 0 ? Math.min(100, 100 - Math.min(100, pct)) : 0;
  return [Math.min(1, drop / 40), Math.max(0, Math.min(1, (drop - 40) / 40))];
}

/** The tooltip's example line shows only while the factor percent is under this: at 95-99 % "about 5 % fewer" adds nothing. */
export const DEMAND_EXAMPLE_BELOW = 95;

/** "about N % fewer" for a factor 0..1: round((1 − factor) × 100) to the nearest 5 (half up). −1 unknown. */
export function fewerPct(factor: number): number {
  if (!(factor >= 0)) return -1;
  return Math.round((100 - Math.min(1, factor) * 100) / 5) * 5;
}

/** Pass demand, mirror of C# SkiMoneyRules.PassFactor. A pass is judged against day tickets: every
 *  household that would buy at the share buys up to PASS_FULL_AT × the ticket price; above it each further ticket's worth takes 1/PASS_SPAN
 *  off: clamp01((12 t − p) / 8 t). 0 with no ticket price or no pass price. −1 for an unknown (not finite) input. */
export const PASS_FULL_AT = 4;
export const PASS_SPAN = 8;
export function passFactor(passPrice: number, ticketPrice: number): number {
  if (!Number.isFinite(passPrice) || !Number.isFinite(ticketPrice)) return -1;
  if (ticketPrice <= 0 || passPrice <= 0) return 0;
  return Math.min(1, Math.max(0, ((PASS_FULL_AT + PASS_SPAN) * ticketPrice - passPrice) / (PASS_SPAN * ticketPrice)));
}
export function passFactorPct(passPrice: number, ticketPrice: number): number {
  const f = passFactor(passPrice, ticketPrice);
  return f < 0 ? -1 : Math.round(f * 100);
}
/** The pass price up to which every would-be buyer buys (PASS_FULL_AT × the ticket price). */
export function passFullPrice(ticketPrice: number): number {
  return PASS_FULL_AT * Math.max(0, ticketPrice);
}

/** A pass price as C# stores it (SkiMoneyRules.ClampPassPrice): snapped to PASS_PRICE_STEP (half up), clamped to MIN..MAX. */
export function clampPassPrice(v: number): number {
  const p = Number.isFinite(v) && v > 0 ? Math.floor(v) : 0;
  return Math.min(PASS_PRICE_MAX, Math.max(PASS_PRICE_MIN, Math.floor((p + PASS_PRICE_STEP / 2) / PASS_PRICE_STEP) * PASS_PRICE_STEP));
}

/** The pass price a household pays now, 0 = nothing is sold. The live row's (C# SalePrice: 0 while an automatic price waits for the area's score). While
 *  the slider is dragged, or without a live row, the plan's. */
export function passPriceNow(l: { passNow: number } | null | undefined, win: PlanWindow | null, dragging: boolean): number {
  if (!win || (win.phase !== "opening" && win.phase !== "stepped")) return 0;
  if (!l || l.passNow < 0) return win.price;
  return l.passNow > 0 && dragging ? win.price : l.passNow;
}

/** The day ticket the automatic price counts: the one the area's pass is judged against, at most the one PASS_AUTO_MAX stands for. */
export function autoTicket(seasonTicket: number): number {
  return Math.min(PASS_AUTO_MAX / PASS_AUTO_TICKETS, seasonTicket);
}

/** The early price of the default plan at an area (C# SkiPassPlanRules.DefaultEarly): the Options price, or with 0 the automatic one, PASS_AUTO_TICKETS x
 *  the ticket its pass is judged against (seasonPassTicketOf). */
export function defaultEarly(optionsPassPrice: number, seasonTicket: number): number {
  if (optionsPassPrice > 0) return clampPassPrice(optionsPassPrice);
  return seasonTicket > 0 ? clampPassPrice(autoTicket(seasonTicket) * PASS_AUTO_TICKETS) : PASS_PRICE_DEFAULT;
}

/** The destination pass of tourist parties (C# SkiPassRules). The day fee per person is a quarter of the pass price (DEST_VISITS =
 *  PASS_FULL_AT, the residents' break-even), half up, at least 1, at most destFeeMax (DEST_FEE_MAX_PCT of the ticket). 0 with tickets off. */
export const DEST_VISITS = PASS_FULL_AT;
export const DEST_FEE_MAX_PCT = 80;
export function destFeeMax(ticketPrice: number): number {
  return !Number.isFinite(ticketPrice) || ticketPrice <= 0 ? 0 : Math.max(1, Math.floor((ticketPrice * DEST_FEE_MAX_PCT + 50) / 100));
}
export function destFee(passPrice: number, ticketPrice: number): number {
  if (!Number.isFinite(ticketPrice) || ticketPrice <= 0) return 0;
  const quarter = Math.floor((clampPassPrice(passPrice) + Math.floor(DEST_VISITS / 2)) / DEST_VISITS);
  return Math.min(destFeeMax(ticketPrice), Math.max(1, quarter));
}

/** The share of tourist parties on a destination pass, 0..1 (C# SkiPassRules.DestShare with SkiDayRules.PriceFactor(fee, tolerance, worth)):
 *  share/100 × passFactor(pass, pass ticket) × priceFactor(fee, tolerance, worth). `counted` = the live row's pass ticket (passTicketOf). 0 with passes off, tickets off or no demand. -1 unknown input. */
export function destShare(sharePct: number, passPrice: number, ticketPrice: number, tolerance = 0, worth = 1, counted = passTicket(ticketPrice, tolerance, worth)): number {
  if (!Number.isFinite(sharePct) || !Number.isFinite(passPrice) || !Number.isFinite(ticketPrice)) return -1;
  const share = Math.min(100, Math.max(0, Math.round(sharePct)));
  if (share <= 0 || ticketPrice <= 0) return 0;
  const fee = priceFactor(destFee(passPrice, ticketPrice), tolerance, worth);
  const demand = passFactor(clampPassPrice(passPrice), counted);
  if (!(fee > 0) || !(demand > 0)) return 0;
  return Math.min(1, share / 100 * demand * Math.min(1, fee));
}
/** destShare as a whole percent for the hub, -1 unknown. */
export function destSharePct(sharePct: number, passPrice: number, ticketPrice: number, tolerance = 0, worth = 1, counted = passTicket(ticketPrice, tolerance, worth)): number {
  const s = destShare(sharePct, passPrice, ticketPrice, tolerance, worth, counted);
  return s < 0 ? -1 : Math.round(s * 100);
}

/** The residents' pass sale window (C# SkiPassRules). Season months, 0 = the season's first month: 0 before, 1-2 opening at the
 *  slider price, 3-4 stepped (+SALE_STEP_PCT %, snapped to the 20 step), 5-11 closed (the winter: first arrivals pay day tickets). */
export const SALE_FIRST_MONTH = 1;
export const SALE_MONTHS = 4;
export const SALE_STEP_MONTH = 3;
export const SALE_STEP_PCT = 15;
export type SalePhase = "before" | "opening" | "stepped" | "closed";

/** A pass price after one rise (C# SkiMoneyRules.RaisePassPrice): half up, snapped to the step. A rise ends at PASS_RISE_TOP, an early price above it stays. */
export const PASS_RISE_TOP = 2000;
function raisePassPrice(passPrice: number, pct: number): number {
  const from = clampPassPrice(passPrice);
  return Math.min(clampPassPrice(Math.floor((from * (100 + pct) + 50) / 100)), Math.max(from, PASS_RISE_TOP));
}

/** The stepped pass price (C# SkiPassRules.SteppedPrice): one rise of SALE_STEP_PCT. */
export function steppedPassPrice(passPrice: number): number {
  return raisePassPrice(passPrice, SALE_STEP_PCT);
}

/** The season month 0..11 of a calendar month index 0..11 (CityStats.month) for a season starting in seasonFirstMonth 1..12
 *  (CityStats.seasonFirstMonth). -1 when either is not known. */
export function seasonMonthOf(month: number, seasonFirstMonth: number): number {
  if (!Number.isInteger(month) || month < 0 || month > 11) return -1;
  if (!Number.isInteger(seasonFirstMonth) || seasonFirstMonth < 1 || seasonFirstMonth > 12) return -1;
  return (month - (seasonFirstMonth - 1) + 12) % 12;
}

/** The sale phase of a season month (C# SkiPassRules.PhaseOf of its floor). null unknown (negative). */
export function salePhaseOf(seasonMonth: number): SalePhase | null {
  if (!Number.isInteger(seasonMonth) || seasonMonth < 0) return null;
  if (seasonMonth < SALE_FIRST_MONTH) return "before";
  if (seasonMonth < SALE_STEP_MONTH) return "opening";
  if (seasonMonth < SALE_FIRST_MONTH + SALE_MONTHS) return "stepped";
  return "closed";
}

/** The Money view's sale line: the phase now and the calendar month indexes 0..11 it names: `open` the window's first month, `stepAt` the
 *  last month at the opening price, `last` the last month of sales. Prices: `price` the opening (slider) price, `stepped` the stepped price.
 *  null while the month or the season is not known. */
export interface SaleWindow { phase: SalePhase; open: number; stepAt: number; last: number; price: number; stepped: number; }
export function saleWindow(month: number, seasonFirstMonth: number, passPrice: number): SaleWindow | null {
  const phase = salePhaseOf(seasonMonthOf(month, seasonFirstMonth));
  if (!phase) return null;
  const cal = (m0: number): number => (seasonFirstMonth - 1 + m0) % 12;
  return {
    phase, open: cal(SALE_FIRST_MONTH), stepAt: cal(SALE_STEP_MONTH - 1), last: cal(SALE_FIRST_MONTH + SALE_MONTHS - 1),
    price: clampPassPrice(passPrice), stepped: steppedPassPrice(passPrice),
  };
}

/** The rise of the stepped price over the early price in whole percent (the 20 step snap and the end of a rise at 2,000 make it differ from
 *  SALE_STEP_PCT at most stops: 100 -> 120 is +20, 2,000 does not rise). 0 when it does not rise. */
export function stepRisePct(win: SaleWindow): number {
  return win.price > 0 && win.stepped > win.price ? Math.round(((win.stepped - win.price) * 100) / win.price) : 0;
}

// ---- Per-area prices. Mirror of C# SkiPassPlanRules (gate test-hub-rules T284). ----

/** A pass plan: the early price, the rise per step, the season months on sale (one unbroken run) and the months a rise starts (bits 0..11,
 *  0 = the season's first month). */
export interface PassPlan { early: number; risePct: number; saleMask: number; riseMask: number }
export const PLAN_MONTHS = 12;
export const PLAN_MONTH_MASK = 0xfff;
export const RISE_MAX_PCT = 50;
export const RISE_STEP_PCT = 5;
export const MAX_RISES = 3;
/** The 1.0.3 calendar: on sale in season months 1-4, one rise of SALE_STEP_PCT from season month 3. */
export const DEFAULT_SALE_MASK = 0x1e;
export const DEFAULT_RISE_MASK = 1 << SALE_STEP_MONTH;
/** The rise slider's stops: 0 to 50 in steps of 5. */
export const RISE_STOPS: readonly number[] = Array.from({ length: RISE_MAX_PCT / RISE_STEP_PCT + 1 }, (_, i) => i * RISE_STEP_PCT);

/** C# SkiPassPlanRules.ClampRisePct: clamped to 0-50, snapped to the nearest 5 (half up). */
export function clampRisePct(pct: number): number {
  const p = Math.min(RISE_MAX_PCT, Math.max(0, Number.isFinite(pct) ? Math.trunc(pct) : 0));
  return Math.min(RISE_MAX_PCT, Math.floor((p + Math.floor(RISE_STEP_PCT / 2)) / RISE_STEP_PCT) * RISE_STEP_PCT);
}
/** The lowest / highest set bit of a mask (0..11), 0 for an empty mask. */
export function firstBit(mask: number): number {
  for (let m = 0; m < PLAN_MONTHS; m++) if (mask & (1 << m)) return m;
  return 0;
}
export function lastBit(mask: number): number {
  for (let m = PLAN_MONTHS - 1; m >= 0; m--) if (mask & (1 << m)) return m;
  return 0;
}
export function bitCount(mask: number): number {
  let n = 0;
  for (let m = 0; m < PLAN_MONTHS; m++) if (mask & (1 << m)) n++;
  return n;
}
/** C# SkiPassPlanRules.Sanitize: prices clamped; the sale months filled to one run (the default run when none); the rises kept inside
 *  the run, not on its first month, the first MAX_RISES of them. */
export function sanitizePlan(p: PassPlan): PassPlan {
  let sale = p.saleMask & PLAN_MONTH_MASK;
  if (sale === 0) sale = DEFAULT_SALE_MASK;
  const first = firstBit(sale), last = lastBit(sale);
  const run = ((1 << (last + 1)) - 1) & ~((1 << first) - 1);
  const rise = p.riseMask & run & ~(1 << first);
  let kept = 0, count = 0;
  for (let m = 0; m < PLAN_MONTHS && count < MAX_RISES; m++) {
    if (rise & (1 << m)) { kept |= 1 << m; count++; }
  }
  return { early: clampPassPrice(p.early), risePct: clampRisePct(p.risePct), saleMask: run, riseMask: kept };
}
/** The Options default plan (C# DefaultPlan) at the early price of defaultEarly. */
export function defaultPlan(early: number): PassPlan {
  return { early: clampPassPrice(early), risePct: SALE_STEP_PCT, saleMask: DEFAULT_SALE_MASK, riseMask: DEFAULT_RISE_MASK };
}
/** The rises started at or before season month `month`. */
export function risesBy(p: PassPlan, month: number): number {
  let n = 0;
  for (let m = 0; m <= month && m < PLAN_MONTHS; m++) if (p.riseMask & (1 << m)) n++;
  return n;
}
/** C# PriceAfter: each rise × (100 + rise) / 100, half up, snapped to the 20 step, up to 2,000 (raisePassPrice). */
export function priceAfter(p: PassPlan, rises: number): number {
  let price = clampPassPrice(p.early);
  const r = Math.min(RISE_MAX_PCT, Math.max(0, p.risePct));
  for (let k = 0; k < rises; k++) price = raisePassPrice(price, r);
  return price;
}
export function priceInMonth(p: PassPlan, month: number): number {
  return priceAfter(p, risesBy(p, month));
}
/** C# PhaseAt for a whole season month: before the run, opening in it before the first rise, stepped from the first rise, closed after. */
export function planPhaseAt(p: PassPlan, month: number): SalePhase {
  if (month < firstBit(p.saleMask)) return "before";
  if (month > lastBit(p.saleMask)) return "closed";
  return risesBy(p, month) > 0 ? "stepped" : "opening";
}

/** The month strip's state of one season month. */
export type MonthChip = "off" | "sale" | "rise";
export function monthChip(p: PassPlan, month: number): MonthChip {
  if (p.riseMask & (1 << month)) return "rise";
  return p.saleMask & (1 << month) ? "sale" : "off";
}
/** One click on a month of the strip, sanitized (the run stays unbroken):
 *  - off: the month goes on sale (the run grows to it);
 *  - on sale: a rise starts there (not on the run's first month, at most MAX_RISES), else an end of the run leaves the run;
 *  - a rise: the rise goes; at an end of the run the month also leaves the run.
 *  A one-month run keeps its month. */
export function cycleMonth(p: PassPlan, month: number): PassPlan {
  const s = sanitizePlan(p);
  const bit = 1 << month;
  const first = firstBit(s.saleMask), last = lastBit(s.saleMask);
  const atEnd = (month === first || month === last) && first !== last;
  const chip = monthChip(s, month);
  if (chip === "off") return sanitizePlan({ ...s, saleMask: s.saleMask | bit });
  if (chip === "sale") {
    if (month !== first && bitCount(s.riseMask) < MAX_RISES) return sanitizePlan({ ...s, riseMask: s.riseMask | bit });
    return atEnd ? sanitizePlan({ ...s, saleMask: s.saleMask & ~bit }) : s;
  }
  return sanitizePlan({ ...s, riseMask: s.riseMask & ~bit, saleMask: atEnd ? s.saleMask & ~bit : s.saleMask });
}

/** The setAreaPassMonths argument: saleMask | riseMask << 12 (C# SkiLiftTicketSystem.EditArea splits it). */
export function planMonthsArg(p: PassPlan): number {
  return (p.saleMask & PLAN_MONTH_MASK) | ((p.riseMask & PLAN_MONTH_MASK) << PLAN_MONTHS);
}

/** The plan C# sent for an area (`next` = the next plan, else the plan in force). null while unknown (no row, or a field below 0). */
export function planOf(l: ResortLive | null | undefined, next: boolean): PassPlan | null {
  if (!l) return null;
  const p = next
    ? { early: l.passNextEarly, risePct: l.passNextRisePct, saleMask: l.passNextSaleMask, riseMask: l.passNextRiseMask }
    : { early: l.passEarly, risePct: l.passRisePct, saleMask: l.passSaleMask, riseMask: l.passRiseMask };
  if (!(p.early > 0) || !(p.risePct >= 0) || !(p.saleMask > 0) || !(p.riseMask >= 0)) return null;
  return p;
}
/** The area's day ticket for the hub: ResortLive.areaTicket once C# sent it (0 or more), else the Options price (hubPrice, -1 unknown). */
export function areaTicketOf(l: ResortLive | null | undefined, city: CityStats | null | undefined): number {
  if (l && typeof l.areaTicket === "number" && Number.isFinite(l.areaTicket) && l.areaTicket >= 0) return l.areaTicket;
  return hubPrice(city);
}
/** The calendar month index 0..11 of a season month for a season starting in calendar month seasonFirstMonth (1..12). */
export function calendarMonthOf(seasonMonth: number, seasonFirstMonth: number): number {
  return (seasonFirstMonth - 1 + seasonMonth + 12 * 4) % 12;
}
/** The season months (bits 0..11) that overlap the climate winter [winterStart, winterEnd) in season positions. 0 unknown. */
export function winterMonthMask(winterStart: number, winterEnd: number): number {
  if (!Number.isFinite(winterStart) || !Number.isFinite(winterEnd) || !(winterEnd > winterStart)) return 0;
  let mask = 0;
  for (let m = 0; m < PLAN_MONTHS; m++) if (m + 1 > winterStart && m < winterEnd) mask |= 1 << m;
  return mask;
}

/** C# SkiPassPlanRules.Demand with value left s 0..1: PassFactor at s = 1; else the price over s against the ticket, × s. */
export function planDemand(passPrice: number, ticketPrice: number, valueLeft: number): number {
  if (!Number.isFinite(valueLeft)) return 0;
  if (valueLeft >= 1) return passFactor(passPrice, ticketPrice);
  if (!(valueLeft > 0) || !(ticketPrice > 0) || !(passPrice > 0)) return 0;
  const ts = ticketPrice * valueLeft;
  const f = ((PASS_FULL_AT + PASS_SPAN) * ts - passPrice) / (PASS_SPAN * ts);
  return Math.min(1, Math.max(0, f)) * valueLeft;
}

/** The Money view's sale line of a plan: the phase in this season month, the calendar months it names (`open` the run's first month,
 *  `through` the last month at the current price, `last` the run's last month), `price` the price now (the early price before the run),
 *  `next` the price after the next rise (0 none) and `risePct` the price now over the early price in whole percent. */
export interface PlanWindow { phase: SalePhase; open: number; through: number; last: number; price: number; next: number; risePct: number }
export function planWindow(p: PassPlan, seasonMonth: number, seasonFirstMonth: number): PlanWindow | null {
  if (!Number.isInteger(seasonMonth) || seasonMonth < 0 || seasonMonth >= PLAN_MONTHS) return null;
  if (!Number.isInteger(seasonFirstMonth) || seasonFirstMonth < 1 || seasonFirstMonth > 12) return null;
  const phase = planPhaseAt(p, seasonMonth);
  const first = firstBit(p.saleMask), last = lastBit(p.saleMask);
  const at = Math.min(last, Math.max(first, seasonMonth));
  const price = priceInMonth(p, at);
  let through = last, next = 0;
  for (let m = at + 1; m <= last; m++) {
    if (p.riseMask & (1 << m)) { through = m - 1; next = priceInMonth(p, m); break; }
  }
  const early = clampPassPrice(p.early);
  const cal = (m: number): number => calendarMonthOf(m, seasonFirstMonth);
  return {
    phase, open: cal(first), through: cal(through), last: cal(last), price, next: next > price ? next : 0,
    risePct: price > early ? Math.round(((price - early) * 100) / early) : 0,
  };
}

/** Where a value sits on a slider track, 0..1, for stops in screen order (evenly spaced). A value on a stop sits on it. A
 *  value between two neighbor stops (a kind's default such as 90 m between 100 and 80) sits in between, by its value: the tightest pair
 *  that holds it (on the spacing list 90 also lies between Off and 200 m). −1 = not on the track (unknown). */
export function sliderPos(stops: readonly number[], value: number): number {
  const n = stops.length;
  if (n < 2 || !Number.isFinite(value)) return -1;
  for (let i = 0; i < n; i++) if (stops[i] === value) return i / (n - 1);
  let best = -1, span = Infinity;
  for (let i = 0; i + 1 < n; i++) {
    const a = stops[i], b = stops[i + 1];
    if ((value - a) * (value - b) < 0 && Math.abs(b - a) < span) { best = i; span = Math.abs(b - a); }
  }
  return best < 0 ? -1 : (best + (value - stops[best]) / (stops[best + 1] - stops[best])) / (n - 1);
}

/** The stop nearest to a track fraction 0..1 (clamped; not finite = 0). */
export function sliderStopAt(stops: readonly number[], frac: number): number {
  const n = stops.length;
  const f = Math.min(1, Math.max(0, Number.isFinite(frac) ? frac : 0));
  return stops[Math.round(f * (n - 1))];
}

/** The Overview's RECEIPT_PARTS line - "school" (RECEIPT_PARTS_SCHOOL, the school term shown) while the
 *  model counts a school value above 0, else "plain"; "parks" / "schoolParks" add the terrain park term while parkValue > 0. */
export function receiptPartsVariant(l: ResortLive | null): "school" | "plain" | "parks" | "schoolParks" {
  const parks = !!l && l.parkValue > 0;   // The terrain park term joins the sum while it adds something
  return l && l.schoolValue > 0 ? (parks ? "schoolParks" : "school") : parks ? "parks" : "plain";
}

/** The Money view's "Lodge spend" income row is drawn only while lodge spend earned money this month
 *  (lodgeSpendMonth > 0). -1 = unknown and 0 = the setting off: both draw nothing. */
export function lodgeSpendShown(l: ResortLive | null): boolean {
  return !!l && l.lodgeSpendMonth > 0;
}

/** The Money view's pass rows and the Guests view's pass-holder row are drawn while passes are on (the
 *  Options share above 0). They are also drawn when a pass was sold or a holder skied. */
export function passesShown(l: ResortLive | null, city: CityStats): boolean {
  if (!l) return false;
  return city.passShare > 0 || l.passesInForce > 0 || l.passesSoldSeason > 0 || l.passHoldersThisMonth > 0 || l.passHoldersLastMonth > 0;
}

/** The Money view's lesson row and the Guests view's "took a lesson" row are drawn once a lesson was taken
 *  this month or last. A working ski school and the Options share above 0 make a lesson happen. */
export function lessonsShown(l: ResortLive | null): boolean {
  return !!l && (l.lessonsThisMonth > 0 || l.lessonsLastMonth > 0);
}

/** The "Turned away by price" row once a game-sent party walked away this month or last. */
export function priceTurnedShown(l: ResortLive | null): boolean {
  return !!l && (l.priceTurnedThisMonth > 0 || l.priceTurnedLastMonth > 0);
}

/** The party price check's full-demand price (C# SkiDayRules.PartyPriceFullAt, PriceSpan): 100 Q + tolerance, so the
 *  default ticket 100 plus the best lodge's tolerance at a worth of 1. */
export const PARTY_PRICE_FULL_AT = 300;
export function partyPriceFullWith(tolerance: number, worth = 1): number {
  return Math.floor((PARTY_PRICE_FULL_AT - PRICE_SPAN) * worthOf(worth) + 1e-9) + Math.max(0, tolerance);
}

/** The residents' pass sale has stopped at the area's limit (C# SkiLiftTicketSystem.PassLimitOf, the numbers the sale itself stops by): the
 *  Money view says so in a line of its own. Only in the sale months (`win`). Not while the area has no room or the price alone leaves no
 *  buyer (limit 0), and not while either number is unknown. */
export function passesSoldOut(l: { passLimit: number; passesInForce: number } | null | undefined, win: PlanWindow | null): boolean {
  return !!l && !!win && (win.phase === "opening" || win.phase === "stepped") && l.passLimit > 0 && l.passesInForce >= l.passLimit;
}

/** The Season pass fold's heading: the passes in force and the area's limit (0 = left out: none, unknown, or passes sold before stand above
 *  it). null = not known yet. */
export function passFold(l: { passLimit: number; passesInForce: number } | null | undefined): { sold: number; max: number } | null {
  if (!l || l.passesInForce < 0) return null;
  return { sold: l.passesInForce, max: l.passLimit > 0 && l.passesInForce <= l.passLimit ? l.passLimit : 0 };
}

/** The "At the lodges" fold's heading: this month's tourists and residents, the sum of its two rows. -1 = not known yet. */
export function lodgeGuests(l: { touristsThisMonth: number; residentsThisMonth: number } | null | undefined): number {
  return l && l.touristsThisMonth >= 0 && l.residentsThisMonth >= 0 ? l.touristsThisMonth + l.residentsThisMonth : -1;
}

/** No pass is for sale because the player kept every lift closed for a full day: a limit of 0 set by the lifts (C# PassLimitOf names nothing
 *  for a limit of 0 by the price). Only in the sale months. */
export function passesNoLift(l: { passLimit: number; passLimitBy: number } | null | undefined, win: PlanWindow | null): boolean {
  return !!l && !!win && (win.phase === "opening" || win.phase === "stepped") && l.passLimit === 0 && l.passLimitBy === SKI_DAY_LIMIT.Lifts;
}

/** The "sold before the season" pass row is drawn under the season's pass row once the pre-season sale sold a pass, and only while
 *  it is a part of the season's figure: before the lifts open every pass is a pre-season pass, and the Income head, the Passes
 *  row and this row read one figure three times. */
export function presaleShown(l: ResortLive | null): boolean {
  return !!l && l.passesPreSeason > 0 && (l.passesPreSeason !== l.passesSoldSeason || l.passIncomePreSeason !== l.passIncomeSeason);
}

/** The city-income estimate row is drawn when C# sent a figure (>= 0). Also under Tourism Overhaul: the game's TouristIncome
 *  statistic keeps counting there (its tourists still start and leave through the vanilla household systems).
 *  `city` stays in the signature for the callers. */
export function cityIncomeShown(l: ResortLive | null, _city: CityStats): boolean {
  return !!l && l.cityIncomeEst >= 0;
}

/** "Tourist spending" (Overview): the area's share of the game's TouristIncome statistic, the Money view's estimate row. That
 *  statistic is money tourists bring minus money they take home (HouseholdInitializeSystem :242, HouseholdMoveAwaySystem :173), so it
 *  is their spending at city businesses, not city money: it is never added to the resort's net.
 *  null when the Money row is not drawn (no figure). */
export function touristSpendingDrawn(l: ResortLive | null, city: CityStats): number | null {
  if (!l || !cityIncomeShown(l, city)) return null;
  return l.cityIncomeEst;
}

/** The "Staying at nearby hotels" row: drawn when the area has a hotel (C# sends -1 without one). */
export function hotelShown(l: ResortLive | null): boolean {
  return !!l && typeof l.hotelGuests === "number" && l.hotelGuests >= 0;
}

/** The areas' sum is over the Options cap (the tip says so). False while the bonus is off. */
export function bonusCapped(city: CityStats): boolean {
  return city.tourismBonusCapPct > 0 && city.tourismBonusSumPct > city.tourismBonusCapPct + 0.005;
}

/** The most the stars of all areas add, above the Options cap, and what one adds (C# TourismBonusRules.StarsMaxPct, PerStarPct). */
export const BONUS_STARS_MAX = 5, BONUS_PER_STAR = 1;

/** The most the city's bonus can be. */
export function bonusMax(city: CityStats): number {
  return city.tourismBonusCapPct > 0 ? city.tourismBonusCapPct + BONUS_STARS_MAX : 0;
}

/** The area's bonus parts for the tip, in percent: base (2 when the area qualifies, else 0), lift lines x 0.25, lodge points x 0.25, its stars that
 *  count, and the open share 0..100. null without a score (-1). The numbers are TourismBonusRules' (ResortBatch TB-1). */
export function bonusParts(l: ResortLive | null): { base: number; lifts: number; lodges: number; stars: number; openPct: number } | null {
  if (!l || !(l.bonusPct >= 0) || !(l.bonusSizePct >= 0)) return null;
  const qualifies = l.bonusSizePct > 0;
  return {
    base: qualifies ? 2 : 0,
    lifts: qualifies ? 0.25 * l.bonusLiftLines : 0,
    lodges: qualifies ? 0.25 * l.bonusTierPoints : 0,
    stars: qualifies ? BONUS_PER_STAR * Math.max(0, l.bonusStars) : 0,
    openPct: l.bonusOpenSharePct,
  };
}

/** A pass is good at another area on the default plan up to this much more than it cost (C# SkiPassPlanRules.PoolPriceMarginPct). */
export const PASS_MARGIN_PCT = 25;

/** The other areas where a pass of this area at `price` is not good, though both sell the default plan: a pass costs much more there. */
export function passNotGoodAt(l: ResortLive | null, price: number, all: readonly ResortLive[]): ResortLive[] {
  if (!l || !l.planOnDefault || !(price > 0)) return [];
  return all.filter((o) => o && !sameEntity(o.sign, l.sign) && !isNullEntity(o.sign) && o.planOnDefault && o.areaTicket > 0 && o.passEarly * 100 > price * (100 + PASS_MARGIN_PCT));
}

/** The Net's eight rows of the month so far, in the
 *  Finances column's order, with their sign. C#'s invariant: Σ sign × max(0, value) over the eight = netMonth (an unknown row, -1, reads 0).
 *  The view draws them as sent. netRowsTotal is that sum for the tests (the UI never shows it: the Net row is netMonth as sent). */
export type NetRowId = "tickets" | "lodge" | "lessons" | "passes" | "lifts" | "runs" | "bus" | "buildings" | "wages";

export function netRows(l: ResortLive): Array<{ id: NetRowId; value: number; sign: 1 | -1 }> {
  return [
    { id: "tickets", value: l.ticketsThisMonth, sign: 1 },
    { id: "lodge", value: l.lodgeIncomeMonth, sign: 1 },
    { id: "lessons", value: l.lessonIncomeMonth, sign: 1 },
    { id: "passes", value: l.passIncomeMonth, sign: 1 },
    { id: "lifts", value: l.liftChargedMonth, sign: -1 },
    { id: "runs", value: l.runCostMonth, sign: -1 },
    { id: "bus", value: l.busChargedMonth, sign: -1 },
    { id: "buildings", value: l.buildingsSoFar, sign: -1 },
    { id: "wages", value: l.wagesSoFar, sign: -1 },
  ];
}

export function netRowsTotal(l: ResortLive): number {
  let s = 0;
  for (const r of netRows(l)) s += r.sign * (Number.isFinite(r.value) && r.value > 0 ? r.value : 0);
  return s;
}

/** Which of the Net's income rows the Finances view draws. Tickets: always. Lodge spend, lessons and passes sold: under their
 *  own conditions OR while the row holds money this month. So a hidden row is always 0 and the drawn rows still add up
 *  to the Net. (Lessons also show at 0 while there is no ski school. The view adds that.) */
export function netRowShown(id: NetRowId, l: ResortLive, city: CityStats): boolean {
  switch (id) {
    case "lodge": return lodgeSpendShown(l) || l.lodgeIncomeMonth > 0;
    case "lessons": return lessonsShown(l) || l.lessonIncomeMonth > 0;
    case "passes": return passesShown(l, city) || l.passIncomeMonth > 0;
    case "bus": return l.busChargedMonth > 0;   // a stop whose bus does not run has no bill
    default: return true;
  }
}

/** hubfix: the Finances tile shows the short money form from this many currency units (sign and the cent mark aside).
 *  Measured in the harness at 1080 and text scale 1.5, the tightest case: "+¢173,238" (six digits) fits, seven digits are cut. The short
 *  form is the game's own: Unit.IntegerRounded writes 1.2M / 123M with the locale's k / M strings. Under it the tile keeps the full number. */
export const MONEY_SHORT_FROM = 1000000;

/** The tile's money in the short form? Only a finite value of at least MONEY_SHORT_FROM in size. */
export function moneyShort(v: number): boolean {
  return Number.isFinite(v) && Math.abs(v) >= MONEY_SHORT_FROM;
}

/** The sign vanilla's {SIGN} argument carries (installed index.js `ed`): "-" below 0, "+" when signed and above 0, else none. Never "+" for 0. */
export function moneySign(v: number, signed: boolean): "-" | "+" | "" {
  return v < 0 ? "-" : signed && v > 0 ? "+" : "";
}

export function buildingsAndWages(live: ResortLive): number {
  return live.buildingsMonth < 0 || live.wagesMonth < 0 ? -1 : live.buildingsMonth + live.wagesMonth;
}

export function hectares(m2: number): number {
  return Number.isFinite(m2) && m2 > 0 ? m2 / 10000 : 0;
}

export type LastMonthMark = "full" | "partial" | "none";

/** A whole month counted -> "full". A since-load month C# sent (>= 0 while !lastMonthFull)
 *  -> "partial" (the Guests view says "(partial)"). Otherwise "none" ("–", GUESTS_LAST_NA). */
export function lastMonthMark(l: ResortLive | null): LastMonthMark {
  if (l && l.lastMonthFull) return "full";
  return l && l.guestsLastMonth >= 0 ? "partial" : "none";
}

// "roomLifts" / "lifts": SKI_DAY_LIMIT.Lifts (4, C# SkiDayLimit.Lifts) = the lifts' seats a day bind.
// "cutOff": SKI_DAY_STATE.CutOff, avalanche debris on the area's road (ResortLive.cutOffRoad names the street).
export type SkiDayLine = "unknown" | "off" | "signOff" | "noRun" | "noLodge" | "night" | "roomRuns" | "roomLodges" | "roomParking" | "roomLifts" | "room" | "full" | "cutOff";

/** The Guests view's one ski-day state line. Room splits by the limit that binds.
 *  An unknown state or a missing row is "unknown" ("–"). */
export function skiDayLine(l: ResortLive | null): SkiDayLine {
  if (!l) return "unknown";
  switch (l.skiDaysState) {
    case SKI_DAY_STATE.Off: return "off";
    case SKI_DAY_STATE.SignOff: return "signOff";
    case SKI_DAY_STATE.NoRun: return "noRun";
    case SKI_DAY_STATE.NoLodge: return "noLodge";
    case SKI_DAY_STATE.Night: return "night";
    case SKI_DAY_STATE.Full: return "full";
    case SKI_DAY_STATE.CutOff: return "cutOff";
    case SKI_DAY_STATE.Room:
      return l.skiDaysLimit === SKI_DAY_LIMIT.Runs ? "roomRuns" : l.skiDaysLimit === SKI_DAY_LIMIT.Lodges ? "roomLodges"
        : l.skiDaysLimit === SKI_DAY_LIMIT.Parking ? "roomParking" : l.skiDaysLimit === SKI_DAY_LIMIT.Lifts ? "roomLifts" : "room";
    default: return "unknown";
  }
}

export type SkiDayTip = "off" | "noLodge" | "runs" | "dark" | "lodges" | "parking" | "lifts" | "cutOff" | null;

/** The state line's tooltip: why it is off, what a ski-day lodge needs, or which limit binds
 *  (Room and Full); "dark": the unlit trails are closed for the dark and the lit ones are the limit. null = no tooltip (SignOff, NoRun, Night: the band or the line says why). */
export function skiDayTip(l: ResortLive | null): SkiDayTip {
  if (!l) return null;
  switch (l.skiDaysState) {
    case SKI_DAY_STATE.Off: return "off";
    case SKI_DAY_STATE.NoLodge: return "noLodge";
    case SKI_DAY_STATE.CutOff: return "cutOff";
    case SKI_DAY_STATE.Room: case SKI_DAY_STATE.Full:
      return l.skiDaysLimit === SKI_DAY_LIMIT.Runs ? (l.dark && !l.outOfHours ? "dark" : "runs") : l.skiDaysLimit === SKI_DAY_LIMIT.Lodges ? "lodges"
        : l.skiDaysLimit === SKI_DAY_LIMIT.Parking ? "parking" : l.skiDaysLimit === SKI_DAY_LIMIT.Lifts ? "lifts" : null;
    default: return null;
  }
}

/** Guests who can still come by car while parking binds: the capacity C# sends then is the guests now plus the free car room
 *  (SkiDayRules.CapacityWithParking). -1 when either number is unknown. */
export function skiDayCarRoom(l: ResortLive | null): number {
  return !l || l.skiDaysCap < 0 || l.skiDaysNow < 0 ? -1 : Math.max(0, l.skiDaysCap - l.skiDaysNow);
}

/** Walk class = sent - car - far without a car (never below 0). -1 when sent is unknown. The three classes
 *  partition Sent, so this equals the simulation's walk count. */
export function skiDayWalk(l: ResortLive | null): number {
  if (!l || !(l.skiDaysSent >= 0)) return -1;
  return Math.max(0, l.skiDaysSent - Math.max(0, l.skiDaysSentCar | 0) - Math.max(0, l.skiDaysSentNoCar | 0));
}

export type TripPlannerNote = "none" | "known" | "knownOff" | "unknown" | "unknownOff";

/** The Guests view's trip-planner note. Rules:
 *  - "" (the game's trip systems all on), null, a missing field (an older DLL) or a non-string -> "none" (no line).
 *  - TRIP_PLANNER_UNKNOWN ("?": a system is off, no known mod loaded) -> "unknown".
 *  - Any other label (a known mod's name) -> "known".
 *  - "Off" when tripPlannerBlocksSkiDays is exactly true (the game's LeisureSystem or CitizenBehaviorSystem is off: ski days
 *    do not arm, ArmVerdict.SystemOff).
 *  A label only: nothing else in the hub reads it. */
export function tripPlannerNote(city: CityStats | null | undefined): TripPlannerNote {
  const label = city ? city.tripPlanner : undefined;
  if (!city || typeof label !== "string" || label === "") return "none";
  const off = city.tripPlannerBlocksSkiDays === true;
  if (label === TRIP_PLANNER_UNKNOWN) return off ? "unknownOff" : "unknown";
  return off ? "knownOff" : "known";
}


/** Score bar (0 to SCORE_MAX): integer flex-grow of [fill, ghost, rest]. Unknown attraction -> [0, 0, SCORE_MAX]. */
export function scoreBarParts(attraction: number, full: number): [number, number, number] {
  const clamp = (x: number): number => Math.min(SCORE_MAX, Math.max(0, Math.round(x)));
  if (!(attraction >= 0)) return [0, 0, SCORE_MAX];
  const a = clamp(attraction);
  const f = Math.max(a, full >= 0 ? clamp(full) : a);
  return [a, f - a, SCORE_MAX - f];
}

/** The score bar's ticks: the attraction the stars 2 to 5 need (C# ResortStarRules.AttractionGoal), out of SCORE_MAX (C# SkiResortScore.MaxAttraction). */
export const SCORE_TICKS: readonly number[] = [50, 100, 150, 200];
export const SCORE_MAX = 300;

export type ScoreTickItem = { kind: "space"; grow: number } | { kind: "tick"; at: number } | { kind: "value"; at: number };

/** The tick row under the score bar as flex items: spaces (flex-grow in score points), the ticks
 *  and one value marker at the score (rounded, 0..max). A value on a tick replaces that tick. Unknown value (< 0, not finite): the
 *  ticks only. A space of 0 is left out. */
export function scoreTickRow(value: number, ticks: readonly number[] = SCORE_TICKS, max: number = SCORE_MAX): ScoreTickItem[] {
  const v = typeof value === "number" && Number.isFinite(value) && value >= 0 ? Math.min(max, Math.round(value)) : -1;
  const points: ScoreTickItem[] = ticks.filter((t) => t !== v).map((t): ScoreTickItem => ({ kind: "tick", at: t }));
  if (v >= 0) points.push({ kind: "value", at: v });
  points.sort((a, b) => (a as { at: number }).at - (b as { at: number }).at);
  const out: ScoreTickItem[] = [];
  let prev = 0;
  for (const p of points) {
    const at = (p as { at: number }).at;
    if (at > prev) out.push({ kind: "space", grow: at - prev });
    out.push(p);
    prev = at;
  }
  if (max > prev) out.push({ kind: "space", grow: max - prev });
  return out;
}

export type ScoreLabelCell = { kind: "gap"; grow: number } | { kind: "label"; grow: number; index: number };

/** The label row as flex cells, each label's cell centered on its tick (a
 *  centered text then sits under the tick): half-width = the room to the nearer of the row's edge or the midpoint to the next tick.
 *  50 [25, 75], 100 [75, 125], 150 [125, 175], 200 [175, 225] of 300. Gaps of 0 are left out. */
export function scoreLabelCells(ticks: readonly number[] = SCORE_TICKS, max: number = SCORE_MAX): ScoreLabelCell[] {
  const out: ScoreLabelCell[] = [];
  let prev = 0;
  ticks.forEach((t, i) => {
    const lo = i === 0 ? 0 : (ticks[i - 1] + t) / 2;
    const hi = i === ticks.length - 1 ? max : (t + ticks[i + 1]) / 2;
    const half = Math.max(0, Math.min(t - lo, hi - t));
    if (t - half > prev) out.push({ kind: "gap", grow: t - half - prev });
    out.push({ kind: "label", grow: 2 * half, index: i });
    prev = t + half;
  });
  if (max > prev) out.push({ kind: "gap", grow: max - prev });
  return out;
}

/** a receipt multiplier as a whole percent (1.15 -> 115), the Efficiency row's style. Unknown (< 0, not finite) -> -1. */
export function multiplierPct(m: number): number {
  return typeof m === "number" && Number.isFinite(m) && m >= 0 ? Math.round(m * 100) : -1;
}

/** A guest bar on a shared scale: integer flex-grow [fill, rest]. value < 0 -> [0, 1] (empty track). */
export function guestBarParts(value: number, max: number): [number, number] {
  const m = Math.max(1, Math.round(max));
  if (!(value >= 0)) return [0, 1];
  const v = Math.min(m, Math.round(value));
  return [v, m - v];
}

/** How far a lodge (and a merged building) may stand from the area's trails and lift stations to count (C# SkiDayRules.SlopesideMaxM =
 *  MergeRules TooFar; test-hub-rules T-units checks the copy). The hub shows it in the player's length unit (numArg, Unit.Length). */
export const SLOPESIDE_M = 800;

/** The other rule distances the hub text states, each a copy of the C# constant that enforces it (test-hub-rules T-units.3 checks every
 *  copy). The texts carry a placeholder and show them in the player's unit: numArg(..., Unit.Length), the lift's top margin Unit.Height. */
export const RULE_DIST_M = {
  /** a lodge's car spaces count within this (C# SkiParkingRules.RadiusM) */
  parking: 600,
  /** a guest walks to a lodge up to this, farther takes a car (C# SkiDayRules.WalkMaxM) */
  walk: 900,
  /** a summit lodge is lift-served within this of a working lift's top (C# SkiCatalog.Ladder.SummitServedRadiusM) */
  summitLift: 300,
  /** or within this of a served trail (C# SkiCatalog.Ladder.SummitRunRadiusM) */
  summitTrail: 100,
  /** a lift reaches a trail top within this of its line (C# SkiCatalog.FixedGrip.ServeRadiusM, every along-line lift type) */
  liftServe: 150,
  /** and at most this above the top station, a height (C# SkiCatalog.FixedGrip.TopMarginM) */
  liftTopMargin: 15,
  /** a cat track this near an off-road lodge's middle is in its base area and links to it (C# BaseAreaRules.OutlineM) */
  catTrackLink: 125,
  /** a patrol building covers trail tops within this (C# SkiCatalog.Patrol.RadiusM) */
  patrol: 1000,
  /** an avalanche cannon covers a start zone within this (C# AvalancheCannonRules.ReachM) */
  cannon: 150,
  /** the slope colors' radius around the cursor (C# SkiSlopeOverlaySystem.Tuning.RadiusM) */
  slopeOverlay: 300,
  /** The widest square region the Resort Planner scans on a vanilla map (C# PlanGeometry.MaxScanSideM; QUICK_STATUS[TooLarge]) */
  plannerScanSide: 10000,
  /** the deepest cut or fill of a trail's regrade (C# TrailRegrade.MaxDepthM) */
  regradeDepth: 12,
  /** people who live within this walk of a Ski Bus Stop take the bus (C# SkiBusCardRules.WalkM) */
  busWalk: 500,
  /** parking spaces within this of a Ski Bus Station count for people who drive to it (C# SkiBusParkRules.SpacesM) */
  busParking: 150,
} as const;

/** The gas an avalanche cannon burns for one trail on one morning (C# AvalancheCannonRules.GasPerTrail). */
export const CANNON_GAS = 150;

/** How far a lift station may be from a lodge for skiers to lunch there (C# SkiLunchRules.LinkM, test-hub-rules T-lunch checks the copy). */
export const LUNCH_LINK_M = 200;

// ---- Mountain hazards in the hub ----------------------------------------------------------------------------------------------

/** How far a patrol hut or HQ reaches to a trail's top (C# PatrolCoverageRules.RadiusM = SkiCatalog.Patrol.RadiusM; test-hub-rules T-haz checks the copy). */
export const PATROL_RADIUS_M = 1000;
/** The trail area one patrol hut covers, in hectares (C# PatrolCoverageRules.HutHa). An HQ covers twice as much (HqHa = 24). */
export const PATROL_HUT_HA = 12;

/** The danger words in C#'s order (AvalancheRules.DangerLevel): the HUB_LOC key names. */
export const DANGER_WORDS: readonly ("dangerLow" | "dangerModerate" | "dangerConsiderable" | "dangerHigh" | "dangerExtreme")[] =
  ["dangerLow", "dangerModerate", "dangerConsiderable", "dangerHigh", "dangerExtreme"];

/** The area's danger word index 0..4, or -1 = no word (switch off, nothing that can slide, before the first pass). The Today row shows with
 *  the Mountain hazards switch, a dash without a word. */
export function dangerShown(l: { hazardsOn: boolean; dangerLevel: number } | null | undefined): number {
  return l && l.hazardsOn && l.dangerLevel >= 0 && l.dangerLevel < DANGER_WORDS.length ? l.dangerLevel : -1;
}

/** What the shown danger comes from (ResortLive.dangerCause), or "none": the word stands alone. */
export function dangerCause(l: { hazardsOn: boolean; dangerLevel: number; dangerCause: number } | null | undefined): "snow" | "warm" | "none" {
  if (!l || dangerShown(l) < 0) return "none";
  return l.dangerCause === DANGER_CAUSE.NewSnow ? "snow" : l.dangerCause === DANGER_CAUSE.WarmSpell ? "warm" : "none";
}

/** How hard it snows now, by SNOW_NOW index (SnowReport.summitSnowNow / baseSnowNow): the HUB_LOC key names. */
export const SNOW_NOW_WORDS: readonly ("snowNowNone" | "snowNowLight" | "snowNowSteady" | "snowNowHeavy")[] =
  ["snowNowNone", "snowNowLight", "snowNowSteady", "snowNowHeavy"];

/** Where the game's panel of the open info view stands (index.js game-main-screen, active-infoview-panel): at the left edge, beside the info
 *  view menu while that is open, or nowhere (a panel in the middle of the screen, photo mode, a selected object's panel in its place).
 *  `panelType` is the __Type of game.activeGamePanel$. */
export function infoviewPanelSpot(panelType: string | null, blocking: boolean, objectPanel: boolean): "left" | "menu" | "none" {
  if (blocking || panelType === "Game.UI.InGame.PhotoModePanel") return "none";
  if (panelType === "Game.UI.InGame.InfoviewMenu") return "menu";
  return objectPanel ? "none" : "left";
}

/** A drawn box in window px. */
export interface SideBox { left: number; top: number; right: number; bottom: number }

/** Where a side card stands, in px from its container. top null: the stylesheet's. maxWidth null: no limit. */
export interface SidePlace { left: number; top: number | null; maxWidth: number | null }

/** The gap between the game's panels, its own number (rem). */
export const SIDE_GAP_REM = 6;
/** The game's toolbar at the bottom of the screen with some air (rem). */
export const SIDE_BOTTOM_REM = 120;

/** The part of a card's least width that will do when no better place is left. */
export const SIDE_TIGHT = 0.7;

/** The place of a card beside the game's selected-info panel (SideCard.tsx). It never covers that panel.
 *  1. Right of it, no wider than the free space up to the hub, when at least `minPx` is free there.
 *  2. Under it, when that is free down to the toolbar.
 *  3. Right of it in the space there is, down to SIDE_TIGHT of `minPx`: more rows wrap.
 *  4. Right of it at full width: the hub is drawn over the card. */
export function sideCardPlace(panel: SideBox, hub: SideBox | null, root: SideBox, heightPx: number, minPx: number, remPx: number): SidePlace {
  const gap = SIDE_GAP_REM * remPx;
  const free = (left: number, top: number): number => {
    const inWay = hub !== null && hub.right > left && hub.top < top + heightPx && hub.bottom > top;
    return Math.min(root.right, inWay ? hub.left : root.right) - gap - left;
  };
  const beside = panel.right + gap, room = free(beside, panel.top);
  if (room >= minPx) return { left: beside - root.left, top: null, maxWidth: room };
  const under = panel.bottom + gap, roomUnder = free(panel.left, under);
  if (roomUnder >= minPx && under + heightPx <= root.bottom - SIDE_BOTTOM_REM * remPx) {
    return { left: panel.left - root.left, top: under - root.top, maxWidth: roomUnder };
  }
  return { left: beside - root.left, top: null, maxWidth: room >= SIDE_TIGHT * minPx ? room : null };
}

/** The width of the game's info view menu (rem): one row per group, 32rem buttons with 1.5rem on both sides, 10rem at both row ends
 *  (index.css .button_FBo, .item_IYJ, .row_B8G). It does not grow with the text scale. */
export function infoviewMenuRem(infoviews: readonly { group: number }[] | null | undefined): number {
  const perGroup = new Map<number, number>();
  for (const v of infoviews ?? []) perGroup.set(v.group, (perGroup.get(v.group) ?? 0) + 1);
  return 20 + 35 * Math.max(0, ...Array.from(perGroup.values()));
}

/** The reason words beside a lift's Closing / Closed (LiftClosedWhy NoTrail, Destroyed, Debris, Opening, Storm): the HUB_LOC key names. */
export const LIFT_WHY_WORDS: readonly ("liftWhyNoTrail" | "liftWhyDestroyed" | "liftWhyDebris" | "liftWhyOpening" | "liftWhyStorm")[] =
  ["liftWhyNoTrail", "liftWhyDestroyed", "liftWhyDebris", "liftWhyOpening", "liftWhyStorm"];

/** LiftRiderCount.closedWhy -> the index into LIFT_WHY_WORDS, or -1 = no reason word (None, or the player's own Close: its check box says it). */
export function liftWhyIndex(closedWhy: number): number {
  return closedWhy === LIFT_CLOSED_WHY.NoTrail ? 0 : closedWhy === LIFT_CLOSED_WHY.Destroyed ? 1 : closedWhy === LIFT_CLOSED_WHY.Debris ? 2
    : closedWhy === LIFT_CLOSED_WHY.Opening ? 3 : closedWhy === LIFT_CLOSED_WHY.Storm ? 4 : -1;
}

/** The Mountain section's coverage row: shown while the switch is on and the system has a share (0..100). -1 = no row. In summer the patrol
 *  buildings are closed: a share of 0 is no gap to fill then, so there is no row. */
export function patrolShown(l: { hazardsOn: boolean; patrolCoveragePct: number } | null | undefined, summer: boolean): number {
  return l && l.hazardsOn && l.patrolCoveragePct >= (summer ? 1 : 0) ? Math.min(100, l.patrolCoveragePct) : -1;
}

// ---- The Lodge seats fold ---------------------------------------------------------------------------------------------------

/** A seat row's bar: integer flex-grow [fill, rest]. The fill is the people inside, clamped at the seats (over full is a full bar: the value
 *  says it). Unknown people inside (-1) or no seats (0, -1) give an empty track [0, 1]. */
export function seatBarParts(inside: number, seats: number): [number, number] {
  if (!(seats > 0) || !(inside >= 0) || !Number.isFinite(seats) || !Number.isFinite(inside)) return [0, 1];
  const total = Math.round(seats);
  const fill = Math.min(total, Math.round(inside));
  return [fill, total - fill];
}

/** The share of the seats taken, in whole percent (half rounds up), over full included (112 of 100 = 112). -1 = unknown (people inside
 *  unknown, or no seats). */
export function seatPercent(inside: number, seats: number): number {
  if (!(seats > 0) || !(inside >= 0) || !Number.isFinite(seats) || !Number.isFinite(inside)) return -1;
  return Math.floor((200 * inside + seats) / (2 * seats));
}

/** The fold header's total: the people inside over the seats of the rows whose people inside are known. -1 / -1 while none is known. */
export function seatTotals(rows: readonly LodgeSeatRow[] | null | undefined): { inside: number; seats: number } {
  let inside = 0, seats = 0, known = 0;
  for (const r of rows ?? []) {
    if (!r || !(r.inside >= 0) || !(r.seats > 0)) continue;
    inside += r.inside;
    seats += r.seats;
    known++;
  }
  return known > 0 ? { inside, seats } : { inside: -1, seats: -1 };
}

/** Which lines a seat row's tooltip shows, in order (the view renders each branch's own <LocText>). A line whose number is -1 is skipped,
 *  never a fake 0. "overFull" and "lever" show while the lodge is over full now or was at its fullest today. A lodge that takes no arrivals
 *  (the Hut, the Summit) says one of three things: "noArrivals" while skiers may lunch there (a lift station is within reach),
 *  "noLink" with its "lunchLever" while none is, "noArrivalsOff" while the lunch break is off in Options. "lunches" shows with the lunch
 *  break on and a lodge that has a link or has served a lunch today. */
export interface SeatTipParts {
  full: boolean;
  split: boolean;
  lunches: boolean;
  fullest: boolean;
  sinceLoad: boolean;
  perMonth: boolean;
  overFull: boolean;
  lever: boolean;
  noArrivals: boolean;
  noArrivalsOff: boolean;
  noLink: boolean;
  lunchLever: boolean;
}

export function seatOverFull(r: LodgeSeatRow): boolean {
  return r.seats > 0 && (r.inside > r.seats || r.fullest > r.seats);
}

export function seatTipParts(r: LodgeSeatRow): SeatTipParts {
  const fullest = r.fullest >= 0 && r.fullestMin >= 0;
  const over = seatOverFull(r);
  return {
    full: seatPercent(r.inside, r.seats) >= 0,
    split: r.inside >= 0 && r.skiers >= 0,
    lunches: r.lunchOn && r.lunches >= 0 && (r.lunchLink || r.lunches > 0),
    fullest,
    sinceLoad: fullest && r.sinceLoad,
    perMonth: r.perMonth >= 0,
    overFull: over,
    lever: over,
    noArrivals: !r.road && r.lunchOn && r.lunchLink,
    noArrivalsOff: !r.road && !r.lunchOn,
    noLink: !r.road && r.lunchOn && !r.lunchLink,
    lunchLever: !r.road && r.lunchOn && !r.lunchLink,
  };
}

/** The Lunch break is off in Options (every row says so: C# writes one switch). Rows empty = false. */
export function seatsLunchOff(rows: readonly LodgeSeatRow[] | null | undefined): boolean {
  return !!rows && rows.length > 0 && rows.every((r) => !!r && !r.lunchOn);
}

/** The Today card shows its Lunches row while the area has a lodge and the Lunch break is on in Options: by what the resort has, never by
 *  the day's count, so the row does not come and go. */
export function lunchesShown(rows: readonly LodgeSeatRow[] | null | undefined, sign: Entity | null | undefined): boolean {
  const mine = (rows ?? []).filter((r) => !!r && sameEntity(r.sign, sign));
  return mine.length > 0 && !seatsLunchOff(mine);
}

/** The people inside who are not skiers at lunch (town visitors, skiers we do not hold). -1 = unknown. */
export function seatOthers(r: LodgeSeatRow): number {
  return r.inside >= 0 && r.skiers >= 0 ? Math.max(0, r.inside - r.skiers) : -1;
}

/** The smallest full-bar scale, so 2 guests do not fill the bar. */
export const GUEST_BAR_MIN_SCALE = 50;

/** Ladder 50, 100, 200, 500, 1000, … (× 2, × 2, × 2.5 repeating). The result is the smallest step >= both months (an
 *  unknown, negative or non-finite month counts 0). It is capped near 1e9. */
export function guestBarScale(thisMonth: number, lastMonth: number): number {
  const a = Number.isFinite(thisMonth) && thisMonth > 0 ? thisMonth : 0;
  const b = Number.isFinite(lastMonth) && lastMonth > 0 ? lastMonth : 0;
  const m = Math.max(a, b);
  let s = GUEST_BAR_MIN_SCALE, k = 0;
  while (s < m && s < 1e9) { s = k === 2 ? s * 2.5 : s * 2; k = (k + 1) % 3; }
  return s;
}


export type LiftLine2 = "detail" | "detailOne" | "detailNone" | "sectionMissing" | "unfinished"
  | "stationsPair" | "stationsBaseOnly" | "stationsTopOnly" | "noRidersWay" | "noRidersUnfed";

/** Line 2 of a lift row. `feed` = LiftRiderCount.feed (LIFT_FEED) of its base station, 0 without one. `partnerPlaced`: a lone station of the
 *  other kind is placed in the same area (loneStations). The census never puts both stations on one
 *  StationsOnly row, so the code finds "both stations placed" across rows, as in C# HubProblems.Build. */
export function liftLine2(row: LiftRow, partnerPlaced = false, feed = 0): LiftLine2 {
  if (row.status === LIFT_STATUS.SectionMissing) return "sectionMissing";
  if (row.status === LIFT_STATUS.Unfinished) {
    if (row.state !== LIFT_STATE.StationsOnly) return "unfinished";
    if (row.hasBase && row.hasTop) return "stationsPair";
    if ((row.hasBase || row.hasTop) && partnerPlaced) return "stationsPair";
    return row.hasBase ? "stationsBaseOnly" : row.hasTop ? "stationsTopOnly" : "unfinished";
  }
  const n = row.runsServed | 0;
  // A lift that gets no riders says why in place of the detail (the capacity and the runs are in its tooltip)
  if (feed === LIFT_FEED.NoWayIn) return "noRidersWay";
  if (feed === LIFT_FEED.OnlyFromUnfed) return "noRidersUnfed";
  return n <= 0 ? "detailNone" : n === 1 ? "detailOne" : "detail";
}

/** A click on the header of the row that is already picked (open) folds it
 *  instead of picking it again. `pickedKey` is the open row's id ("" = none), `rowKey` the clicked row's. True = fold (no camera fly);
 *  false = pick it (open it, fly the camera). */
export function pickFolds(pickedKey: string, rowKey: string): boolean {
  return pickedKey !== "" && pickedKey === rowKey;
}

/** A lift row's id: (entity, top) as "index:version/index:version", the key focusLift sends and the Lifts view's React key. */
export function liftKey(entity: Entity | null | undefined, top: Entity | null | undefined): string {
  return `${entityId(entity)}/${entityId(top)}`;
}

function isEntityValue(v: unknown): v is Entity {
  return !!v && typeof v === "object" && typeof (v as Entity).index === "number" && typeof (v as Entity).version === "number";
}

/** The memo comparator of a row: the same keys with the same values (===), an entity ({ index, version }) by index and version. The keys
 *  in `nested` hold an object (or undefined) that is compared the same way, one level down (a row's RunRow / RunLive). Every field counts,
 *  so a new field can never be missed (a hand list missed one twice). */
export function sameFields<T extends object>(a: T | null | undefined, b: T | null | undefined, nested: readonly string[] = []): boolean {
  if (a === b) return true;
  if (!a || !b) return false;
  const keys = Object.keys(a);
  if (keys.length !== Object.keys(b).length) return false;
  for (const k of keys) {
    if (!(k in b)) return false;
    const x = (a as Record<string, unknown>)[k], y = (b as Record<string, unknown>)[k];
    if (x === y) continue;
    if (nested.includes(k)) {
      if (sameFields(x as object | undefined, y as object | undefined)) continue;
    } else if (isEntityValue(x) && isEntityValue(y) && x.index === y.index && x.version === y.version) continue;
    return false;
  }
  return true;
}

/** Lone stations of an area's lift rows: a row of state Unfinished or StationsOnly with
 *  exactly one of hasBase / hasTop. The C# LiftNoPair / HubProblems pairing reads the same rows. */
export function loneStations(rows: readonly LiftRow[] | null | undefined): { base: boolean; top: boolean } {
  let base = false, top = false;
  for (const r of rows ?? []) {
    if (!r || (r.state !== LIFT_STATE.StationsOnly && r.state !== LIFT_STATE.Unfinished)) continue;
    if (r.hasBase && !r.hasTop) base = true;
    else if (r.hasTop && !r.hasBase) top = true;
  }
  return { base, top };
}

/** What a mid station's two lifts cost a month off-season, and the two sums behind it: both running, both standing. Which of them runs
 *  is C#'s answer (LiftRow.sights). null = no mid station above this lift, or one of the two is not complete. */
export function summerPairCost(row: LiftRow, lifts: readonly LiftRow[]): { now: number; running: number; closed: number } | null {
  const id = entityId(row.entity);
  const upper = row.summer >= 0 ? lifts.find((l) => !!l && l.hasBase && !!l.below && entityId(l.below) === id) : undefined;
  if (!upper || [row, upper].some((l) => !(l.costRunning >= 0 && l.costClosed >= 0))) return null;
  const cost = (l: LiftRow): number => (l.sights ? l.costRunning : l.costClosed);
  return { now: cost(row) + cost(upper), running: row.costRunning + upper.costRunning, closed: row.costClosed + upper.costClosed };
}

/** One part of the Lifts list: its fold id ("" = no heading), its groups (liftGroups), its lifts in them. */
export interface LiftSection { id: string; groups: LiftRow[][]; lifts: number }

/** From this many finished lifts of two or more types on, the list has a heading per type. From LIFTS_FOLDED_FROM on they start closed. */
export const LIFTS_BY_TYPE_FROM = 9;
export const LIFTS_FOLDED_FROM = 13;

/** The Lifts list in parts: the finished lifts (by type in a large area), then the unfinished ones under their own heading. An area with
 *  nothing finished has no heading. A gondola with a mid station stays whole, in the finished part when one of its lifts is finished. */
export function liftSections(rows: readonly LiftRow[]): LiftSection[] {
  const left = (g: readonly LiftRow[]): boolean => g.every((r) => r.status === LIFT_STATUS.Unfinished);
  const groups = liftGroups(rows), done = groups.filter((g) => !left(g)), open = groups.filter(left);
  const part = (id: string, gs: LiftRow[][]): LiftSection => ({ id, groups: gs, lifts: gs.reduce((n, g) => n + g.length, 0) });
  if (done.length === 0) return open.length > 0 ? [part("", open)] : [];
  const all = part("", done), rank = (id: string): number => (LIFT_TYPE_IDS as readonly string[]).indexOf(id) >>> 0;   // an unknown type last
  const types = liftTypesOf(done.map((g) => g[0])).sort((a, b) => rank(a) - rank(b));
  const parts = all.lifts >= LIFTS_BY_TYPE_FROM && types.length >= 2
    ? types.map((id) => part(id, done.filter((g) => g[0].type === id)))
    : [all];
  // a row without a type is never lost
  const rest = parts.length > 1 ? done.filter((g) => !types.includes(g[0].type)) : [];
  return parts.concat(rest.length > 0 ? [part("", rest)] : [], open.length > 0 ? [part("unfinished", open)] : []);
}

/** The rows of an area as groups: the lifts of a gondola with a mid station together (LiftRow.below), the lowest first, every other lift alone.
 *  A group stands where its lowest lift stood in the list. A lower lift that is not in the list leaves its upper lift alone. No row is lost. */
export function liftGroups(rows: readonly LiftRow[]): LiftRow[][] {
  const above = new Map<string, LiftRow>(), here = new Set<string>();
  for (const r of rows) if (r && r.hasBase) here.add(entityId(r.entity));
  const under = (r: LiftRow): string => {
    const id = r.hasBase && r.below ? entityId(r.below) : "";
    return id !== "" && id !== entityId(r.entity) && here.has(id) ? id : "";
  };
  for (const r of rows) {
    const id = r ? under(r) : "";
    if (id !== "" && !above.has(id)) above.set(id, r);
  }
  const uppers = new Set(above.values()), done = new Set<LiftRow>();
  const out: LiftRow[][] = [];
  const take = (first: LiftRow): void => {
    const group: LiftRow[] = [];
    for (let r: LiftRow | undefined = first; r && !done.has(r); r = r.hasBase ? above.get(entityId(r.entity)) : undefined) {
      done.add(r);
      group.push(r);
    }
    if (group.length > 0) out.push(group);
  };
  for (const r of rows) if (r && !uppers.has(r)) take(r);
  for (const r of rows) if (r) take(r);   // a ring of pairs has no lowest lift
  return out;
}

/** The distinct lift types (LiftRow.type, "" and non-strings skipped) of some rows, first-seen order. The
 *  Lifts view shows a type word per row only when an area's rows span two or more. */
export function liftTypesOf(rows: readonly LiftRow[] | null | undefined): string[] {
  const out: string[] = [];
  for (const r of rows ?? []) {
    if (!r || typeof r.type !== "string" || r.type === "") continue;
    if (out.indexOf(r.type) < 0) out.push(r.type);
  }
  return out;
}

export function partnerPlaced(row: LiftRow, lone: { base: boolean; top: boolean }): boolean {
  if (row.hasBase && !row.hasTop) return lone.top;
  if (row.hasTop && !row.hasBase) return lone.base;
  return false;
}

export type LiftCostReason = "noPower" | "destroyed" | "sectionMissing" | "unfinished" | "closedByYou" | "noOpenRun" | null;

/** Why a lift is billed at a part of its rate (the lift tooltip's line, which LiftTable.tsx maps to LIFT_COST_REDUCED[*]). null while
 *  billed in full. Unfinished (a missing section is unfinished) and no power are the status's own reasons: a quarter. The player's Close (billedClosed) comes
 *  first: a tenth, with or without power. Any other complete lift is billed reduced only for no counted run in its ski area
 *  (LiftBilling.NoOpenRun: a tenth). A lift without power whose area
 *  has no open trail pays the tenth too, so its line names no share. */
export function liftCostReason(row: LiftRow): LiftCostReason {
  if (!row || !row.billedReduced) return null;
  if (row.billedClosed) return "closedByYou";
  if (row.status === LIFT_STATUS.NoPower) return "noPower";
  if (row.status === LIFT_STATUS.Destroyed) return "destroyed";
  if (row.status === LIFT_STATUS.SectionMissing) return "sectionMissing";
  if (row.status === LIFT_STATUS.Unfinished) return "unfinished";
  return "noOpenRun";
}

/** A lift the player closed (LIFT_CLOSED_WHY, LIFT_SERVICE of its riders row) that is still billed in full: outside the lift hours (`night`),
 *  before it was closed for a full day. */
export function liftCostFullClosed(row: LiftRow, why: number, service: number, night: boolean): boolean {
  return !!row && night && !row.billedReduced && row.costClosed >= 0 && why === LIFT_CLOSED_WHY.Player && service === LIFT_SERVICE.Closed;
}

export type LiftTone = "normal" | "warn" | "dim";

export function liftMark(status: number): { ring: boolean; tone: LiftTone } {
  switch (status) {
    case LIFT_STATUS.Running: return { ring: false, tone: "normal" };
    case LIFT_STATUS.NoPower: case LIFT_STATUS.Destroyed: return { ring: false, tone: "warn" };
    case LIFT_STATUS.ChairsStopped: return { ring: false, tone: "dim" };
    case LIFT_STATUS.Closed: return { ring: false, tone: "dim" }; // held closed (no open run), like chairs stopped
    case LIFT_STATUS.SectionMissing: return { ring: true, tone: "warn" };
    default: return { ring: true, tone: "dim" };
  }
}

/** The Lifts tile is built / drawn: liftsComplete of every census
 *  row of the area (complete lifts, unfinished lines, lone stations). null = unknown (no live row, or liftsComplete -1). */
export function liftsTile(row: ResortRow, live: ResortLive | null): { built: number; drawn: number; open: number; closed: number } | null {
  if (!live || !(live.liftsComplete >= 0)) return null;
  const drawn = Math.max(row.liftRows | 0, live.liftsComplete);
  // A complete lift that takes no riders now (a storm hold, debris, a blocked top, the player's Close, no
  // open run; no power, chairs stopped, C# HubRules.LiftCarriesNow) is not open. The tile shows open / drawn; the tip names the count.
  const closed = Math.min(live.liftsComplete, Math.max(0, live.liftsClosed | 0));
  return { built: live.liftsComplete, drawn, open: live.liftsComplete - closed, closed };
}

/** The Lifts tip's "Running with power: N" line. liftsCounted counts powered lifts, closed ones too, so next to "Closed now"
 *  it would call a storm-held lift running. The power line yields to the closure line: null while any lift is closed (or a count is
 *  unknown), else liftsCounted. */
export function liftsPoweredTip(row: ResortRow, live: ResortLive | null): number | null {
  if (!live || !(live.liftsCounted >= 0)) return null;
  const lt = liftsTile(row, live);
  if (lt && lt.closed > 0) return null;
  return live.liftsCounted;
}

/** The Trails tile, open trails out of all. A trail open by its snow that a hazard or the player's Close keeps shut is
 *  not open (runsClosed). Null while runsOpen is unknown (-1). */
export function runsTile(row: ResortRow, live: ResortLive | null): { open: number; total: number; closed: number } | null {
  if (!live || !(live.runsOpen >= 0)) return null;
  const now = trailsBySnow(live);
  const closed = Math.min(now.open, now.closed);
  return { open: now.open - closed, total: trailsOf(row), closed };
}

/** A lift row's shown status. A Running row whose lift takes no riders now (LiftRiderCount.closedWhy, its base
 *  station) reads closed: "Storm" for a storm hold, "Debris" for a slide's debris, "Closed" for any other reason (the player's Close, a
 *  blocked top, a timed opening, a ruin). Any other status keeps its own word (No power, Section missing ... say more). */
export function liftRowShown(status: number, closedWhy: number): { status: number; word: "storm" | "debris" | null } {
  if (status !== LIFT_STATUS.Running || !(closedWhy > LIFT_CLOSED_WHY.None)) return { status, word: null };
  return {
    status: LIFT_STATUS.Closed,
    word: closedWhy === LIFT_CLOSED_WHY.Storm ? "storm" : closedWhy === LIFT_CLOSED_WHY.Debris ? "debris" : null,
  };
}

/** The base stations (entityId) of the lifts that take no riders now: the player's Close (LiftRiderCount.closed) or
 *  any closedWhy (storm, debris, a blocked top, a timed opening, a ruin). The Today card reads them as closed, never "All running". */
export function closedLiftIds(counts: ReadonlyArray<{ entity: Entity; closed: boolean; closedWhy: number } | null | undefined> | null | undefined): Set<string> {
  const s = new Set<string>();
  for (const c of counts ?? []) if (c && (c.closed || c.closedWhy > LIFT_CLOSED_WHY.None)) s.add(entityId(c.entity));
  return s;
}

/** The base stations (entityId) of the lifts closed only for the night (nightWhy: outside the lift hours or in the dark, not closed by
 *  the player). The Today card says "Closed for the night" when every counted lift is one of them. */
export function nightLiftIds(counts: ReadonlyArray<{ entity: Entity; closed: boolean; closedWhy: number } | null | undefined> | null | undefined): Set<string> {
  const s = new Set<string>();
  for (const c of counts ?? []) if (c && !c.closed && nightWhy(c.closedWhy)) s.add(entityId(c.entity));
  return s;
}

/** Unfinished lines and lone stations of an area: lift rows minus complete lifts (never below 0).
 *  0 when the live row does not know the complete count (no live row, or
 *  liftsComplete -1: the Not linked entry, or a sign without a score result). The hub shows no number
 *  unless it is real. */
export function unfinishedLifts(row: ResortRow, live: ResortLive | null): number {
  if (!live || !(live.liftsComplete >= 0)) return 0;
  return Math.max(0, (row.liftRows | 0) - live.liftsComplete);
}


/** C# SkiResortHubUISystem.ReasonKeyAlreadyBuilt: build[].reason. C# sends it while the SHOWN sign's InstalledUpgrade buffer already holds the
 *  item's ForbidMultiple prefab (the school), switched off or not (UpgradeConflict, Deleted / Temp skipped). */
export const REASON_ALREADY_BUILT = "SkiResort.Hub.REASON[AlreadyBuilt]";

/** The shown sign has a ski school: the school tile carries the AlreadyBuilt lock (C# sends it for the shown sign only). */
export function schoolBuiltOf(build: readonly BuildItem[] | null | undefined): boolean {
  for (const b of build ?? []) if (b && b.id === "school" && b.locked && b.reason === REASON_ALREADY_BUILT) return true;
  return false;
}

/** The ski school of a sign, for the rows whose 0 has a cause. The states:
 *  - "on" = its value counts (schoolValue > 0).
 *  - "noGreen" = runs count but no green one and no cat track (the sign's PROBLEM.SchoolNoGreenRun row, C# HubProblemCode 25, sent
 *    only while RunsCounted > 0, SkiResortStatsSystem.cs:2700; a counted cat track serves the school).
 *  - "noOpenGreen" = the same, while a green run or a cat track that would count exists but none is open (row 25's detail 1, or
 *    without the row ResortLive.bandsWhenOpen).
 *  - "waiting" = built, no run counts at all (live.summer: SkiResortScore.cs
 *    :414 summer ⇔ RunsCounted == 0, so SchoolRule gives +0, SkiResortScore.cs:467).
 *    Row 25 is a dim band row: the band keeps at most 8 (HubRules.MaxBandRows), so it can be cut. The score's own green bit
 *    (varietyBands & VARIETY_BAND green, C# Result.VarietyBands = the GreenCounted flag, SkiResortScore.cs:416) decides too (a
 *    full band made a school with no counted green run read "Deactivated"). Without row 25 the fallback cannot tell a switched-off
 *    school beside an open cat track from a missing run (rare: only a full band cuts the row).
 *  - "off" = built, runs count, a green run counts, still 0. The only way is SchoolActive false, the building switched off
 *    (BuildingOption.Inactive, SkiResortAttractivenessSystem.cs:1445). varietyBands unknown (< 0) falls back to "off".
 *  - "closed" = built and closed by the resort for the off-season (live.schoolOffSeason). Dim, never a fault.
 *  - "none" = no school.
 *  - "unknown" = no live row or schoolValue < 0.
 *  `built` = schoolBuiltOf(build) for the SAME shown sign. It reads only C#'s fields: no new contract field.
 *  A school on a sign with no runs must not read "No ski school" (no row 25 there). */
export type SchoolState = "on" | "noGreen" | "noOpenGreen" | "waiting" | "off" | "closed" | "none" | "unknown";
export function schoolState(l: ResortLive | null, problems: readonly ProblemRow[] | null | undefined, sign: Entity | null | undefined,
  built = false): SchoolState {
  if (!l || !(l.schoolValue >= 0)) return "unknown";
  if (l.schoolValue > 0) return "on";
  for (const p of problems ?? []) {
    if (p && p.code === PROBLEM.SchoolNoGreenRun && sameEntity(p.sign, sign)) return p.detail === 1 ? "noOpenGreen" : "noGreen";
  }
  if (!built) return "none";
  if (l.schoolOffSeason === true) return "closed";   // The resort closed it for the off-season: not a fault
  if (l.summer) return "waiting";
  const bands = typeof l.varietyBands === "number" ? l.varietyBands : -1;
  if (!(bands >= 0) || (bands & VARIETY_BAND.Green) !== 0) return "off";
  const whenOpen = typeof l.bandsWhenOpen === "number" ? l.bandsWhenOpen : -1;
  return whenOpen >= 0 && (whenOpen & (VARIETY_BAND.Green | VARIETY_BAND.CatTrack)) !== 0 ? "noOpenGreen" : "noGreen";
}

/** The School row's flag (HUB_LOC key name) by state. null = no flag ("on" / "unknown"). "waiting" is a state, not a fault: the
 *  row draws it dim (InfoLine flagDim). */
export function schoolFlagOf(s: SchoolState, why: ClosedWhy = "offSeason"): "noSchool" | "schoolNoGreen" | "schoolNoOpenGreen" | "schoolOff" | "schoolWaiting"
  | SchoolClosedKey | null {
  switch (s) {
    case "none": return "noSchool";
    case "noGreen": return "schoolNoGreen";
    case "noOpenGreen": return "schoolNoOpenGreen";
    case "off": return "schoolOff";
    case "waiting": return "schoolWaiting";
    case "closed": return schoolClosedKey(why);
    default: return null;
  }
}

/** Why the resort closed the area's lodges and school (OffSeasonStaffSystem: no open trail seen in the season). "convert": the
 *  open season while the old runs wait for the conversion; "noTrail": the open season with no open trail (it waits for snow);
 *  "offSeason": summer and autumn. The same reading as closedSeasonLine, so the status line and the receipts agree. */
export type ClosedWhy = "convert" | "noTrail" | "offSeason";
export function closedWhy(l: ResortLive | null | undefined, waiting: boolean): ClosedWhy {
  const s = closedSeasonLine(l, waiting);
  return s === "convert" ? "convert" : s === "snow" ? "noTrail" : "offSeason";
}

export type SchoolClosedKey = "schoolClosed" | "schoolClosedNoTrail" | "schoolClosedConvert";
/** The school's closed word by closedWhy (HUB_LOC key name). */
export function schoolClosedKey(why: ClosedWhy): SchoolClosedKey {
  return why === "convert" ? "schoolClosedConvert" : why === "noTrail" ? "schoolClosedNoTrail" : "schoolClosed";
}

/** The Lifts receipt's held-lifts part by closedWhy, with the school's reason words: "liftsMissingSeason" (HUB_FMT, "{N} off-season")
 *  in the off-season; in a closed winter the reason instead of the count (HUB_LOC): "liftsMissingConvert" (old runs wait) while the old
 *  runs wait for the conversion, "liftWhyNoTrail" (no open trail) otherwise. An old save in February read "4 off-season". */
export function liftsSeasonKey(why: ClosedWhy): "liftsMissingSeason" | "liftWhyNoTrail" | "liftsMissingConvert" {
  return why === "convert" ? "liftsMissingConvert" : why === "noTrail" ? "liftWhyNoTrail" : "liftsMissingSeason";
}

/** The Overview line for the lodges the resort closed, by closedWhy (HUB_FMT key name). */
export function lodgesClosedKey(why: ClosedWhy): "lodgesOffSeason" | "lodgesOffSeasonNoTrail" | "lodgesOffSeasonConvert" {
  return why === "convert" ? "lodgesOffSeasonConvert" : why === "noTrail" ? "lodgesOffSeasonNoTrail" : "lodgesOffSeason";
}

/**
 * The spacing ladder of a prop row: the snow gun and light sliders' rungs (RUN_PROP_SPACING_STOPS, Off at the left,
 * then sparse to dense). A value between rungs (a kind's default such as 90 m) sits between them on the track until the player moves it.
 * Range = RunPropPlacerRules.ClampSpacing (20-200 m).
 */
export const RUN_PROP_SPACING_LADDER = [20, 30, 40, 50, 60, 80, 100, 130, 160, 200];

/** The tree density slider's stops, level 1..8 (bindings GLADE_LEVEL_MIN..MAX). */
export const GLADE_STOPS: readonly number[] = Array.from({ length: GLADE_LEVEL_MAX - GLADE_LEVEL_MIN + 1 }, (_, i) => GLADE_LEVEL_MIN + i);

/** A spacing slider's stops, left to right: Off, then the ladder from sparse to dense, so right is always "more". */
export const RUN_PROP_SPACING_STOPS: readonly number[] = [RUN_PROP_SPACING_OFF, ...RUN_PROP_SPACING_LADDER.slice().reverse()];

/* ---- icon tags in hub text (icon scheme) ----------------------------------------------------------------------
 * `<icon:NAME>` stands for a word: its word form is SkiResort.Hub.ICON[NAME] ("green", "open or patchy").
 * `<mark:NAME>` sits beside a word that stays, at the start of the text or of a sentence. It opens a hanging row (icon | text), so it
 * needs no inline layout. Its word form is nothing.
 * NAME is a HUB_ICON key (hubIcons.ts) or, as in vanilla text, a Media/ path. The rules below are pure: iconText.tsx renders them,
 * tools/test-hub-rules.js T42 holds the literal oracles. */
export type IconToken = { kind: "text"; text: string } | { kind: "icon" | "mark"; name: string };

/** The tag grammar (vanilla's own `<icon:Media/...>` form). check-bundle R-icon and check-ste read the same pattern. */
export const ICON_TAG_SOURCE = "<(icon|mark):([A-Za-z0-9_./-]+)>";

/** The text split into text runs and tags, in order. Empty runs are dropped. Not a string gives []. */
export function iconTokens(s: string): IconToken[] {
  const out: IconToken[] = [];
  if (typeof s !== "string") return out;
  const re = new RegExp(ICON_TAG_SOURCE, "g");
  let last = 0;
  let m: RegExpExecArray | null;
  while ((m = re.exec(s)) !== null) {
    if (m.index > last) out.push({ kind: "text", text: s.slice(last, m.index) });
    out.push({ kind: m[1] === "mark" ? "mark" : "icon", name: m[2] });
    last = re.lastIndex;
  }
  if (last < s.length) out.push({ kind: "text", text: s.slice(last) });
  return out;
}

/** The word form: every icon tag becomes its word, every mark tag goes (with the spaces after it). What renderString, the logs and
 *  check-ste see, and what a tooltip shows while the icons are off. */
export function iconWordForm(s: string, word: (name: string) => string): string {
  let out = "";
  let dropSpace = false;
  for (const tk of iconTokens(s)) {
    if (tk.kind === "text") {
      out += dropSpace ? tk.text.replace(/^\s+/, "") : tk.text;
      dropSpace = false;
    } else if (tk.kind === "icon") {
      out += word(tk.name);
      dropSpace = false;
    } else {
      dropSpace = true;
    }
  }
  return out;
}

/** One hanging row: the mark that opens it (null = the text before the first mark) and its tokens, trimmed at both ends. */
export interface IconRow { mark: string | null; tokens: IconToken[] }

function textOf(tk: IconToken): string {
  return tk.kind === "text" ? tk.text : "";
}

function trimTokens(tokens: readonly IconToken[]): IconToken[] {
  const out = tokens.slice();
  while (out.length && out[0].kind === "text" && !textOf(out[0]).trim()) out.shift();
  while (out.length && out[out.length - 1].kind === "text" && !textOf(out[out.length - 1]).trim()) out.pop();
  if (out.length && out[0].kind === "text") out[0] = { kind: "text", text: textOf(out[0]).replace(/^\s+/, "") };
  const n = out.length - 1;
  if (n >= 0 && out[n].kind === "text") out[n] = { kind: "text", text: textOf(out[n]).replace(/\s+$/, "") };
  return out;
}

/** The text cut at every mark. Without a mark: one row with mark null. A blank lead before the first mark is dropped. */
export function iconRows(tokens: readonly IconToken[]): IconRow[] {
  const rows: IconRow[] = [];
  let cur: IconRow = { mark: null, tokens: [] };
  for (const tk of tokens) {
    if (tk.kind === "mark") {
      const lead = trimTokens(cur.tokens);
      if (cur.mark !== null || lead.length) rows.push({ mark: cur.mark, tokens: lead });
      cur = { mark: tk.name, tokens: [] };
    } else cur.tokens.push(tk);
  }
  const rest = trimTokens(cur.tokens);
  if (cur.mark !== null || rest.length) rows.push({ mark: cur.mark, tokens: rest });
  return rows;
}

/** A piece of a wrapping paragraph: free text, or a glued run that must not break (an icon, its neighbor icons, and the next word or
 *  punctuation), so an icon never starts a line alone and "●." never splits. */
export type IconPiece = { kind: "text"; text: string } | { kind: "glue"; items: IconToken[] };

export function iconPieces(tokens: readonly IconToken[]): IconPiece[] {
  const out: IconPiece[] = [];
  let i = 0;
  while (i < tokens.length) {
    const tk = tokens[i];
    if (tk.kind === "text") {
      out.push({ kind: "text", text: tk.text });
      i++;
      continue;
    }
    const items: IconToken[] = [];
    while (i < tokens.length && tokens[i].kind !== "text") items.push(tokens[i++]);
    // ASCII spaces only: a U+00A0 of unitNbsp ("376 m") keeps a number and its unit inside the one glued word.
    const m = i < tokens.length ? /^[ \t\r\n]*[^ \t\r\n]+/.exec(textOf(tokens[i])) : null;
    if (m) {
      const text = textOf(tokens[i]);
      items.push({ kind: "text", text: m[0] });
      out.push({ kind: "glue", items });
      if (text.length > m[0].length) out.push({ kind: "text", text: text.slice(m[0].length) });
      i++;
    } else out.push({ kind: "glue", items });
  }
  return out;
}

/** The view pager's page after a re-page (fit.tsx useViewPager, 1.0.4 price edges: an edit made a row grow, appear or go, and the
 *  same page index then showed other rows, "page jumps around a lot"). `pageOf` = each row's page (rising), `asked` = the page the
 *  state holds, `anchorRow` = the row that was first on the shown page at the last pass (-1 = none), `anchorPage` = the page it was
 *  first on. While the player has not paged since (asked = anchorPage), the view shows the page that holds that row now, so the rows
 *  in view stay in view. Else (the player paged, or no anchor) the asked page, within the count. */
export function anchoredPage(pageOf: readonly number[], asked: number, anchorRow: number, anchorPage: number): number {
  const n = pageOf.length > 0 ? pageOf[pageOf.length - 1] + 1 : 1;
  if (anchorRow >= 0 && anchorRow < pageOf.length && anchorPage === asked) return pageOf[anchorRow];
  return Math.min(Math.max(0, asked), n - 1);
}

/** The pager's anchor row after a fresh pass (fit.tsx useViewPager): the kept anchor while it is still on the shown page, else the
 *  shown page's first row (-1 = none). The anchor stays the row that was first when the page was shown. A row that a live update
 *  pushes onto the page's top must not take its place: the History card's "not measured" note showed for half a second, pushed the
 *  first card's last row onto page 2, and when the note went the page followed that row back to page 1. */
export function nextAnchorRow(pageOf: readonly number[], anchorRow: number, shown: number): number {
  if (anchorRow >= 0 && anchorRow < pageOf.length && pageOf[anchorRow] === shown) return anchorRow;
  return pageOf.indexOf(shown);
}

/** Slider.tsx after a commit (a paused game echoes in 0.25-5.0 s, and a fixed 3 s would let the thumb snap back
 *  to the old value). The slider shows the asked value while this holds: C#'s value is still the one it had at the commit
 *  (`sentFrom`) and is not the asked one. Any echo ends it, the asked value or another (C# clamped or refused it), so a refusal shows at
 *  once when C# says so. PENDING_ECHO_MS is the safety cap when C# never answers. */
export const PENDING_ECHO_MS = 8000;
export function pendingHolds(pending: number | null, sentFrom: number, value: number): boolean {
  return pending !== null && value === sentFrom && value !== pending;
}

/** A computed CSS length in px (fit.tsx reads margins and paddings with getComputedStyle). Chrome returns px; Gameface returns the
 *  authored unit: "4rem" for a margin, and "0.0520833vw" for the root font size ("4rem" would read as 4 px, exact only at
 *  1920 px wide, under-read by width / 1920 at 4K). `remPx` = px of 1 rem (rootFontPx), `vw` / `vh` = the viewport in px. Units:
 *  px, rem, vw, vh, a bare number (px); anything else or unparsable = 0. */
export function cssPx(value: string | null | undefined, remPx: number, vw: number, vh: number): number {
  const m = /^\s*(-?[0-9]*\.?[0-9]+(?:e-?[0-9]+)?)\s*(px|rem|vw|vh)?\s*$/i.exec(value || "");
  if (!m) return 0;
  const n = parseFloat(m[1]);
  if (!Number.isFinite(n)) return 0;
  const u = (m[2] || "px").toLowerCase();
  const px = u === "px" ? n : u === "rem" ? n * remPx : u === "vw" ? n * vw / 100 : n * vh / 100;
  return Number.isFinite(px) ? px : 0;
}
/** px of 1 rem from the root's computed font size (Gameface: "0.0520833vw" = 1 px per 1920 px of width; Chrome: "16px"). A rem
 *  in the root's own font size is the CSS initial 16 px. 0 or unparsable: 16. */
export function rootFontPx(fontSize: string | null | undefined, vw: number, vh: number): number {
  const px = cssPx(fontSize, 16, vw, vh);
  return px > 0 ? px : 16;
}

/** U+00A0, the no-break space of the inline rescue (iconInlinePieces). */
export const NBSP = " ";

/**
 * iconPieces for Gameface's inline layout (`<p cohinline>`), at render time only: the locale string, check-ste and the word form keep
 * their ASCII spaces. Gameface drops the leading ASCII space of a text run that follows an inline element ("andone", "runis", "[green]runis", "or" glued to the
 * next diamond). A trailing space before an
 * inline element survives (replacing only the leading spaces and read right), so it stays ASCII and stays a break point.
 * - Inside a glue run, a text item after an icon starts with one U+00A0 instead of its spaces (the run is nowrap anyway).
 * - A text piece after a glue run gives its leading spaces to the END of that run, as one U+00A0. Gameface may break a line at the element
 *   boundary (the probe showed " Otherwise" with a visible lead space at text scale 1.25 when the NBSP led the next run), so the space now
 *   ends the line it belongs to, where it shows nothing. A text piece of spaces only (between two glue runs) disappears.
 */
export function iconInlinePieces(tokens: readonly IconToken[]): IconPiece[] {
  const out: IconPiece[] = [];
  for (const pc of iconPieces(tokens)) {
    if (pc.kind === "glue") {
      const items: IconToken[] = [];
      for (const it of pc.items) {
        const prev = items.length ? items[items.length - 1] : null;
        items.push(it.kind === "text" && prev !== null && prev.kind !== "text" ? { kind: "text", text: it.text.replace(/^ +/, NBSP) } : it);
      }
      out.push({ kind: "glue", items });
      continue;
    }
    const last = out.length ? out[out.length - 1] : null;
    if (last !== null && last.kind === "glue" && /^ /.test(pc.text)) {
      const n = last.items.length - 1;
      const tail = last.items[n];
      if (tail.kind === "text") last.items[n] = { kind: "text", text: tail.text + NBSP };
      else last.items.push({ kind: "text", text: NBSP });
      const rest = pc.text.replace(/^ +/, "");
      if (rest) out.push({ kind: "text", text: rest });
    } else out.push(pc);
  }
  return out;
}

/**
 * The units the hub writes after a number: in locale strings ("600 m", "+1 %", "{RADIUS} km", "3.3 °C (6 °F)") and in vanilla's
 * LocalizedNumber output, which puts an ASCII space between the number and the unit ("376 m", "1.2 km", "3 ha"; installed
 * index.js@503140 turns only a digit-space-digit into U+00A0). Longer forms first, so "km²" wins over "km" and "°C" over "°".
 */
export const UNIT_WORDS: readonly string[] = ["km²", "km", "cm", "m²", "m/s", "m", "ha", "%", "ft", "mi", "in", "°C", "°F", "°"];

/** The number-unit space: a digit, ASCII spaces, then a UNIT_WORDS entry that no letter or digit continues ("2 months" is no unit). */
export const UNIT_GAP_SOURCE = `(\\d)[ ]+(?=(?:${UNIT_WORDS.map((u) => u.replace(/[/\\^$*+?.()|[\]{}]/g, "\\$&")).join("|")})(?![A-Za-z0-9²]))`;
const UNIT_GAP = new RegExp(UNIT_GAP_SOURCE, "g");

/**
 * Numbers stay with their units (at text scale 1.25 the Vertical tooltip broke
 * "600 / m" and "376 / m."). At render time only, the space between a number and its unit becomes U+00A0, the no-break space vanilla
 * itself uses inside numbers (index.js@503140). Every hub text passes here: useT (l10n.ts), LocText, Num / SignedNum (parts.tsx) and
 * IconText (iconText.tsx). Locale strings, check-ste, export-locale and the word form keep ASCII spaces: never write U+00A0 into a string.
 * Idempotent. A value that is not a string comes back unchanged.
 */
export function unitNbsp(s: string): string {
  return typeof s === "string" && s.indexOf(" ") >= 0 ? percentTight(s).replace(UNIT_GAP, `$1${NBSP}`) : s;
}

/** a percent sign follows its number with no space, "60%" (US style, the form vanilla's own prose writes). Vanilla's number
 *  format (Common.VALUE_PERCENT "{SIGN}{VALUE} %") puts a space there; every hub number (parts.tsx renderNumber) and every hub text
 *  (unitNbsp) drops it. A space before "%" that no digit precedes stays. Idempotent. Not a string comes back unchanged. */
export function percentTight(s: string): string {
  return typeof s === "string" && s.indexOf("%") >= 0 ? s.replace(PERCENT_GAP, "$1%") : s;
}
const PERCENT_GAP = /(\d)[ \u00A0\u202F]+%/g;

/** An item of a one-line structured row (flex, never wraps). `gap` = a space stood before it in the text (a left margin of one
 *  space: a flex text box drops its edge spaces). */
export type IconLineItem = { kind: "text"; text: string; gap: boolean } | { kind: "icon"; name: string; gap: boolean };

export function iconLineItems(tokens: readonly IconToken[]): IconLineItem[] {
  const out: IconLineItem[] = [];
  let space = false;
  for (const tk of tokens) {
    if (tk.kind === "text") {
      const text = tk.text.trim();
      if (text) {
        out.push({ kind: "text", text, gap: out.length > 0 && (space || /^\s/.test(tk.text)) });
        space = /\s$/.test(tk.text);
      } else space = space || tk.text.length > 0;
    } else {
      out.push({ kind: "icon", name: tk.name, gap: out.length > 0 && space });
      space = false;
    }
  }
  return out;
}

/* ---- the receipt's missing lines. Every number is C#'s (D10): the rules only pick what to show. ------------- */

/** The variety needs not met (VARIETY_BAND bits cleared), in the order green, blue, black. [] = nothing to say: the bonus applies,
 *  the bits are unknown (-1 or an older contract), or no run counts at all (summer: the Runs row already says why). */
export type VarietyNeed = "green" | "blue" | "black";
export function varietyMissing(l: ResortLive | null | undefined): VarietyNeed[] {
  if (!l || !(l.varietyBands >= 0) || l.summer) return [];
  const b = l.varietyBands | 0;
  if ((b & VARIETY_BAND.All) === VARIETY_BAND.All) return [];
  const out: VarietyNeed[] = [];
  if (!(b & VARIETY_BAND.Green)) out.push("green");
  if (!(b & VARIETY_BAND.Blue)) out.push("blue");
  if (!(b & VARIETY_BAND.Black)) out.push("black");
  return out;
}

/** A need of varietyMissing whose runs exist (they count while open, ResortLive.bandsWhenOpen) but none is open: the line says
 *  "open green run". False when bandsWhenOpen is unknown (-1). */
export function varietyClosed(l: ResortLive | null | undefined, need: VarietyNeed): boolean {
  if (!l || !(l.bandsWhenOpen >= 0)) return false;
  const bit = need === "green" ? VARIETY_BAND.Green : need === "blue" ? VARIETY_BAND.Blue : VARIETY_BAND.Black;
  return ((l.bandsWhenOpen | 0) & bit) !== 0 && ((l.varietyBands | 0) & bit) === 0;
}

/** Meters to the full vertical bonus, or -1 = no line (unknown, or under half a meter: the bonus is full). */
export function verticalShort(l: ResortLive | null | undefined): number {
  if (!l || !(l.verticalShortM >= 0.5)) return -1;
  return l.verticalShortM;
}

/** The area's lifts that add nothing because the player closed them for a whole lift day (a complete lift not counted with power, one just
 *  opened too until it was open for an hour; not one held for the season, whose line names it). */
export function liftsClosedForDay(areaLifts: readonly LiftRow[]): number {
  return areaLifts.filter((r) => r.costClosed >= 0 && r.powered && !r.counted && r.status !== LIFT_STATUS.Closed).length;
}

/** The Lifts row's missing counts: complete lifts without power, unfinished lines and lifts held for the season
 *  while every trail is closed (C# Result.LiftsHeld, of liftsCounted). null = nothing missing or unknown. */
export function liftsMissing(row: ResortRow, l: ResortLive | null | undefined): { noPower: number; unfinished: number; season: number } | null {
  if (!l || !(l.liftsComplete >= 0) || !(l.liftsCounted >= 0)) return null;
  const noPower = Math.max(0, (l.liftsComplete | 0) - (l.liftsCounted | 0));
  const unfinished = unfinishedLifts(row, l);
  const season = l.liftsHeld > 0 ? Math.min(l.liftsHeld | 0, l.liftsCounted | 0) : 0;
  return noPower + unfinished + season > 0 ? { noPower, unfinished, season } : null;
}

/** The Lifts row's sightseeing line (RECEIPT_TIP[LiftsSightseeing]): the area scores in the summer mode (no counted trail: a summer, a
 *  closed winter, old runs waiting for the conversion) and its lift term is above 0. In that mode a chairlift or gondola is held for the
 *  season and adds nothing (C# SkiResortScore.LiftAdds), so the points are a sightseeing tram's, and they stand outside its hours too:
 *  the row shows a number while the Lifts tile reads 0 open at night. False while unknown. */
export function liftsSightseeing(l: ResortLive | null | undefined): boolean {
  return !!l && l.summer === true && l.liftsValue > 0;
}

/** The Runs row's missing counts: closed, patchy, and member runs no lift serves. null = every run open and served, or unknown. */
export function runsMissing(row: ResortRow, l: ResortLive | null | undefined, areaRuns: readonly RunRow[] | null | undefined):
  { closed: number; patchy: number; noLift: number } | null {
  if (!l || !(l.runsOpen >= 0) || !(l.runsPartly >= 0)) return null;
  let noLift = 0;
  for (const r of areaRuns ?? []) if (r && r.member && !r.served && !isCatTrackRow(r)) noLift++;
  const closed = closedRuns(row, l);
  const patchy = trailsBySnow(l).partly;
  return closed + patchy + noLift > 0 ? { closed, patchy, noLift } : null;
}

/** The cap of the other lodges' extras in winter (C# SkiResortScore extra cap, pinned in RECEIPT_TIP[LodgeBase] by CG-T5). */
export const LODGE_EXTRA_CAP = 24;

/** The Lodge base row's extras below the cap: the extras, or -1 = no line (no lodge, summer, unknown, or at the cap). */
export function lodgeExtraShort(l: ResortLive | null | undefined): number {
  if (!l || l.summer || !(l.lodgesActive >= 1) || !(l.lodgeExtra >= 0) || l.lodgeExtra >= LODGE_EXTRA_CAP - 0.05) return -1;
  return l.lodgeExtra;
}

/** The Efficiency row sits on its floor (C# holds the score's efficiency between 25 % and 100 %). */
export const EFFICIENCY_FLOOR_PCT = 25;
export function efficiencyAtFloor(l: ResortLive | null | undefined): boolean {
  return !!l && l.efficiencyPct >= 0 && l.efficiencyPct <= EFFICIENCY_FLOOR_PCT;
}

/** An Attraction receipt row whose lever the player has maxed. Its tooltip then says so (RECEIPT_TIP_MAX[...]) instead
 *  of the "To <goal>, <action>." line. Unknown fields (-1) are never maxed.
 *  - lodgeBase: the best lodge is a top tier (summit or grand, B 40 in C# SkiCatalog.Lodges) AND the other lodges' extras are at the
 *    cap (LODGE_EXTRA_CAP). Winter only: the summer extras are scaled per lodge (SkiResortScore LodgeLadder), so they cannot show the cap.
 *  - variety: all three VARIETY_BAND bits (green, blue, black or harder).
 *  - vertical: under half a meter to the full bonus (the line verticalShort draws nothing there).
 *  - school: the school's term at its score value (C# SchoolRule.ScoreValueOf: 0 or SkiCatalog.School.ScoreValue 12, one per area).
 *  - efficiency: 100 % (the display rounds, so from 99.5). */
export type ReceiptLever = "lodgeBase" | "variety" | "vertical" | "school" | "efficiency" | "parks";
/** The terrain park term's cap (C# SkiResortScore: the best park 8 / 12 / 16, 4 for each other, at most 24). */
export const PARK_SCORE_CAP = 24;
export const TOP_LODGE_TIERS: readonly string[] = ["lodgeSummit", "lodgeGrand"];
export const SCHOOL_SCORE = 12;
/** The receipt's Terrain parks row: the parks' term plus the T-bar's bonus. -1 without a result. */
export function parkScore(l: ResortLive | null | undefined): number {
  return l ? l.parkValue + (l.parkLiftValue > 0 ? l.parkLiftValue : 0) : -1;
}
export function receiptMaxed(l: ResortLive | null | undefined, row: ReceiptLever): boolean {
  if (!l) return false;
  switch (row) {
    case "lodgeBase": return !l.summer && TOP_LODGE_TIERS.indexOf(l.lodgeBest) >= 0 && l.lodgeExtra >= LODGE_EXTRA_CAP - 0.05;
    case "variety": return l.varietyBands >= 0 && ((l.varietyBands | 0) & VARIETY_BAND.All) === VARIETY_BAND.All;
    case "vertical": return l.verticalShortM >= 0 && l.verticalShortM < 0.5;
    case "school": return l.schoolValue >= SCHOOL_SCORE - 0.05;
    case "efficiency": return l.efficiencyPct >= 99.5;
    case "parks": return l.parkValue >= PARK_SCORE_CAP - 0.05;
    default: return false;
  }
}

/** Why a terrain park with standing features adds nothing (C# SkiResortScore: its trail counts, so open, and
 *  a lift serves it), as a HUB_LOC key name. Closed first (the trail's open state, RunLive.openState), then no lift (RunRow.served). null =
 *  it counts, it is off, it has no features, or nothing stands (the facts line says 0 standing: a halfpipe waits for its snow). */
export function parkUncounted(row: RunRow | null | undefined, openState: number | undefined): "trailParkUncountedClosed" | "trailParkUncountedNoLift" | null {
  if (!row || !row.park || row.parkFeatures <= 0) return null;
  if (openState === OPEN_STATE.Closed) return "trailParkUncountedClosed";
  if (row.parkStanding <= 0) return null;
  return row.served ? null : "trailParkUncountedNoLift";
}

/** The School row's missing line (HUB_LOC key name) by state. null = no line. */
export function schoolMissingOf(s: SchoolState): "receiptMissingSchoolNone" | "receiptMissingSchoolGreen" | "receiptMissingSchoolWaiting" | null {
  switch (s) {
    case "none": case "off": return "receiptMissingSchoolNone";
    case "noGreen": case "noOpenGreen": return "receiptMissingSchoolGreen";
    case "waiting": return "receiptMissingSchoolWaiting";
    default: return null;   // "closed" too: a state, not a missing part
  }
}

/** One IconText of a tooltip, as the tooltip key sees it: its text with tags (the English fallback: tags are the same in every locale)
 *  and whether it is a one-line row (`line`, a missing-line part). */
export interface IconKeySource { text: string; line: boolean }

/** At most this many icon | word pairs per tooltip key row (the key never needs flex-wrap, which Gameface lacks). */
export const ICON_KEY_PER_ROW = 3;

/**
 * The tooltip key (legend at the point of use): the `<icon:NAME>` names a tooltip shows as images, once each, in legend
 * order, cut into rows of ICON_KEY_PER_ROW. Marks are left out (their row text already says the word). Mode "words" shows no image, so
 * no key. Mode "flex" shows images only in one-line rows, so only those count. A name without a legend row is left out (test-hub-rules T42 forbids it
 * in text anyway).
 */
export function iconKeyRows(sources: readonly IconKeySource[], mode: "inline" | "flex" | "words", order: readonly string[]): string[][] {
  if (mode === "words") return [];
  const seen = new Set<string>();
  for (const src of sources) {
    if (!src || (mode === "flex" && !src.line)) continue;
    for (const tk of iconTokens(src.text)) if (tk.kind === "icon" && order.indexOf(tk.name) >= 0) seen.add(tk.name);
  }
  const names = order.filter((n) => seen.has(n));
  const rows: string[][] = [];
  for (let i = 0; i < names.length; i += ICON_KEY_PER_ROW) rows.push(names.slice(i, i + ICON_KEY_PER_ROW));
  return rows;
}

/* ---- the key row width budget. At text scale 1.25 the Variety key row 2 (double-black, open or patchy) measured
 * scrollWidth 730 px in a 720 px box (4K). Gameface has no flex-wrap, and a measure-then-repack
 * would lag a drawn frame and change the balloon after it opened. So the key packs its pairs by an ESTIMATE, at mount, from the
 * text scale alone: no size read, no second render. The estimate leans wide (row 2 at text scale 1.25: 740 px estimated, 730 px measured), so a row
 * breaks a little early rather than late. ------------------------------------------------------------------------------------- */

/** Overpass-Regular advance widths in em: the game's --fontFamily is Overpass, then Noto Sans (index.css :root); the files ship in
 *  Cities2_Data/Content/Game/UI/Fonts (hmtx / unitsPerEm 1000). Lowercase and the punctuation of the icon words. */
const GLYPH_EM: Readonly<Record<string, number>> = {
  a: 0.53, b: 0.56, c: 0.5, d: 0.56, e: 0.54, f: 0.33, g: 0.56, h: 0.56, i: 0.25, j: 0.25, k: 0.53, l: 0.26, m: 0.85, n: 0.56, o: 0.56,
  p: 0.56, q: 0.56, r: 0.39, s: 0.47, t: 0.37, u: 0.56, v: 0.51, w: 0.72, x: 0.52, y: 0.53, z: 0.51, " ": 0.24, "-": 0.4, ".": 0.23,
  ",": 0.23, "(": 0.34, ")": 0.34, "%": 0.87, "/": 0.49, "'": 0.21,
};
/** Any other character (capitals, digits, other scripts): wider than most lowercase, so the estimate stays on the safe side. */
const GLYPH_EM_OTHER = 0.8;

/** The estimated width of a one-line text in em of its own font. */
export function textEm(s: string): number {
  let em = 0;
  for (const ch of String(s ?? "")) em += GLYPH_EM[ch] ?? GLYPH_EM_OTHER;
  return em;
}

/** .tipLines max-width (hub.module.scss): the box a tooltip key row must fit, in rem. */
export const TIP_MAX_REM = 360;
/** The share of TIP_MAX_REM a key row may fill by the estimate. */
export const ICON_KEY_FILL = 0.98;
/** .iconKeyGap (0.8em between pairs) and .iconGap (0.3em between an icon and its word). */
export const ICON_KEY_GAP_EM = 0.8;
const ICON_WORD_GAP_EM = 0.3;

/** The tooltip font in rem: vanilla --fontSizeS of index.css :root, calc(14rem * var(--fontScale) + var(--fontScaleChange) * 1.1 * 14rem)
 *  (.tooltip-base sets font-size: var(--fontSizeS); the 16rem form belongs to .menu-theme, the main menu). */
export function tipFontRem(scale: number): number {
  const s = Number.isFinite(scale) && scale > 0 ? scale : 1;
  return 14 * s + (s - 1) * 1.1 * 14;
}

/** One key pair in em: the icon (.iconImg 1.3em, .iconImgWide 1.95em, damped by the text scale) + 0.3em + its word. */
export function iconKeyPairEm(word: string, wide: boolean, scale: number): number {
  const s = Number.isFinite(scale) && scale > 0 ? scale : 1;
  return (wide ? 1.95 : 1.3) * (1 - (s - 1) / 2) + ICON_WORD_GAP_EM + textEm(word);
}

/** The em a key row may take at a text scale. */
export function iconKeyBudgetEm(scale: number): number {
  return TIP_MAX_REM * ICON_KEY_FILL / tipFontRem(scale);
}

/**
 * The key rows re-packed to fit: the names in the same order, at most ICON_KEY_PER_ROW per row, and a new row before a pair that would
 * take the row past `budgetEm`. A pair wider than the budget alone gets its own row (its word never wraps). `pairEm` gives a pair's
 * width in em. Pure: the same names and scale always give the same rows, so the key never re-lays out after it opened.
 */
export function iconKeyFit(rows: readonly (readonly string[])[], pairEm: (name: string) => number, budgetEm: number): string[][] {
  const out: string[][] = [];
  let cur: string[] = [];
  let width = 0;
  for (const name of rows.reduce<string[]>((a, r) => a.concat(r), [])) {
    const w = pairEm(name);
    const next = cur.length ? width + ICON_KEY_GAP_EM + w : w;
    if (cur.length && (cur.length >= ICON_KEY_PER_ROW || next > budgetEm)) {
      out.push(cur);
      cur = [name];
      width = w;
    } else {
      cur.push(name);
      width = next;
    }
  }
  if (cur.length) out.push(cur);
  return out;
}

/** The Mountain fold's fact sheet, the numbers a resort's web page or paper trail map lists. Inputs are one area's rows (runsOf /
 *  liftsOf of the same sign). Pistes = runs that are not cat tracks. Longest = the longest trail, cat tracks included, by lengthM (horizontal; ties: the first in
 *  C#'s order), "" and -1 without one. Snowmaking / night = the pistes whose feature is on (gunSpacingM / lightSpacingM > 0); the share is of
 *  the piste plan area (-1 without piste area). Lifts = complete rows only (LIFT_STATE Running or Static), counted per type in
 *  LIFT_TYPE_IDS order (an unknown type counts in `lifts` only). Nothing is recomputed that C# sends as a total (vertical, area, capacity). */
export interface MountainFacts {
  pistes: number;
  catTracks: number;
  longestM: number;
  longestName: string;
  snowmakingPct: number;
  nightRuns: number;
  lifts: number;
  liftsByType: Array<{ type: string; count: number }>;
}
export function mountainFacts(runs: readonly RunRow[] | null | undefined, lifts: readonly LiftRow[] | null | undefined,
  typeIds: readonly string[]): MountainFacts {
  let pistes = 0, catTracks = 0, longestM = -1, longestName = "", nightRuns = 0, area = 0, gunArea = 0;
  for (const r of runs ?? []) {
    if (!r) continue;
    // The longest line in the list, so a long green cat track there is never longer than the "longest trail"
    if (r.lengthM > longestM) { longestM = r.lengthM; longestName = r.name ?? ""; }
    if (r.kind === RUN_KIND.CatTrack) { catTracks++; continue; }
    pistes++;
    const a = r.areaM2 > 0 ? r.areaM2 : 0;
    area += a;
    if (r.gunSpacingM > 0) gunArea += a;
    if (r.lightSpacingM > 0) nightRuns++;
  }
  const counts = new Map<string, number>();
  let complete = 0;
  for (const l of lifts ?? []) {
    if (!l || (l.state !== LIFT_STATE.Running && l.state !== LIFT_STATE.Static)) continue;
    complete++;
    counts.set(l.type, (counts.get(l.type) ?? 0) + 1);
  }
  const liftsByType: Array<{ type: string; count: number }> = [];
  for (const id of typeIds) { const n = counts.get(id) ?? 0; if (n > 0) liftsByType.push({ type: id, count: n }); }
  return {
    pistes, catTracks, longestM, longestName, nightRuns, lifts: complete, liftsByType,
    snowmakingPct: area > 0 ? Math.round((100 * gunArea) / area) : -1,
  };
}

/** The pager draws one dot per page up to this many pages, else the "N / COUNT" text. */
export const PAGER_DOTS_MAX = 6;

/** The row whose name labels the pager's forward button (fit.tsx). `pageOf[i]` = the page of row i, `titled[i]` = row i
 *  names a part of the view (a PagePart marker: each paged view is cut into parts with fixed short names, PAGE_NAME). `skip[i]` = row i
 *  is a divider: a page that starts with dividers is named by its first other row. The next page's first row when it is named; else the
 *  first named row on the next page. Never a part whose title is on the shown page (a continued part): the button then reads the next
 *  section or "Next page". -1 when there is no next page or no named row on it. */
export function nextPageTitleRow(pageOf: readonly number[], titled: readonly boolean[], shown: number, skip: readonly boolean[] = []): number {
  let first = pageOf.indexOf(shown + 1);
  if (first < 0) return -1;
  while (first + 1 < pageOf.length && pageOf[first + 1] === shown + 1 && skip[first] && !titled[first]) first++;
  if (titled[first]) return first;
  for (let i = first + 1; i < pageOf.length && pageOf[i] === shown + 1; i++) if (titled[i]) return i;
  return -1;
}

/** Where the next page starts when the view pager breaks before row `i` (the first row that does not fit; `start` = the first row of the page
 *  being filled). A section heading is never the last thing of a page: when row i-1 is a heading (`heading[k]`), the break moves up to it, and
 *  past the headings that stand right before it and the markers that open its part (`marker[k]`: the divider and the PagePart row), so the part starts a page whole.
 *  Row i itself may be the heading or a marker of the part: then the markers before it move too.
 *  `heights` guards the page left behind: with no drawn row left on it (everything above was markers) the heading stays where it fell. */
export function breakBeforeHeading(i: number, start: number, heading: readonly boolean[], marker: readonly boolean[], heights: readonly number[]): number {
  const opens = heading[i] || marker[i];
  if (!(i - 1 > start) || !(heading[i - 1] || (opens && marker[i - 1]))) return i;
  let from = i - 1;
  while (from - 1 > start && (marker[from - 1] || heading[from - 1])) from--;
  for (let k = start; k < from; k++) if (heights[k] > 0) return from;
  return i;
}

/* ---- 1.1 hub life: skier levels (H-B), the Today card (H-C) -------------------------------------------------------------------- */

/** The day ledger row of an area (skiDay binding), or null: the ledger not ready, Not linked, or the area not listed yet. */
export function skiDayOf(state: SkiDayState | null | undefined, sign: Entity | null | undefined): SkiDayArea | null {
  if (!state || !state.ready || !sign || (sign.index | 0) === 0) return null;
  for (const a of state.areas ?? []) if (a && sameEntity(a.sign, sign)) return a;
  return null;
}

/** The level bar's four integer flex parts (Beginner .. Expert). A missing, negative or not finite count is 0. */
export function levelParts(levels: readonly number[] | null | undefined): number[] {
  const out = [0, 0, 0, 0];
  for (let i = 0; i < 4; i++) {
    const v = levels ? levels[i] : 0;
    out[i] = typeof v === "number" && Number.isFinite(v) && v > 0 ? Math.round(v) : 0;
  }
  return out;
}

/** The level whose skiers most often found no trail of their own from a lift top (C# SkiResortDayRules.MissingLevel: the share and
 *  the floor are C#'s), or -1. The summer shows none: no trail is open, so nothing is missing for a reason the player can fix. */
export function skierMissingLevel(a: SkiDayArea | null, summer: boolean): number {
  if (!a || summer) return -1;
  const m = a.missingLevel | 0;
  return m >= 0 && m <= 3 ? m : -1;
}

/** The ski area is closed: no trail counts open (the score's SummerMode, or the season hint). Why: closedSeasonLine. */
export function todaySummer(l: ResortLive | null): boolean {
  return !!l && (l.summer || l.seasonHint === SEASON_HINT.ClosedForSummer);
}

/** The old runs of a 1.0 save wait for the conversion (TrailConvertSystem: Preparing, Offer or Saving with runs, or the last choice was
 *  Undo conversion): they are frozen, score nothing and open no trail until the player chooses. Review (converted, the trails serve) and
 *  None are not waiting. */
export function convertWaiting(c: ConvertState | null | undefined): boolean {
  if (!c) return false;
  if (c.undone && (c.runs | 0) > 0) return true;
  const p = c.phase | 0;
  return (p === CONVERT_PHASE.Preparing || p === CONVERT_PHASE.Offer || p === CONVERT_PHASE.Saving) && ((c.runs | 0) > 0 || (c.total | 0) > 0);
}

/** Which closed-season line the status line and the Today card say while todaySummer holds (an old save in February at -15 C
 *  read "Closed for the summer"). The score's summer mode means only "no trail counts"; the lodge season (C# LodgeSeasonOf, the
 *  calendar) and openSeason say why: "convert" in the open season while the old runs wait for the conversion, "snow" in the open season
 *  with no open trail (it waits for snow: a November before the first snow read "Closed for the summer"), "autumn" one or two months before the open season (todayAutumn) and always
 *  outside the player's own months (they can end in a winter) and on the last evening of them, else "summer". */
export type ClosedSeasonLine = "convert" | "snow" | "autumn" | "summer";
export function closedSeasonLine(l: ResortLive | null | undefined, waiting: boolean): ClosedSeasonLine {
  const season = l ? l.lodgeSeason : -1;
  const own = !!l && l.seasonOwn === true;
  const open = !(l && l.seasonOver === true) && ((season === LODGE_SEASON.Winter && !own) || (!!l && l.openSeason === true));
  if (waiting && (open || season === LODGE_SEASON.Spring)) return "convert";
  if (open) return "snow";
  return l && (own || todayAutumn(l)) ? "autumn" : "summer";
}

/** The Trails, Lifts and Buildings tiles show how many the area has, not "0 / 8", while the area is closed for the season (the status line's summer and
 *  off-season lines). In the open season with no open trail, at night or in a storm the open count is the news and stays. */
export function tilesOffSeason(l: ResortLive | null | undefined, waiting: boolean): boolean {
  return todaySummer(l ?? null) && closedWhy(l, waiting) === "offSeason";
}

/** Months before the climate winter a trail may open (C# SnowGunPlumeRules.OpenMonthsBeforeWinter). */
export const OPEN_MONTHS_BEFORE_WINTER = 1;

/** The off-season note is the autumn one: the month is one or two months before the area's opening month (seasonOpenMonth), so the
 *  note says the season comes, never "summer". false while unknown. */
export function todayAutumn(l: ResortLive | null): boolean {
  const open = seasonOpenMonth(l);
  if (!l || open < 0 || !(l.seasonMonth >= 0) || !(l.seasonFirstMonth >= 1)) return false;
  const ahead = (((open - (l.seasonFirstMonth - 1) - Math.floor(l.seasonMonth)) % 12) + 12) % 12;
  return ahead >= 1 && ahead <= 2;
}

/** The status line opens the Today card only when it has something to expand: never for Not linked, no trails yet, settling after a
 *  load, or an unknown row (design H-C 2.1: a control with nothing to act on is not drawn). */
export function todayAvailable(row: ResortRow | null, live: ResortLive | null): boolean {
  const v = statusVariant(row, live);
  return v !== "unlinked" && v !== "noRuns" && v !== "settling" && v !== "unknown";
}

/** The lifts' state as ONE answer for the status line, the Today card's Lifts row and the lift rows (they never disagree).
 *  - "all": every counted lift runs. "stopped" n / "closedSome" n / "closedStopped": some run, the others stopped / closed / both.
 *  - "night": NO counted lift runs and at least one is closed only for the night; `stopped` = the lifts stopped by a problem (they
 *    stay problems in the band, they never make the area read Open).
 *  - "closed": no counted lift runs and none for the night (held for no open trail, closed by the player, a storm, or every one
 *    stopped); `stopped` as above. "none": no counted lift. */
export type TodayLifts = { kind: "none" } | { kind: "all" } | { kind: "closed"; stopped: number } | { kind: "night"; stopped: number }
  | { kind: "stopped"; n: number } | { kind: "closedSome"; n: number } | { kind: "closedStopped"; closed: number; stopped: number };

/** The Today card's Lifts value and the status line's lift state. Unfinished lifts do not count. A lift without power, with a missing
 *  section or with its chairs stopped is stopped. A lift held for want of an open trail (LIFT_STATUS.Closed) or closed by the player or
 *  any closedWhy (closedIds: entityId of its base station) is closed, never stopped; of those, closedWhy Night (nightIds, outside the
 *  lift hours) is closed for the night. A lift without power that is closed for the night is closed for the night, not stopped: its
 *  power matters when it opens, and the band leaves its row out (bandRowsShown). A lift that is neither runs. No lift running: night
 *  when any lift is closed for the night, else closed (one stopped lift at 21:44 read "1 stopped" under an "Open" header while nothing ran). */
export function todayLifts(lifts: readonly LiftRow[], closedIds: ReadonlySet<string>, nightIds?: ReadonlySet<string>): TodayLifts {
  let counted = 0, stopped = 0, closed = 0, night = 0;
  for (const l of lifts) {
    if (!l || l.status === LIFT_STATUS.Unfinished) continue;
    counted++;
    if (l.status === LIFT_STATUS.NoPower && nightIds && nightIds.has(entityId(l.entity))) {
      closed++;
      night++;
    } else if (l.status === LIFT_STATUS.NoPower || l.status === LIFT_STATUS.SectionMissing || l.status === LIFT_STATUS.ChairsStopped || l.status === LIFT_STATUS.Destroyed) stopped++;
    else if (l.status === LIFT_STATUS.Closed || closedIds.has(entityId(l.entity))) {
      closed++;
      if (l.status !== LIFT_STATUS.Closed && nightIds && nightIds.has(entityId(l.entity))) night++;
    }
  }
  if (counted === 0) return { kind: "none" };
  if (stopped + closed === counted) return night > 0 ? { kind: "night", stopped } : { kind: "closed", stopped };
  if (stopped > 0 && closed > 0) return { kind: "closedStopped", closed, stopped };
  if (stopped > 0) return { kind: "stopped", n: stopped };
  if (closed > 0) return { kind: "closedSome", n: closed };
  return { kind: "all" };
}

/** No lift of the area runs now (todayLifts night or closed). The status line then never says "Open". */
export function noLiftRuns(s: TodayLifts): boolean {
  return s.kind === "night" || s.kind === "closed";
}

/** Why a counted lift does not run, as the Today card's Lifts row names it. storm, debris (a slide's debris or a ruined station), no
 *  power, stopped (a missing section, chairs stopped), closed (the player's Close, no open trail, avalanche control, the night). "other"
 *  sums the kinds past the row's third. */
export type LiftReason = "storm" | "noPower" | "debris" | "stopped" | "closed" | "other";
export interface LiftReasons { running: number; counted: number; parts: { kind: LiftReason; n: number }[] }

/** The Today card's Busiest lift and Longest line need this many rides in the area today: from one or two rides they named a lift at
 *  random. Under it they read the dash. */
export const DAY_SAMPLE_MIN_RIDES = 10;

/** The row's order of the reasons: the ones the player can see or fix first. */
const LIFT_REASON_ORDER: readonly LiftReason[] = ["storm", "noPower", "debris", "stopped", "closed"];
/** The row names at most this many reasons ("2 of 7 running · 3 storm hold · 2 no power"); a fourth and a fifth fold into "other". */
export const LIFT_REASONS_SHOWN = 3;

/** The Today card's Lifts row: running of counted (unfinished lifts do not count, as todayLifts) and each reason for the rest, by
 *  LIFT_REASON_ORDER. `counts`: the liftRiders rows of the same area (closedWhy, the player's Close), null while not ready (every
 *  complete Running lift then runs). */
export function liftReasons(lifts: readonly LiftRow[],
  counts: ReadonlyArray<{ entity: Entity; closed: boolean; closedWhy: number } | null | undefined> | null | undefined): LiftReasons {
  const why = new Map<string, { closed: boolean; closedWhy: number }>();
  for (const c of counts ?? []) if (c) why.set(entityId(c.entity), c);
  const n: Record<string, number> = { storm: 0, noPower: 0, debris: 0, stopped: 0, closed: 0 };
  let counted = 0, running = 0;
  for (const l of lifts) {
    if (!l || l.status === LIFT_STATUS.Unfinished) continue;
    counted++;
    const c = why.get(entityId(l.entity));
    // without power but closed for the night (nightLiftIds): closed, as the band leaves its power row out (bandRowsShown)
    const idleNight = !!c && !c.closed && nightWhy(c.closedWhy);
    if (l.status === LIFT_STATUS.NoPower && !idleNight) n.noPower++;
    else if (l.status === LIFT_STATUS.Destroyed) n.debris++;
    else if (l.status === LIFT_STATUS.SectionMissing || l.status === LIFT_STATUS.ChairsStopped) n.stopped++;
    else if (c && c.closedWhy === LIFT_CLOSED_WHY.Storm) n.storm++;
    else if (c && (c.closedWhy === LIFT_CLOSED_WHY.Debris || c.closedWhy === LIFT_CLOSED_WHY.Destroyed)) n.debris++;
    else if (l.status === LIFT_STATUS.Closed || (c && (c.closed || c.closedWhy > LIFT_CLOSED_WHY.None))) n.closed++;
    else running++;
  }
  const all = LIFT_REASON_ORDER.filter((k) => n[k] > 0).map((k) => ({ kind: k, n: n[k] }));
  if (all.length <= LIFT_REASONS_SHOWN) return { running, counted, parts: all };
  const kept = all.slice(0, LIFT_REASONS_SHOWN - 1);
  kept.push({ kind: "other", n: all.slice(LIFT_REASONS_SHOWN - 1).reduce((s, p) => s + p.n, 0) });
  return { running, counted, parts: kept };
}

/** Some lifts run and some are out for a fault or the weather (storm, debris, no power, stopped): the status line reads "Limited" in
 *  the warning color, never the calm "Open". A lift the player closed, or one waiting for snow or the morning control, is no fault. */
export function liftsLimited(r: LiftReasons, s: TodayLifts): boolean {
  if (noLiftRuns(s) || r.running <= 0) return false;
  return r.parts.some((p) => p.kind === "storm" || p.kind === "noPower" || p.kind === "debris" || p.kind === "stopped" || p.kind === "other");
}

/** The empty Events list's words. "calm" ("No events today.") only while nothing is wrong now. With a lift out for any reason but
 *  a plain close (liftReasons), or a band row of severity 2 (`bandSevere`), "none" ("No events listed yet."): the calm line stood under a
 *  "no power" band while riders hung on a stopped chair. */
export function noEventsWord(r: LiftReasons, bandSevere: boolean): "calm" | "none" {
  if (bandSevere) return "none";
  return r.parts.some((p) => p.kind !== "closed") ? "none" : "calm";
}

/** the stopped lifts of todayLifts all have no power (LIFT_STATUS.NoPower), so the Today card says the Lifts list's own
 *  word ("No power: 2") instead of "2 stopped". false with no stopped lift or any other stop (a missing section, chairs stopped).
 *  A lift without power in `nightIds` is closed for the night in todayLifts, not stopped, so it is not counted here either. */
export function todayStoppedNoPower(lifts: readonly LiftRow[], nightIds?: ReadonlySet<string>): boolean {
  let stopped = 0, noPower = 0;
  for (const l of lifts) {
    if (!l || l.status === LIFT_STATUS.Unfinished) continue;
    if (l.status === LIFT_STATUS.NoPower) {
      if (nightIds && nightIds.has(entityId(l.entity))) continue;
      stopped++;
      noPower++;
    } else if (l.status === LIFT_STATUS.SectionMissing || l.status === LIFT_STATUS.ChairsStopped || l.status === LIFT_STATUS.Destroyed) stopped++;
  }
  return stopped > 0 && stopped === noPower;
}

/** the lifts of the area that run but get no skiers (LiftRiderCount.feed NoWayIn / OnlyFromUnfed, the band's LiftNoRiders
 *  problem), so "All open" carries the note "· N without riders". `runningIds`: entityId of the running lifts' base stations
 *  (runningLiftIds). 0 while the counts are not ready. */
export function liftsWithoutRiders(counts: ReadonlyArray<{ entity: Entity; feed: number } | null | undefined> | null | undefined,
  runningIds: ReadonlySet<string>): number {
  let n = 0;
  for (const c of counts ?? []) {
    if (!c || !(c.feed === LIFT_FEED.NoWayIn || c.feed === LIFT_FEED.OnlyFromUnfed)) continue;
    if (runningIds.has(entityId(c.entity))) n++;
  }
  return n;
}

/** The Lifts tile's "Open without riders: N". An open lift that no skier reaches stays open (it runs; a
 *  skier who got there could ride), so the tile keeps counting it and its tip names it, the count the Today card's "All open · N without
 *  riders" and the band's "no skiers reach it" row use (liftsWithoutRiders). `lifts` are every lift row; the area's are those of `sign`.
 *  `riders` is the liftRiders snapshot: 0 unless it is ready and of the same area. Never more than `open` (the tile's open count). */
export function liftsOpenNoRiders(lifts: readonly LiftRow[] | null | undefined,
  riders: { ready: boolean; sign: Entity; lifts: ReadonlyArray<{ entity: Entity; closed: boolean; closedWhy: number; feed: number } | null | undefined> } | null | undefined,
  sign: Entity | null | undefined, open: number): number {
  if (!riders || !riders.ready || !sign || !sameEntity(riders.sign, sign) || !(open > 0)) return 0;
  const area: LiftRow[] = [];
  for (const r of lifts ?? []) if (r && sameEntity(r.sign, sign)) area.push(r);
  const n = liftsWithoutRiders(riders.lifts, runningLiftIds(area, closedLiftIds(riders.lifts)));
  return Math.min(n, open);
}

/** The status line's lift state of the shown area: todayLifts over its lifts and the liftRiders rows (counts) of the same area.
 *  counts null (not ready, another area's snapshot): every complete Running lift reads running. */
export function areaLifts(lifts: readonly LiftRow[], counts: ReadonlyArray<{ entity: Entity; closed: boolean; closedWhy: number } | null | undefined> | null | undefined): TodayLifts {
  return todayLifts(lifts, closedLiftIds(counts), nightLiftIds(counts));
}

/** What seasonDone reads. */
type SeasonFacts = Pick<ResortLive, "seasonHint"> & Partial<Pick<ResortLive, "summer" | "openSeason" | "seasonOver">>;

/** Out of the season: no trail of the area opens in the coming morning, whatever its snow. So nothing promises the morning: the status line,
 *  the trails and the lifts all ask here. The calendar's off-season (ClosedForSummer), a date out of the season with no trail open (a cold
 *  October before a December winter), or the player's months over by the morning (seasonOver, from noon of the last day on). One
 *  exception: the evening before the opening still reads out of the season, though trails can open that morning. */
export function seasonDone(l: SeasonFacts | null | undefined): boolean {
  return !!l && (l.seasonHint === SEASON_HINT.ClosedForSummer || (l.summer === true && l.openSeason === false) || l.seasonOver === true);
}

/** A closed trail of the area stays closed, whatever its snow: seasonDone, or a date out of the season while another trail is still open on
 *  the snow that is left (April). A trail opens only in the open season (C# TrailSnowRules.GatedState). */
export function closedTrailsStay(l: SeasonFacts | null | undefined): boolean {
  return seasonDone(l) || (!!l && l.openSeason === false);
}

/** The nights from the last evening of the player's months on: the status line says the season is over, also while the trails count open. Night is
 *  the area's lift hours or, before 22:00 with a lit trail, its lifts all closed for the night (areaLifts). */
export function seasonOverNight(l: Pick<ResortLive, "outOfHours"> & Partial<Pick<ResortLive, "seasonOver">> | null | undefined, lifts: TodayLifts): boolean {
  return !!l && l.seasonOver === true && (l.outOfHours === true || lifts.kind === "night");
}

/** The trail rows read the night close ("Closed for the night", then the snow line only when the snow would keep the trail shut in the
 *  morning, nightSnowLineShown): the area is outside its lift hours (ResortLive.outOfHours, C# the lifts' own hours rule), or the lifts
 *  say so (areaLifts kind night). Never out of the season (seasonDone). Not from
 *  the lifts alone: at 22:26 every lift of an area whose trails all waited for the morning check read "no open trail" (C# LiftClosedWhyOf
 *  ranks it over the night), so the trail fell back to its snow line. Not from ResortLive.summer either: the score sets it whenever no
 *  trail counts open, so a winter night with every trail shut read as off-season (measured in game, a December night on Corwen). */
export function trailsNightClosed(live: (Pick<ResortLive, "outOfHours"> & SeasonFacts) | null | undefined, lifts: TodayLifts): boolean {
  if (seasonDone(live)) return false;
  return (!!live && live.outOfHours === true) || lifts.kind === "night";
}

/** trailNightMin of a trail that is closed now and does not open again this season, while it may still count open. */
export const TRAIL_SEASON_DONE = -2;

/** When a trail closed for the night opens again (minutes after midnight): 0 = it is not closed for the night, -1 = it stays closed (no
 *  lights, and no daylight today), TRAIL_SEASON_DONE on the last evening of the player's months. `areaNight` = areaTrailsNight. A trail without lights also closes with the sun (ResortLive.dark) while
 *  the lit ones go on. Never by the dark out of the season (seasonDone). */
export function trailNightMin(areaNight: boolean, live: (Pick<ResortLive, "dark" | "unlitOpenMin"> & Partial<Pick<ResortLive, "outOfHours">> & SeasonFacts) | null | undefined,
  lit: boolean): number {
  const dark = !lit && !!live && live.dark === true;
  if (live && seasonDone(live)) return live.seasonOver === true && (dark || areaNight || live.outOfHours === true) ? TRAIL_SEASON_DONE : 0;
  if (!areaNight && !dark) return 0;
  return lit || !live || !Number.isFinite(live.unlitOpenMin) ? LIFTS_OPEN_MIN : live.unlitOpenMin < 0 ? -1 : live.unlitOpenMin;
}

/** The state mark of a trail (the row's dot, the trail map): closed while it is closed for the night (`night` = trailNightMin) or by the
 *  player, else its state by the snow (RunLive.openState, which does not move at dusk). */
export function trailStateShown(openState: number, closedByPlayer: boolean, night: number): number {
  return closedByPlayer || (night !== 0 && openState !== OPEN_STATE.None) ? OPEN_STATE.Closed : openState;
}

/** The hazard a trail's row names. At night a control with hazardUntilMin -1 says nothing: it ends before the trail opens again. One with -2 lasts
 *  past the trail's close and stays (C# DaylightRules.ControlWordsOf). */
export function trailHazardShown(live: Pick<RunLive, "hazard" | "hazardUntilMin"> | null | undefined, night: number): number {
  if (!live) return RUN_HAZARD.None;
  return live.hazard === RUN_HAZARD.Control && night !== 0 && live.hazardUntilMin === -1 ? RUN_HAZARD.None : live.hazard;
}

/** Night in the shown area, for trailNightMin: trailsNightClosed, or seasonOverNight on the last evening. From its lift rows and the liftRiders
 *  snapshot (null = its counts are not there yet). */
export function areaTrailsNight(live: ResortLive | null | undefined, lifts: readonly LiftRow[],
  riders: { ready: boolean; sign: Entity; lifts: ReadonlyArray<{ entity: Entity; closed: boolean; closedWhy: number } | null | undefined> } | null | undefined, sign: Entity): boolean {
  const state = areaLifts(lifts, riders && riders.ready && sameEntity(riders.sign, sign) ? riders.lifts : null);
  return trailsNightClosed(live, state) || seasonOverNight(live, state);
}

/** The plan of the trail map: "1" for each of its trails drawn closed, "0" for the others, in their order. Closed by the snow or the player
 *  (TrailMapTrail.openState), by a hazard, or for the night, as in the Trails list. A string, so an unchanged answer redraws nothing. */
export function trailsShutKey(trails: ReadonlyArray<{ entity: Entity; openState: number }>, runs: ReadonlyArray<Pick<RunRow, "entity" | "lightSpacingM"> | null | undefined> | null | undefined,
  runLive: readonly RunLive[] | null | undefined, live: ResortLive | null | undefined, areaNight: boolean): string {
  const lit = new Set<string>(), hazards = runLiveMap(runLive);
  for (const r of runs ?? []) if (r && r.lightSpacingM > 0) lit.add(entityId(r.entity));
  const litNight = trailNightMin(areaNight, live, true), unlitNight = trailNightMin(areaNight, live, false);
  return trails.map((r) => {
    const id = entityId(r.entity), night = lit.has(id) ? litNight : unlitNight;
    const shut = trailHazardShown(hazards.get(id), night) !== RUN_HAZARD.None;
    return trailStateShown(r.openState, shut, night) === OPEN_STATE.Closed ? "1" : "0";
  }).join("");
}

/** The share of a trail with enough snow that opens it (C# RunSnowRules.OpenAtShare 0.60; the "It opens at 60%" text). */
export const TRAIL_OPEN_SHARE_PCT = 60;

/** At night a trail's detail leads with the night reason; its snow line follows only when the snow would still keep the trail shut in the
 *  morning: a patchy or estimated-closed trail, a gap in the snow (top-to-bottom rule), or a closed trail under the opening share. A
 *  trail open by its snow, or closed at the opening share or more (it opens in the morning), keeps no snow line. */
export function nightSnowLineShown(live: Pick<RunLive, "openState" | "snowPct" | "snowGap" | "snowEstimated"> | null | undefined): boolean {
  if (!live) return false;
  if (live.openState === OPEN_STATE.Open || live.openState === OPEN_STATE.None) return false;
  if (live.openState === OPEN_STATE.Partly) return true;
  if (live.snowGap !== RUN_SNOW_GAP.None || live.snowEstimated) return true;
  return live.snowPct < TRAIL_OPEN_SHARE_PCT;
}

/** A closed trail whose snow already reaches the opening share (no gap in it) is not shut by its snow: it waits for the patrol
 *  (C# TrailSnowRules.GatedState: it opens at 07:00 or a later full hour up to 12:00, after holding the bar for hours), or for the season. Its row
 *  must not say "It opens at 60%" while 71% of it has the snow. */
export function closedWaitsForCheck(live: Pick<RunLive, "openState" | "snowPct" | "snowGap" | "snowEstimated"> | null | undefined): boolean {
  if (!live || live.openState !== OPEN_STATE.Closed || live.snowEstimated) return false;
  return live.snowGap === RUN_SNOW_GAP.None && live.snowPct >= TRAIL_OPEN_SHARE_PCT;
}

/** The lift hours' first chair, minutes after midnight (C# SkiDayRules.LiftsOpenHour = 9.0; test-hub-rules ties the pair). */
export const LIFTS_OPEN_MIN = 540;
/** When a lit trail closes, minutes after midnight (C# SkiDayRules.NightCloseHour = 22.0; test-hub-rules ties the pair). */
export const NIGHT_CLOSE_MIN = 1320;

/** The area's last ride of the day: the latest LiftRow.lastRideMin of its lifts (minutes after midnight), -1 when no lift has one.
 *  `ids` (entityId of the base station) limits it to those lifts. */
export function todayLastRide(lifts: readonly LiftRow[], ids?: ReadonlySet<string>): number {
  let m = -1;
  for (const l of lifts) {
    if (!l || !Number.isFinite(l.lastRideMin) || l.lastRideMin <= m) continue;
    if (ids && !ids.has(entityId(l.entity))) continue;
    m = l.lastRideMin;
  }
  return m;
}

/** The clock a lift row shows beside its status. "closes": the lift takes riders now; the time is its posted last ride
 *  (LiftRow.lastRideMin, C# SkiLiftDayRules.PostedMinute: a quarter hour). "lastRide": closed for the night after the area had rides
 *  today (the ski day rolls at 05:00). "opens": closed for the night before any ride today (LIFTS_OPEN_MIN). null: no clock (a lift
 *  stopped, closed for another reason, unfinished, or no time known). `why` = LiftRiderCount.closedWhy of its base station,
 *  `unlitOpenMin` = ResortLive.unlitOpenMin (a lift with unlit trails only opens with them; -1 = not today). `done` = seasonDone of the
 *  area: only a lift that runs for sightseers still says when it opens. */
export type LiftClock = { kind: "closes" | "lastRide" | "opens"; min: number } | null;

export function liftClock(row: LiftRow, why: number, rodeToday: boolean, areaNight = false, unlitOpenMin = LIFTS_OPEN_MIN, done = false): LiftClock {
  const c = liftClockAnyDay(row, why, rodeToday, areaNight, unlitOpenMin);
  return done && c && c.kind === "opens" && !runsInSummer(row) ? null : c;
}

function liftClockAnyDay(row: LiftRow, why: number, rodeToday: boolean, areaNight: boolean, unlitOpenMin: number): LiftClock {
  if (!row) return null;
  // Closed for the night: a lift held by "no open trail" (status Closed; C# LiftClosedWhyOf ranks NoTrail over Night, so its why is NoTrail)
  // reads the same clock as the tram that kept Running. `areaNight` = the area is outside its lift hours (never out of the season).
  if (row.status === LIFT_STATUS.Closed && (nightWhy(why) || (areaNight && why === LIFT_CLOSED_WHY.NoTrail))) {
    if (!rodeToday) return why === LIFT_CLOSED_WHY.Dark && unlitOpenMin < 0 ? null : { kind: "opens", min: why === LIFT_CLOSED_WHY.Dark ? unlitOpenMin : LIFTS_OPEN_MIN };
    return row.lastRideMin >= 0 ? { kind: "lastRide", min: row.lastRideMin } : null;
  }
  if (row.status !== LIFT_STATUS.Running) return null;
  if (nightWhy(why)) {
    if (!rodeToday) return why === LIFT_CLOSED_WHY.Dark && unlitOpenMin < 0 ? null : { kind: "opens", min: why === LIFT_CLOSED_WHY.Dark ? unlitOpenMin : LIFTS_OPEN_MIN };
    return row.lastRideMin >= 0 ? { kind: "lastRide", min: row.lastRideMin } : null;
  }
  if (why > LIFT_CLOSED_WHY.None) return null;
  return row.lastRideMin >= 0 ? { kind: "closes", min: row.lastRideMin } : null;
}

/** The Today card's clock row, the same rule as the rows: while a lift runs, "close" = the latest posted last ride of the
 *  running lifts; with none running, "last" = the latest posted last ride once the area had rides today, else "open" (the first chair)
 *  while it is closed for the night and opens again (`over` = ResortLive.seasonOver: only a sightseeing lift of `nightIds` does, as in
 *  liftClock). null = the dash (closed for another reason before any ride, or no time known). */
export type TodayClock = { kind: "close" | "last" | "open"; min: number } | null;

export function todayClock(lifts: readonly LiftRow[], state: TodayLifts, runningIds: ReadonlySet<string>, rodeToday: boolean, over = false,
  nightIds?: ReadonlySet<string>): TodayClock {
  if (state.kind === "none") return null;
  if (!noLiftRuns(state)) {
    const m = todayLastRide(lifts, runningIds);
    return m >= 0 ? { kind: "close", min: m } : null;
  }
  if (rodeToday) {
    const m = todayLastRide(lifts);
    return m >= 0 ? { kind: "last", min: m } : null;
  }
  const opens = !over || lifts.some((x) => runsInSummer(x) && x.status === LIFT_STATUS.Running && !!nightIds && nightIds.has(entityId(x.entity)));
  return state.kind === "night" && opens ? { kind: "open", min: LIFTS_OPEN_MIN } : null;
}

/** The sum of the capacities the rows hold (LiftRow.capacityPerHour >= 0: a lift that carries, or one closed for the night; "–" rows add
 *  nothing). -1 when no row holds one. The fallback of areaCapacityShown. */
export function liftsCapacitySum(lifts: readonly LiftRow[]): number {
  let sum = 0, any = false;
  for (const l of lifts) {
    if (!l || !(l.capacityPerHour >= 0) || !Number.isFinite(l.capacityPerHour)) continue;
    sum += l.capacityPerHour;
    any = true;
  }
  return any ? Math.round(sum) : -1;   // rounded once, like the C# area sum (per-row rounding read 10,793 vs 10,794)
}

/** The capacity the Lifts view shows for one area: the C# area sum (ResortRow.capacityPerHour, -1 = none) when the row is there, else the
 *  rows' own sum. The Overview's Mountain facts show the same number. The trail map and the poster show the mountain's rated sum
 *  (ResortRow.ratedPerHour): a print does not follow the hour. */
export function areaCapacityShown(areaSum: number | null | undefined, lifts: readonly LiftRow[]): number {
  if (typeof areaSum === "number" && Number.isFinite(areaSum)) return areaSum >= 0 ? Math.round(areaSum) : -1;
  return liftsCapacitySum(lifts);
}

/** the total reads "riders/h" instead of "skiers/h" when the lifts that carry all run for sightseers in summer (their
 *  rows say riders/h too). False with no lift that carries. Used by the Lifts view's total. */
export function capacityInRiders(lifts: readonly LiftRow[], summer: boolean): boolean {
  if (!summer) return false;
  let any = false;
  for (const l of lifts) {
    if (!l || !(l.capacityPerHour >= 0) || !Number.isFinite(l.capacityPerHour)) continue;
    if (!runsInSummer(l)) return false;
    any = true;
  }
  return any;
}

/** The line rules (C# LiftRiderRules): a line is "over" a level when it holds more people than the lift loads in that many minutes
 *  (capacity per hour x minutes / 60) and more than the floor. A lift's row names its line from LIFT_LINE_ROW_ON_MIN of loading and drops it
 *  back at LIFT_LINE_ROW_OFF_MIN; the band's long-line row (C# LongLineOnMin / LongLineOffMin, with the holds) is the same rule at
 *  LIFT_LINE_BAND_ON_MIN / LIFT_LINE_BAND_OFF_MIN. test-hub-rules ties every constant to the C# file. */
export const LIFT_LINE_ROW_ON_MIN = 8;
export const LIFT_LINE_ROW_OFF_MIN = 6;
export const LIFT_LINE_BAND_ON_MIN = 15;
export const LIFT_LINE_BAND_OFF_MIN = 10;
export const LIFT_LINE_ROW_ON_FLOOR = 6;
export const LIFT_LINE_ROW_OFF_FLOOR = 4;

/** the people a level allows (C# LiftRiderRules.LineLimit): capacity x minutes / 60 rounded down, at least the floor; -1 for an unknown capacity. */
export function lineLimit(capacityPerHour: number, loadMin: number, floor: number): number {
  if (!(capacityPerHour > 0) || !Number.isFinite(capacityPerHour)) return -1;
  return Math.max(floor, Math.floor((capacityPerHour * loadMin) / 60));
}

/** whether `line` people hold more than the lift loads in `loadMin` minutes (C# LiftRiderRules.LineOver); an unknown capacity: never. */
export function lineOver(line: number, capacityPerHour: number, loadMin: number, floor: number): boolean {
  const limit = lineLimit(capacityPerHour, loadMin, floor);
  return limit >= 0 && Number.isFinite(line) && line > limit;
}

/** whether a row names its line now (C# LiftRiderRules.RowLineShown): on over LIFT_LINE_ROW_ON_MIN of loading, held until the line is back
 *  to LIFT_LINE_ROW_OFF_MIN, so a count wobbling around the level does not flicker the row. */
export function liftLineRowShown(wasShown: boolean, line: number, capacityPerHour: number): boolean {
  return wasShown
    ? lineOver(line, capacityPerHour, LIFT_LINE_ROW_OFF_MIN, LIFT_LINE_ROW_OFF_FLOOR)
    : lineOver(line, capacityPerHour, LIFT_LINE_ROW_ON_MIN, LIFT_LINE_ROW_ON_FLOOR);
}

/** whether the line takes longer to board than the ride lasts (C# LiftRiderRules.Grade = Long): line x 3600 / capacity above the ride
 *  seconds; false with no line, an unknown capacity or an unknown ride. Both sides are the same 1x clock. */
export function lineLongerThanRide(line: number, capacityPerHour: number, rideTimeS: number): boolean {
  if (!(line > 0) || !(capacityPerHour > 0) || !Number.isFinite(capacityPerHour) || !(rideTimeS > 0) || !Number.isFinite(rideTimeS)) return false;
  return (line * 3600) / capacityPerHour > rideTimeS;
}

/** The area had lift rides in today's ski day (the ledger day rolls at 05:00): false without a ledger row. */
export function rodeToday(a: SkiDayArea | null | undefined): boolean {
  return !!a && (a.rides | 0) > 0;
}

/** The base stations (entityId) of the area's lifts that take riders now: complete, Running, no closedWhy and not closed by the player. */
export function runningLiftIds(lifts: readonly LiftRow[], closedIds: ReadonlySet<string>): Set<string> {
  const s = new Set<string>();
  for (const l of lifts) if (l && l.status === LIFT_STATUS.Running && !closedIds.has(entityId(l.entity))) s.add(entityId(l.entity));
  return s;
}

/** One mark of the snow stake: its height as a share of the scale (0..1), a major mark (longer, labeled) and the label value in the shown
 *  unit (whole in or cm), null for a minor mark. */
export interface SnowStakeTick { at: number; major: boolean; label: number | null }

/** The snow stake beside the snow report (SnowReport.tsx SnowStake): a ruler of the summit depth in the shown unit. topCm = the scale's top;
 *  depthAt = the depth line, newFromAt = where the last 24 hours' snow starts (the band from there to the depth line; newFromAt = depthAt
 *  without a band). All shares of the scale, 0..1. */
export interface SnowStake { inches: boolean; topCm: number; depthAt: number; newFromAt: number; ticks: SnowStakeTick[] }

/** The stake's scales: [top, minor step, major step] in the shown unit. The short scale up to 120 in (300 cm); a depth over it takes the tall
 *  one (320 in, 800 cm: the snow map holds at most 8 m, 315 in). */
export const SNOW_STAKE_SCALES: Readonly<Record<"in" | "cm", readonly (readonly [number, number, number])[]>> = {
  in: [[120, 6, 24], [320, 20, 80]],
  cm: [[300, 10, 50], [800, 50, 200]],
};

/** The snow stake of a report: depthCm the summit depth row (settled), newCm its 24-hour row (settled, never over the depth row). Null while
 *  the depth is unknown (negative): the stake shows no guess. The scale is chosen by the depth alone, so a storm does not rescale it. */
export function snowStake(depthCm: number, newCm: number, inches: boolean): SnowStake | null {
  if (!(depthCm >= 0)) return null;
  const unit = inches ? 2.54 : 1;
  const scales = SNOW_STAKE_SCALES[inches ? "in" : "cm"];
  const short = scales[0], tall = scales[scales.length - 1];
  const [top, minor, major] = depthCm / unit > short[0] ? tall : short;
  const topCm = top * unit;
  const share = (cm: number): number => Math.max(0, Math.min(1, cm / topCm));
  const depthAt = share(depthCm);
  const fresh = newCm > 0 ? Math.min(newCm, depthCm) : 0;
  const ticks: SnowStakeTick[] = [];
  for (let v = 0; v <= top; v += minor) {
    const isMajor = v % major === 0;
    ticks.push({ at: v / top, major: isMajor, label: isMajor ? v : null });
  }
  return { inches, topCm, depthAt, newFromAt: fresh > 0 ? share(depthCm - fresh) : depthAt, ticks };
}

/** The Today card's rows by source. LEDGER rows (from skiDay: Skiers today, Lift rides, Vertical
 *  skied, Lessons, Groomed last night, Busiest lift, Longest line, the events list and its "No events today." line) show the dash while the
 *  ledger has no row for the area (the ledger is off, not ready, or the area is not listed): `a` is null. The New snow row shows the snow
 *  report's number (SkiSnowReportSystem, the same one the ledger copies hourly as newSnowCm), and the card holds it back with the ledger: a
 *  day card whose ledger is off claims nothing about the day. Lifts and Last ride come from the lift rows (status, lastRideMin), never from
 *  the ledger, so they keep their values. -1 = none (the dash). */
export function todayNewSnowCm(a: SkiDayArea | null, report: { known: boolean; summitNew24Cm: number } | null | undefined): number {
  if (!a || !report || !report.known || !(report.summitNew24Cm >= 0)) return -1;
  return report.summitNew24Cm;
}

/** The text of a vanilla Name (SkiDayEvent.name) as vanilla's LocalizedEntityName renders it (installed index.js:
 *  names.CustomName -> name; LocalizedName / FormattedName -> the translated nameId, " (copy)" removed, FormattedName's {KEY} arguments
 *  translated in turn). LocalizedEntityName itself is a plain component, not a LocComponent, so it cannot be a <LocText> argument: this
 *  string can. "" when the name is missing or has no text. */
export function entityNameText(name: unknown, translate: (id: string) => string | null): string {
  if (!name || typeof name !== "object") return "";
  const n = name as { __Type?: unknown; name?: unknown; nameId?: unknown; nameArgs?: unknown };
  const type = typeof n.__Type === "string" ? n.__Type : "";
  if (type.startsWith("names.CustomName")) return typeof n.name === "string" ? n.name : "";
  if (!type.startsWith("names.LocalizedName") && !type.startsWith("names.FormattedName")) return "";
  if (typeof n.nameId !== "string") return "";
  const id = n.nameId.replace(" (copy)", "");
  const text = translate(id) ?? id;
  if (!type.startsWith("names.FormattedName") || !n.nameArgs || typeof n.nameArgs !== "object") return text;
  const args = n.nameArgs as Record<string, unknown>;
  return text.replace(/\{([A-Za-z0-9_]+)\}/g, (m, k: string) => {
    const v = args[k];
    return typeof v === "string" ? translate(v) ?? v : m;
  });
}

/** The evening sweep line's form. "one" / "none": the area had one open trail (no "1 of 1 trails"); "count": N of M. */
export function sweepLine(count: number, total: number): "one" | "none" | "count" {
  if (total === 1) return count >= 1 ? "one" : "none";
  return "count";
}

/** The card lists every event C# sends: the newest 12 of the day (SkiResortDayRules.EventsMax), the older ones counted (moreEvents). */
export const SKI_DAY_EVENTS_SHOWN = 12;

/** Events that fit under the Today rows on the card's first page. More than this and the Events part starts its own page (a page
 *  break before its header), so no page holds a lone leftover row. */
export const SKI_DAY_EVENTS_FIRST_PAGE = 3;

/** The ledger's events as the card lists them: the known kinds, newest first, all of them (at most SKI_DAY_EVENTS_SHOWN), and the
 *  count of the rest (the rows cut here plus the ones C# dropped, SkiDayArea.moreEvents). */
export function todayEvents(a: SkiDayArea | null): { rows: SkiDayArea["events"]; more: number } {
  if (!a) return { rows: [], more: 0 };
  const all = (a.events ?? []).filter((e) => !!e && e.kind > 0);
  const rows = all.slice(0, SKI_DAY_EVENTS_SHOWN);
  return { rows, more: Math.max(0, all.length - rows.length) + Math.max(0, a.moreEvents | 0) };
}

/** The plan sheet as the hub draws it. A lift that stands leaves the list once the queue is done (the Lifts view has it), and what its base
 *  station still lacks makes the one line under it. Neither = nothing to draw. */
export function sheetParts(s: Pick<QuickRunsSheet, "rows" | "running">): { list: QuickRunsSheetRow[]; next: QuickRunsSheetRow[] } {
  return {
    list: s.running ? s.rows : s.rows.filter((r) => r.state !== "Built"),
    next: s.running ? [] : s.rows.filter((r) => r.state === "Built" && r.need !== SHEET_NEED.None && !isNullEntity(r.station)),
  };
}

/** The Next line's jumps: one button per base station up to this many (each goes when its station has power, so the rest follow). */
export const NEXT_JUMPS_MAX = 6;

/** the Trails list order. Numbered trails by their shown number ("7 Lower Chickadee" before "10 Clear Creek"), then the
 *  unnumbered rows (bowls, unlinked: number 0) in C#'s order (SkiRunCatalogSystem.DisplayOrder: top height), and the cat tracks last, a
 *  group of their own that no trail count holds. A copy; ties keep C#'s order (index tie-break, no reliance on a stable sort). */
export function trailListOrder<T extends { number: number; kind: number; trailKind: number }>(rows: readonly T[]): T[] {
  return rows.map((r, i) => ({ r, i })).sort((a, b) => {
    const ta = isCatTrackRow(a.r) ? 1 : 0, tb = isCatTrackRow(b.r) ? 1 : 0;
    if (ta !== tb) return ta - tb;
    const na = a.r.number > 0 ? a.r.number : Number.MAX_SAFE_INTEGER;
    const nb = b.r.number > 0 ? b.r.number : Number.MAX_SAFE_INTEGER;
    return na !== nb ? na - nb : a.i - b.i;
  }).map((x) => x.r);
}

/** One group of the Trails list: its fold id, the band and grade its marker shows (cat tracks have none), its trails in the list's order. */
export interface TrailGroup<T> { id: string; cat: boolean; band: number; gradePct: number; rows: T[] }

/** The Trails list by rating, the easiest first, then the trails being rated and those that cannot be, the cat tracks last. A group is
 *  what the player sees as one rating: `euClass` = units.ts euClassOf with
 *  European grading (it splits the Green band into green and blue pistes), else null. No empty groups. */
export function trailGroups<T extends { kind: number; trailKind: number; band: number; gradePct: number }>(rows: readonly T[], euClass: ((band: number, gradePct: number) => number) | null): TrailGroup<T>[] {
  const byRank = new Map<number, TrailGroup<T>>();
  for (const r of rows) {
    const cat = isCatTrackRow(r), rated = r.band >= BAND.Flat && r.band <= BAND.DoubleBlack;
    const rank = cat ? 9 : rated ? (euClass ? euClass(r.band, r.gradePct) : r.band) : r.band === BAND.Unrateable ? 8 : 7;
    let g = byRank.get(rank);
    if (!g) byRank.set(rank, g = { id: "r" + rank, cat, band: r.band, gradePct: r.gradePct, rows: [] });
    g.rows.push(r);
  }
  return [...byRank.keys()].sort((a, b) => a - b).map((k) => byRank.get(k) as TrailGroup<T>);
}

/** From this many trails on, the list starts with its groups closed: the headings alone are the overview. */
export const TRAILS_FOLDED_FROM = 13;

// ---------------------------------------------------------------- hub truth: closed states, conditions, units

/** The area takes no skier now: closed for the summer, or every complete lift takes no riders (night, storm, the player's Close;
 *  liftsTile open 0). The Trails tile then reads 0 open, never the trails' own open count under a closed status line; its tip names
 *  the trails with snow to open. false while the lift count is unknown or the area has no complete lift. */
export function areaShut(row: ResortRow, live: ResortLive | null): boolean {
  if (!live) return false;
  if (todaySummer(live)) return true;
  const lt = liftsTile(row, live);
  return !!lt && lt.built > 0 && lt.open === 0;
}

/** The trails that take skiers now: the Trails tile's number and the status line's tooltip. -1 unknown. */
export function trailsOpenNow(row: ResortRow, live: ResortLive | null): number {
  const rt = runsTile(row, live);
  return !rt ? -1 : areaShut(row, live) ? 0 : rt.open;
}

/** The Today card's grooming row: "Grooming tonight" once every lift closed for the night after a day with rides (the groomers' shift
 *  after the close; C# SkiResortDayRules.GroomTonight counts from the close then), else "Groomed last night". */
export function groomTonight(lifts: TodayLifts, rode: boolean): boolean {
  return rode && lifts.kind === "night";
}

/** The status line's condition word, in its own fixed place before the snow pair: powder day, or a season warning (thawing, waiting for
 *  snow, too warm). null = none. The same gates as statusHint (a linked area with trails, counts known); never in summer. */
export function statusCondition(row: ResortRow | null, live: ResortLive | null): "powder" | "warn" | null {
  if (!row || row.kind !== 0 || (row.runs | 0) <= 0 || !live || live.runsOpen < 0 || todaySummer(live)) return null;
  if (live.skiDaysPowderPct >= POWDER_MARK_PCT) return "powder";
  return SEASON_HINT_WARN.includes(live.seasonHint) ? "warn" : null;
}

/** The status line's snow pair ("64 cm · 88% covered") shows whenever a number is known, whatever the condition word says (the slot
 *  never swaps between the snow and a word). Never in summer. */
export function statusSnowShown(row: ResortRow | null, live: ResortLive | null): boolean {
  if (!row || row.kind !== 0 || (row.runs | 0) <= 0 || !live || live.runsOpen < 0 || todaySummer(live)) return false;
  return live.snowDepthCm >= 0 || live.snowPct >= 0;
}

/** A season's opening and last month (0..11, -1 = the climate has none): those in force (C# ResortLive.seasonOpen / seasonClose) or the
 *  map's own (seasonMapOpen / seasonMapClose). */
export interface SeasonMonths { open: number; close: number }

const seasonNone = (s: SeasonMonths): boolean => !(s.open >= 0) || !(s.close >= 0);

/** The next months after a click on an arrow: that month moves by one. A climate without a season gets November to April first. */
export function seasonStep(s: SeasonMonths, part: "open" | "close", by: number): SeasonMonths {
  if (seasonNone(s)) return { open: 10, close: 3 };
  const step = (m: number): number => (((m + by) % 12) + 12) % 12;
  return { open: part === "open" ? step(s.open) : s.open, close: part === "close" ? step(s.close) : s.close };
}

/** The trigger's one int (C# RequestKind.SetAreaSeason): opening month | last month << 4. The map's own two months give the automatic
 *  dates back (C# SkiSeasonSystem.Edit). */
export function seasonArg(s: SeasonMonths): number {
  return s.open | (s.close << 4);
}

/** C# has answered the clicked months. The answer to an older click has other months: the line keeps the clicked ones. */
export function seasonAnswered(sent: SeasonMonths, live: SeasonMonths): boolean {
  return sent.open === live.open && sent.close === live.close;
}

/** What the pickers' tooltips say. "last", what the last month does: "map" (the map's months: an open trail stays open on its snow),
 *  "own" (the trails close after it), "year" (the season never ends). "map": the map's own months while the area has others, "none" =
 *  the climate has none (also while the area has none), "" = they are the area's. */
export function seasonTips(now: SeasonMonths, map: SeasonMonths): { last: "map" | "own" | "year"; map: "" | "months" | "none" } {
  const same = seasonNone(now) || (now.open === map.open && now.close === map.close);
  const year = !seasonNone(now) && (now.close + 1) % 12 === now.open;
  return { last: year ? "year" : same ? "map" : "own", map: seasonNone(map) ? "none" : same ? "" : "months" };
}

/** The area is closed by its own months, whatever the weather: no season text about the air fits. */
export function seasonOwnOver(l: ResortLive | null | undefined): boolean {
  return !!l && l.seasonOwn === true && l.openSeason === false && l.seasonHint === SEASON_HINT.ClosedForSummer;
}

/** The calendar month (0..11) the area's ski season opens in (C# ResortLive.seasonOpen). Without that number: the climate winter's
 *  month (the season's first month 1..12 plus the winter's start, months into the season) less OPEN_MONTHS_BEFORE_WINTER. -1 while
 *  unknown. The Today card's summer note reads the same. */
export function seasonOpenMonth(l: { seasonFirstMonth: number; winterStart: number; seasonOpen?: number } | null | undefined): number {
  if (l && typeof l.seasonOpen === "number") return l.seasonOpen >= 0 ? l.seasonOpen : -1;
  if (!l || !(l.seasonFirstMonth >= 1) || !Number.isFinite(l.winterStart) || !(l.winterStart >= 0)) return -1;
  return (((l.seasonFirstMonth - 1 + Math.floor(l.winterStart) - OPEN_MONTHS_BEFORE_WINTER) % 12) + 12) % 12;
}

/** A lift row's line 2 as shown. The census variant (liftLine2), except: a closed row (the shown status Closed: held, the player's
 *  Close, the night, a storm) or one that carries nobody (capacity -1: no power) reads "state": the clock or the reason
 *  (liftClosedLine), never "– skiers/h · no trails"; a lift open in summer reads "sightseeing" (riders, not skiers). */
export type LiftLine2Shown = LiftLine2 | "state" | "sightseeing";
export function liftLine2Shown(row: LiftRow, partnerPlaced: boolean, feed: number, why: number, summer: boolean): LiftLine2Shown {
  const v = liftLine2(row, partnerPlaced, feed);
  if (v !== "detail" && v !== "detailOne" && v !== "detailNone" && v !== "noRidersWay" && v !== "noRidersUnfed") return v;
  const shown = liftRowShown(row.status, why);
  if (shown.status !== LIFT_STATUS.Running || !(row.capacityPerHour >= 0)) return "state";
  if (summer && runsInSummer(row)) return "sightseeing";
  return v;
}

/** Line 2 of a row whose liftLine2Shown is "state": why the lift takes nobody. "" = the row says it elsewhere (its clock, or "Chairs
 *  stopped" with no reason from C#).
 *  - "control" / "noTrail" / "player" / "power": their own line. "why": the LIFT_WHY_WORDS reason after "Closed:" (storm, debris, a ruin).
 *  - "ruin": a destroyed station, with its remedy.
 *  - "night": closed for the night, or for the dark, with no clock to show.
 *  - "reopens": the area's hold (LIFT_STATUS.Closed, C# LiftClosedRule: one game hour) still runs after a trail opened (`areaOpen`: a
 *    trail counts open, ResortLive.summer off). Without one it is "noTrail".
 *  `clock`: the row shows liftClock. A "no open trail" lift then keeps the night's words; avalanche control never has a clock. */
export type LiftClosedLine = "" | "ruin" | "control" | "season" | "noTrail" | "player" | "power" | "why" | "night" | "reopens";
export function liftClosedLine(status: number, why: number, clock: boolean, areaOpen: boolean, season = false): LiftClosedLine {
  if (status === LIFT_STATUS.NoPower) return "power";
  if (status === LIFT_STATUS.Destroyed) return "ruin";
  if (why === LIFT_CLOSED_WHY.Player) return "player";
  if (why === LIFT_CLOSED_WHY.Opening) return "control";
  if (why === LIFT_CLOSED_WHY.Storm || why === LIFT_CLOSED_WHY.Debris || why === LIFT_CLOSED_WHY.Destroyed) return "why";
  if (clock) return "";
  if (season && (why === LIFT_CLOSED_WHY.NoTrail || (status === LIFT_STATUS.Closed && !areaOpen))) return "season";   // seasonDone: no trail opens, so none is missing
  if (why === LIFT_CLOSED_WHY.NoTrail) return "noTrail";
  if (nightWhy(why)) return "night";
  return status === LIFT_STATUS.Closed ? (areaOpen ? "reopens" : "noTrail") : "";
}

/** A lift row's dot: its worst state. A running lift that gets no riders (LIFT_FEED NoWayIn / OnlyFromUnfed) carries the caution tone
 *  its line 2 has (a white dot beside a yellow "no riders" read as fine). */
export function liftRowMark(status: number, feed: number): { ring: boolean; tone: LiftTone } {
  const m = liftMark(status);
  return status === LIFT_STATUS.Running && (feed === LIFT_FEED.NoWayIn || feed === LIFT_FEED.OnlyFromUnfed) ? { ring: false, tone: "warn" } : m;
}

/** The Trails list's length column, one unit for every row: miles (imperial) or kilometers, two decimals ("0.28 mi" beside "1.12 mi",
 *  never yards beside miles). NaN for a bad length. */
export function columnLength(m: number, imperial: boolean): number {
  if (!Number.isFinite(m) || m < 0) return NaN;
  return Math.round((m / (imperial ? 1609.344 : 1000)) * 100) / 100;
}

/** A Trails row drawn as a cat track (a way, a promenade): its marker is the cat-track bar, not a difficulty disc. */
export function isCatTrackRow(r: { kind: number; trailKind: number }): boolean {
  return r.kind === RUN_KIND.CatTrack || r.trailKind === TRAIL_KIND.CatTrack;
}

/** The Today card's danger value tone: Considerable and above in the caution color (the word alone read as calm). */
export function dangerTone(level: number): "warn" | "none" {
  return level >= 2 ? "warn" : "none";
}
