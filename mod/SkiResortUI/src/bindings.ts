/*
 * src/bindings.ts - THE single source of truth for the C# <-> UI contract of the Ski Resort hub.
 * C# (SkiResortHubUISystem, group "skiResort") must register EXACTLY these names with these shapes. To change a name, a type or a
 * field, change it here and in C# together. Then bump HUB_CONTRACT in both files, run `npm run contract:lock` and review the diff of
 * tools/contract.lock. tools/check-bundle.js reads the literal shapes of this file (HUB_CONTRACT, BINDING / TRIGGER, CORE_NAMES,
 * interfaces, gate rules R16 / R17). Keep them literal.
 * Engine notes: EngineNotes/bindings.ts.md
 */
import { bindValue, trigger } from "cs2/api";
import type { ValueBinding } from "cs2/api";
import type { Entity } from "cs2/utils";
import type { Name } from "cs2/l10n";

// ---- identity -----------------------------------------------------------------------------------

/** Binding group of every value and trigger in this file. */
export const GROUP = "skiResort";

/**
 * Bump both this and C# SkiResortHubUISystem.HubContract whenever a binding, trigger, field or meaning below changes.
 * tools/check-bundle.js compares against tools/contract.lock and fails a change without a bump. The panel renders the resort views
 * only when C#'s `contract` equals this. On a mismatch, the panel shows the Build strip and the tree controls (CORE only) and
 * says why.
 */
export const HUB_CONTRACT = 184;

/** The `contract` value while the C# binding is absent (the fallback). Real contracts start at 1. */
export const CONTRACT_ABSENT = 0;

/**
 * This bundle's build stamp (webpack DefinePlugin). Compare with buildStamp$ (the DLL's
 * SkiResortMod.BuildStamp.Value). Equal stamps mean the DLL and this bundle came from the same C# build.
 * A standalone UI build (`npm run build` / `npm run dev`) has a "ui-" stamp and never matches.
 */
export const BUNDLE_STAMP: string = __BUILD_STAMP__;

/** Prefix of a stamp produced by a UI-only build (webpack.config.js newStandaloneStamp). */
export const STANDALONE_STAMP_PREFIX = "ui-";

// ---- entities -----------------------------------------------------------------------------------

/** Entity.Null as it travels: { index: 0, version: 0 }. */
export const NULL_ENTITY: Entity = { index: 0, version: 0 };

/** true for Entity.Null, and for a missing / malformed value (treated as Null). */
export function isNullEntity(e: Entity | null | undefined): boolean {
  return !e || (e.index === 0 && e.version === 0);
}

/** Entity equality with null / undefined read as Entity.Null (cs2/utils entityEquals does not:
 *  index.js@414492 `e===t||null!=e&&null!=t&&...`). */
export function sameEntity(a: Entity | null | undefined, b: Entity | null | undefined): boolean {
  const ai = a ? a.index : 0, av = a ? a.version : 0;
  const bi = b ? b.index : 0, bv = b ? b.version : 0;
  return ai === bi && av === bv;
}

/** A stable React key / map key for an entity. */
export function entityId(e: Entity | null | undefined): string {
  return e ? `${e.index}:${e.version}` : "0:0";
}

function wire(e: Entity | null | undefined): Entity {
  return e ? { index: e.index, version: e.version } : { index: 0, version: 0 };
}

// ---- enumerations (C# enums of the same values. Gate rule R17 compares them) ---------------------

/** Run type. C# RunKind (EntityRef.cs): append only, never renumbered. */
export type RunKind = 0 | 1 | 2 | 3 | 4;
export const RUN_KIND = { Groomed: 0, Snowmaking: 1, Night: 2, Natural: 3, CatTrack: 4 } as const;

/** RunRow.paidSteps bits (C#: SkiRunFees.PaidGroomed / PaidSnowmaking / PaidLights). */
export const RUN_PAID = { Groomed: 4, Snowmaking: 8, Lights: 16 } as const;

/** RunRow.band: -2 cannot be rated (final for the current outline and terrain), -1 not
 *  rated yet, 0 Flat .. 4 DoubleBlack (C#: SkiRunRatingRules.RowBand). The values are literal ints, with no enum. */
export const BAND = { Unrateable: -2, Pending: -1, Flat: 0, Green: 1, Blue: 2, Black: 3, DoubleBlack: 4 } as const;

/** The run grading the player sees (binding gradeScheme). C# GradeScheme (DisplayUnits.cs): Options > Run grading, Auto =
 *  the city's theme. Display only: bands, run kinds and saved data never change (src/hub/units.ts maps names, markers and icons). */
export const GRADE_SCHEME = { NorthAmerican: 0, European: 1 } as const;

/** The resolved unit and slope choices (binding displayUnits): one int of bits. C# DisplayUnits.PackUnits / Pack* (the
 *  ResortBatch DU-7 checks pin the values). Options > Lengths and elevation, Weather and Slope; Auto resolves to the game's setting in C#.
 *  LengthImperial: lengths, heights, areas, earthwork, line speed. DepthImperial: snow depth in inches. TempShift / TempMask: the
 *  temperature unit (0 °C, 1 °F, 2 K, the values of cs2/l10n TemperatureUnit). SlopePercent: slopes in whole percent grade. */
export const UNITS = { LengthImperial: 1, DepthImperial: 2, TempShift: 2, TempMask: 3, SlopePercent: 16 } as const;

/** ResortLive.varietyBands bits. C#: SkiResortScore.VarietyGreen / VarietyBlue / VarietyBlack / VarietyAll (literal ints,
 *  ResortBatch guards the values). Black covers double-black: either one sets it. CatTrack (C# BandCatTrack) appears only in
 *  ResortLive.bandsWhenOpen: a cat track never sets a variety bit. */
export const VARIETY_BAND = { Green: 1, Blue: 2, Black: 4, All: 7, CatTrack: 8 } as const;

/** LiftRow.state (stats rules). The values are literal ints in C#, with no enum. */
export const LIFT_STATE = { Running: 0, Static: 1, Open: 2, Unfinished: 3, StationsOnly: 4 } as const;

/** ResortLive.status. C# HubRules ResortStatus. */
export const RESORT_STATUS = { NoRuns: 0, Closed: 1, Partly: 2, Open: 3 } as const;

/** RunLive.openState. C# HubRules RunOpenState. */
export const OPEN_STATE = { None: -1, Closed: 0, Partly: 1, Open: 2 } as const;

/** ResortLive.seasonHint. C# HubRules SeasonHint. */
export const SEASON_HINT = { None: 0, SnowSeason: 1, SnowGunsOnly: 2, Thawing: 3, WaitingForSnow: 4, TooWarm: 5, GatingOff: 6, ClosedForSummer: 7 } as const;

/** ResortLive.lodgeSeason. C# SkiResortScore.LodgeSeason: Spring, Autumn, SummerQuiet and Winter are the off-season. */
export const LODGE_SEASON = { Full: 0, Summer: 1, Spring: 2, Autumn: 3, SummerQuiet: 4, Winter: 5 } as const;

/** ResortLive.nextStep. C# HubRules NextStepKind. */
export const NEXT_STEP = { Done: 0, Lodge: 1, Lift: 2, Run: 3 } as const;

/** LiftRow.status. C# HubRules HubLiftStatus. */
export const LIFT_STATUS = { Running: 0, NoPower: 1, ChairsStopped: 2, SectionMissing: 3, Unfinished: 4, Closed: 5, Destroyed: 6 } as const;  // Closed: a held lift, no open run. Destroyed: a station is a ruin

/** RunLive.snowGap. C# RunSnowRules RunSnowGap. */
export const RUN_SNOW_GAP = { None: 0, Bottom: 1, Partway: 2 } as const;

/** RunLive.runEnd. C# SkiRunGraphRules RunEnd: where the skiers' run graph says the run's end leads. */
export const RUN_END = { Unknown: 0, Lift: 1, Nowhere: 2 } as const;

/** LiftRiderCount.topEnd. C# SkiRunGraphRules LiftTopEnd: where the skiers go at the lift's top. Run = an open run
 *  starts there; Lift = no run, but another lift starts near it (they glide to its line); Nowhere = neither. */
export const LIFT_TOP_END = { Unknown: 0, Run: 1, Lift: 2, Nowhere: 3 } as const;

/** LiftRiderCount.feed. C# SkiLiftSpreadRules LiftFeed: why the lift gets riders. Lodge = a lodge feeds it, Skiing = skiers reach it on
 *  the runs; NoWayIn = no trail ends at its base and no lift top reaches it; OnlyFromUnfed = only lifts without riders lead to it. Unknown = no
 *  graph, or no skier has reached a lodge yet this load. */
export const LIFT_FEED = { Unknown: 0, Lodge: 1, Skiing: 2, NoWayIn: 3, OnlyFromUnfed: 4 } as const;

/** RunLive.gunWhy. C# HubRules RunGunWhy. Held: a cat track whose guns are off, too warm, while its made snow is held. NoPump: every pump of
 *  the ski area feeds other trails. NoPumpHouse / PumpHouseOff: the ski area has none, or only switched-off ones. */
export const RUN_GUN_WHY = { None: 0, Making: 1, DepthReached: 2, TooWarm: 3, OutOfSeason: 4, Waiting: 5, Held: 6, NoPump: 7, NoPumpHouse: 8, PumpHouseOff: 9 } as const;

/** RunLive.groomWhy. C# HubRules RunGroomWhy: why a groomed trail is not groomed, or not all of it. 0 = it is, or nothing limits it. */
export const RUN_GROOM_WHY = { None: 0, NoShed: 1, ShedOff: 2, NoGroomer: 3, Partly: 4 } as const;

/** ResortLive.ticketGate. C# SkiMoneyRules.TicketGate (chapter 4). */
export const TICKET_GATE = { Open: 0, Off: 1, NoEfficiency: 2, NothingOpen: 3, NotKnownYet: 4 } as const;

/** ProblemRow.code. C# HubRules HubProblemCode (append only). */
export const PROBLEM = {
  Unlinked: 0, NoLodge: 1, LodgesAllOff: 2, LodgesSomeOff: 3, Efficiency: 4, LiftNoPower: 5,
  LiftSectionMissing: 6, LiftUnfinished: 7, NoLift: 8, NoRuns: 9, StationsOnly: 10, LiftChairsStopped: 11,
  RunsUnserved: 12, RunsUnrateable: 13, RunsRating: 14, FreeLodges: 15, Factor: 16,
  RunsFlat: 17,
  SignNoRoad: 18,  // the Welcome Sign's Building.m_RoadEdge is null (C# HubProblemCode.SignNoRoad)
  LodgeNoRoad: 19,  // a lodge of the area has Building.m_RoadEdge null. `subject` = the first such lodge
  SkiDaysCannotReach: 20,  // most car ski-day guests never arrived (sev 2). `subject` = that lodge, else the sign. `detail` = the dominant failure cause, REACH_CAUSE
  NoParkingNearLodge: 21,  // ski-day lodges with 0 car spaces within 600 m (sev 1). Uses `count`
  LodgeNotSlopeside: 22,  // active lodges more than 800 m from the runs and stations (sev 1). Uses `count`
  MixedLiftTypes: 23,  // a lift's line and stations span two of our lift types (sev 2). Counts are 0
  SummitLodgeNotLiftServed: 24,  // summit-bonus lodges no working lift's top reaches (sev 1). Uses `count`
  SchoolNoGreenRun: 25,  // the ski school is on but no green run or cat track counts (sev 1). `detail` 1 = such runs exist, none open. `subject` = the top-level school
  SchoolsNotLinked: 26,  // top-level ski schools on no sign, Not linked entry (sev 1). Uses `count`. `subject` = the first
  SkiDaysNoGuestsNear: 27,  // an open hill with almost no homes or hotels within a ski day's drive (sev 2). `detail` = the nearest in tenths of a km
  DepotNoHillLodge: 28,  // no row uses it: the number stays taken
  DepotNoRoad: 29,  // a Ski Bus Stop has no road (sev 2). Uses `count`. `subject` = the first such stop
  LiftBend: 30,  // a complete or open lift's sharpest tower bend in plan is over 5 deg (sev 1). `count` = the tower number. `detail` = tenths of a degree. `subject` = the tower's net node, `subjectTop` null
  LiftTrainLimit: 31,  // a complete or open lift has a tower whose rope goes past what its sheave train follows (sev 1). `count` = the tower number. `subject` = the tower's net node, `subjectTop` null
  LiftLowSpan: 32,  // a complete or open lift has a span whose carriers pass under the floor (sev 1). `count` / `more` = the tower numbers at its ends (0 = a station). `detail` = their height above the ground in tenths (0 = at or below it). `pct` = 1 cabins / 0 chairs. `subject` = the span's net edge, `subjectTop` null
  HazardClosed: 33,  // trails the avalanche danger closed (sev 1). Uses `count`. `subject` = null; the row opens the run list
  HazardDebris: 34,  // trails a slide buried (sev 1). Uses `count`
  LiftNoRiders: 35,  // A running lift no skier can reach (sev 2 no way in, 1 only from lifts without riders). `detail` = LIFT_FEED. `subject` = its base station
  LiftLongLine: 36,  // a running lift whose line held long (sev 1). `detail` = the people in line. `subject` = its base station
  TrailLooseEnd: 37,  // trail ends that stop short of another trail and that skiers do not pass (sev 1), one row per area. `count` = how many, `subject` = the first trail, `subjectTop` = the trail beside it, `detail` 0 = its top, 1 = its bottom
  SkiDaysOutOfTime: 38,  // many guests of the last day ran out of time on the way, by any way to travel (sev 2). `subject` = the sign. Replaces row 20 with the cause OutOfTime
  DepotNoLine: 39,  // no row uses it: the number stays taken
  SkiingOff: 40,  // guests do not ski after an error of the mod. `detail` = SKIING_OFF. sev 3 (all) or 2 (the way down only). `subject` = the sign
  LiftRuin: 42,  // a lift whose base or top station is destroyed (sev 2). `subject` = its base station. It stands for the LiftNoPower row
  // Open Ski Bus Stops from which no bus drives (sev 2). `count` = how many, `subject` = the first one
  BusLodgeNoRoad: 43,  // the hill lodge has no road
  BusNoWay: 44,  // no road leads from the stop to it
  BusTooLong: 45,  // the ride leaves no ski day
  BusTraffic: 46,  // a traffic jam. `detail` 0 = no bus runs at `subject` today, else all its buses are stuck, and this is their number
  LiftOut: 41,  // a lift takes no guests until the next load after an error of its own (sev 2). `subject` = its base station
} as const;

/** ProblemRow.detail of PROBLEM.SkiingOff. C# SkiFaultBook SkiingOff. ForNow = the mod tries once more; ThisLoad = off until the next load. */
export const SKIING_OFF = { On: 0, AllForNow: 1, AllThisLoad: 2, TrailsForNow: 3, TrailsThisLoad: 4 } as const;

/** ProblemRow.detail of PROBLEM.SkiDaysCannotReach: C# SkiDayRules.ReachCause, the cause that holds at least half of
 *  the recent failed car ski days. None = no clear cause (the plain tip). */
export const REACH_CAUSE = {
  None: 0,
  NoRoute: 1,    // the pathfinder found no route from home to the lodge
  Stuck: 2,      // the guest or the car lost its path or got stuck on the way
  NeverLeft: 3,  // the guest never left home
  OutOfTime: 4,  // still on the way when the ski day ran out
} as const;

/** ProblemRow.detail of PROBLEM.LiftNoPower: C# LiftPowerCause, what the base station lacks. Plain = a destroyed station (the plain tip). */
export const POWER_CAUSE = { Plain: 0, RoadDead: 1, WireDead: 2, NoSupply: 3, LowerLift: 4 } as const;

/** ResortLive.skiDaysState. C# HubRules HubSkiDayState. CutOff 8 = avalanche debris on the area's road (no new ski days until it is cleared; ResortLive.cutOffRoad). */
export const SKI_DAY_STATE = { Unknown: 0, Off: 1, SignOff: 2, NoRun: 3, NoLodge: 4, Night: 5, Room: 6, Full: 7, CutOff: 8 } as const;

/** ResortLive.skiDaysLimit. C# SkiDayRules SkiDayLimit: which term sets the capacity. */
export const SKI_DAY_LIMIT = { None: 0, Runs: 1, Lodges: 2, Parking: 3, Lifts: 4 } as const;

/** LiftRiderCount.wait. C# LiftRiderRules LiftWaitGrade: the wait for the last skier in line against the ride
 *  time. Long = longer than the ride: the lift limits the skiers it serves. */
export const LIFT_WAIT = { None: 0, Short: 1, Medium: 2, Long: 3, Unknown: 4 } as const;

/** LiftRiderCount.service. C# SkiLiftDayRules LiftServiceState (L2): Closing = Close lift on and skiers still on the chairs
 *  (they ride to the top), Closed = Close lift on and the chairs empty. */
export const LIFT_SERVICE = { Open: 0, Closing: 1, Closed: 2 } as const;

/** LiftRiderCount.closedWhy. C# LiftClosedWhy (HubRules.cs). */
export const LIFT_CLOSED_WHY = { None: 0, Player: 1, NoTrail: 2, Destroyed: 3, Debris: 4, Opening: 5, Storm: 6, Night: 7, Dark: 8 } as const;

/** RunLive.hazard. C# HazardReason (HazardRules.cs). Control = a timed morning avalanche control, Danger = closed for avalanche danger, Debris = buried by a slide. */
export const RUN_HAZARD = { None: 0, Control: 1, Danger: 2, Debris: 3 } as const;

/** BuildingRow.kind. C# BuildingKind (BuildingRowRules.cs). Lodge = one of our five lodge tiers, Merged = a city
 *  building merged as a lodge. */
export const BUILDING_KIND = { Lodge: 0, School: 1, Patrol: 2, Depot: 3, Merged: 4, GroomingShed: 5, PumpHouse: 6, Cannon: 7 } as const;

/** Why a built park feature waits (C# ParkWait; RunRow.parkWait): the halfpipe's snow guns are off, or the snow under it is under the trail's open depth. */
export const PARK_WAIT = { None: 0, Guns: 1, Snow: 2 } as const;

/** BuildingRow.state. C# BuildingState (BuildingRowRules.cs). Closed = the resort closed it for the off-season, Off = the player
 *  deactivated it, NotCounted = a merged building that adds nothing now (BuildingRow.merge says why). */
export const BUILDING_STATE = { Open: 0, Closed: 1, Off: 2, Destroyed: 3, NotCounted: 4 } as const;
/** The step of snowOrderMove (C# SnowCapacityRules.Move): one place earlier or later, or to the front. */
export const SNOW_ORDER_STEP = { Earlier: -1, First: 0, Later: 1 } as const;
/** BuildingRow.idle (C# CannonIdle): no start zone in its reach, it stands below one, no patrol building works there, another cannon covers its trails. */
export const CANNON_IDLE = { None: 0, NoZone: 1, TooLow: 2, NoPatrol: 3, Taken: 4 } as const;

/** RiderRow.state. C# SkiCustodyRules CustodyState. Holding = the rider's chair was removed: it waits at the station and
 *  boards first. SkiCarrier (skiing a trail) and DeckSeat (a lunch seat) mirror the enum; RiderRow never carries them. */
export const RIDER_STATE = { Line: 0, Chair: 1, Holding: 2, SkiCarrier: 3, DeckSeat: 4, Bus: 5 } as const;

/** Names listed per lift (C# LiftRiderRules.ListMax). The view keeps this many fixed slots. */
export const RIDER_LIST_MAX = 4;

/** Build-strip ids: the 39 ids of the ONE C# table, SkiCatalog.cs BUILD-ITEMS, in its order. Gate
 *  rule R16 compares the union, this list, BUILD_ITEM_PREFAB and buildItems.ts BUILD_ITEMS / BUILD_GROUPS /
 *  BUILD_ITEM_ICON with that table. C# owns what each id launches and which ids it SENDS. C# does not send a pending prefab
 *  that is not imported, and it does not send any item of a Shuttle lift type. The strip draws
 *  BUILD_GROUPS. */
export type BuildItemId =
  | "sign" | "lodge" | "lodgeHut" | "lodgeMid" | "lodgeSummit" | "lodgeGrand" | "busDepot" | "busStation"
  | "school" | "patrolHut" | "patrolHQ"
  | "baseStation" | "topStation" | "lift"
  | "baseStationDetachable" | "topStationDetachable" | "liftDetachable"
  | "baseStationGondola" | "topStationGondola" | "liftGondola"
  | "baseStationTram" | "topStationTram" | "liftTram"
  | "baseStationTbar" | "topStationTbar" | "liftTbar"
  | "runNatural" | "runGroomed" | "runSnowmaking" | "runNight" | "runCatTrack"
  | "safetyFence" | "ropeLine"
  | "snowShed08" | "snowShed16" | "snowShed24"
  | "groomingShed" | "pumpHouse" | "avalancheCannon";
export const BUILD_ITEM_IDS: readonly BuildItemId[] = [
  "sign", "lodge", "lodgeHut", "lodgeMid", "lodgeSummit", "lodgeGrand", "busDepot", "busStation",
  "school", "patrolHut", "patrolHQ",
  "baseStation", "topStation", "lift",
  "baseStationDetachable", "topStationDetachable", "liftDetachable",
  "baseStationGondola", "topStationGondola", "liftGondola",
  "baseStationTram", "topStationTram", "liftTram",
  "baseStationTbar", "topStationTbar", "liftTbar",
  "runNatural", "runGroomed", "runSnowmaking", "runNight", "runCatTrack",
  "safetyFence", "ropeLine",
  "snowShed08", "snowShed16", "snowShed24",
  "groomingShed", "pumpHouse", "avalancheCannon",
];

/** Display only: the prefab behind each id (rule R16 compares it with the C# table row's Names.X value). */
export const BUILD_ITEM_PREFAB: Readonly<Record<BuildItemId, string>> = {
  sign: "SkiResortGate",
  safetyFence: "SkiSafetyFence",
  ropeLine: "SkiRopeLine",
  lodge: "SkiAFrameDayLodge",
  lodgeHut: "SkiLodgeHut",
  lodgeMid: "SkiLodgeMid",
  lodgeSummit: "SkiLodgeSummit",
  lodgeGrand: "SkiLodgeGrand",
  busDepot: "SkiBusDepot",
  busStation: "SkiBusStation",
  school: "SkiSchool",
  patrolHut: "SkiPatrolHut",
  patrolHQ: "SkiPatrolHQ",
  baseStation: "SkiBaseStationBuilding",
  topStation: "SkiTopStationBuilding",
  lift: "SkiChairliftHV",
  baseStationDetachable: "SkiDQBaseStationBuilding",
  topStationDetachable: "SkiDQTopStationBuilding",
  liftDetachable: "SkiDetachableHV",
  baseStationGondola: "SkiGondolaBaseStationBuilding",
  topStationGondola: "SkiGondolaTopStationBuilding",
  liftGondola: "SkiGondolaHV",
  baseStationTram: "SkiTramBaseStationBuilding",
  topStationTram: "SkiTramTopStationBuilding",
  liftTram: "SkiTramHV",
  baseStationTbar: "SkiTBarBaseStationBuilding",
  topStationTbar: "SkiTBarTopStationBuilding",
  liftTbar: "SkiTBarHV",
  runNatural: "SkiRunNaturalA",
  runGroomed: "SkiRunGroomedA",
  runSnowmaking: "SkiRunSnowmakingA",
  runNight: "SkiRunNightA",
  runCatTrack: "SkiRunCatTrackA",
  snowShed08: "SkiSnowShed08",
  snowShed16: "SkiSnowShed16",
  snowShed24: "SkiSnowShed24",
  groomingShed: "SkiGroomingShed",
  pumpHouse: "SkiPumpHouse",
  avalancheCannon: "SkiAvalancheCannon",
};

/** LiftRow.type: C# SkiCatalog.Lifts[i].Id, APPEND ONLY (Lifts[0] = fixedGrip forever). "" = unknown. Display only:
 *  the hub maps it to LIFT_TYPE[...] (hubText.ts). BUILD_ITEMS rows carry the same ids (gate R16). */
export const LIFT_TYPE_IDS: readonly string[] = ["fixedGrip", "detachable", "gondola", "tram", "tbar"];

// ---- value shapes (C# -> UI). C# structs mirror them field for field -----------------------------

/** One Build-strip entry. CORE: only optional fields may be added. */
export interface BuildItem {
  /** One of BUILD_ITEM_IDS (typed as string: treat an unknown id as "not for this bundle"). */
  id: string;
  /** Locked by progression, a missing prefab, no sign for an upgrade item, or already on the shown
   *  sign (ForbidMultiple applies to the school. It applies to a lodge tier only if its prefab still has m_ForbidMultiple.
   *  The prefab flag decides until the surgery sets it false). `reason` says why. */
  locked: boolean;
  /** This item's tool is the active tool (clicking it again returns to the default tool). */
  active: boolean;
  /** A locale key explaining `locked`, or "". */
  reason: string;
  /** Run items: base fee (SkiRunFees.BaseFee). -1 for other items. */
  price?: number;
  /** A locale key or "" (line items: HINT[LiftNoPair] for the SHOWN area's rows of that lift type). */
  hint?: string;
  /** Run items: fee per hectare (SkiRunFees.PerHaFee). -1 for other items. */
  pricePerHa?: number;
  /** Sign and stations: construction cost. Lodges, school, patrol huts: upgrade cost. -1 unknown. */
  cost?: number;
  /** Line items: line construction per km (the type's row). The fence: its net cost per km (same unit as vanilla's road panel). -1 for other items. */
  costPerKm?: number;
  /** Line items: fixed running cost per complete lift a month (the type's row). -1 for other items. */
  monthly?: number;
  /** Run items: running cost per active hectare a month. -1 for other items. */
  monthlyPerHa?: number;
  /** Line items: running cost per km of line a month (the type's row). The fence: its upkeep per km a month. -1 for other items. */
  monthlyPerKm?: number;
  /** The Run tile only. Groomed off: the run pays the natural fee and nothing a month. Snow guns and lights each add a one-time
   *  step (base + per ha) and an upkeep step per ha a month. -1 on every other item. C# writes every field on every BuildItem:
   *  one shape per __Type, see SkiResortHubUISystem. */
  naturalPrice?: number;
  naturalPerHa?: number;
  gunsPrice?: number;
  gunsPerHa?: number;
  gunsMonthlyPerHa?: number;
  lightsPrice?: number;
  lightsPerHa?: number;
  lightsMonthlyPerHa?: number;
}

/** One ski area's snow report (C# SnowReport, SkiSnowReportSystem). Elevations in m (the lowest and highest
 *  node of its runs, cat tracks excluded), temperatures now in °C, depths and snowfall in whole cm, -1 = unknown. Snowfall comes from the
 *  climate (rebuilt from the date, nothing saved). known false: no run outline (every other field unknown). */
export interface SnowReport {
  known: boolean;
  baseM: number;
  summitM: number;
  tempKnown: boolean;
  baseTempC: number;
  summitTempC: number;
  /** The snow map at the node (3 x 3 texels), -1 without a usable snapshot. */
  baseDepthCm: number;
  summitDepthCm: number;
  /** Snowfall over the last 24 game hours. */
  baseNew24Cm: number;
  summitNew24Cm: number;
  /** Snowfall since the first hour of the ski season's first month. */
  baseSeasonCm: number;
  summitSeasonCm: number;
  /** The ski season's first calendar month, 1..12, 0 unknown. */
  seasonFirstMonth: number;
  /** How hard it snows at the node now (SNOW_NOW). None in rain and in air too warm for snow. -1 unknown. */
  baseSnowNow: number;
  summitSnowNow: number;
}

/** C# DangerCause. */
export const DANGER_CAUSE = { None: 0, NewSnow: 1, WarmSpell: 2 } as const;

/** C# SnowNow (SnowReportRules.SnowNowOf). */
export const SNOW_NOW = { None: 0, Light: 1, Steady: 2, Heavy: 3 } as const;

/** The snow report card beside the game's selected-info panel. Sent while a Welcome Sign is selected. */
export interface SnowCardState {
  shown: boolean;
  report: SnowReport;
}

export const UNKNOWN_SNOW_REPORT: SnowReport = {
  known: false, baseM: 0, summitM: 0, tempKnown: false, baseTempC: 0, summitTempC: 0, baseDepthCm: -1, summitDepthCm: -1,
  baseNew24Cm: -1, summitNew24Cm: -1, baseSeasonCm: -1, summitSeasonCm: -1, seasonFirstMonth: 0, baseSnowNow: -1, summitSnowNow: -1,
};

/** A run re-emitted under a new entity (Groomed toggled). seq counts replacements this load. 0 = none. */
export interface RunReplaced {
  seq: number;
  from: Entity;
  to: Entity;
}

/** Why Connect left a trail's or cat track's end as it was, or (`ground`) why a trail was not graded to a road. `why` = the reason's key (hubText JOIN_WHY), "" = none. `shortM` = TOO_STEEP's missing
 *  length in meters. `partly` = the other end was connected. */
export interface JoinRefused {
  trail: Entity;
  partly: boolean;
  ground: boolean;
  why: string;
  shortM: number;
}

/** WorldPick.kind. */
export const WORLD_PICK_KIND = { Trail: 1, Lift: 2 } as const;

/** The last trail or lift picked outside the hub: a world click on a trail (SkiWorldPickSystem) or a name of the skier card. C# already
 *  switched the shown ski area to it and opened the hub. A new seq turns into the Trails or Lifts view with it picked (hubState.ts
 *  applyWorldPick, from HubRoot). seq 0 = none (reset at every load). kind: WORLD_PICK_KIND. entity = the trail, or the lift's base
 *  station with top = its top station (LiftRow's pair). */
export interface WorldPick {
  seq: number;
  kind: number;
  entity: Entity;
  top: Entity;
}

/** The Signs dock (the Safety family). kinds = the sign kind ids offered now (C# PlacedSignRules.Kinds: the grading
 *  scheme's markers, then the hazard signs), costs = what the object tool charges for each, the same order. active = the kind the
 *  vanilla object tool places now ("" = none). placeSign(id) arms a kind; the active one again or "" stops. */
export interface SignToolState {
  active: string;
  kinds: string[];
  costs: number[];
}

/** The Trail tile's option row. Active while the trail tool is open. `bowl` = the tool's bowl brush (else a stroke
 *  draws a trail). `groomed` picks the trail kind it builds; `guns` and `lights` the features a new groomed trail starts with. */
export interface DrawRun {
  active: boolean;
  bowl: boolean;
  groomed: boolean;
  guns: boolean;
  lights: boolean;
  /** The tool is in park mode (Edit features on a trail); parkPick = the palette index (PARK_PICKS). */
  park: boolean;
  parkPick: number;
  /** A new trail gets its signs (FlagSignsOff clear). */
  signs: boolean;
  /** The park mode's trail and its name (NULL_ENTITY and "": off). */
  parkTrail: Entity;
  parkTrailName: string;
  /** A drawn trail waits for Create (the dock shows Create and Cancel). */
  pending: boolean;
  /** Why Create is off, a C# TrailRules refusal key ("REFUSE_SHORT", "REFUSE_LONG", "REFUSE_SHAPE", "REFUSE_MONEY", "REFUSE_HIGHWAY",
   *  "REFUSE_LAND"); "" = it may go. */
  pendingBlock: string;
  /** New trails are graded roads (the tool's Cat track mode: one width, cut and filled). */
  catTrack: boolean;
  /** A graded road only digs (narrow; off at each load). */
  skiWay: boolean;
  /** A graded road's Even slope check: one straight ramp (C# option CatTrackGradeConstant, saved). */
  evenSlope: boolean;
  /** Its Smooth rolls check: the track never goes uphill (C# option CatTrackSmoothRolls, saved). One of the two turns the other off. */
  smoothRolls: boolean;
  /** A new cat track gets snowmaking (on at each load). */
  trackGuns: boolean;
  /** The trail tool snaps to lift stations and built trails (on at start, kept for the session). */
  snap: boolean;
  /** Of `drawn` pending trails, how many get snow guns. */
  gunTrails: number;
  drawn: number;
  /** Where the trails lie in one ski area with a pump house: its hectares with snow guns, the pending trails included. Else -1. */
  gunsHa: number;
  /** What the area's pumps feed at that air, and whether every pump house is off. */
  feedHa: number;
  feedC: number;
  feedOff: boolean;
  /** A stroke is built when the button comes up (on at start, kept for the session). Off: strokes wait for Create. */
  direct: boolean;
  /** The picked trail, which alone shows its handles (NULL_ENTITY: none), its name and its TRAIL_KIND. */
  picked: Entity;
  pickedName: string;
  pickedKind: number;
  /** What its delete gives back. */
  pickedRefund: number;
  /** The bar's act that waits for a press on it (TRAIL_OP). */
  op: number;
  /** Keep to: the hardest rating a new trail may get, a BAND (Green, Blue, Black), 0 = any. Kept for the session. */
  target: number;
  /** The BAND (Green, Blue, Black) that a regrade of the picked trail can bring it to, 0 = no offer. */
  regradeTo: number;
  /** Where the player is with it (REGRADE). */
  regrade: number;
  /** Open: the earth it moves (m3), its deepest cut or fill (m) and its price. Refused: regradeDepth = what it would need. */
  regradeEarth: number;
  regradeDepth: number;
  regradeCost: number;
  /** Refused: why (hubText REGRADE_WHY). Open: "MONEY" when the city cannot pay. Else "". */
  regradeWhy: string;
}

/** DrawRun.op and setDrawRun("op", ...) (C# TrailOp). */
export const TRAIL_OP = { None: 0, Split: 1, Cut: 2, Point: 3 } as const;

/** DrawRun.regrade (C# RegradeStage). */
export const REGRADE = { None: 0, Working: 1, Ready: 2, Refused: 3, Open: 4 } as const;

/** The Ground option: setTrailGround on a built trail, setDrawRun("ground") for new ones (C# TrailGround). */
export const TRAIL_GROUND = { AsIs: 0, Graded: 1, DigOnly: 2 } as const;

/** The player's current key for each of our actions ("Ctrl+Shift+T"; "" = unbound). Keys can be rebound, so the
 *  build dock's status line prints these, never a default (C# SkiResortHubUISystem.KeyHints.cs, KeyHintRules). */
export interface KeyHints {
  trail: string;
  liftLine: string;
  build: string;
  glade: string;
  gladeDensity: string;
  gladeTarget: string;
  planner: string;
  slope: string;
  hub: string;
}

/** The opening guide of the city. `steps`: it has no skier so far, the hub shows the steps to the first ski day. `lift`: the base station the first
 *  skier rode from while that is news (one day), else Entity.Null. C# OpeningGuideSystem. */
export interface OpeningGuide { steps: boolean; lift: Entity }

/** RunRow.trailKind and TrailMapTrail.trailKind (C# TrailRules.Trail*). 0 = a 1.0.x run area. */
export const TRAIL_KIND = { Area: 0, Groomed: 1, Natural: 2, CatTrack: 3, Bowl: 4 } as const;

/** The park palette in C# TerrainParkRules.Palette order (DrawRun.parkPick, setDrawRun("parkPick", i)); the hub text keys
 *  SkiResort.Hub.PARK_FEATURE[...]. */
export const PARK_PICKS = ["KICKER_S", "KICKER_M", "KICKER_L", "RAIL", "RAIL_KINK", "BOX", "BOX_WIDE", "PIPE"] as const;

/** The trail map's view box side in map units (C# TrailMapRules.MapUnits). */
export const TRAIL_MAP_UNITS = 1000;

/** One run on the trail map. A corridor trail is its spine (`pts` x, y pairs in map units, north up), a bowl or an old run
 *  area its outline loop (`loop`). `thin` and `icy` are stretches along a spine as (from, to) permille pairs. */
export interface TrailMapTrail {
  entity: Entity;
  name: string;
  /** BAND. */
  band: number;
  gradePct: number;
  /** RunKind. */
  kind: number;
  /** TRAIL_KIND. */
  trailKind: number;
  /** The trail's saved number (the SkiTrailNumber of its ski area), 0 = none. Always the saved number, whatever Options
   *  "Trail numbers" says: the numbered discs of the trail map pictures keep it. The Plan label follows TrailMapState.numbersOn. */
  number: number;
  /** The name is the generated fallback "Trail N" with N = number, which already holds the number: the label takes no
   *  prefix. A pool name ("Falcon Plunge") and a player's name take it. */
  defaultName: boolean;
  /** OPEN_STATE, -1 unknown. Closed for a trail the player closed (RunRow.closed), whatever its snow says. */
  openState: number;
  loop: boolean;
  /** Mean width of a spine, m (0 for a loop). */
  widthM: number;
  pts: number[];
  thin: number[];
  icy: number[];
  /** The terrain park size, 0 none, 1-3 = S / M / L (the orange oval badge, the legend item). */
  park: number;
}

/** One lift on the trail map, base (x0, y0) to top (x1, y1) in map units. */
export interface TrailMapLift {
  entity: Entity;
  top: Entity;
  name: string;
  x0: number;
  y0: number;
  x1: number;
  y1: number;
  /** LIFT_STATUS. */
  status: number;
  /** The areas (TrailMapArea.id) of its base and top station, 0 without areas. */
  area: number;
  areaTop: number;
}

/** TrailMapSpot.kind, what a spot height marks (C# SkiResortHubUISystem SpotSummit / SpotBase / SpotLiftTop).
 *  Low = the lowest trail point's quiet height (only when it lies 100 ft or more below the base); LiftTop = a secondary peak. */
export const TRAIL_MAP_SPOT = { Summit: 0, Base: 1, LiftTop: 2, Low: 3 } as const;

/** TrailMapState.reliefLayers bits, what the relief image draws (C# TrailMapReliefSystem.LayerForest / LayerWater). */
export const TRAIL_MAP_LAYER = { Forest: 1, Water: 2 } as const;

/** TrailMapState.view, Plan (the default each load) or the painted map (trigger trailMapView). */
export const TRAIL_MAP_VIEW = { Plan: 0, Painted: 1 } as const;

/** TrailMapState.panoState (C# PanoramaSystem.State*): none asked for, being painted (none shown yet), shown, off for this
 *  load (the map shows Plan; the painted view's buttons are disabled). */
export const TRAIL_MAP_PANO_STATE = { Off: 0, Building: 1, Shown: 2, Failed: 3 } as const;

/** TrailMapPanoName.kind (C# PrintRules.KindTrail / KindLift, PanoramaSystem.KindBase). */
export const TRAIL_MAP_PANO_NAME = { Trail: 0, Lift: 1, Base: 2 } as const;

/** TrailMapState.exportState (C# PanoramaSystem.Export*): none this load, saving, saved (exportFile), failed
 *  (exportFail). */
export const TRAIL_MAP_EXPORT = { Idle: 0, Saving: 1, Saved: 2, Failed: 3 } as const;

/** TrailMapState.exportFail (C# PanoramaSystem.ExportFail*): the Screenshots folder could not be written, or the picture could
 *  not be made. */
export const TRAIL_MAP_EXPORT_FAIL = { None: 0, Folder: 1, Other: 2 } as const;

/** TrailMapExport's size (C# SkiResortHubUISystem.ExportSize*): the game window's size, or the 4096 x 2560 poster. */
export const TRAIL_MAP_EXPORT_SIZE = { Screen: 0, Poster: 1 } as const;

/** One name printed in the shown painted picture, as the box a click hits (C# PanoramaSystem.NameBox): its center and size in map units over
 *  the image (0..MAP_UNITS, y down), turned by `angle` degrees about the center. The text itself is part of the image. */
export interface TrailMapPanoName {
  /** TRAIL_MAP_PANO_NAME. */
  kind: number;
  /** The trail, the lift, or a base's building (hubTriggers.focusBuilding). */
  entity: Entity;
  name: string;
  /** The picture had no room for the name and shows the trail's number only. */
  number: boolean;
  x: number;
  y: number;
  w: number;
  h: number;
  angle: number;
}

/** One area of a ski area that is painted in parts (C# PanoramaAreaMap.Area, the player's changes applied). */
export interface TrailMapArea {
  /** Stays the same while the area exists; 0 is the whole mountain (trailMapArea). */
  id: number;
  name: string;
  /** It has a lift, so it has a picture and a button. */
  picture: boolean;
  /** Its picture is on the poster. */
  poster: boolean;
  /** The direction its picture looks, in steps of 15 degrees from north by east (0..23), -1 before it is known. */
  view: number;
}

/** A place's fact bits (C# PanoramaPlaces.Fact*). One icon each, the bit order is the icon order (low bit first);
 *  Paid is never an icon of its own: it turns a P badge into P$. Parking is its own badge row. */
export const TRAIL_MAP_FACT = { Tickets: 1, Food: 2, School: 4, FirstAid: 8, Restroom: 16, Lodging: 32, Medical: 64, Bus: 128, Train: 256, Parking: 512, Paid: 1024 } as const;
/** A place row's kind (C# PanoramaPlaces.Kind*): the lowest member kind (Resort when any member is ours), Parking for a P badge. */
export const TRAIL_MAP_PLACE_KIND = { Resort: 0, Vanilla: 1, Transit: 2, Parking: 3 } as const;
/** A place row's priority (C# PanoramaPlaces.Rank*). The rows arrive sorted by it; caps cut from the end per kind. */
export const TRAIL_MAP_PLACE_RANK = { Base: 0, ParkingTop: 1, Food: 2, FirstAid: 3, Transit: 4, LodgingMedical: 5, ParkingOther: 6, Other: 7 } as const;

/** One merged row of places (C# PanoramaPlaces rows). x, y in the
 *  map's units (the box, y down from the north edge), the anchor = the member highest on the picture; facts =
 *  TRAIL_MAP_FACT bits; spaces = car spaces (a P badge only); members = places merged into it; kind = TRAIL_MAP_PLACE_KIND; rank =
 *  TRAIL_MAP_PLACE_RANK. */
export interface TrailMapPlace {
  x: number;
  y: number;
  facts: number;
  spaces: number;
  members: number;
  kind: number;
  rank: number;
}

/** One spot height on the trail map, its point in map units and its height (m, the game's height). C# sends at most 3
 *  (TrailMapRules.SpotCap), apart: the summit in the box, the lowest lift base, the lift tops highest first. */
export interface TrailMapSpot {
  x: number;
  y: number;
  m: number;
  /** TRAIL_MAP_SPOT. */
  kind: number;
}

/** One base area on the trail map: the lodges and lift stations that stand together (C# BaseAreaRules). */
export interface TrailMapBase {
  /** The building the name flies to (hubTriggers.focusBuilding). */
  entity: Entity;
  /** In the player's language. */
  name: string;
  /** The outline: one flat x, y list per arc, map units, not clamped to the map. */
  lines: number[][];
}

/** The trail map of the shown area (SkiResortHubUISystem.TrailMap.cs). C# owns `open` (trailMapOpen) and builds
 *  the rest only while open: `ready` false = nothing built yet. The box is the square the map shows (m); `shade` = `grid` x `grid`
 *  characters, rows from the north edge: one base-36 code per cell, tone x 3 + elevation band (C# TrailMapRules.Shade,
 *  trailMapRules.ts shadeFill). `spots` = the spot heights. `more` = runs and lifts past the caps. `relief`
 *  = the URL of the smooth terrain image (C# TrailMapReliefSystem, live://), "" only when the relief is off: the cells draw.
 *  ReliefMinX / reliefMinZ / reliefSizeM = the box the image holds (it may lag the map's box while a new one builds:
 *  the image is placed by its own box; size 0 = nothing built yet, plain paper); reliefLayers = TRAIL_MAP_LAYER bits it draws. */
export interface TrailMapState {
  open: boolean;
  ready: boolean;
  minX: number;
  minZ: number;
  sizeM: number;
  grid: number;
  shade: string;
  relief: string;
  reliefMinX: number;
  reliefMinZ: number;
  reliefSizeM: number;
  /** TRAIL_MAP_LAYER bits. */
  reliefLayers: number;
  /** TRAIL_MAP_VIEW. */
  view: number;
  /** The painted picture's URL (live://) while one is shown in the painted view, "" otherwise (the map shows Plan). */
  pano: string;
  /** TRAIL_MAP_PANO_STATE. */
  panoState: number;
  /** The shown panorama's view direction in degrees (0 = looking north, 90 = east; C# PanoramaRules.MakeView), 0
   *  without one. The compass turns its needle by minus this. */
  panoAzDeg: number;
  /** The picture asked for is being painted; `pano` keeps the one before it until then. */
  panoBusy: boolean;
  /** The area on the shown picture and the one asked for (TrailMapArea.id), 0 = the whole mountain. */
  panoArea: number;
  panoWanted: number;
  /** The place pictograms the shown picture draws, one bit each (trailMapRules PICTO). */
  panoMask: number;
  /** The areas can be changed now; not while a changed resort is measured again. */
  panoCanEdit: boolean;
  /** The player changed the areas (trailMapAreaReset has something to undo). */
  panoEdited: boolean;
  /** The art style of the ski area's painted map (C# PanoramaStyle: 0 Classic, 1 Alpine, 2 Watercolor); another number is painted as Classic. */
  panoStyle: number;
  /** Empty for a ski area that is painted as one mountain, unless the player made it one. */
  panoAreas: TrailMapArea[];
  panoNames: TrailMapPanoName[];
  /** The area's summit and base for the stats line (whole meters: the highest and lowest point of its trails and lift
   *  stations), -1 = none. baseM is the base area (the lowest lift bottom of the cluster where most lifts start:
   *  the lodges, the Welcome Sign), not the lowest trail point; the hub's vertical drop stays summit to lowest trail point. */
  summitM: number;
  baseM: number;
  /** Options "Trail numbers" is on: the labels put TrailMapTrail.number before the name. */
  numbersOn: boolean;
  /** The Plan's place rows (merged in C# at PanoramaPlaces.PlanMergeUnits, priority order). */
  places: TrailMapPlace[];
  /** The area's car spaces in lots and garages (each lane once), and on the street; 0 = none. */
  lotSpaces: number;
  streetSpaces: number;
  /** The last "Save as picture" of this load (TRAIL_MAP_EXPORT), the saved file's name ("" until one is saved),
   *  and why it failed (TRAIL_MAP_EXPORT_FAIL). */
  exportState: number;
  exportFile: string;
  /** The poster's trail list when it is a picture of its own ("" = none). */
  exportList: string;
  exportFail: number;
  trails: TrailMapTrail[];
  lifts: TrailMapLift[];
  spots: TrailMapSpot[];
  more: number;
  bases: TrailMapBase[];
}

/** BuildingCardState.kind. C# CardKind (ResortCardRules.cs). */
export const CARD_KIND = { None: 0, Hotel: 1, CanBeLodge: 2, UsedAsLodge: 3, CannotBeLodge: 4, Own: 5 } as const;
/** BuildingCardLine.slot. C# CardSlot. */
export const CARD_SLOT = { Does: 0, Now: 1, Costs: 2, Helps: 3 } as const;
/** BuildingCardState.action. C# CardAction. */
export const CARD_ACTION = { None: 0, Use: 1, Stop: 2 } as const;
/** BuildingCardLine.fact. C# CardFact says what a, b and c are. No card uses BusLodges, NeedsBusLine and 41 to 60 (a Ski Bus Stop has its row in `bus`): the numbers stay taken. */
export const CARD_FACT = {
  HotelWalk: 0, HotelNoWalk: 1, HotelRooms: 2, HotelSkiing: 3, HotelFree: 4, HotelFull: 5, HotelRoomsFree: 6, LodgeSize: 7, GuestsElsewhere: 8,
  AttractionThen: 9, LodgeState: 10, SizeLowered: 11, OncePrice: 12, MonthlyFee: 13, NoFeeNow: 14, NoMoney: 15, Restart: 16, CannotWhy: 17,
  Purpose: 18, OwnState: 19, Upkeep: 20, Seats: 21, CarSpaces: 22, AreaJobs: 23, NeedsParking: 24, NeedsSeats: 25, Lessons: 26, HaInUse: 27,
  NeedsPatrol: 28, NeedsGroomer: 29, NeedsPump: 30, BusLodges: 31, NeedsBusLine: 32, TrailsMissed: 33, NoRestart: 34,
  CannonTrails: 35, CannonShots: 36, CannonGas: 37, CannonNoZone: 38, CannonTooLow: 39, CannonTaken: 40,
  /* 41 to 60 stay free */ StarNeed: 61, SeatSplit: 62, SeatPeak: 63, NoLunchLink: 64,
} as const;
/** Why no bus drives from a Ski Bus Stop. C# BusWhyNot. */
export const BUS_WHY_NOT = { None: 0, StopNoRoad: 1, NoLodge: 2, LodgeNoRoad: 3, NoWay: 4, AreaClosed: 5, NoOpenTrail: 6, TooLong: 7, NoStop: 8, Traffic: 9 } as const;
/** How the time of a stop's next bus reads. C# BusDay. */
export const BUS_DAY = { Today: 0, Tomorrow: 1, Now: 2, Powder: 3, WithGuests: 4 } as const;
/** What one bus of a stop does (BusTrip.state, BusSpot.at). C# BusTripState. */
export const BUS_TRIP = { Leaves: 0, WithGuests: 1, InTown: 2, ToHill: 3, AtHill: 4, ToTown: 5 } as const;
/** May a stop share the buses of another one. C# BusJoin. */
export const BUS_JOIN = { Can: 0, Unknown: 1, Full: 2, NoDay: 3 } as const;
/** The a of a CannotWhy line. C# CardWhy. */
export const CARD_WHY = { Zoned: 0, TooSmall: 1, TooFar: 2, NoTrails: 3, Industry: 4, Service: 5, PartOfOther: 6, Damaged: 7 } as const;

export interface BuildingCardLine {
  slot: number;
  fact: number;
  a: number;
  b: number;
  c: number;
}

/** The building card beside the game's selected-info panel. Kind None = hidden. */
export interface BuildingCardState {
  kind: number;
  building: Entity;
  /** Its ski area's name. "" when none. */
  area: string;
  /** The build item of a building of the mod. "" for a city building. */
  item: BuildItemId | "";
  action: number;
  /** The city can pay the button's price now. */
  payable: boolean;
  lines: readonly BuildingCardLine[];
  /** The row of a Ski Bus Stop, as `busStops` has it. Empty for any other building. */
  bus: readonly BusStopRow[];
}

/** One hotel of a ski area: a road lodge is within the walk, or it is used as a lodge itself. */
export interface HotelRow {
  sign: Entity;
  building: Entity;
  name: string;
  rented: number;
  rooms: number;
  /** Its guests, and those of them at a lodge or on the hill now. */
  people: number;
  skiing: number;
}

/** The outlines of the tile "Use as lodge" (C# SkiMergeOverlaySystem): the buildings near a ski area that can be used as a lodge (green),
 *  the hotels that belong to one (blue), the lots too small (gray). */
export interface MergeOverlayState {
  armed: boolean;
  /** Outlined green. 0 while disarmed, as the other two. */
  allowed: number;
  /** Outlined gray. */
  tooSmall: number;
  /** Outlined blue. */
  hotels: number;
  /** Some ski area has a trail or a lift station. False: no building can be near, and the hub says so. */
  geometry: boolean;
  /** C# SkiDayRules.SlopesideMaxM in whole meters, the {M} of that text. */
  reachM: number;
}

/** SkiSyncSystem.ItemState of a Sync card row. */
export const SYNC_STATE = { Open: 0, Queued: 1, Working: 2, Failed: 3, HandEdited: 4 } as const;

/** One ski area with objects Sync can bring up to date (n > 0). sign Entity.Null = Not linked. */
export interface SyncArea {
  sign: Entity;
  n: number;
}

/** One row of the open Sync card (the card's area only). */
export interface SyncRow {
  entity: Entity;
  /** SkiRulesKind (C#): 4 = a patrol building. */
  kind: number;
  /** SkiSyncCatalog step number (hubText SYNC_STEP). */
  step: number;
  name: string;
  /** The row's check box: false = skipped by the next Sync. */
  include: boolean;
  /** SYNC_STATE. */
  state: number;
}

/** Sync Resort (SkiResortHubUISystem.Sync.cs). ready = the load's intake finished. */
export interface SyncState {
  ready: boolean;
  areas: readonly SyncArea[];
  /** The Sync card is open (C# draws the world rings only then) for sign. */
  open: boolean;
  sign: Entity;
  rows: readonly SyncRow[];
  /** A Sync runs: objects queued or waiting for their check. */
  running: boolean;
  /** The last Sync of this session: objects synced, not synced, started. */
  done: number;
  failed: number;
  total: number;
}

/** `glade`: the tree tool (SkiGladeToolSystem, density dial). CORE. */
export interface GladeState {
  /** The tool is armed and can be activated. */
  available: boolean;
  /** The tool is the active tool. */
  active: boolean;
  /** Tree density level, GLADE_LEVEL_MIN..GLADE_LEVEL_MAX. */
  level: number;
  /** false = run interior, true = tree line. */
  treeLine: boolean;
  /** A locale key explaining `available == false`, or "". */
  reason: string;
}

/** `liftLine`: the lift-line generator (LiftLineToolSystem, the lift planner as a tool). Shortcut: Ctrl+Shift+L. Panel only. */
export interface LiftLineState {
  /** A city is loaded and the tool exists (it may still refuse: not armed, or disabled after an exception. C# logs why). */
  available: boolean;
  /** The tool is the active tool. */
  active: boolean;
  /** LiftLineToolSystem.ToolState name: PickBase, PickTop, Edit, Checking, Emitted, Applying ("" while unknown). */
  state: string;
  /** the LiftTypeDef.Id the tool uses (fixedGrip, detachable, gondola, tram): the base station's type once a line
   *  starts, else the preset type (a tile or a lift's Edit), else "" (the tool opened by its key, before the first station). "" while off. */
  type: string;
  /** The angle of the next mid station as seen riding up: left, straight or right. "" = no gondola station on the tool, none in the city that
   *  could be its other half, or a loose line end in reach, which the station joins. */
  midStation: string;
  /** The type can change now: no end is picked, or the picked ends are open ground and stay. false = a standing station gives the type. */
  typeFree: boolean;
}

/** One top cluster of the Quick runs preview: `label` is a locale key (QUICK_POD[Beginner], QUICK_POD[MidStation], QUICK_CLUSTER). */
export interface QuickRunsCluster {
  label: string;
  /** Runs the cluster's top serves. */
  runs: number;
}

/** One group of the Resort Planner's plan (PlanPod: the runs one lift starts, or the last group "Other runs" with liftId -1) + the hub's totals over its runs. Empty list unless a plan shows. */
export interface QuickRunsPod {
  /** Index in the plan. The UI letter is `letter` (A, B, ...). */
  id: number;
  /** The stable toggle key (a signed int: the plan's unsigned FNV key, sent back as is in quickRunsSet("pod", key)). */
  key: number;
  letter: string;
  /** A locale key: the pod's Ecosign class (SkiResort.Tooltip.QUICK_CLASS[*]). */
  classKey: string;
  /** Pistes in the group (cat tracks not counted), and how many are switched on (the group, its lift and single runs count). */
  runs: number;
  enabledRuns: number;
  /** Cat tracks in the group that are switched on; the group count counts them green. */
  tracks: number;
  /** Enabled trails by SlopeBand (0 Flat, 1 Green, 2 Blue, 3 Black, 4 Double black). A switched-on cat track counts as Green (the green way home, as the built list rates it). */
  count: number[];
  /** Of count[1]: the trails European grading shows green (crux under 15 %, units.ts euCounts). */
  euGreen: number;
  skiers: number;
  fee: number;
  /** Neither the pod nor its lift is switched off. */
  on: boolean;
  /** PlanLift.Id of the lift serving it, -1 = unserved. */
  liftId: number;
  /** A locale key: the lift's way-home verdict (SkiResort.Tooltip.QUICK_VERDICT[*]), "" = none / unserved. */
  homeKey: string;
}

/** One lift of the plan: proposed (origin 0) or an existing one planned around (origin 1, pinned). */
export interface QuickRunsLift {
  id: number;
  /** The stable toggle key (signed int, as QuickRunsPod.key). Sent in quickRunsSet("lift", key). */
  key: number;
  /** LiftOrigin: 0 Proposed, 1 Pinned. */
  origin: number;
  /** 1-based place among the lifts of its origin: "P1" for a proposal, "Existing lift" for a pinned one (no number). */
  ordinal: number;
  /** The lift type id (SkiCatalog LiftTypeDef.Id: fixedGrip, detachable, gondola, tram, tbar) for LIFT_TYPE. "" when unknown. */
  typeKey: string;
  /** Plan pod index the lift serves (-1 none). */
  pod: number;
  lengthM: number;
  riseM: number;
  /** Stations plus line (SkiCatalog), 0 for a pinned lift. */
  cost: number;
  serves: number;
  startsNearTop: number;
  /** Locale key of the way-home verdict (SkiResort.Tooltip.QUICK_VERDICT[*]), "" = none. */
  homeKey: string;
  /** The queue builds the line, with one tower over its sheave-train limit (PlanLift.BuildsFlagged). The sheet row will be flagged. */
  flagged: boolean;
  /** The line waits in the lift tool for the player (PlanLift.HandFit and not flagged). */
  waits: boolean;
  /** Towers over their sheave-train limit in the planned line (PlanLift.OverLimitTowers), 0 when the line is not planned. */
  overLimitTowers: number;
  /** The lift is switched on (off = it and the runs of its group are left out). */
  on: boolean;
}

/** The plan's summary line numbers. All 0 without a plan. */
export interface QuickRunsPlan {
  liftsProposed: number;
  liftsPinned: number;
  runKm: number;
  /** Km of cat tracks in the plan. */
  trackKm: number;
  runKmPerKm2: number;
  deadEnds: number;
  /** The terrain's honest mix in whole percents of the run km. [0] Flat, [1] Green, [2] Blue, [3] Black and Double black together,
   *  [4] always 0. [1..3] are the shares the hub and the tooltip print (one rounded value each). [3] = the rated total minus [1] and [2]. */
  mountainMix: number[];
  /** The site verdict's detail line (sitePercent / siteTier stay the line). The next three fields hold: pods a lift serves, how many of
   *  them have their way home (the verdict meets the level asked for), and the largest bench in ha (one decimal). The field keeps its
   *  stage A name. */
  sitePods: number;
  siteGreenHome: number;
  siteBenchHa: number;
}

/** One row of the plan sheet: a lift the Resort Planner proposed, with its build state. The rows come from the sheet, not
 *  from the preview, so they stay after the run build and with the planner closed. */
export interface QuickRunsSheetRow {
  /** The stable key (signed int, as QuickRunsLift.key). Sent in quickLiftsAct("build", key). */
  key: number;
  /** "P1", "P2" ... */
  name: string;
  /** The lift type id (SkiCatalog LiftTypeDef.Id) for LIFT_TYPE. "" when unknown. */
  typeKey: string;
  lengthM: number;
  riseM: number;
  /** Both stations and the line (SkiCatalog), an estimate. */
  cost: number;
  /** Switched on in the plan: Build lifts builds only these. */
  on: boolean;
  /** SheetLiftState name: Proposed, StationsPlaced, Built, Refused, NeedsFitting. */
  state: string;
  /** "" idle, "queued" (waiting for its turn), "building" (the lift in flight). */
  step: string;
  /** A locale key (SkiResort.Tooltip.QUICK_LIFT_WHY[*]) for why the row is Refused, NeedsFitting or a stopped StationsPlaced. "" otherwise. */
  reasonKey: string;
  /** The planned line builds with one tower over its limit (PlanLift.BuildsFlagged), from the plan of the same key. False when the tool no longer holds the plan. */
  flagged: boolean;
  /** The planned line waits in the lift tool (PlanLift.HandFit and not flagged). False when the tool no longer holds the plan. */
  waits: boolean;
  /** A Built row whose line has towers past their sheave-train limit: how many (the queue builds a line with exactly one), 0 = none. */
  overLimitTowers: number;
  /** The first such tower: its place counted from the base (1 = the first tower), -1 = none. */
  overLimitTower: number;
  /** That tower's distance along the line from the base (m), its bend (deg) and its sheave train's limit (deg). 0 with none. */
  overLimitAlongM: number;
  overLimitBendDeg: number;
  overLimitCapDeg: number;
  /** SHEET_NEED of a Built row. */
  need: number;
  /** Its base station. Entity.Null while none stands. */
  station: Entity;
}

/** QuickRunsSheetRow.need, C# SheetNeed: what a built lift's base station still lacks. Supply = no road that carries electricity and no wire;
 *  Power = it has one, and no power comes. */
export const SHEET_NEED = { None: 0, Supply: 1, Power: 2 } as const;

/** The plan sheet and the lift build queue. Empty and zero while the sheet is empty, and while the hub shows another area
 *  than the sheet's with the planner closed and the queue idle (C# HubRules.PlanSheetShown). */
export interface QuickRunsSheet {
  rows: QuickRunsSheetRow[];
  /** The queue is on (a lift in flight or lifts waiting). */
  running: boolean;
  /** "Building lift N / M": the 1-based place of the lift in flight (or next), and the lifts asked in this run. 0 / 0 when idle. */
  index: number;
  total: number;
  /** Stop was asked: the lift in flight finishes, nothing starts after it. */
  stopping: boolean;
  /** The lifts total, apart from the runs total: lifts switched on and not built, lifts not built, lifts built, and the estimated cost of the first group. */
  toBuild: number;
  unbuilt: number;
  built: number;
  cost: number;
  /** A locale key (SkiResort.Tooltip.QUICK_LIFTS_NOTICE[*]) for the latest refusal of a lift call, or "". */
  notice: string;
}

/** `quickRuns`: the Resort Planner tool (code name Quick runs, QuickRunsToolSystem). Experimental, Ctrl+Shift+Q. Panel only. Every count,
 *  total, the cluster list and the plan fields are 0 / empty unless `phase` is Preview with a plan. */
export interface QuickRunsState {
  /** The tool can open: the option is on, it is armed and not disabled. */
  available: boolean;
  /** The tool is the active tool. */
  active: boolean;
  /** A locale key explaining `available == false` (SkiResort.Hub.QUICK_REASON[*]), or "". */
  reason: string;
  /** QuickRunsToolSystem.ToolPhase name: Region, Scanning, Preview, Emitted, Retry. */
  phase: string;
  /** Region corners placed. */
  corners: number;
  /** The census knows a lift station: a click on one plans runs around it (the Region step's hint is true only then). */
  canPlanAround: boolean;
  areaM2: number;
  /** The area cap (9 km2, PlanGeometry.V1MaxAreaM2). */
  maxAreaM2: number;
  /** Top to bottom of the region. */
  verticalM: number;
  /** QuickRegionState name: Open, TooSmall, Ok, Near, Over. */
  regionState: string;
  /** Scan progress 0..1 while Scanning. */
  progress: number;
  /** AutoKinds flags: 1 Groomed, 2 Natural, 4 Snowmaking, 8 Night. */
  kinds: number;
  /** The plans to pick from, smallest first, the last one the whole mountain. One entry = nothing to pick. Empty without a preview. */
  choices: QuickRunsChoice[];
  /** The player switched lifts or trails of the picked plan. The next pick drops that. */
  choiceEdited: boolean;
  /** Pistes in the plan (the cat tracks are counted apart in `tracks`). */
  runs: number;
  /** Pistes switched on. */
  enabled: number;
  /** Cat tracks switched on. */
  tracks: number;
  /** Enabled trails by SlopeBand (0 Flat, 1 Green, 2 Blue, 3 Black, 4 Double black). A switched-on cat track counts as Green (the green way home, as the built list rates it). */
  count: number[];
  /** Of count[1]: the trails European grading shows green (crux under 15 %, units.ts euCounts). */
  euGreen: number;
  /** The mix target by SlopeBand. All zeros with the runs-first planner: the hub then prints the counts alone. */
  target: number[];
  /** Total construction fee of the enabled runs. */
  fee: number;
  /** Skiers a day the enabled runs hold once served. */
  skiers: number;
  /** The enabled runs meet the mix target. */
  variety: boolean;
  /** A locale key: why the last scan found nothing (QUICK_STATUS[*]), or "". */
  status: string;
  /** Locale keys (QUICK_WARN[*]). */
  warnings: string[];
  /** Enabled pistes with no Welcome Sign in range: the N of QUICK_WARN[NoSignSome] ("N of M runs", M = `enabled`). */
  unbound: number;
  clusters: QuickRunsCluster[];
  /** Runs of the last build that Undo removes (with a refund). */
  batchRuns: number;
  /** A locale key for the latest notice (QUICK_*), or "". */
  notice: string;
  /** The tree filler is on. */
  trees: boolean;
  /** Tree density level, GLADE_LEVEL_MIN..GLADE_LEVEL_MAX. */
  treeLevel: number;
  /** Tree line height in meters. -1 = none (trees everywhere). */
  treeLine: number;
  /** The region's lowest and highest ground, the tree line slider's range. */
  groundMin: number;
  groundMax: number;
  /** Species group chip: 0 Conifer, 1 Deciduous, 2 Palm, 3 All trees (in force while `species` is -1). */
  group: number;
  /** One species: an index into speciesNames. -1 = the group. */
  species: number;
  /** Every tree prefab with wood, sorted. */
  speciesNames: string[];
  /** Each species' SkiGladeSpecies.TreeGroup (0 Conifer, 1 Deciduous, 2 Palm, 3 Bush, 4 Ungrouped). */
  speciesGroups: number[];
  /** Trees still to plant for the whole slope (not one slice), and trees the filler removes now. */
  plant: number;
  remove: number;
  /** Planted trees Undo removes. */
  treesUndo: number;
  /** "Building runs N / M": runs built by the build in flight / runs it builds. buildTotal is 0 when no build runs. */
  buildDone: number;
  buildTotal: number;
  /** Plant pressed: slices apply until the slope is complete or Stop. */
  planting: boolean;
  /** "Planting trees N / M" (planting) or "Removing trees N / M" (Undo trees in flight: planting false, treesTotal > 0). treesTotal is 0
   *  when neither runs. */
  treesDone: number;
  treesTotal: number;
  /** What Plant will cost (money): the ready preview's Temp cost per tree times `plant` (exact up to one slice). 0 without a
   *  ready preview. */
  treesCost: number;
  /** Why the scan dropped lines. The QUICK_REJECT_BUCKETS counts follow this order (QuickRunsRules.RejectBuckets): too short,
   *  overlap other runs, too close to the region edge, blocked by other areas, too narrow, too twisted, too flat, other. All 0 unless the
   *  scan has a result (a preview, or the refusal shown in the Region step). */
  rejects: number[];
  /** The site verdict: the region's mean terrain grade as a whole percent (the corner phase's estimate, then the scan's
   *  figure), -1 = unknown. `siteTier` is its tier (QuickRunsRules.SiteTier: 0 unknown, 1 Gentle, 2 Steep, 3 Very steep, 4 Beyond any real area). */
  sitePercent: number;
  siteTier: number;
  /** The plan, only while a Resort preview shows. */
  pods: QuickRunsPod[];
  planLifts: QuickRunsLift[];
  plan: QuickRunsPlan;
  /** The plan sheet and the lift queue. Not tied to the preview. */
  sheet: QuickRunsSheet;
}

/** One plan of the planner's cards (C# PlanChoiceRules, QuickRunsToolSystem.Choices.cs). */
export interface QuickRunsChoice {
  /** PlanSize: 0 First, 1 Growing, 2 Whole. The value of quickRunsSet("plan"). */
  size: number;
  picked: boolean;
  lifts: number;
  /** Trails, cat tracks not counted. `count` holds the same trails by SlopeBand, `euGreen` those of count[1] European grading shows green. */
  trails: number;
  count: number[];
  euGreen: number;
  /** Lifts and trails together. */
  price: number;
  /** Skiers a day the plan holds once served. */
  skiers: number;
  /** The city cannot pay the price now. */
  tooDear: boolean;
  /** Lifts whose towers the player fits by hand: the build queue does not build them alone. */
  waits: number;
  /** SVG path texts in a box of PLAN_MAP_W x PLAN_MAP_H, by PLAN_MAP (C# PlanChoiceMap). */
  map: string[];
}

/** C# PlanChoiceMap: the box and the places of the paths in QuickRunsChoice.map. */
export const PLAN_MAP_W = 320;
export const PLAN_MAP_H = 200;
export const PLAN_MAP = { Region: 0, Tracks: 1, EasyGreen: 2, Green: 3, Blue: 4, Black: 5, DoubleBlack: 6, Lifts: 7 } as const;

/** The length of QuickRunsState.rejects (QuickRunsRules.RejectBuckets). */
export const QUICK_REJECT_BUCKETS = 8;

/** The quickLiftsAct actions (ResortLiftBuildSystem.HubAct): buildAll, build (key = the row's key), stop, clear. */
export type QuickLiftsAction = "buildAll" | "build" | "stop" | "clear";

/** The quickRunsSet keys (QuickRunsToolSystem.HubSet). */
export type QuickRunsKey =
  | "plan" | "kind" | "scan" | "build" | "undo"
  | "trees" | "plant" | "treesUndo" | "treeLine" | "group" | "species" | "level" | "stop"
  | "pod" | "lift";

/** RunPropPlacerRules: the Runs view's prop rows, 0 = off, then min..max (tools/check-run-props.js compares them). */
export const RUN_PROP_SPACING_OFF = 0;
export const RUN_PROP_SPACING_MIN = 20;
export const RUN_PROP_SPACING_MAX = 200;
export const RUN_PROP_SPACING_STEP = 10;

export const GLADE_LEVEL_MIN = 1;
export const GLADE_LEVEL_MAX = 8;
/** SkiGladeCompose.DefaultLevel. */
export const GLADE_LEVEL_DEFAULT = 4;

/** One ski area (a live Welcome Sign) or the Not linked row (always last): identity and slow facts. */
export interface ResortRow {
  /** The sign. Entity.Null on the Not linked row. */
  sign: Entity;
  /** 0 = a sign. 1 = the "Not linked" row: always sent, always last. */
  kind: 0 | 1;
  /** The sign's custom name, else "Ski area N" (C#). The UI ignores it on the Not linked row. */
  name: string;
  customName: boolean;
  /** Every run, cat tracks too. The trails a player reads = runs - catTracks (hubRules.trailsOf). */
  runs: number;
  /** Trails with a rating (band >= 0). "being rated" = trails - rated - unrateable (counted from runs). No cat track in it or in the bands. */
  rated: number;
  flat: number;
  green: number;
  /** Of green: the runs European grading shows green (crux under 15 %), the rest show blue (units.ts euCounts). */
  euGreen: number;
  blue: number;
  black: number;
  doubleBlack: number;
  /** m^2, plan area of the runs. */
  areaM2: number;
  /** Highest run top - lowest run bottom (stations do not count). -1 = no run. */
  verticalM: number;
  /** true while any run of the area is still being rated (node estimates). */
  verticalApprox: boolean;
  lodges: number;
  /** Lodge-prefab buildings on no live sign (Not linked row). */
  freeLodges: number;
  /** Census rows of the area (complete lifts, unfinished lines, lone stations). */
  liftRows: number;
  liftLengthM: number;
  /** Sum of the lifts that take riders now, and of those closed only for the night, riders/h at 1x. -1 none. */
  capacityPerHour: number;
  /** Sum of every complete lift's rated capacity, open or closed: the mountain's figure, the same on the saved poster. -1 none. */
  ratedPerHour: number;
  /** Of runs, the cat tracks. */
  catTracks: number;
}

/** Per-area values that move (same order and count as `resorts`, joined by `sign`). Score fields
 *  are the model's Result (never recomputed in the UI). -1 = unknown or no result. */
export interface ResortLive {
  sign: Entity;
  /** RESORT_STATUS. */
  status: number;
  /** Cat tracks too, as runsPartly and runsClosed; -1 unknown. The counts shown as trails: hubRules.trailsBySnow. */
  runsOpen: number;
  runsPartly: number;
  snowEstimated: boolean;
  snowPct: number;
  snowDepthCm: number;
  /** SEASON_HINT. */
  seasonHint: number;
  topTempKnown: boolean;
  topTempC: number;
  /** The snow report. */
  snowReport: SnowReport;
  attraction: number;
  attractionFull: number;
  /** The first provider write after a load is held: the game keeps the saved score (show "..."). */
  attractionHeld: boolean;
  lodgesActive: number;
  summer: boolean;
  lodgePart: number;
  terrain: number;
  runsValue: number;
  runsValueFull: number;
  openSharePct: number;
  liftsValue: number;
  liftsComplete: number;
  liftsCounted: number;
  varietyMultiplier: number;
  verticalMultiplier: number;
  scoreVerticalM: number;
  efficiencyPct: number;
  sharePct: number;
  estKnown: boolean;
  estTourists: number;
  /** NEXT_STEP. */
  nextStep: number;
  thisMonthSinceLoad: boolean;
  /** A whole month was counted. Last-month fields are -1 only when no month rolled since counting
   *  started. With lastMonthFull false, they hold a partial month (shown with "(partial)"). */
  lastMonthFull: boolean;
  guestsThisMonth: number;
  touristsThisMonth: number;
  touristGroupsThisMonth: number;
  residentsThisMonth: number;
  paidThisMonth: number;
  unpaidThisMonth: number;
  freeThisMonth: number;
  ticketsThisMonth: number;
  guestsLastMonth: number;
  touristsLastMonth: number;
  touristGroupsLastMonth: number;
  residentsLastMonth: number;
  paidLastMonth: number;
  ticketsLastMonth: number;
  /** TICKET_GATE. */
  ticketGate: number;
  ticketIncomeMonth: number;
  ticketPaidMonth: number;
  ticketIncomeEstimated: boolean;
  /** Run upkeep a month by feature at today's rate (SkiRunUpkeepRates.PisteUpkeep). Grooming and lights: a groomed run's
   *  hectares with snow (a gun run's at depth too). Snowmaking: only where its guns make snow. Cat tracks: by plan area while their guns
   *  run. */
  costGroomingMonth: number;
  costSnowmakingMonth: number;
  costLightsMonth: number;
  costCatTracksMonth: number;
  /** Their hectares. Natural runs: by plan area (billed nothing). */
  haNatural: number;
  haGroomed: number;
  haSnowmaking: number;
  haLit: number;
  haCatTracks: number;
  liftCostMonth: number;
  liftsBilled: number;
  liftsBilledReduced: number;
  buildingsMonth: number;
  wagesMonth: number;
  jobs: number;
  jobsFilled: number;
  /** The one net (C# HubRules.NetMonth): this month's booked income - costs, so far. The nine rows that add up to
   *  it: ticketsThisMonth + lodgeIncomeMonth + lessonIncomeMonth + passIncomeMonth - liftChargedMonth - runCostMonth - buildingsSoFar -
   *  wagesSoFar - busChargedMonth (each max(0, row)). Not linked: -(lift charge + run upkeep booked for Not linked). Used as sent. */
  netMonth: number;
  /** Some term of the net is unknown (read as 0). */
  netEstimated: boolean;
  // Ski days: appended in this order, as in C# ResortLiveStats.
  /** SKI_DAY_STATE (0 Unknown, also on the Not linked row). */
  skiDaysState: number;
  /** Ski-day guests who reached a lodge this month. -1 unknown. */
  skiDaysThisMonth: number;
  /** The same, last month. -1 until a month rolled since counting started (partial when !lastMonthFull). */
  skiDaysLastMonth: number;
  /** Ski-day claims this month, all classes. -1 unknown. */
  skiDaysSent: number;
  /** Of those, class Car (farther than walking, had a car). -1 unknown. */
  skiDaysSentCar: number;
  /** Of those, class "far, no car". -1 unknown. Walk = sent - car - no car (hubRules.skiDayWalk). */
  skiDaysSentNoCar: number;
  /** Claimed guests on the way plus on site now. -1 unknown. */
  skiDaysNow: number;
  /** Capacity at once (Cap incl. powder, whole skiers). 0 is real and reads Full. -1 unknown. */
  skiDaysCap: number;
  /** SKI_DAY_LIMIT: which term binds (0 None). */
  skiDaysLimit: number;
  /** Powder 0-100 (HubRules.Percent of the area's powder). -1 unknown. */
  skiDaysPowderPct: number;
  // Lodge-ladder fields (the model's Result, never recomputed here): appended in this order, as in C# ResortLiveStats.
  /** The best counted lodge of the season's selection, as its BuildItemId ("lodge", "lodgeGrand", ...). "" none. */
  lodgeBest: string;
  /** The other lodges' extras as applied (after the extras cap, ExtraCap 24). -1 unknown. */
  lodgeExtra: number;
  /** RETAINED FOR THE WIRE ONLY, always 0 (was: luxury lodges the one-per-area cap did not count).
   *  The cap was removed: no limit on lodges. Kept so the contract and tools/contract.lock do not change. No view reads it. */
  luxuryIgnored: number;
  /** The ski school's term in the terrain sum (0 while no green run counts or no school). -1 unknown. */
  schoolValue: number;
  /** Runs a ski patrol hut covers. -1 unknown. */
  patrolledRuns: number;
  /** The highest counted lodge's ticket price tolerance (Luxury 40, Chalet 20, else 0). -1 unknown. */
  priceTolerance: number;
  /** Lodge spend income a month, the tickets' month rule. -1 unknown, 0 while the setting is 0. */
  lodgeSpendMonth: number;
  // Season passes: appended in this order, as in C# ResortLiveStats.
  /** Season passes sold at this area in the current ski season (July to June). Kept in the save. -1 unknown. */
  passesSoldSeason: number;
  /** What those passes paid. -1 unknown. */
  passIncomeSeason: number;
  /** Guests who arrived on a season pass this month (a subset of guestsThisMonth). -1 unknown. */
  passHoldersThisMonth: number;
  /** The same, last month. -1 until a month rolled since counting started. */
  passHoldersLastMonth: number;
  /** people of game-sent tourist parties (vanilla outings) who walked away at the ticket price this month,
   *  counted since the game was loaded. -1 unknown. */
  priceTurnedThisMonth: number;
  /** The same, last month. -1 until a month rolled since counting started. */
  priceTurnedLastMonth: number;
  // Lessons and city income: appended in this order, as in C# ResortLiveStats.
  /** People who took a lesson at this area this month (one lesson each). -1 unknown. */
  lessonsThisMonth: number;
  /** The same, last month. -1 until a month rolled since counting started. */
  lessonsLastMonth: number;
  /** What this month's lessons paid so far (the ledger's raw month figure, no projection). -1 unknown. */
  lessonIncomeMonth: number;
  /** The part of passesSoldSeason sold in the pre-season sale (once per ski area per season). -1 unknown. */
  passesPreSeason: number;
  /** What those pre-season passes paid. -1 unknown. */
  passIncomePreSeason: number;
  /** The resort's share of the city's tourist draw (sharePct) x the game's TouristIncome statistic, in money. -1 unknown or no share.
   *  C# SkiResortStatsSystem reads CityStatisticsSystem.GetStatisticValue(StatisticType.TouristIncome). Measured in game:
   *  collection Daily = the rolling sum of the last 32 samples (CityStatisticsSystem.cs:324-335, 1.6.4f1), one game day = one month.
   *  It books a tourist household's starting money at arrival (HouseholdInitializeSystem.cs:242) minus its money at departure
   *  (HouseholdMoveAwaySystem.cs:173): tourists' SPENDING at city businesses (lodging, leisure, shops), not city money. The name stays
   *  for the contract. */
  cityIncomeEst: number;
  // The one Net's money rows: appended in this order, as in C# WriteResortLive.
  // The Net's rows of the month in progress not sent above (ticketsThisMonth and lessonIncomeMonth are the other two). -1 unknown.
  /** Season passes sold at this area this month, pre-season sales included (the Net's pass row). */
  passIncomeMonth: number;
  /** The pre-season-sale part of passIncomeMonth (a subset, for a tooltip). Never add it again. */
  passIncomePreMonth: number;
  /** Lodge spend booked this month (the Net's lodge row). lodgeSpendMonth keeps the last-month / projected rule. */
  lodgeIncomeMonth: number;
  /** Lift charge booked this month (the Net's lift row). liftCostMonth stays the rate. */
  liftChargedMonth: number;
  /** Run upkeep booked this month for this area (the Net's run row). costGroomed/Snowmaking/NightMonth stay the rates per kind. */
  runCostMonth: number;
  /** buildingsMonth x monthShare, rounded (the Net's buildings row). */
  buildingsSoFar: number;
  /** wagesMonth x monthShare, rounded (the Net's wages row). */
  wagesSoFar: number;
  /** The share of the month simulated, 0..1. -1 unknown (Not linked, counter not armed). */
  monthShare: number;
  /** The bill of the ski buses booked this month (the Net's ninth row). busBillMonth is the rate now. */
  busChargedMonth: number;
  /** Active Ski Bus Stops linked to this area. */
  depots: number;
  /** Ski days that arrived at a depot this month. -1 while ski days are off. */
  busGuestsMonth: number;
  /** The coach bill's rate per month now, over the depots that work. */
  busBillMonth: number;
  /** The Net's two sides (C# HubRules.IncomeMonth / CostsMonth over the same terms). incomeMonth - costsMonth = netMonth. */
  incomeMonth: number;
  costsMonth: number;
  /** The score's variety flags as bits (VARIETY_BAND: green 1, blue 2, black or harder 4), a band set when a
   *  counted, Rated run of it exists. 7 = the bonus applies. The receipt's Variety line names the cleared bits. -1 without a score. */
  varietyBands: number;
  /** Meters to the full vertical bonus (C# HubRules.VerticalShortM, 600 m minus the score's vertical, never below 0). -1 without a score. */
  verticalShortM: number;
  /** VarietyBands' bits plus VARIETY_BAND.CatTrack over the member runs that count while open (open or not; C#
   *  Result.BandsWhenOpen). A bit here that varietyBands lacks = such runs exist and none is open ("open green run"). -1 without a score. */
  bandsWhenOpen: number;
  /** This area's part of the resort tourism bonus in percent, (size + stars) x open share, before the
   *  city-wide limits (C# ResortTourismBonusSystem.AreaView). -1 without a score. bonusSizePct = the size term (2 % + 0.25 % per lift line
   *  and lodge point), bonusLiftLines / bonusTierPoints = its inputs, bonusStars = the stars that count now, bonusOpenSharePct = the open share 0..100. */
  bonusPct: number;
  bonusSizePct: number;
  bonusLiftLines: number;
  bonusTierPoints: number;
  bonusStars: number;
  bonusOpenSharePct: number;
  /** The hotels of this area together: the people of the tourist households renting their rooms, the rooms rented, and all their
   *  rooms. Their own row, never added into the lodge guests. -1 = no hotel here. */
  hotelGuests: number;
  hotelRented: number;
  hotelRooms: number;
  /** How many of the area's lodges the resort closed for the off-season (C# OffSeasonStaffSystem.IsClosedByResort;
   *  a lodge the player switched off is not counted), and whether its ski school is closed that way. */
  lodgesOffSeason: number;
  schoolOffSeason: boolean;
  /** Passes sold at this area this month, the ledger's count behind passIncomeMonth (whose money also holds the
   *  destination passes' day fees). -1 unknown. */
  passesSoldMonth: number;
  // The area's own prices (C# SkiLiftTicketSystem.AreaPrice of SkiPassPlanRules.Resolve). Appended in this order, as in
  // C# WriteResortLiveRows. Not linked and unknown: -1 / false. The plan "in force" is this season's (locked once a pass is sold or its sale is over); "next"
  // is the one the area's controls edit, the plan the next season gets as things stand (the same one while not locked).
  /** The area's day ticket (its own, or the Options default). 0 = tickets off. */
  areaTicket: number;
  /** The ticket is the area's own (not the Options default). */
  ticketOwn: boolean;
  /** The automatic ticket starts here with the next season: this season's passes were sold before there was one. Until then areaTicket is the Options price. */
  ticketWaits: boolean;
  /** What a lesson costs at the area, in money. 0 = no lessons (tickets off, or the Options share is 0). */
  areaLesson: number;
  /** What a lesson costs there without an own price, in money: demand is judged against it (hubRules.lessonFactor). 0 = no lessons, -1 unknown. */
  lessonDefault: number;
  /** The lesson price is the area's own, else the Options default (it follows the ticket). */
  lessonOwn: boolean;
  /** The plan in force: early price, rise per step (0-50 %), the season months on sale and the months a rise starts (bits 0..11, 0 = the
   *  season's first month). */
  passEarly: number;
  passRisePct: number;
  passSaleMask: number;
  passRiseMask: number;
  /** The next plan, the same four fields. */
  passNextEarly: number;
  passNextRisePct: number;
  passNextSaleMask: number;
  passNextRiseMask: number;
  /** The next plan is the area's own (not the Options default plan). */
  planOwn: boolean;
  /** Its early price is the area's own too. false = the default price, also when only the rise or the months are the area's own. */
  planOwnEarly: boolean;
  /** This season's plan is locked: a pass is sold, or its sale is over. */
  planLocked: boolean;
  /** The plan in force is the default one: the area's passes are good at every area on the default plan this season with an early price up to 25 % above theirs. */
  planOnDefault: boolean;
  /** The pass price a resident pays now (0 = not on sale or tickets off). */
  passNow: number;
  /** The share of would-be buyers who buy at passNow, value left counted, whole percent. -1 while not on sale. */
  passDemandPct: number;
  /** The share of the winter still ahead, whole percent (100 before the winter). With the player's season months (seasonOwn): of that season,
   *  by its months with snow. */
  valueLeftPct: number;
  /** The season month now (0..11) and the season's first calendar month (1..12, 7 = July). */
  seasonMonth: number;
  seasonFirstMonth: number;
  /** The climate winter in season positions (months from the season's start, fractional; winterEnd at most 12). */
  winterStart: number;
  winterEnd: number;
  /** The Welcome Sign alone, as its own info panel shows it (the Welcome Sign fold). */
  signPanel: SignPanel;
  /** The receipt's sum before the square root, C#'s Result.S = (runs + lifts [+ school]) x variety x vertical. terrain =
   *  K x sqrt(terrainSum). 0 = nothing counts yet, -1 = no result. */
  terrainSum: number;
  /** The parts of `attraction` (C# HubRules.AttractionParts): whole points that add up to it. -1 each = no result. */
  partLodge: number;
  partTrails: number;
  partLifts: number;
  partSchool: number;
  partParks: number;
  /** The Mountain hazards switch is on and the system runs. false = no danger row, no coverage row. */
  hazardsOn: boolean;
  /** The area's avalanche danger word, 0..4 (Low .. Extreme). -1 unknown (switch off, no trail with a start zone, before the first pass). */
  dangerLevel: number;
  /** What makes that danger (DANGER_CAUSE), on the trail with the highest one. None at Low and while the level is unknown. */
  dangerCause: number;
  /** The share of the area's trail start zones a patrol hut or HQ covers, 0..100. -1 unknown. */
  patrolCoveragePct: number;
  /** Of runsOpen, the trails closed now: the player's Close, a hazard, or no lights after sunset while the area's lift hours go on (outOfHours
   *  false). The Trails tile shows runsOpen - runsClosed. -1 unknown. */
  runsClosed: number;
  /** Of liftsComplete, the lifts that take no riders now (no open run, the player's Close, a blocked top, a storm
   *  hold, debris, a ruin). The Lifts tile shows liftsComplete - liftsClosed. -1 unknown. */
  liftsClosed: number;
  /** The cat tracks in runsOpen, runsPartly and runsClosed. 0 while those are unknown. */
  catTracksOpen: number;
  catTracksPartly: number;
  catTracksClosed: number;
  /** The terrain park term of the score (8 / 12 / 16 for the best park by size, 4 for each other, at most 24) and
   *  the parks that count. 0 / 0 before a result or without a park. */
  parkValue: number;
  parksCounted: number;
  /** The bonus of a T-bar that serves a counted park (4, once per area), not in parkValue. 0 without one. */
  parkLiftValue: number;
  /** The street whose avalanche debris cuts the area off (SKI_DAY_STATE.CutOff), as its label shows it. "" when
   *  the area is not cut off or the street is gone. */
  cutOffRoad: string;
  /** Of liftsCounted, the lifts held for the season while every trail is closed (C# Result.LiftsHeld): they add nothing
   *  to the score. The receipt's "Not counted" line names them. -1 unknown. */
  liftsHeld: number;
  /** The lodge base's season (C# SkiResortScore.LodgeSeason, LODGE_SEASON): the receipt's label names it; spring,
   *  autumn, a quiet summer and a closed winter draw the off-season share of the winter base. -1 unknown. */
  lodgeSeason: number;
  /** The area is outside its lift hours now (C# LiftHoursRules.OutOfHours at the area's close: 22:00 while a night run counts, else sunset;
   *  the lifts' own rule). The trail rows read "Closed for the night" by it, whatever the lifts do. false without a score result. */
  outOfHours: boolean;
  /** The trails without lights are closed for the dark now (C# DaylightRules.PhaseOf). */
  dark: boolean;
  /** The minutes after midnight those trails open and close today. -1 = no daylight today: they stay closed. */
  unlitOpenMin: number;
  unlitCloseMin: number;
  /** The area's open season runs (C# SkiSeasonSystem.IsOpen): with no open trail the resort waits for snow, never "summer". */
  openSeason: boolean;
  /** The season's dates in force: the month (0..11) it opens in and the last month it is open. -1 = the climate has no ski season. */
  seasonOpen: number;
  seasonClose: number;
  /** The dates are the player's own. false: the climate at the height of the area's trails sets them. */
  seasonOwn: boolean;
  /** The map's own dates, also while the player's are in force. -1 = the climate has no ski season. */
  seasonMapOpen: number;
  seasonMapClose: number;
  /** The player's months are over by the coming morning (C# SkiSeasonSystem.IsOverByMorning): from noon of the last day on no trail opens
   *  again, whatever snow lies. Always false with the map's months. */
  seasonOver: boolean;
  /** What a day at the area is worth to a guest in percent, 100..300 (C# SkiWorthRules.DayWorth: its attraction when fully open, 100 at
   *  least). The price curves stretch by it (hubRules.priceFactor and the others take it as a factor). -1 unknown. */
  dayWorthPct: number;
  /** The most season passes the area can have in force this season: its room for guests on one full day x the pass demand at the early
   *  price. The sale stops there. It moves only when the area changes, not with the price steps. -1 unknown (before its first hourly sale run of the season). */
  passLimit: number;
  /** The households that hold one of this season's passes from this area. -1 unknown. */
  passesInForce: number;
  /** What sets the limit (C# SkiDayLimit): 1 the trails, 2 the lodges, 4 the lifts. 0 unknown, or the price alone (a limit of 0). */
  passLimitBy: number;
  /** The lift ticket a destination pass is judged against (C# SkiWorthRules.PassTicket): the area's ticket, at most the one that earns the
   *  most from ski days there. -1 unknown. */
  passTicket: number;
  /** The same for a season pass: passTicket x the worth of the area's season (passSeasonPct). -1 unknown. */
  seasonPassTicket: number;
  /** What a season pass is worth against one for the map's own season, whole percent, 50 to 125 (C# SkiPassSeasonRules.Worth). 100 while the
   *  area has the map's months, -1 unknown. */
  passSeasonPct: number;
  /** Capacity at once without the parking term: the room for all guests, also those who walk or take transit. skiDaysCap is lower while
   *  parking binds. -1 unknown. */
  skiDaysRoom: number;
  /** The guests who decided lately by their own budget, parts of 1,000 (C# SkiBudgetRules.Shares): 8 steps of residents (0.7 to 1.4), then 8
   *  of tourists. The demand words and track colors are the average over them (hubRules.guestPriceFactor, guestPassDemand). Empty = not known: the plain curves. */
  budgets: number[];
}

/** One factor row of the Welcome Sign's own efficiency, as the game's Efficiency section lists it. `factor` is the
 *  EfficiencyFactor name (the SelectedInfoPanel.EFFICIENCY_FACTORS key), `pct` the change, `result` the running result (whole
 *  percent; -100 / -100 for a factor that stops the building). */
export interface SignFactorRow {
  factor: string;
  pct: number;
  result: number;
}

/** The Welcome Sign building alone, not the area. The numbers match the sign's own info panel. */
export interface SignPanel {
  /** round(100 x the game's efficiency of the sign). -1 = not known. */
  efficiencyPct: number;
  /** The sign's jobs and the filled jobs (0 / 0 while it hosts no jobs). */
  jobs: number;
  filled: number;
  /** jobs and filled split by education level, 5 entries (uneducated .. highly educated). */
  eduJobs: number[];
  eduFilled: number[];
  /** The sign's own upkeep and wages per month at the service budget. -1 = not known. */
  upkeepMonth: number;
  wagesMonth: number;
  /** The efficiency factor rows, sorted like the game (empty = none). */
  factors: SignFactorRow[];
}

/** One run of ours: identity, rating, service, value parts. */
export interface RunRow {
  entity: Entity;
  /** Custom name, or "Groomed run N" etc. (C#, numbered per area). Empty -> the type name. */
  name: string;
  kind: RunKind;
  bound: boolean;
  /** m, horizontal. */
  lengthM: number;
  /** m, true drop when rated. Max - min node height when approx. */
  dropM: number;
  /** m^2, plan area. */
  areaM2: number;
  /** The sign the run is bound to. Entity.Null = not linked. */
  sign: Entity;
  ordinal: number;
  customName: boolean;
  /** The trail's saved number, shown before its name ("12 Falcon Plunge"). 0 = none: a cat track, a bowl, a 1.0.x run area,
   *  no number yet, or Options "Trail numbers" is off. */
  number: number;
  /** BAND. */
  band: number;
  /** Hardest unavoidable pitch, %. -1 not rated. */
  gradePct: number;
  /** Steepest patch, %. -1 not rated. */
  steepestPct: number;
  /** The band is easier than the ground of the steepest pitch: that pitch is too short, or under the trail limits (C# RatingBandRules).
   *  Never on a band kept from an old run. */
  easier: boolean;
  /** true = lengthM / dropM are node estimates. */
  approx: boolean;
  /** Counted by its area's score (bound to a live sign). */
  member: boolean;
  /** A complete, powered lift reaches its top (the served rule, e1-spec I-04). */
  served: boolean;
  /** The serving lift's row entity (LiftRow.entity), else Entity.Null. */
  servedBy: Entity;
  valueFull: number;
  bandValue: number;
  sizeFactor: number;
  typeFactor: number;
  servedFactor: number;
  /** Meters between this run's snow guns and hydrants. 0 = off (no guns, no made snow, no bill). -1 = it carries none (a natural run:
   *  snow guns need Groomed). The Snowmaking feature. */
  gunSpacingM: number;
  /** Meters between this run's floodlight masts. 0 = off, -1 = it carries none (a natural run). The Lights feature. */
  lightSpacingM: number;
  /** The one-time steps already paid for this run (RUN_PAID bits). Turning a paid feature on again is free. */
  paidSteps: number;
  /** TRAIL_KIND: the 1.1 trail kind, 0 = a 1.0.x run area. A trail's gunSpacingM / lightSpacingM are the spacing its props
   *  use now (the density option), 0 = off, -1 = it carries none; the row sets them on / off (setTrailGuns, setTrailLights). */
  trailKind: number;
  /** The trail's generated signs are off (C# SkiTrail FlagSignsOff; setTrailSigns). False for a run area. */
  signsOff: boolean;
  /** The player closed the trail (C# SkiTrail FlagClosed; setTrailClosed). Skiers do not enter it. False
   *  for a run area. */
  closed: boolean;
  /** A terrain park (C# FlagPark); parkSize = its largest feature built (0 none, 1 S, 2 M, 3 L, all year);
   *  parkFeatures = built; parkStanding = standing now (the trail has the snow for it); parkUpkeep = the month's upkeep of what stands;
   *  parkWait = why a built feature waits (0 none, 1 snow guns off, 2 snow), parkWaitNowCm = the snow under it (-1 = not read yet),
   *  parkWaitNeedCm = the depth it waits for (the trail's open depth). */
  park: boolean;
  parkSize: number;
  parkFeatures: number;
  parkStanding: number;
  parkUpkeep: number;
  parkWait: number;
  parkWaitNowCm: number;
  parkWaitNeedCm: number;
  /** The trails its loose top / bottom stops short of (C# TrailSystem.LooseEndsOf: the corridors touch, skiers do not get across): the
   *  row's Join loose end (joinLooseEnd). Null when none. */
  joinTop: Entity;
  joinBottom: Entity;
  /** What making it a graded road costs now, plain and dig only (setTrailGround). -1 = it is one, or a bowl or a run area. */
  roadCost: number;
  digCost: number;
  /** What the trail's delete gives back (earthworks stay spent). */
  refund: number;
  /** The trail tool's last undo step changed this trail (undoTrail takes it back). */
  undo: boolean;
  /** m, the height skiers climb on foot on a trail or cat track (C# TrackClimbRules). 0 = none. */
  climbM: number;
}

/** Per-run values that move (same order and count as `runs`, joined by `entity`). */
export interface RunLive {
  entity: Entity;
  /** OPEN_STATE. */
  openState: number;
  openFactor: number;
  snowPct: number;
  snowEstimated: boolean;
  valueNow: number;
  costMonth: number;
  /** Coverage-weighted mean snow depth, cm. -1 not measured. */
  snowDepthCm: number;
  /** RUN_GUN_WHY, the snow guns of a snowmaking or night run or a cat track now (a track: its made-snow model). */
  gunWhy: number;
  /** The part of its guns that has water while they make snow, percent. 0 = they make none. */
  gunPct: number;
  /** Its place among the trails that wait for a pump (1 = the next one). 0 = it does not wait. */
  gunPlace: number;
  /** RUN_GROOM_WHY. */
  groomWhy: number;
  /** The part of the trail the groomers get to, percent. 100 = all of it. */
  groomPct: number;
  /** RUN_SNOW_GAP: where the snow is too thin for the run to open (the top-to-bottom rule). 0 none. */
  snowGap: number;  // RUN_SNOW_GAP
  /** RUN_END: where the run's end leads for the skiers (a lift, directly, by a run-out or through other runs; or nowhere). 0 unknown. */
  runEnd: number;  // RUN_END
  /** A trail's stretches too thin to ski (snow under 10 cm while some of it has snow): meters and how many stretches. 0 none. */
  thinM: number;
  thinCount: number;
  /** A trail's icy meters. 0 none. */
  icyM: number;
  /** RUN_HAZARD. 0 none (always 0 for a run area and with the switch off). */
  hazard: number;
  /** The clock minute 0..1439 the hazard closure ends. -1 none, unknown, or a control that ends when the trail is closed for the
   *  night (the row then names the night alone). -2 a control up to the trail's close or past it: it opens no more that day. */
  hazardUntilMin: number;
  /** The trail's own danger word 0..4. -1 unknown (a cat track, a trail with no start zone). */
  hazardLevel: number;
}

/** One lift (LiftCensus row). */
export interface LiftRow {
  /** Row id: the base station, else the top station, else the lowest-index line edge. */
  entity: Entity;
  /** The top station. Entity.Null when none. */
  top: Entity;
  /** The area: nearest sign within 5 km of the base station. Entity.Null = not linked. */
  sign: Entity;
  name: string;
  customName: boolean;
  /** LIFT_STATE. */
  state: number;
  sections: number;
  towers: number;
  chairs: number;
  chairsRiding: number;
  gaps: number;
  towersRemoved: number;
  /** m, sum of the line's sections. */
  lengthM: number;
  /** m, top station - base station. */
  riseM: number;
  horizontalM: number;
  alignKnown: boolean;
  alignOffsetM: number;
  alignYawDeg: number;
  /** Riders per hour at 1x game speed. -1 unknown. */
  capacityPerHour: number;
  hasBase: boolean;
  hasTop: boolean;
  /** Raw LiftPower != NoPower (the status mark). Read only for a complete lift: true for a lone station, whose status says what is missing. `counted`: it adds its value (LiftServedRule.IsPowered, not closed for a whole lift day). */
  powered: boolean;
  counted: boolean;
  /** LIFT_STATUS. */
  status: number;
  rideTimeS: number;
  runsServed: number;
  costMonth: number;
  billedReduced: boolean;
  // Appended in this order, as in C# LiftStats.
  /** The row's lift type: SkiCatalog.Lifts[row.Type].Id (LIFT_TYPE_IDS). "" = unknown. */
  type: string;
  /** Seats per carrier of that type (the capacity tooltip's {SEATS}). 0 unknown. */
  seats: number;
  /** Cable speed of that type, m/s (the capacity and ride tooltips' {SPEED}). 0 unknown. */
  speedMps: number;
  /** The last minute of the day a day rider may board (minutes after midnight; its ride ends by the closing plus the grace). -1 = none
   *  shown. */
  lastRideMin: number;
  /** Upkeep a month while the lift runs, and while the player has it closed, whatever it is billed now. -1 = not complete. */
  costRunning: number;
  costClosed: number;
  /** It is billed as closed by the player now (LiftBilling.ClosedByPlayer): costMonth is costClosed. False while riders are still on it. */
  billedClosed: boolean;
  /** The row entity of the lift that ends at this lift's base station, front to front: the two are one gondola with a mid station.
   *  Entity.Null = none. */
  below: Entity;
  /** A gondola with a mid station and a lodge at its base: it runs for sightseers while its area is closed for the season, like a tram. */
  sights: boolean;
  /** The lower lift of a mid station: 1 = the player has both lifts open in summer, 0 = closed. -1 = any other lift. */
  summer: number;
  /** The top of a trail is in the lift's reach, whatever the season and the power (runsServed reads 0 in summer). */
  reaches: boolean;
}

/** The riders of the shown area's lifts (SkiResortHubUISystem.Riders.cs). The Lifts view only (no Demand). */
export interface LiftRidersState {
  /** The custody core runs (SkiRiderSystem). false: the view draws no rider row. */
  ready: boolean;
  /** The area of `lifts` (the shown area when C# took the snapshot). */
  sign: Entity;
  /** One row per lift of the area with a base station (LiftRow.entity = that base station). */
  lifts: LiftRiderCount[];
  /** The lift whose riders `riders` lists (ridersOpen). Entity.Null = none. */
  open: Entity;
  /** The open lift's riders, at most RIDER_LIST_MAX: on a chair first, then held, then in line. */
  riders: RiderRow[];
  /** The open lift's riders beyond `riders`. */
  more: number;
}

/** TrailConvertSystem.Phase of the old-run conversion. */
export const CONVERT_PHASE = { None: 0, Preparing: 1, Offer: 2, Saving: 3, Review: 4 } as const;

/** ConvertRow.what (TrailConvertSystem.Row*). */
export const CONVERT_ROW = { Lost: 1, Bowl: 2, BowlFeatures: 3, Band: 4 } as const;

/** One old run that needs the player's eye (at most 4; ConvertState.more counts the rest). */
export interface ConvertRow {
  name: string;
  /** CONVERT_ROW. */
  what: number;
  /** A lost run: what Keep trails pays back. */
  refund: number;
  /** The kept band (BAND index; 0 none) and the band the new shape reads (Band rows). */
  band: number;
  shapeBand: number;
}

/** The old-run conversion (SkiResortHubUISystem.Convert.cs). The panel shows the card in place of its body while
 *  `open`, else one notice line while phase is not None. Every number is C#'s. */
export interface ConvertState {
  phase: number;
  open: boolean;
  /** Old runs waiting (Offer) or converted and out of service (Review). */
  runs: number;
  /** Preparing: runs planned so far of total. */
  done: number;
  total: number;
  corridors: number;
  networks: number;
  bowls: number;
  lost: number;
  trails: number;
  /** Paid back to the lost runs at Keep trails. */
  refund: number;
  bandsKept: number;
  /** Bowls from gun or night runs: their snow guns and lights do not carry. */
  featuresDropped: number;
  backupFailed: boolean;
  /** The backup save written before Convert (empty before it). */
  backupName: string;
  /** The last choice was Undo conversion: the old runs are out of service until they are converted. */
  undone: boolean;
  /** Trails a load by an older version took away (a notice line with Dismiss; 0 = none). Shows also while phase is None. */
  trailsLost: number;
  /** The bulldozer was refused on an old run in the last seconds (C# debounces it): a short notice. */
  refused: boolean;
  rows: readonly ConvertRow[];
  more: number;
}

/** One lift's riders now. */
export interface LiftRiderCount {
  /** The base station (LiftRow.entity). */
  entity: Entity;
  /** Riders on its chairs or cabins. */
  chair: number;
  /** Riders standing in its line, `held` included (skiers on the way are `way`). */
  line: number;
  /** Of `line`: riders whose chair was removed. They board first and leave after 1 game hour without a chair. */
  held: number;
  /** Day skiers on the way to this lift, hidden in the world: walking to its line, or back down from a top no ski run leaves. */
  way: number;
  /** Skiers who left this lift at the top and ski down a run now (on ski carriers, visible; C# SkiRiderSystem DayCounts). */
  skiing: number;
  /** LIFT_WAIT. */
  wait: number;
  /** The player's Close lift choice (saved: SkiLiftService on the base station). */
  closed: boolean;
  /** LIFT_SERVICE. */
  service: number;
  /** Lift rows that load at this base station (2: one Close lift choice closes both). */
  shared: number;
  /** LIFT_TOP_END: where the skiers go at its top (a run, another lift's line, or nowhere). 0 unknown. */
  topEnd: number;
  /** LIFT_FEED: why the lift gets riders or not. 0 unknown, or closed by the player. */
  feed: number;
  /** LIFT_CLOSED_WHY: why a Closing / Closed lift takes no riders. 0 none. */
  closedWhy: number;
  /** closedWhy Opening: the clock minute (0..1439) avalanche control lets it open. -1 none, unknown, or not before its trails close. */
  opensMin: number;
}

/** One rider of the open lift. */
export interface RiderRow {
  /** The creature: selectRider selects it (the citizen panel opens). */
  entity: Entity;
  /** The citizen's name, the vanilla Name shape (LocalizedEntityName renders it). */
  name: Name;
  /** RIDER_STATE. */
  state: number;
  /** The rider's ski level (C# SkiCarrierRules tier: 0 green, 1 blue, 2 black, 3 double black); -1 not a
   *  resident (a tourist or an unknown citizen keeps no level). */
  level: number;
  /** RIDER_FLAG bits. */
  flags: number;
}

/** RiderRow.flags bits (C# SkiCarrierSystem.LevelOf). Board = a snowboarder, Local = grew up here. */
export const RIDER_FLAG = { Board: 1, Local: 2 } as const;

/** SkiDayEvent.kind. C# SkiResortDayRules SkiDayEventKind. SeasonOpen and Record are reserved (not raised yet). */
export const SKI_DAY_EVENT = { None: 0, NoPower: 1, PowerBack: 2, TrailThin: 3, TrailBack: 4, Powder: 5, SeasonOpen: 6, Record: 7, NewLift: 8, LocalUp: 9, PowderRush: 10, AvalancheControl: 11, HazardClosed: 12, Avalanche: 13, LiftDebris: 14, BuildingsLost: 15, StormStop: 16, StormOver: 17, RoadDebris: 18, RoadClear: 19, PatrolSweep: 20, DangerChange: 21, RidersReleased: 22, PatrolSweepStart: 23, MapSlide: 24, AvalancheBlast: 25, AvalancheCannon: 26 } as const;

/** One notable event of today (newest first, at most 12; SkiDayArea.moreEvents counts the dropped). */
export interface SkiDayEvent {
  /** SKI_DAY_EVENT. */
  kind: number;
  /** Minutes after midnight, game time. */
  minute: number;
  /** The event's number N (skiers in line, trails open late, buildings lost). 0 for the older kinds. */
  count: number;
  /** The event's second number M (PatrolSweep: the open trails at the call; MapSlide: the buildings damaged). 0 for the other kinds. */
  total: number;
  /** The event's third number (PatrolSweep: the patrol staff called in from home for tonight's sweep). 0 for the other kinds. */
  extra: number;
  /** The lift, trail, citizen, street or district (RoadDebris / RoadClear / MapSlide: null when it is gone); null for an area-wide event (Powder). */
  subject: Entity;
  /** The vanilla name of the subject (the area's sign when the subject is null or gone). The UI may prefer its own row names. */
  name: Name;
}

/** The day before on this area. known false = the ledger did not see that day (the first day after a load or a day skipped). */
export interface SkiDayTotals {
  known: boolean;
  /** The day started before the load: the counts are since load. */
  sinceLoad: boolean;
  skiers: number;
  rides: number;
  verticalM: number;
  lessons: number;
  levelsGained: number;
  /** Lunches started in the area's lodges that day. */
  lunches: number;
}

/** Today on one area (C# SkiResortDaySystem, memory only, never saved; the day rolls at 05:00). Counts start
 *  at the load when the load fell mid-day (sinceLoad). -1 = not known yet (groomed, groomable, newSnowCm, lineN, lineMinute,
 *  lastBoardMinute). */
export interface SkiDayArea {
  sign: Entity;
  sinceLoad: boolean;
  /** Distinct skiers today (each counted once a day). */
  skiers: number;
  /** The per-area skier set hit its cap: skiers is a floor. */
  skiersCapped: boolean;
  /** Skiers by level (4 slots: green, blue, black, double black). */
  levels: number[];
  /** Skiers by level whose level had no trail at the top they came up to (4 slots). */
  noLevel: number[];
  /** The level that most often found no trail of its own at the top (0-3; needs MissingMin skiers and MissingShare of the level), -1 none. */
  missingLevel: number;
  boarders: number;
  residents: number;
  tourists: number;
  /** Lift rides (boardings from the line). */
  rides: number;
  /** Vertical skied today, meters. */
  verticalM: number;
  lessons: number;
  levelsGained: number;
  /** Lunches started in the area's lodges today (a party member counts one each). 0 = none or the lunch break is off. */
  lunches: number;
  /** The lodge with the most lunches today; null none. Its name comes from the lodgeSeats row of the same entity. */
  busiestLodge: Entity;
  busiestLodgeLunches: number;
  /** The most skiers eating at that lodge at once, and the minute of the day (0..1439) that was first reached. 0 / -1 = none. */
  busiestLodgePeak: number;
  busiestLodgeMin: number;
  /** The lift with the most rides today; null none. */
  busiestLift: Entity;
  busiestRides: number;
  /** The lift with the longest line today (the people in its line just before a boarding); null none. */
  lineLift: Entity;
  /** That line, in people (-1 none). */
  lineN: number;
  /** The minute of the day (0..1439) it stood, -1 none. */
  lineMinute: number;
  /** The last boarding today, minutes after midnight. */
  lastBoardMinute: number;
  /** Trails groomed last night (the hourly check) of the groomable ones. */
  groomed: number;
  groomable: number;
  openTrails: number;
  /** New snow at the summit in the last 24 h, cm. */
  newSnowCm: number;
  yesterday: SkiDayTotals;
  events: SkiDayEvent[];
  moreEvents: number;
}

/** The day ledger of every area. Pushed about once a second when it changed. */
export interface SkiDayState {
  ready: boolean;
  areas: SkiDayArea[];
}

/** The city's resident skiers (a scan job while observed: at first observe, at a season change and once an
 *  in-game hour). Tourists and commuters are not counted. -1 = not known (known false, or seasonKnown false for the season fields). */
export interface ResidentSkiersState {
  known: boolean;
  seasonKnown: boolean;
  /** Residents with a ski ability. */
  rows: number;
  onSkis: number;
  skiedThisSeason: number;
  lessonThisSeason: number;
  /** Moved up at least one level through days on the snow or lessons. */
  movedUp: number;
  grewUp: number;
  /** Black and above. */
  advancedPlus: number;
  /** Grew up here and black and above. */
  localAdvanced: number;
}

/** One problem of one area (band rows ranked by C#, then Factor rows). */
export interface ProblemRow {
  sign: Entity;
  /** PROBLEM. */
  code: number;
  severity: number;
  subject: Entity;
  subjectTop: Entity;
  name: string;
  count: number;
  pct: number;
  /** An EfficiencyFactor enum name (the UI reads the game's own text for it). */
  factor: string;
  more: number;
  detail: number;
  ifFixed: number;
  /** A BuildItemId (the footer dot) or "". */
  buildItem: string;
}

/** One active road lodge and its car spaces (the Guests view). Rows come per sign in `resorts` order, a sign's lodges by
 *  entity. Only lodges with a road edge that take arrivals: the Hut, the Summit and an off-road lodge have no row. */
export interface LodgeParkingRow {
  sign: Entity;
  lodge: Entity;
  /** The lodge's BuildItemId (its LODGE_BUILDING name: own lodges only). */
  item: string;
  /** Street, lot and garage spaces within 600 m of this lodge (SkiLodgeParkingSystem). -1 = not counted yet. */
  carSpaces: number;
  /** The area's car spaces, each counted once (the census's lot and garage groups and street total: a lot near two lodges
   *  counts once, where the rows count it for each lodge). The same on every row of a sign. -1 = not counted yet. */
  areaSpaces: number;
  /** Its number among the area's lodges of its tier (LodgeNumberSystem, persisted). 0 = the only one, no number shown. */
  number: number;
  /** The name the player gave the lodge in the game. See NameSystem and LodgeNumberRule.DisplayName (one line, at most
   *  64 UTF-16 units, a cut name ends in "…"). "" = none, the tier word and number show. The UI shows it instead of them.
   *  It is a plain string argument. */
  name: string;
}

/** One active own lodge of an area and its seats (the Guests view's "Lodge seats" fold). Rows come per sign in
 *  `resorts` order, a sign's lodges by entity: road lodges and roadless ones (the Hut, the Summit, an off-road lodge). A merged building has
 *  no row. Every number is vanilla's own (the info panel's Park visitors row and the district panel's visitors per month), read inside
 *  C#'s lunch share job. -1 = not known (never a fake 0). */
export interface LodgeSeatRow {
  sign: Entity;
  lodge: Entity;
  /** The lodge's BuildItemId (its LODGE_BUILDING name). */
  item: string;
  /** As LodgeParkingRow.number: 0 = the only lodge of its tier in the area, no number shown. */
  number: number;
  /** As LodgeParkingRow.name: the name the player gave the lodge, "" = none (the tier word and number show). A plain string argument. */
  name: string;
  /** The lodge takes arrivals (a road lodge). The Hut, the Summit and an off-road lodge do not: no skier sits there, town visitors may. */
  road: boolean;
  /** Vanilla's capacity of the lodge (its lunch seats). -1 = none. */
  seats: number;
  /** The people inside now, as vanilla counts them after C# trimmed the lunch crowd. -1 = not read yet (a lodge just built, a load). */
  inside: number;
  /** The skiers at lunch among them. The rest are visitors from town. -1 = unknown. */
  skiers: number;
  /** The highest `inside` of the resort day (it rolls at 05:00, memory only). -1 = nobody yet. */
  fullest: number;
  /** The minute of the day it was first reached (0..1439). -1 = none. */
  fullestMin: number;
  /** The resort day began before the load: `fullest` counts since the load. */
  sinceLoad: boolean;
  /** Vanilla's visitors per month for this lodge (the park district panel's formula over ParkVisitorCounter). -1 = no counter. */
  perMonth: number;
  /** A lift station of the lodge's ski area is within reach, so skiers may lunch here (SkiLunchRules.Links). */
  lunchLink: boolean;
  /** Lunches started here today (memory only: since the load on the load's day). */
  lunches: number;
  /** The Options switch Lunch break is on. False = off in Options (the header tip says so). */
  lunchOn: boolean;
}

/** One building of an area, own or merged (the Buildings view and tile). Rows come per sign in
 *  snapshot order, Not linked (sign Entity.Null) last; inside an area: own lodges, merged lodges, school, patrol, depot, by entity (merged ones by
 *  name). Every field is written on every row (one shape). A lodge row's seats and car spaces are its LodgeSeatRow / LodgeParkingRow (same
 *  entity). Nothing saved. */
export interface BuildingRow {
  sign: Entity;
  building: Entity;
  /** BUILDING_KIND. */
  kind: number;
  /** An own building's BuildItemId ("lodgeMid", "school", "patrolHQ", "busDepot", ...). "" for a merged one. */
  item: string;
  /** Its number among the area's buildings of its item: a lodge's saved LodgeParkingRow.number; a school, patrol or depot numbered by entity
   *  (not saved). 0 = the only one, no number shown. */
  number: number;
  /** Own: the name the player gave it, "" = none (the building word and number show). Merged: the building's name. A plain string argument. */
  name: string;
  /** A Ski Bus Stop without a name of the player's: its street address. "" = none, and for every other kind. */
  street: string;
  /** BUILDING_STATE. */
  state: number;
  /** Merged: its tier (MERGE_TIER_ITEM index). Own: -1. */
  tier: number;
  /** Merged: MergeRules.State (MERGE_STATE words). Own: -1. */
  merge: number;
  /** Merged: its monthly fee while billed, else 0. A lodge: its upkeep. A grooming shed or pump house: its upkeep with its bought units. Other own ones: 0. */
  monthly: number;
  /** Own: its workplaces now, the carried ones included. -1 = no workplaces of its own (merged, or its jobs are at the area's carrier). */
  jobs: number;
  /** The people employed there, -1 = no workplaces or not known. */
  staff: number;
  /** Of `jobs`, the ones it carries for its ski area: the lifts', the patrol's and those of buildings without a road. */
  carried: number;
  /** A grooming shed's groomers or a pump house's pumps (1..OPS_UNITS_MAX). The trails an avalanche cannon fires for (-1 = not known). 0 for every other kind. */
  units: number;
  /** CANNON_IDLE: why an avalanche cannon fires for no trail. 0 for every other kind. */
  idle: number;
}

/** One ski area's grooming and snowmaking (C# OperationsRowRules.Area). Counts are of the working buildings, Off counts the switched-off ones. */
export interface OperationsArea {
  /** Entity.Null = the trails and buildings of no ski area. */
  sign: Entity;
  sheds: number;
  shedsOff: number;
  groomers: number;
  /** What the groomers finish in a night on trails near the shed, and what they do tonight (hectares). */
  groomCanHa: number;
  groomHa: number;
  /** Tonight's trails: groomed in full, and the others whose turn it is. */
  trails: number;
  missed: number;
  pumpHouses: number;
  pumpHousesOff: number;
  pumps: number;
  /** Hectares at once: what the pumps feed in this air, what the guns that want to run need, what gets water. */
  pumpCanHa: number;
  pumpWantHa: number;
  pumpHa: number;
  /** What one pump feeds in this air. 0 = the air at the pump house is not known. */
  pumpEachHa: number;
  /** The air at the pump house, °C. Only with pumpEachHa above 0. */
  airC: number;
  /** The trails with snow guns in the player's order. */
  order: readonly Entity[];
  /** The guests missed grooming costs now, in percent (C# GroomDemandRules). 0 = none, or nothing is judged (the free season, no open trail). */
  guestLossPct: number;
  /** The open trails it comes from, the dearest first. */
  costing: readonly Entity[];
  /** A pump house stands and open groomed trails have no snow guns: what guns on them cost (0 = paid before). Else -1. */
  gunsCost: number;
  /** The city has that money. */
  canBuyGuns: boolean;
  /** Those trails. */
  gunless: readonly Entity[];
  /** Trails without snow guns that the player has closed: not in the list or the price. */
  gunlessClosed: number;
  /** A trail of the area has snow guns (cat tracks do not count). */
  gunsSome: boolean;
  /** With an offer: hectares with snow guns after it (cat tracks count), and what the pumps feed at that air. */
  gunsHa: number;
  feedHa: number;
  feedC: number;
  /** With an offer: every pump house is switched off or without power. */
  feedOff: boolean;
}

/** One Ski Bus Stop (C# SkiBusCardRules.Row), joined to its `buildings` row by entity. A number below 0 is not known and has no line. A stop
 *  without a row: nothing is known, or it is switched off. */
export interface BusStopRow {
  stop: Entity;
  buses: number;
  maxBuses: number;
  /** Of one bus. */
  seats: number;
  buyPrice: number;
  sellPrice: number;
  /** The city has the money and the stop has room; a bus can go. */
  canBuy: boolean;
  canSell: boolean;
  /** Minutes since midnight, and BUS_DAY. WithGuests: no run is planned, nextMin is -1. */
  nextMin: number;
  nextDay: number;
  lastMin: number;
  /** People on its buses, of the seats of all of them. */
  onBoard: number;
  allSeats: number;
  /** Since midnight: taken to the hill; found no seat (above 0). */
  brought: number;
  left: number;
  /** Money a month: the building, all its buses, one bus. */
  stopMonthly: number;
  busesMonthly: number;
  oneBusMonthly: number;
  /** BUS_WHY_NOT. Traffic: the next bus still shows, tomorrow's. */
  why: number;
  /** Of its buses, those in a traffic jam, above 0. */
  stuck: number;
  /** The hours of the ride home when it is so long that few people come. Never next to a reason or a jam. */
  slowHome: number;
  /** AreaClosed: the month (0..11) the ski area opens in. */
  openMonth: number;
  /** The stop whose buses serve it. Null = its own. */
  home: Entity;
  /** With a home: the buses it owns and does not use, from 2 on. */
  kept: number;
  /** Other stops that ride along with its buses. */
  routeStops: number;
  /** The ride to the hill in the morning, minutes. */
  rideMin: number;
  /** Seats on the next bus that nobody has yet. */
  free: number;
  /** A Ski Bus Station in town: of brought, those who drove to it; and the free parking spaces near it. */
  cars: number;
  spaces: number;
  station: boolean;
  /** A Ski Bus Station beside a lodge at the hill. It owns no buses, and nextMin, nextDay, free and lastMin are about the buses home. */
  dropOff: boolean;
  /** Of a drop-off: the stops that send their buses there, above 0. */
  fromStops: number;
  /** The most trips to the hill that one bus makes a day. */
  dayTrips: number;
  /** The clock, minutes since midnight. */
  nowMin: number;
  /** With a home: the player's name of that stop or its street address, "" = neither. */
  homeName: string;
  /** The board: one row per bus of the stop, at most four, those with an hour first. One that shares another stop's buses has the run that comes by. */
  trips: readonly BusTrip[];
  /** Where its buses are now, one entry per place. */
  spots: readonly BusSpot[];
  /** Other stops with their own buses in the ski area. Empty also when others ride along with this one. */
  choices: readonly BusChoice[];
}

/** One bus on the board. state: BUS_TRIP. min and day (BUS_DAY) as nextMin, -1 = no hour. aboard: the people on one that is away. */
export interface BusTrip {
  state: number;
  min: number;
  day: number;
  free: number;
  aboard: number;
  /** In a traffic jam. */
  stuck: boolean;
}

/** The buses at one place (BUS_TRIP InTown, ToHill, AtHill, ToTown) and the people aboard. */
export interface BusSpot {
  at: number;
  buses: number;
  aboard: number;
  stuck: boolean;
}

/** Another stop whose buses could serve this one. addMin: what that adds to the ride from there. can: BUS_JOIN. */
export interface BusChoice {
  home: Entity;
  /** As homeName. */
  name: string;
  addMin: number;
  can: number;
}

/** The grooming sheds and pump houses (C# OperationsRowRules.State). */
export interface OperationsState {
  /** Grooming needs a shed and snowmaking a pump house now. False = the season a city from an older version gets without them. */
  needed: boolean;
  /** The notice of that season shows (the player closes it for good). */
  notice: boolean;
  /** The month (0..11) the next season begins in. */
  startMonth: number;
  /** The open season and the snow guns' season run now. */
  open: boolean;
  gunSeason: boolean;
  /** Prices of one more groomer or pump, its refund, its upkeep a month. */
  groomerBuy: number;
  groomerSell: number;
  groomerUpkeep: number;
  pumpBuy: number;
  pumpSell: number;
  pumpUpkeep: number;
  /** The city has the money. */
  canBuyGroomer: boolean;
  canBuyPump: boolean;
  areas: readonly OperationsArea[];
}

/** SkierCardState.placeKind (C# SkierPlace). */
export const SKIER_PLACE = { None: 0, Trail: 1, Lift: 2, Lodge: 3, Stop: 4 } as const;

/** The skier card beside the game's selected-info panel. Shown for a selected citizen on a ski day, from its way to the lodge to its way
 *  home. C# keeps the last content for up to 2 s while the person is between two of its tables. */
export interface SkierCardState {
  shown: boolean;
  /** 0..3 as RiderRow.level. -1 = not known. */
  level: number;
  /** RIDER_FLAG bits. */
  flags: number;
  /** C# SkierDoing, the index of hubText.ts SKIER_DOING_TEXT. */
  doing: number;
  /** SKIER_PLACE: what `place` is. */
  placeKind: number;
  /** The trail, the lift's base station or the lodge that goes with `doing`. */
  place: Entity;
  /** The lift's top station. */
  placeTop: Entity;
  /** "" = no place, or its name is not known. */
  placeName: string;
  /** Lift rides of the day. -1 = not known. */
  rides: number;
  /** The vertical of those rides, meters. */
  verticalM: number;
  /** The counts are the whole day. false = since the game was loaded. */
  whole: boolean;
  /** C# SkierTicket, the index of hubText.ts SKIER_TICKET_TEXT. 0 = not known. */
  ticket: number;
  /** It took a ski lesson today. */
  lesson: boolean;
  /** The trail it skied most today, at least twice and more than any other. */
  favorite: Entity;
  /** "" = no favorite. */
  favoriteName: string;
}

/** The legend of the avalanche areas beside the game's Disaster Control panel. Shown while that view is open with the option on. */
export interface AvalancheLegendState {
  shown: boolean;
  /** No result yet: the first scan of the map still runs. */
  computing: boolean;
  /** The colors the areas are drawn in ("#rrggbb", C# AvalancheZoneColors), by the largest avalanche that can arrive. */
  small: string;
  large: string;
  veryLarge: string;
}

/** City-wide settings and session facts. */
export interface CityStats {
  known: boolean;
  daysPerYear: number;
  scaleK: number;
  backcountryPct: number;
  /** The Options default ticket. Not in use while ticketAuto is on. */
  ticketPrice: number;
  /** An area without its own ticket follows its attraction (C# SkiMoneyRules.AutoTicket). ResortLive.areaTicket has the price. */
  ticketAuto: boolean;
  snowGating: boolean;
  snowmakingMarginC: number;
  snowVisualsOff: boolean;
  tourismOverhaul: boolean;
  realisticWorkplaces: boolean;
  /** Which known mod replaced the game's trip systems, read at each city load
   *  (C# SkiDaySystem.TripPlannerLabel = SkiTripSystems.Label). "" = the game's six trip systems all on.
   *  The other values are "Realistic PathFinding", "Realistic Trips", both joined ", ", or TRIP_PLANNER_UNKNOWN when a system
   *  is off and no known replacement is loaded. A label only: the UI decides nothing on it
   *  except the Guests view's note (hubRules.tripPlannerNote). */
  tripPlanner: string;
  /** The game's LeisureSystem or CitizenBehaviorSystem is switched off, so ski days do not arm
   *  this load (C# ArmVerdict.SystemOff, SkiDaySystem.TripPlannerBlocksSkiDays = SkiTripSystems.BlocksSkiDays). */
  tripPlannerBlocksSkiDays: boolean;
  /** The Options setting Season pass share, 0-100 (0 = passes off). */
  passShare: number;
  /** The Options setting Season pass price, money (20-3,000 step 20, SkiMoneyRules.PassPriceMin..Max). 0 = automatic (hubRules.defaultEarly). */
  passPrice: number;
  /** The calendar month of the game date, 0 = January .. 11 = December (C# SkiMoneyRules.MonthKey, the month the guest
   *  ledger counts). -1 = not known. The views name it through vanilla Common.MONTH:<n> (hubText.monthEntry). */
  month: number;
  /** The resort tourism bonus in the city's attractiveness modifier now, percent (0 = none), the Options cap
   *  "Resort tourism bonus" (0 = off) and the areas' sum before the cap, without the stars. */
  tourismBonusPct: number;
  tourismBonusSumPct: number;
  tourismBonusCapPct: number;
  /** The city's tourist count averaged over the last game day (-1 until 3 game hours are sampled after a load). */
  touristsDayMean: number;
  /** The ski season's first calendar month 1..12 (C# SkiClimateCalendar.SeasonFirstMonth), for the pass
   *  sale window (hubRules.saleWindow). 0 = not known. */
  seasonFirstMonth: number;
  /** Our resort buildings that stand inside a vanilla park district (C# LeisureDistrictCheckSystem.BuildingsInDistrict), 0 = none
   *  or no district in the city. The Money view shows a note above 0. */
  parkDistrictBuildings: number;
}

/**
 * HistoryArea.flags bits. 1..64 are the STORED bits of C# HistoryFlags (Systems/SkiResortHistory.cs). tools/test-hub-rules.js
 * compares them literally. Current = 128 is binding only (C# SkiResortHubUISystem.HistoryFlagCurrent): the month in progress, always the
 * last entry. Partial: counting started partway (a load not seeded, a calendar jump). Short: under 95 % of the month simulated.
 * CostsEstimated: reserved (never set in v1). SnapshotMissing: buildings / wages / attraction / snow unknown. Gap: no data for that month
 * (flows 0, unknowns -1). SkiDaysPartial: the ski-day count is since-load while the rest is whole. First: the area's first month (it may
 * have been placed partway through it).
 */
export const HISTORY_FLAG = {
  Partial: 1, Short: 2, CostsEstimated: 4, SnapshotMissing: 8, Gap: 16, SkiDaysPartial: 32, First: 64, Current: 128,
} as const;

/**
 * `history`: one row per live ski area, in `resorts` order. Not linked has none. Months run oldest -> newest. C# densifies it.
 * Index i is month firstMonthKey + i. Every array has the same length n >= 1. The last entry is the month in progress (flags & Current).
 * Money in whole credits, costs positive. Rates and point values (buildingsCost, wagesCost, attraction, snowPct, snowDepthCm) are snapshots at the
 * month's roll. For the month in progress, buildings / wages are the rate x the share simulated so far. -1 = unknown in skiDays,
 * buildingsCost, wagesCost, attraction, snowPct, snowDepthCm. The view sums areas for "whole city" and buckets long ranges into seasons
 * (src/hub/historyRules.ts). C#: SkiResortHubUISystem WriteHistory (EngineNotes/SkiResortHubUISystem.md, History binding).
 */
export interface HistoryArea {
  sign: Entity;
  /** Month key of entry 0: year x 12 + calendar month 0..11 (C# SkiMoneyRules.MonthKey). */
  firstMonthKey: number;
  /** The ski season's first calendar month 0..11 on this map: 5 months before the climate's winter (C# SkiMoneyRules.SeasonFirstMonthOf). */
  seasonFirstMonth0: number;
  /** HISTORY_FLAG bits per month. */
  flags: number[];
  tourists: number[];
  residents: number[];
  /** Ski-day guests who reached a lodge. -1 unknown. */
  skiDays: number[];
  ticketsPaid: number[];
  ticketIncome: number[];
  lodgeIncome: number[];
  passIncome: number[];
  lessonIncome: number[];
  liftCost: number[];
  runCost: number[];
  /** -1 unknown. */
  buildingsCost: number[];
  /** -1 unknown. */
  wagesCost: number[];
  /** -1 unknown. */
  attraction: number[];
  /** Run snow coverage 0-100 at the roll. -1 unknown. */
  snowPct: number[];
  /** Mean snow depth on the runs at the roll, whole cm. -1 unknown (gap months, months stored before snow was recorded). */
  snowDepthCm: number[];
}

/** SeasonFinding.kind (C# SeasonFindingKind). No finding uses DepotNoLine: the number stays taken. */
export const SEASON_FINDING = { EndEarlier: 1, OpenLater: 2, LiftNoTrail: 3, DepotNoLine: 4, LiftNoPower: 5 } as const;

/** What cost money without need in the last season that is over. Money in whole credits. */
export interface SeasonFinding {
  kind: number;
  /** The calendar months it is about, bit 0 = January. */
  monthMask: number;
  /** EndEarlier: the new last month, OpenLater: the new first month (0..11). -1 for the others. */
  month: number;
  /** Guests of those months. */
  guests: number;
  /** What those months or that lift cost. */
  cost: number;
  /** EndEarlier, OpenLater: what the change saves in a year, less the pass income it costs. 0 for the others: their change costs money too. */
  worth: number;
  /** LiftNoTrail, LiftNoPower: the lift's base station (LiftRow.entity), else Entity.Null. */
  lift: Entity;
}

/** One month's lift hours inside the season dates, in game minutes: all, and of them without an open trail, held by a storm, and with the lifts
 *  closed by the player or without power. */
export interface SeasonWatchMonth {
  key: number;
  dayMin: number;
  snowMin: number;
  stormMin: number;
  offMin: number;
  /** Riders who boarded a lift of the area. */
  rides: number;
}

/** `seasonReport`: one row per ski area with a month on record. Its months are the `history` rows, so both show one number. */
export interface SeasonReportArea {
  sign: Entity;
  /** The season to name first (the year of its first month): the last one until the next opens, then the one that runs. */
  season: number;
  /** The newest season whose dates are over: `findings` are about it. */
  over: number;
  /** The season whose card waits (C# SeasonReportRules.CardSeason). -1 = none. */
  card: number;
  /** Months of `season` on record, the one in progress too, and their result. */
  months: number;
  net: number;
  /** At most three: the largest worth first, then by cost. */
  findings: SeasonFinding[];
  /** The lifts without power in half of a month's lift hours or more (LiftNoPower), the longest first, at most three. No cost, no worth. */
  noPower: SeasonFinding[];
  /** The watched months, oldest first. Empty in a city that never ran with 1.2. */
  watch: SeasonWatchMonth[];
}

/** `toolFacts`: what the trail tool or the lift tool has drawn, for the small card. -1 = not known. */
export interface ToolFacts {
  lengthM: number;
  /** The trail's drop or the lift's rise. */
  heightM: number;
  /** The lift's line towers. -1 for a trail. */
  towers: number;
  /** What Create charges, for every drawn trail together (`pieces`). For a lift about what it costs, with the stations its open ends take. */
  cost: number;
  /** Skiers per hour of the drawn lift, -1 = none. */
  perHour: number;
  /** A C# TrailRules refusal key, "NO_SIGN" or a LiftLineInput plan key (ToolCard.tsx). "" = nothing is wrong. */
  why: string;
  /** A trail's rating (BAND) and steepest part (%), -1 = none. about: an estimate until the mouse rests or the stroke ends. */
  band: number;
  gradePct: number;
  about: boolean;
  /** + 1 per Create of drawn trails this load, whatever tool runs. */
  built: number;
  /** The side view (C# TrailSideRules), the top first: heights over the lowest point (0.1 m), and per part between two heights its grade
   *  (%) and rating. [] without a trail, for a cat track and for a lift. */
  ground: readonly number[];
  grades: readonly number[];
  bands: readonly number[];
  /** The drawn trails that wait for Create. The cost is for all of them, every other fact is about the one under the mouse or drawn last.
   *  0 while a stroke is being drawn and for a lift. */
  pieces: number;
}

/** One thing a resort star needs (C# StarNeedKind). */
export const STAR_NEED = {
  Lift: 1, Lodge: 2, Trail: 3, FirstGuest: 4, Attraction: 5, MonthGuests: 6, YearProfit: 8, MountainLodge: 10, School: 11, Patrol: 12, Extra: 13, Hotel: 14, GoodMonths: 15,
  Green: 16, Blue: 17, Black: 18, Lit: 19,
} as const;

export interface StarNeed {
  /** STAR_NEED. An unknown kind draws nothing. */
  kind: number;
  /** What the area has and what the star asks for. YearProfit: the result of the months on record, goal 0. */
  now: number;
  goal: number;
  /** YearProfit: the months it counts so far of the ones it needs. Else 0. */
  months: number;
  monthsNeeded: number;
  done: boolean;
}

/** One month with guests, for the tip of the good months. */
export interface StarMonth {
  /** 0 = January. */
  month: number;
  guests: number;
  /** The lifts' hours open, and the part of the daylight hours without room for one more guest, in percent. open -1 = nobody watched the month. */
  open: number;
  full: number;
  /** What set the room when the month was full last (SKI_DAY_LIMIT), 0 = not known. Never Parking: full lots stop only guests who drive. */
  fullBy: number;
  /** A good month for the next star. */
  good: boolean;
}

/** What a ski area can be known for (C# Specialty). */
export const SPECIALTY = { Families: 1, Experts: 2, Night: 3, BigMountain: 4, Parks: 5, Lunches: 6, SmallHill: 7, Apres: 8, ByBus: 9 } as const;

/** What a player can build for a star (C# StarPart). RoadFreeLodge: a lodge that can stand without a road. Lights: on one more trail. */
export const STAR_PART = { Lift: 1, Trail: 2, Lodge: 3, RoadFreeLodge: 4, School: 5, Patrol: 6, Park: 7, Lights: 8, BusStop: 9 } as const;

/** One more of `part` (STAR_PART) brings the open need `need` (STAR_NEED) of the next star nearer. */
export interface StarUse {
  part: number;
  need: number;
  /** What the area has and what the need asks for. Lights: the lit trails (STAR_NEED.Lit), for one alone is no night skiing yet. */
  now: number;
  goal: number;
  /** Lift and Trail: so many of the area's are too short to count. Else 0. */
  tooShort: number;
}

/** `resortStars`: one row per ski area with a score. */
export interface ResortStarsArea {
  sign: Entity;
  /** 0 to 5. They never fall. */
  stars: number;
  /** Old runs wait for their conversion: no star counts yet, `needs` and `months` are empty. */
  waits: boolean;
  /** What the next star needs. Empty at five stars. */
  needs: StarNeed[];
  /** The newest months with guests, at most four, oldest first. */
  months: StarMonth[];
  /** What the area is known for, at most two (SPECIALTY). */
  specialties: number[];
  /** What helps the next star now, one row per part. A part without a row helps no need. */
  uses: StarUse[];
}

/** One kind of season goal (C# SeasonGoalKind). */
export const SEASON_GOAL = {
  Guns: 1, Green: 2, Blue: 3, Black: 4, School: 5, Park: 6, Lit: 7, Lifts: 8, Guests: 9, MonthGuests: 10, Rides: 11, Profit: 12, NoLoss: 13, LiftHours: 14, Net: 15,
  Trails: 16, Lodges: 17, MountainLodge: 18, Patrol: 19, BusGuests: 20, Groomed: 21, Avalanches: 22,
} as const;

export interface SeasonGoalRow {
  /** SEASON_GOAL. An unknown kind draws nothing. */
  kind: number;
  /** What it asks for and what the area has, -1 = not known. Profit: the net so far. NoLoss: the full ski months at a loss so far. 0 in `last`. */
  goal: number;
  now: number;
  /** True as things stand. */
  holds: boolean;
  /** Reached for good. */
  reached: boolean;
  /** It counts at the end of the season year: until then `holds` can turn false again. */
  atEnd: boolean;
}

/** `seasonGoals`: one row per ski area with goals. */
export interface SeasonGoalsArea {
  sign: Entity;
  /** The season year of `goals`. `last` is the one before. */
  season: number;
  /** The calendar month (0 = January) from which the goals of a coming season count. The one to build counts at once. -1 = the season runs. */
  from: number;
  goals: SeasonGoalRow[];
  /** Empty in the first season with goals. */
  last: SeasonGoalRow[];
  /** All of `last` were reached, and the crowd of the first morning is still to come. */
  crowdDue: boolean;
}

/** The kinds of news (C# SkiNewsKind, saved: append only). */
export const NEWS = { SeasonResult: 1, Star: 2, Goals: 3, FirstRide: 4, Avalanche: 5, Danger: 6, NoPower: 7, BuildingsNeeded: 8, TrailsLost: 9, Record: 10 } as const;

/** `news`: what happened and is over, the newest first, at most 30. */
export interface NewsRow {
  /** NEWS. An unknown kind draws nothing. */
  kind: number;
  /** Written since the hub was closed last. */
  fresh: boolean;
  /** Month key (year * 12 + month). */
  month: number;
  /** The ski area, Entity.Null = the city. */
  sign: Entity;
  /** The lift's base station or the trail, Entity.Null = none or gone. */
  subject: Entity;
  /** Goals reached, skiers injured, days, hours without power, trails lost or the record. */
  count: number;
  /** Goals: of how many. Danger: the most trails closed on one day. Record: RecordRow.extra. */
  total: number;
  /** The season year (SeasonResult, Goals, Danger), the star, the month key from which the buildings are needed, or the season times 32 plus RECORD. */
  key: number;
}

/** The kinds of records (C# SkiRecordKind, saved: append only). */
export const RECORD = { BusiestDay: 1, Rides: 2, Line: 3, Vertical: 4, SeasonGuests: 5, SeasonNet: 6, SeasonMonths: 7, Depth: 8, NewSnow: 9, Avalanche: 10, AvalanchesDay: 11,
  BuildingsLost: 12, NoInjury: 13, TreesLost: 14, AvalancheCost: 15, BlastedAvalanche: 16, CloseCall: 17 } as const;

/** `records`: the best of each kind, per ski area and for the avalanches outside them. */
export interface RecordRow {
  /** The ski area, Entity.Null = outside the ski areas. */
  sign: Entity;
  /** RECORD. An unknown kind draws nothing. */
  kind: number;
  /** Month key of the record. A season's: its last month with guests. */
  month: number;
  /** Skiers, rides, people, m, cm, money, months, avalanches, buildings or trees. Avalanche, BlastedAvalanche, CloseCall: the size, 1 to 5. */
  value: number;
  /** The same three: the length in m. NoInjury: the month key from which nobody was injured until now. Else 0. */
  extra: number;
  /** The same three: the snow in m³, 0 = not known. Else 0. Of two avalanches the one with more snow is the record. */
  volume: number;
  /** The record as it stood before the season of `month`, 0 = none. */
  before: number;
  /** The lift, the trail or the place, "" = none or gone. */
  name: string;
  /** That lift's base station, that trail or place; Vertical: the citizen. Entity.Null = none or gone. */
  subject: Entity;
  /** Vertical: the citizen's name (LocalizedEntityName renders it). Else, and when the citizen is gone, a CustomName "". */
  skier: Name;
}

/** `hiddenHints`: one row per ski area with a hint the player hid. A hint that shows again is not in it. */
export interface HiddenHintsArea {
  sign: Entity;
  ids: string[];
  /** Per id the month key it comes back in, -1 = the next day. */
  until: number[];
  /** Per id the trails or buildings at the click, -1 = it counts nothing. With more of them the hint shows again (overviewRules.ts putAside). */
  counts: number[];
}

/** AvalancheMorning.choice and the avalancheMorning trigger's argument. C# MorningChoice. None = nobody chose: the trails open as Wait says.
 *  NoPatrol = no patrol covers the dangerous trails, so there is nothing to choose. */
export const AVALANCHE_MORNING = { None: 0, Blast: 1, Closed: 2, Wait: 3, NoPatrol: 4 } as const;

/** `avalancheMornings`: one row per ski area whose trails wait for the morning's avalanche control, from 05:00 until they are open. */
export interface AvalancheMorning {
  sign: Entity;
  /** AVALANCHE_MORNING. */
  choice: number;
  /** The trails open as usual, and a blast keeps some of them from closing for the rising danger later today. Only Blast and Wait. */
  quiet: boolean;
  /** The area's danger word 0..4, -1 unknown. */
  danger: number;
  /** New snow of the last 24 hours in whole cm, at the most dangerous trail. */
  newCm: number;
  /** The trails that wait (NoPatrol: the dangerous ones without a patrol; quiet: those that will close). */
  trails: number;
  /** The clock minute (0..1439) the first one opens. Closed: as it would open without that. -1 = at once, or none (NoPatrol). -2 = not today. */
  openMin: number;
  /** Some of them open much later than the first. */
  later: boolean;
  /** The clock minute the blasted ones open. -1 = no trail gains by a blast now. */
  blastMin: number;
  /** The trails that gain by a blast, what it costs, and whether the city has that. */
  blastTrails: number;
  cost: number;
  canPay: boolean;
  /** The trail with the highest danger. */
  trail: Entity;
}

/** SnowLoad.state and the snowLoad trigger's argument (Ordered or Kept). C# LoadHold. Bare = no patrol and no cannon clears the snow. Auto = closed, and blasted before
 *  the lifts open. Asks = closed, and the player decides. Kept = the player keeps it closed. Ordered = blasted when nobody is in the way.
 *  Closed = the player closed the trail, so no blast comes. */
export const SNOW_LOAD = { Bare: 0, Auto: 1, Asks: 2, Kept: 3, Ordered: 4, Closed: 5 } as const;

/** `snowLoads`: one row per trail whose snow load is high: its next slide or blast can be a large avalanche. */
export interface SnowLoad {
  trail: Entity;
  sign: Entity;
  name: string;
  /** SNOW_LOAD. */
  state: number;
  /** The size of the avalanche, 3 to 5. For Bare the largest that the slope can carry. */
  size: number;
  /** What it reaches: buildings that it destroys, roads and tracks that it buries, lifts that it closes, open trails that it buries (0 under size 4). */
  buildings: number;
  roads: number;
  lifts: number;
  trails: number;
  /** The names of the first of the buildings. */
  names: readonly string[];
  /** What the blast costs, by a cannon or by the patrol, and whether the city has that. */
  cost: number;
  cannon: boolean;
  canPay: boolean;
}

/** MountainState.state: being painted and none to show yet, shown, none for this area (nothing on the mountain, or the painting failed). */
export const MOUNTAIN_STATE = { wait: 0, shown: 1, none: 2 } as const;

/** One lift of the painted mountain. `pts`: x, y (1/10,000 of the picture) and 1 when seen, for each station and tower from the base up. */
export interface MountainLift {
  entity: Entity;
  top: Entity;
  pts: number[];
}

/** `mountain`: the Overview's painted mountain. C# paints it only while the UI observes this. `lodges`: x, y of each lodge that is seen. */
export interface MountainState {
  state: number;
  sign: Entity;
  url: string;
  lifts: MountainLift[];
  lodges: number[];
}

/** CityStats.tripPlanner when a trip system is off and no known replacement is loaded. Manual parity with
 *  C# SkiTripSystems.UnknownLabel (no gate rule compares string constants. Both sides test the literal "?":
 *  tools/test-hub-rules.js T11.8 and ResortBatch SkiDayTests section X). */
export const TRIP_PLANNER_UNKNOWN = "?";

export function clampGladeLevel(level: number): number {
  const n = Math.round(Number.isFinite(level) ? level : GLADE_LEVEL_DEFAULT);
  return Math.min(GLADE_LEVEL_MAX, Math.max(GLADE_LEVEL_MIN, n));
}

// ---- names --------------------------------------------------------------------------------------

/** Value binding names (C# -> UI). */
export const BINDING = {
  hubOpen: "hubOpen",
  contract: "contract",
  buildStamp: "buildStamp",
  showHubButton: "showHubButton",
  build: "build",
  glade: "glade",
  resorts: "resorts",
  resortLive: "resortLive",
  selectedResort: "selectedResort",
  runs: "runs",
  runLive: "runLive",
  lifts: "lifts",
  problems: "problems",
  city: "city",
  pisteMap: "pisteMap",
  follow: "follow",
  history: "history",
  liftLine: "liftLine",  // the lift-line generator
  quickRuns: "quickRuns",  // the Quick runs tool (experimental)
  slopeOverlay: "slopeOverlay",  // the slope overlay option is on
  lodgeParking: "lodgeParking",  // car spaces per road lodge
  lodgeSeats: "lodgeSeats",  // seats and people inside per lodge
  runReplaced: "runReplaced",  // a re-emitted run's old and new entity
  joinRefused: "joinRefused",  // why Connect left a cat track as it was
  worldPick: "worldPick",  // a world click on a trail (always observed: HubRoot)
  signTool: "signTool",  // the Signs dock (offered kinds, costs, the active kind)
  drawRun: "drawRun",  // the Run tile's option row
  keyHints: "keyHints",  // the player's keys for the build dock's status line
  buildingCard: "buildingCard",  // the card beside the game's panel, always observed
  hotels: "hotels",  // the hotels of every ski area
  buildings: "buildings",  // every building of every area, own and merged
  mergeOverlay: "mergeOverlay",  // the outlines of the tile "Use as lodge"
  gradeScheme: "gradeScheme",  // the run grading the player sees (GRADE_SCHEME), always observed
  displayUnits: "displayUnits",  // the resolved unit and slope choices (UNITS bits), always observed
  sync: "sync",  // Sync Resort (the Overview's button and card)
  snowCard: "snowCard",  // the snow report card, always observed
  skierCard: "skierCard",  // a selected citizen's ski day, always observed
  avalancheLegend: "avalancheLegend",  // the legend of the avalanche areas, always observed
  liftRiders: "liftRiders",  // the Lifts view's riders, Close lift and wait
  convert: "convert",  // the old-run conversion card
  trailMap: "trailMap",  // the trail map
  skiDay: "skiDay",  // the day ledger per area
  seasonReport: "seasonReport",  // the season report per area
  toolFacts: "toolFacts",  // the small card's numbers
  hubMotion: "hubMotion",  // the option "Animations in the hub"
  resortStars: "resortStars",  // the resort stars and what the next one needs
  seasonGoals: "seasonGoals",  // the season goals and what the last ones bring
  news: "news",  // what happened, saved with the city
  records: "records",  // the books of records
  hiddenHints: "hiddenHints",  // the hints the player hid on the Overview
  avalancheMornings: "avalancheMornings",  // the avalanche mornings, always observed (the launcher's mark)
  snowLoads: "snowLoads",  // the trails with a high snow load, always observed (the launcher's mark)
  mountain: "mountain",  // the Overview's painted mountain, its ropes and lodges
  mountainMoves: "mountainMoves",  // per lift of `mountain`: it moves now
  guide: "guide",  // the opening guide
  residentSkiers: "residentSkiers",  // the resident skier scan (runs while observed)
  operations: "operations",  // the grooming sheds and pump houses
  busStops: "busStops",  // the Ski Bus Stops with their buses
} as const;

/** Trigger names (UI -> C#). */
export const TRIGGER = {
  toggleHub: "toggleHub",
  setHubOpen: "setHubOpen",
  uiHello: "uiHello",
  uiError: "uiError",
  launch: "launch",
  focusRun: "focusRun",
  deleteCatTrack: "deleteCatTrack",  // the cat track row's trash button
  gladeToggle: "gladeToggle",
  gladeSetLevel: "gladeSetLevel",
  gladeSetTreeLine: "gladeSetTreeLine",
  dumpHub: "dumpHub",
  selectResort: "selectResort",
  rename: "rename",
  focusLift: "focusLift",
  focusBuilding: "focusBuilding",
  uiLayout: "uiLayout",
  setPisteMap: "setPisteMap",
  hoverRun: "hoverRun",
  liftMidStation: "liftMidStation",  // the angle of the next mid station (left, straight, right)
  liftLineToggle: "liftLineToggle",  // the lift-line generator
  quickRunsToggle: "quickRunsToggle",  // the Quick runs tool
  quickRunsSet: "quickRunsSet",
  quickLiftsAct: "quickLiftsAct",  // the plan sheet's buttons (action, key)
  setRunGunSpacing: "setRunGunSpacing",  // the Runs view's prop rows
  setRunLightSpacing: "setRunLightSpacing",
  setRunGroomed: "setRunGroomed",  // the Groomed feature (a re-emit)
  setDrawRun: "setDrawRun",  // the Run tile's option row (key, value)
  makeLodge: "makeLodge",  // the building card's button
  stopLodge: "stopLodge",
  armMergeOverlay: "armMergeOverlay",  // the tile "Use as lodge"
  syncCard: "syncCard",  // Sync Resort card open / closed (sign, open)
  syncInclude: "syncInclude",  // a row's check box (entity, on)
  syncKeep: "syncKeep",  // a row's Keep as is (entity)
  syncRun: "syncRun",  // the card's Sync button (sign)
  setTicketPrice: "setTicketPrice",  // the default ticket price (no hub caller: the Money view's slider fires setAreaTicket)
  setPassPrice: "setPassPrice",  // the Money view's season pass slider
  setSlopeOverlay: "setSlopeOverlay",  // the Runs tab's Slope colors chip
  setAreaTicket: "setAreaTicket",  // the area's ticket slider (sign, price)
  setAreaLesson: "setAreaLesson",  // the area's lesson price (sign, price)
  setAreaSeason: "setAreaSeason",  // the area's season months (sign, opening month | last month << 4)
  setAreaPassEarly: "setAreaPassEarly",  // the area's early pass price (sign, price)
  setAreaPassRise: "setAreaPassRise",  // the area's rise per step (sign, percent)
  setAreaPassMonths: "setAreaPassMonths",  // the area's month strip (sign, saleMask | riseMask << 12)
  setAreaUseDefault: "setAreaUseDefault",  // back to the Options default (sign, 1 ticket / 2 pass plan)
  ridersOpen: "ridersOpen",  // the lift whose riders liftRiders lists (lift; Null = none)
  selectRider: "selectRider",  // a rider name click (creature)
  selectSkier: "selectSkier",  // a citizen's name in the records (citizen)
  openTrail: "openTrail",  // a trail name of the skier card or the records: the hub on it (trail)
  openLift: "openLift",  // a lift name of the skier card: the hub on it (base station, top station)
  followSkier: "followSkier",  // Follow a skier (lift: the picked row's base station)
  setLiftClosed: "setLiftClosed",  // the Close lift check box (lift, closed)
  setLiftSummer: "setLiftSummer",  // the Open in summer check box (the lower lift of a mid station, open)
  convertCard: "convertCard",  // the conversion card open / closed (open)
  convertRun: "convertRun",  // Convert (after a failed backup: Convert without a backup)
  convertKeep: "convertKeep",  // Keep trails
  convertUndo: "convertUndo",  // Undo conversion
  setTrailGuns: "setTrailGuns",  // a trail row's Snow guns on / off (trail, on)
  setTrailLights: "setTrailLights",  // a trail row's Lights on / off (trail, on)
  deleteTrail: "deleteTrail",  // a trail row's trash (trail)
  editTrail: "editTrail",  // a trail row's Edit (trail): the trail tool in its mode
  trailMapOpen: "trailMapOpen",  // the trail map open / closed (open)
  setTrailSigns: "setTrailSigns",  // a trail row's Signs on / off (trail, on)
  setTrailPark: "setTrailPark",  // a trail row's Terrain park on / off (trail, on)
  editParkFeatures: "editParkFeatures",  // the trail tool's park mode on the trail (a toggle)
  parkAutoLine: "parkAutoLine",  // fill the park with Auto line
  parkClear: "parkClear",  // remove every feature (refunded)
  trailMapReliefFailed: "trailMapReliefFailed",  // the map's relief image failed (error, or no load in time)
  trailMapView: "trailMapView",  // the map's view (TRAIL_MAP_VIEW)
  trailMapPanoFailed: "trailMapPanoFailed",  // the panorama image failed (error, or no load in time)
  trailMapExport: "trailMapExport",  // save the map as a picture (TRAIL_MAP_EXPORT_SIZE, names on or off)
  trailMapArea: "trailMapArea",  // paint an area of the map (TrailMapArea.id, 0 = the whole mountain)
  trailMapAreaName: "trailMapAreaName",  // rename an area (id, name; "" = its automatic name)
  trailMapAreaPoster: "trailMapAreaPoster",  // an area's picture on the poster on / off (id, on)
  trailMapAreaTurn: "trailMapAreaTurn",  // turn an area's view one step (id, right)
  trailMapAreaLift: "trailMapAreaLift",  // put a lift and its trails into an area (lift, id)
  trailMapAreaReset: "trailMapAreaReset",  // undo every change of the areas
  trailMapStyle: "trailMapStyle",  // paint the ski area's map in another art style (TrailMapState.panoStyle)
  deleteLift: "deleteLift",  // a lift's Delete lift (lift, top): the whole line and its stations, paid back as by the bulldozer
  editLift: "editLift",  // a lift row's Edit (lift, top): the lift tool on that lift, the camera flies there
  setTrailClosed: "setTrailClosed",  // a trail row's Closed check (trail, closed)
  setTrailGround: "setTrailGround",  // a trail row's Ground option (trail, TRAIL_GROUND)
  undoTrail: "undoTrail",  // a trail row's Undo (trail): the last undo step, when it is this trail's
  joinLooseEnd: "joinLooseEnd",  // a trail row's Join loose end (trail): its loose ends bend onto the trails they stop short of
  placeSign: "placeSign",  // arm the object tool with a sign kind ("" = stop)
  operationsUnits: "operationsUnits",  // buy or sell a groomer or a pump (building, buy)
  busUnits: "busUnits",  // buy or sell a bus of a Ski Bus Stop (stop, buy)
  busRoute: "busRoute",  // whose buses serve a Ski Bus Stop (stop, home; Null = its own)
  snowOrderMove: "snowOrderMove",  // move a trail in the snowmaking order (trail, SNOW_ORDER_STEP)
  addAreaGuns: "addAreaGuns",  // snow guns on an area's open groomed trails without them (sign)
  hideHint: "hideHint",  // hide a hint of the Overview (sign, id, its count)
  showHint: "showHint",  // show a hidden hint again (sign, id)
  newsSeen: "newsSeen",  // the News page shows: its entries stop being new when the hub closes
  closeRecordNews: "closeRecordNews",  // remove a record's news line (sign, the row's key)
  avalancheMorning: "avalancheMorning",  // the player's choice of an avalanche morning (sign, AVALANCHE_MORNING)
  snowLoad: "snowLoad",  // the player's choice for a trail with a high snow load (trail, SNOW_LOAD)
  operationsNoticeClose: "operationsNoticeClose",  // the notice of the free season, closed for good
} as const;

/**
 * CORE = frozen. These names may only gain
 * OPTIONAL fields. Never rename, retype or remove them. This is the ONE machine-readable list:
 * tools/check-bundle.js reads it (string literals only) and checks it against tools/contract.lock.
 * On a contract mismatch the panel reads only these names (spec 4.5).
 */
export const CORE_NAMES: readonly string[] = [
  "hubOpen", "contract", "buildStamp", "showHubButton", "build", "glade",
  "toggleHub", "setHubOpen", "uiHello", "uiError", "launch", "focusRun",
  "gladeToggle", "gladeSetLevel", "gladeSetTreeLine", "dumpHub",
];

// ---- fallbacks (what the UI shows while a binding is not registered in C#) -----------------------

const EMPTY_BUILD: readonly BuildItem[] = [];
const EMPTY_RESORTS: readonly ResortRow[] = [];
const EMPTY_RESORT_LIVE: readonly ResortLive[] = [];
const EMPTY_RUNS: readonly RunRow[] = [];
const EMPTY_RUN_LIVE: readonly RunLive[] = [];
const EMPTY_LIFTS: readonly LiftRow[] = [];
const EMPTY_PROBLEMS: readonly ProblemRow[] = [];
const EMPTY_HISTORY: readonly HistoryArea[] = [];
const EMPTY_LODGE_PARKING: readonly LodgeParkingRow[] = [];
const EMPTY_LODGE_SEATS: readonly LodgeSeatRow[] = [];
const EMPTY_HOTELS: readonly HotelRow[] = [];
const EMPTY_BUILDINGS: readonly BuildingRow[] = [];
const EMPTY_QUICK_RUNS: QuickRunsState = {
  available: false, active: false, reason: "", phase: "", corners: 0, canPlanAround: false, areaM2: 0, maxAreaM2: 1000000, verticalM: 0, regionState: "Open",
  progress: 0, kinds: 3, choices: [], choiceEdited: false, runs: 0, enabled: 0, tracks: 0, count: [0, 0, 0, 0, 0], euGreen: 0, target: [0, 0, 0, 0, 0], fee: 0, skiers: 0,
  variety: false, status: "", warnings: [], unbound: 0, clusters: [], batchRuns: 0, notice: "", trees: false, treeLevel: GLADE_LEVEL_DEFAULT,
  treeLine: -1, groundMin: 0, groundMax: 0, group: 0, species: 0, speciesNames: [], speciesGroups: [], plant: 0, remove: 0, treesUndo: 0,
  buildDone: 0, buildTotal: 0, planting: false, treesDone: 0, treesTotal: 0, treesCost: 0, rejects: [0, 0, 0, 0, 0, 0, 0, 0],
  sitePercent: -1, siteTier: 0, pods: [], planLifts: [],
  plan: { liftsProposed: 0, liftsPinned: 0, runKm: 0, trackKm: 0, runKmPerKm2: 0, deadEnds: 0, mountainMix: [0, 0, 0, 0, 0], sitePods: 0, siteGreenHome: 0, siteBenchHa: 0 },
  sheet: { rows: [], running: false, index: 0, total: 0, stopping: false, toBuild: 0, unbuilt: 0, built: 0, cost: 0, notice: "" },
};

export const FALLBACK = {
  hubOpen: false,
  contract: CONTRACT_ABSENT,
  buildStamp: "",
  /** The setting's default is true. Without C#, the button opens the "not connected" notice. */
  showHubButton: true,
  build: EMPTY_BUILD,
  glade: { available: false, active: false, level: GLADE_LEVEL_DEFAULT, treeLine: false, reason: "" } as GladeState,
  resorts: EMPTY_RESORTS,
  resortLive: EMPTY_RESORT_LIVE,
  selectedResort: NULL_ENTITY,
  runs: EMPTY_RUNS,
  runLive: EMPTY_RUN_LIVE,
  lifts: EMPTY_LIFTS,
  problems: EMPTY_PROBLEMS,
  city: {
    known: false, daysPerYear: 0, scaleK: 4, backcountryPct: 40, ticketPrice: 0, snowGating: true,
    snowmakingMarginC: 2, snowVisualsOff: false, tourismOverhaul: false, realisticWorkplaces: false,
    tripPlanner: "", tripPlannerBlocksSkiDays: false, passShare: 50, passPrice: 0, month: -1,
    tourismBonusPct: 0, tourismBonusSumPct: 0, tourismBonusCapPct: 10, touristsDayMean: -1, seasonFirstMonth: 0, parkDistrictBuildings: 0,
  } as CityStats,
  /** The piste map is on by default (C# owns the value). */
  pisteMap: true,
  follow: 0,
  /** North American until C# says otherwise (the 1.0.0 look). */
  gradeScheme: 0,
  /** Metric, °C, degrees until C# says otherwise. */
  displayUnits: 0,
  history: EMPTY_HISTORY,
  liftLine: { available: false, active: false, state: "", type: "", midStation: "", typeFree: true } as LiftLineState,
  quickRuns: EMPTY_QUICK_RUNS,
  /** Off until C# says otherwise (the option's default). */
  slopeOverlay: false,
  lodgeParking: EMPTY_LODGE_PARKING,
  lodgeSeats: EMPTY_LODGE_SEATS,
  runReplaced: { seq: 0, from: NULL_ENTITY, to: NULL_ENTITY } as RunReplaced,
  joinRefused: { trail: NULL_ENTITY, partly: false, ground: false, why: "", shortM: 0 } as JoinRefused,
  worldPick: { seq: 0, kind: 0, entity: NULL_ENTITY, top: NULL_ENTITY } as WorldPick,
  signTool: { active: "", kinds: [], costs: [] } as SignToolState,
  drawRun: { active: false, bowl: false, groomed: true, guns: false, lights: false, park: false, parkPick: 0, signs: true, parkTrail: NULL_ENTITY, parkTrailName: "", pending: false, pendingBlock: "", catTrack: false, skiWay: false, evenSlope: false, smoothRolls: false, trackGuns: true, snap: true, gunTrails: 0, drawn: 0, gunsHa: -1, feedHa: 0, feedC: 0, feedOff: false, direct: true, picked: NULL_ENTITY, pickedName: "", pickedKind: 0, pickedRefund: 0, op: 0, target: 0, regradeTo: 0, regrade: 0, regradeEarth: 0, regradeDepth: 0, regradeCost: 0, regradeWhy: "" } as DrawRun,
  keyHints: { trail: "", liftLine: "", build: "", glade: "", gladeDensity: "", gladeTarget: "", planner: "", slope: "", hub: "" } as KeyHints,
  buildingCard: { kind: 0, building: NULL_ENTITY, area: "", item: "", action: 0, payable: true, lines: [], bus: [] } as BuildingCardState,
  hotels: EMPTY_HOTELS,
  buildings: EMPTY_BUILDINGS,
  mergeOverlay: { armed: false, allowed: 0, tooSmall: 0, hotels: 0, geometry: true, reachM: 0 } as MergeOverlayState,
  sync: { ready: false, areas: [], open: false, sign: { index: 0, version: 0 }, rows: [], running: false, done: 0, failed: 0, total: 0 } as SyncState,
  snowCard: { shown: false, report: UNKNOWN_SNOW_REPORT } as SnowCardState,
  skierCard: { shown: false, level: 0, flags: 0, doing: 0, placeKind: 0, place: NULL_ENTITY, placeTop: NULL_ENTITY, placeName: "", rides: 0, verticalM: 0, whole: false, ticket: 0, lesson: false, favorite: NULL_ENTITY, favoriteName: "" } as SkierCardState,
  avalancheLegend: { shown: false, computing: false, small: "", large: "", veryLarge: "" } as AvalancheLegendState,
  liftRiders: { ready: false, sign: { index: 0, version: 0 }, lifts: [], open: { index: 0, version: 0 }, riders: [], more: 0 } as LiftRidersState,
  convert: { phase: 0, open: false, runs: 0, done: 0, total: 0, corridors: 0, networks: 0, bowls: 0, lost: 0, trails: 0, refund: 0, bandsKept: 0, featuresDropped: 0, backupFailed: false, backupName: "", undone: false, trailsLost: 0, refused: false, rows: [], more: 0 } as ConvertState,
  trailMap: { open: false, ready: false, minX: 0, minZ: 0, sizeM: 0, grid: 48, shade: "", relief: "", reliefMinX: 0, reliefMinZ: 0, reliefSizeM: 0, reliefLayers: 0, view: 0, pano: "", panoState: 0, panoAzDeg: 0, panoBusy: false, panoArea: 0, panoWanted: 0, panoMask: 0, panoCanEdit: false, panoEdited: false, panoStyle: 0, panoAreas: [], panoNames: [], numbersOn: false, places: [], lotSpaces: 0, streetSpaces: 0, exportState: 0, exportFile: "", exportList: "", exportFail: 0, trails: [], lifts: [], spots: [], more: 0, bases: [], summitM: -1, baseM: -1 } as TrailMapState,
  skiDay: { ready: false, areas: [] } as SkiDayState,
  seasonReport: [] as readonly SeasonReportArea[],
  toolFacts: { lengthM: -1, heightM: -1, towers: -1, cost: -1, perHour: -1, why: "", band: -1, gradePct: -1, about: false, built: 0, ground: [], grades: [], bands: [], pieces: 0 } as ToolFacts,
  /** Still without C#. */
  hubMotion: false,
  resortStars: [] as readonly ResortStarsArea[],
  seasonGoals: [] as readonly SeasonGoalsArea[],
  news: [] as readonly NewsRow[],
  records: [] as readonly RecordRow[],
  hiddenHints: [] as readonly HiddenHintsArea[],
  avalancheMornings: [] as readonly AvalancheMorning[],
  snowLoads: [] as readonly SnowLoad[],
  mountain: { state: 0, sign: NULL_ENTITY, url: "", lifts: [], lodges: [] } as MountainState,
  mountainMoves: [] as readonly boolean[],
  guide: { steps: false, lift: NULL_ENTITY } as OpeningGuide,
  residentSkiers: { known: false, seasonKnown: false, rows: -1, onSkis: -1, skiedThisSeason: -1, lessonThisSeason: -1, movedUp: -1, grewUp: -1, advancedPlus: -1, localAdvanced: -1 } as ResidentSkiersState,
  /** Needed until C# says otherwise: a new city has no free season, and no area draws nothing. */
  operations: { needed: true, notice: false, startMonth: 0, open: false, gunSeason: false, groomerBuy: 0, groomerSell: 0, groomerUpkeep: 0, pumpBuy: 0, pumpSell: 0, pumpUpkeep: 0, canBuyGroomer: false, canBuyPump: false, areas: [] } as OperationsState,
  busStops: [] as readonly BusStopRow[],
} as const;

// ---- value bindings -----------------------------------------------------------------------------

/** Is the hub panel open. C# owns it (launchers toggle, X closes, selecting a sign opens). */
export const hubOpen$: ValueBinding<boolean> = bindValue<boolean>(GROUP, BINDING.hubOpen, FALLBACK.hubOpen);
/** C#'s contract number (HUB_CONTRACT on a match. CONTRACT_ABSENT when C# lacks the binding, or
 *  after the C# hub system's one-shot exception until the next load). */
export const contract$: ValueBinding<number> = bindValue<number>(GROUP, BINDING.contract, FALLBACK.contract);
/** The DLL's build stamp (SkiResortMod.BuildStamp.Value). */
export const buildStamp$: ValueBinding<string> = bindValue<string>(GROUP, BINDING.buildStamp, FALLBACK.buildStamp);
/** Setting ShowHubButton: show the top-left launcher. */
export const showHubButton$: ValueBinding<boolean> = bindValue<boolean>(GROUP, BINDING.showHubButton, FALLBACK.showHubButton);
/** The Build strip. Subscribe only while the panel is open. CORE. */
export const build$: ValueBinding<readonly BuildItem[]> = bindValue<readonly BuildItem[]>(GROUP, BINDING.build, FALLBACK.build);
/** The tree tool. Subscribe only while the panel is open. CORE. */
export const glade$: ValueBinding<GladeState> = bindValue<GladeState>(GROUP, BINDING.glade, FALLBACK.glade);
/** The lift-line generator. Panel only, the Build strip's Lifts tab (never on a mismatch). */
export const liftLine$: ValueBinding<LiftLineState> = bindValue<LiftLineState>(GROUP, BINDING.liftLine, FALLBACK.liftLine);
/** The Quick runs tool. Panel only, the Build strip's Runs tab and RunsView (never on a mismatch). */
export const quickRuns$: ValueBinding<QuickRunsState> = bindValue<QuickRunsState>(GROUP, BINDING.quickRuns, FALLBACK.quickRuns);
/** The ShowSlopeOverlay option as C# holds it (the chip, the key and the Options page all change it). */
export const slopeOverlay$: ValueBinding<boolean> = bindValue<boolean>(GROUP, BINDING.slopeOverlay, FALLBACK.slopeOverlay);
/** The building card. Always mounted: C# sends a kind only while a building it is about is selected. */
export const buildingCard$: ValueBinding<BuildingCardState> = bindValue<BuildingCardState>(GROUP, BINDING.buildingCard, FALLBACK.buildingCard);
/** The snow report card. Always mounted: C# sends it only while a Welcome Sign is selected. */
export const snowCard$: ValueBinding<SnowCardState> = bindValue<SnowCardState>(GROUP, BINDING.snowCard, FALLBACK.snowCard);
/** The skier card. Always mounted: C# sends it only while a citizen on a ski day is selected. */
export const skierCard$: ValueBinding<SkierCardState> = bindValue<SkierCardState>(GROUP, BINDING.skierCard, FALLBACK.skierCard);
/** The legend of the avalanche areas. Always mounted: C# sends it only while the game's Disaster Control view is open with the option on. */
export const avalancheLegend$: ValueBinding<AvalancheLegendState> = bindValue<AvalancheLegendState>(GROUP, BINDING.avalancheLegend, FALLBACK.avalancheLegend);
/** The hotels of every ski area. Panel only: the Buildings view (no Demand). */
export const hotels$: ValueBinding<readonly HotelRow[]> = bindValue<readonly HotelRow[]>(GROUP, BINDING.hotels, FALLBACK.hotels);
/** Every building of every area, own and merged. Panel only: the Buildings view and the view tiles (no Demand). */
export const buildings$: ValueBinding<readonly BuildingRow[]> = bindValue<readonly BuildingRow[]>(GROUP, BINDING.buildings, FALLBACK.buildings);
/** The outlines of the tile "Use as lodge". Panel only (no Demand). */
export const mergeOverlay$: ValueBinding<MergeOverlayState> = bindValue<MergeOverlayState>(GROUP, BINDING.mergeOverlay, FALLBACK.mergeOverlay);
/** Sync Resort. Panel only, the Overview subscribes it (no Demand). */
export const sync$: ValueBinding<SyncState> = bindValue<SyncState>(GROUP, BINDING.sync, FALLBACK.sync);
/** One row per sign, then the Not linked row (always last). Panel only. */
export const resorts$: ValueBinding<readonly ResortRow[]> = bindValue<readonly ResortRow[]>(GROUP, BINDING.resorts, FALLBACK.resorts);
/** The moving values of each `resorts` row. Panel only: read by leaf components only. */
export const resortLive$: ValueBinding<readonly ResortLive[]> = bindValue<readonly ResortLive[]>(GROUP, BINDING.resortLive, FALLBACK.resortLive);
/** The area the hub shows: a sign, or Entity.Null = the Not linked view. Panel only. */
export const selectedResort$: ValueBinding<Entity> = bindValue<Entity>(GROUP, BINDING.selectedResort, FALLBACK.selectedResort);
/** One row per run of ours. Panel only (never read on a contract mismatch). */
export const runs$: ValueBinding<readonly RunRow[]> = bindValue<readonly RunRow[]>(GROUP, BINDING.runs, FALLBACK.runs);
/** The moving values of each `runs` row. Panel only. */
export const runLive$: ValueBinding<readonly RunLive[]> = bindValue<readonly RunLive[]>(GROUP, BINDING.runLive, FALLBACK.runLive);
/** One row per lift. Panel only. */
export const lifts$: ValueBinding<readonly LiftRow[]> = bindValue<readonly LiftRow[]>(GROUP, BINDING.lifts, FALLBACK.lifts);
/** The problems band and the efficiency factors of every area. Panel only. */
export const problems$: ValueBinding<readonly ProblemRow[]> = bindValue<readonly ProblemRow[]>(GROUP, BINDING.problems, FALLBACK.problems);
/** The car spaces of every active road lodge. Panel only, and the Guests view (the total) and the Buildings view (the rows) subscribe it (no Demand). */
export const lodgeParking$: ValueBinding<readonly LodgeParkingRow[]> = bindValue<readonly LodgeParkingRow[]>(GROUP, BINDING.lodgeParking, FALLBACK.lodgeParking);
/** The seats and people inside of every active own lodge. Panel only, and the Guests view (the total) and the Buildings view (the rows) subscribe it (no Demand). */
export const lodgeSeats$: ValueBinding<readonly LodgeSeatRow[]> = bindValue<readonly LodgeSeatRow[]>(GROUP, BINDING.lodgeSeats, FALLBACK.lodgeSeats);
/** The last re-emitted run (HubPanel moves the focus to the new entity). */
export const runReplaced$: ValueBinding<RunReplaced> = bindValue<RunReplaced>(GROUP, BINDING.runReplaced, FALLBACK.runReplaced);
export const joinRefused$: ValueBinding<JoinRefused> = bindValue<JoinRefused>(GROUP, BINDING.joinRefused, FALLBACK.joinRefused);
/** The last world click on a trail. Not a panel binding: HubRoot reads it with the hub closed. */
export const worldPick$: ValueBinding<WorldPick> = bindValue<WorldPick>(GROUP, BINDING.worldPick, FALLBACK.worldPick);
/** The Signs dock. Panel only (no Demand): the build strip reads it. */
export const signTool$: ValueBinding<SignToolState> = bindValue<SignToolState>(GROUP, BINDING.signTool, FALLBACK.signTool);
/** The option row (the Runs view shows it while the trail tool is open). */
export const drawRun$: ValueBinding<DrawRun> = bindValue<DrawRun>(GROUP, BINDING.drawRun, FALLBACK.drawRun);
/** The player's keys (the build dock's key hints). Panel only (no Demand). */
export const keyHints$: ValueBinding<KeyHints> = bindValue<KeyHints>(GROUP, BINDING.keyHints, FALLBACK.keyHints);
/** City-wide settings and session facts. Panel only. */
export const city$: ValueBinding<CityStats> = bindValue<CityStats>(GROUP, BINDING.city, FALLBACK.city);
/** The piste map toggle as C# holds it. Panel only. */
export const pisteMap$: ValueBinding<boolean> = bindValue<boolean>(GROUP, BINDING.pisteMap, FALLBACK.pisteMap);
/** A counter C# moves on each automatic area switch (selection rule 7). Panel only. */
export const follow$: ValueBinding<number> = bindValue<number>(GROUP, BINDING.follow, FALLBACK.follow);
/** The run grading: GRADE_SCHEME. Not a panel binding (no Demand): names, markers and icons read it anywhere. */
export const gradeScheme$: ValueBinding<number> = bindValue<number>(GROUP, BINDING.gradeScheme, FALLBACK.gradeScheme);
/** The unit and slope choices: UNITS bits, decoded by units.ts unpackUnits. Not a panel binding (no Demand). */
export const displayUnits$: ValueBinding<number> = bindValue<number>(GROUP, BINDING.displayUnits, FALLBACK.displayUnits);
/** The monthly history of every live ski area. Panel only, no Demand: the History view, the Overview and the Guests view subscribe it.
 *  C# builds and sends it only while observed. The triggers are a stored month, an area change, or the month in progress (at most every 5 s). */
export const history$: ValueBinding<readonly HistoryArea[]> = bindValue<readonly HistoryArea[]>(GROUP, BINDING.history, FALLBACK.history);
/** The shown area's lift riders. Panel only, and only the Lifts view subscribes it (no Demand). C# takes a snapshot
 *  about twice a second while observed and pushes it when it changed. */
export const liftRiders$: ValueBinding<LiftRidersState> = bindValue<LiftRidersState>(GROUP, BINDING.liftRiders, FALLBACK.liftRiders);
/** The old-run conversion. Panel only, the panel subscribes it (no Demand). */
export const convert$: ValueBinding<ConvertState> = bindValue<ConvertState>(GROUP, BINDING.convert, FALLBACK.convert);
/** The trail map. Panel only, the map panel subscribes it; C# builds it only while open (and demands the stats). */
export const trailMap$: ValueBinding<TrailMapState> = bindValue<TrailMapState>(GROUP, BINDING.trailMap, FALLBACK.trailMap);
/** Today on the mountain, every area. Memory only; SkierFolds.tsx and TodayCard.tsx subscribe it. */
export const skiDay$: ValueBinding<SkiDayState> = bindValue<SkiDayState>(GROUP, BINDING.skiDay, FALLBACK.skiDay);
export const seasonReport$: ValueBinding<readonly SeasonReportArea[]> = bindValue<readonly SeasonReportArea[]>(GROUP, BINDING.seasonReport, FALLBACK.seasonReport);
/** The small card's numbers. Panel only. */
export const toolFacts$: ValueBinding<ToolFacts> = bindValue<ToolFacts>(GROUP, BINDING.toolFacts, FALLBACK.toolFacts);
/** The option "Animations in the hub". Panel only. */
export const hubMotion$: ValueBinding<boolean> = bindValue<boolean>(GROUP, BINDING.hubMotion, FALLBACK.hubMotion);
/** The resort stars of every ski area. Panel only. */
export const resortStars$: ValueBinding<readonly ResortStarsArea[]> = bindValue<readonly ResortStarsArea[]>(GROUP, BINDING.resortStars, FALLBACK.resortStars);
export const seasonGoals$: ValueBinding<readonly SeasonGoalsArea[]> = bindValue<readonly SeasonGoalsArea[]>(GROUP, BINDING.seasonGoals, FALLBACK.seasonGoals);
/** The hints the player hid. Panel only; the Overview subscribes it. */
export const guide$: ValueBinding<OpeningGuide> = bindValue<OpeningGuide>(GROUP, BINDING.guide, FALLBACK.guide);
export const mountain$: ValueBinding<MountainState> = bindValue<MountainState>(GROUP, BINDING.mountain, FALLBACK.mountain);
export const mountainMoves$: ValueBinding<readonly boolean[]> = bindValue<readonly boolean[]>(GROUP, BINDING.mountainMoves, FALLBACK.mountainMoves);
/** The news. Panel only. */
export const news$: ValueBinding<readonly NewsRow[]> = bindValue<readonly NewsRow[]>(GROUP, BINDING.news, FALLBACK.news);

/** The records. Panel only. */
export const records$: ValueBinding<readonly RecordRow[]> = bindValue<readonly RecordRow[]>(GROUP, BINDING.records, FALLBACK.records);
export const hiddenHints$: ValueBinding<readonly HiddenHintsArea[]> = bindValue<readonly HiddenHintsArea[]>(GROUP, BINDING.hiddenHints, FALLBACK.hiddenHints);
/** The avalanche mornings. Always observed: the launcher shows a mark while one waits for a choice. */
export const avalancheMornings$: ValueBinding<readonly AvalancheMorning[]> = bindValue<readonly AvalancheMorning[]>(GROUP, BINDING.avalancheMornings, FALLBACK.avalancheMornings);
/** The trails with a high snow load. Always observed: the launcher shows a mark while one waits for a choice. */
export const snowLoads$: ValueBinding<readonly SnowLoad[]> = bindValue<readonly SnowLoad[]>(GROUP, BINDING.snowLoads, FALLBACK.snowLoads);
/** The resident skier facts. Observing it runs the scan job; subscribe only where it shows. */
export const residentSkiers$: ValueBinding<ResidentSkiersState> = bindValue<ResidentSkiersState>(GROUP, BINDING.residentSkiers, FALLBACK.residentSkiers);
/** The grooming sheds and pump houses. Panel only: the panel (its notice) and the Buildings view subscribe it (no Demand). */
export const operations$: ValueBinding<OperationsState> = bindValue<OperationsState>(GROUP, BINDING.operations, FALLBACK.operations);
export const busStops$: ValueBinding<readonly BusStopRow[]> = bindValue<readonly BusStopRow[]>(GROUP, BINDING.busStops, FALLBACK.busStops);

// ---- triggers -----------------------------------------------------------------------------------

function fire(name: string, ...args: unknown[]): void {
  try {
    trigger(GROUP, name, ...args);
  } catch (e) {
    // Never let a trigger failure escape into React or the registrar.
    console.error(`SkiResortMod UI: trigger ${GROUP}.${name} failed`, e);
  }
}

/** Every UI -> C# call. C# applies each one in OnUpdate and writes one log line per call. */
export const hubTriggers = {
  /** Flip hubOpen. */
  toggleHub: (): void => fire(TRIGGER.toggleHub),
  /** Set hubOpen (the panel's X sends false). */
  setHubOpen: (open: boolean): void => fire(TRIGGER.setHubOpen, open),
  /** Handshake, fired by the always-mounted HubRoot. C# logs "UI hub connected" or the mismatch. */
  uiHello: (contract: number, bundleStamp: string): void => fire(TRIGGER.uiHello, contract, bundleStamp),
  /** From the error boundary (src/hub/report.ts dedupes per message). C# logs once per message. */
  uiError: (message: string): void => fire(TRIGGER.uiError, message),
  /** Start the tool of a Build item (or return to the default tool when it is already active).
   *  Sent for locked items too: C# refuses and logs "refused - locked" (spec 4.2). */
  launch: (id: BuildItemId): void => fire(TRIGGER.launch, id),
  /** Fly the camera to a run (zoom to fit). */
  focusRun: (run: Entity): void => fire(TRIGGER.focusRun, wire(run)),
  /** Delete a cat track (its Runs row's trash button, after the second click). C# queues it. SkiCatTrackDeleteSystem deletes
   *  it in PostTool (never in the callback). The ground stays graded, no refund. */
  deleteCatTrack: (run: Entity): void => fire(TRIGGER.deleteCatTrack, wire(run)),
  /** Tree tool on/off. */
  gladeToggle: (): void => fire(TRIGGER.gladeToggle),
  /** Lift-line generator on / off: C# LiftLineToolSystem.TryActivate("hub") / Deactivate(). */
  liftMidStation: (way: string): void => fire(TRIGGER.liftMidStation, way),
  liftLineToggle: (): void => fire(TRIGGER.liftLineToggle),
  /** Quick runs tool on / off: C# QuickRunsToolSystem.TryActivate("hub") / Deactivate(). C# refuses (and logs) while the tool is unavailable. */
  quickRunsToggle: (): void => fire(TRIGGER.quickRunsToggle),
  /** A Quick runs knob, button or tree setting (QuickRunsToolSystem.HubSet). C# clamps every value. */
  quickRunsSet: (key: QuickRunsKey, value: number): void => fire(TRIGGER.quickRunsSet, key, Math.round(value)),
  /** A plan sheet button: buildAll, build (key = QuickRunsSheetRow.key), stop, clear. C# refuses a call it cannot take with a notice. */
  quickLiftsAct: (action: QuickLiftsAction, key: number): void => fire(TRIGGER.quickLiftsAct, action, Math.round(key)),
  /** The slope overlay on / off. C# SkiSlopeOverlaySystem.RequestSet saves the options file and logs `SlopeOverlay: ON|off (hub)`. */
  setSlopeOverlay: (on: boolean): void => fire(TRIGGER.setSlopeOverlay, on),
  /** A run's prop spacing in meters. C# clamps to Off or 20..200 and re-places after its settle. Look only. */
  setRunGunSpacing: (run: Entity, meters: number): void => fire(TRIGGER.setRunGunSpacing, wire(run), Math.round(meters)),
  setRunLightSpacing: (run: Entity, meters: number): void => fire(TRIGGER.setRunLightSpacing, wire(run), Math.round(meters)),
  /** Groomed on or off. C# re-emits the run under a new entity (runReplaced). */
  setRunGroomed: (run: Entity, groomed: boolean): void => fire(TRIGGER.setRunGroomed, wire(run), groomed),
  /** The Trail tile's option row, each 0 / 1: "bowl" (the tool's mode), "groomed", "guns", "lights". */
  setDrawRun: (key: "bowl" | "ground" | "evenSlope" | "smoothRolls" | "trackGuns" | "snap" | "groomed" | "guns" | "lights" | "signs" | "park" | "parkPick" | "direct" | "target" | "op" | "deletePicked" | "regrade" | "create" | "cancel", value: number): void => fire(TRIGGER.setDrawRun, key, value),
  /** Tree density level, clamped 1..8 here and again in C#. */
  gladeSetLevel: (level: number): void => fire(TRIGGER.gladeSetLevel, clampGladeLevel(level)),
  /** false = run interior, true = tree line. */
  gladeSetTreeLine: (treeLine: boolean): void => fire(TRIGGER.gladeSetTreeLine, treeLine),
  /** Dev aid: C# dumps the hub state to the mod log. */
  dumpHub: (): void => fire(TRIGGER.dumpHub),
  /** Show an area: a live sign, or Entity.Null = the Not linked view. Never selects the sign in
   *  the world (OD-14). */
  selectResort: (sign: Entity): void => fire(TRIGGER.selectResort, wire(sign)),
  /** Rename our sign, run or station (a lift row: its base station, else its top station).
   *  Trimmed and cut to 64 here and again in C#. "" restores the default name. */
  rename: (entity: Entity, name: string): void => fire(TRIGGER.rename, wire(entity), name),
  /** Fly to a lift: (row `entity`, row `top`). C# flies to the gap when a section is missing. */
  focusLift: (lift: Entity, top: Entity): void => fire(TRIGGER.focusLift, wire(lift), wire(top)),
  /** Fly to a building (sign, lodge or station) without selecting it. */
  focusBuilding: (building: Entity): void => fire(TRIGGER.focusBuilding, wire(building)),
  /** Dev aid: measured panel heights. C# logs `Hub [layout] ...` once per distinct text. */
  uiLayout: (text: string): void => fire(TRIGGER.uiLayout, text),
  /** Set the piste-map toggle. C# owns the value (pisteMap$) and logs `Hub [piste] map on|off`. */
  setPisteMap: (on: boolean): void => fire(TRIGGER.setPisteMap, on),
  /** The hovered run (Null clears). Send through hubState.ts sendHoverRun only (dedup). */
  hoverRun: (run: Entity): void => fire(TRIGGER.hoverRun, wire(run)),
  /** Use a city building as a lodge. C# picks the size from the lot and charges at once; a refusal is logged. */
  makeLodge: (building: Entity): void => fire(TRIGGER.makeLodge, wire(building)),
  /** Stop: the building is a plain city building again. No money back. */
  stopLodge: (building: Entity): void => fire(TRIGGER.stopLodge, wire(building)),
  /** Arm (true) or disarm (false) the merge overlay. C# answers through mergeOverlay$ (Escape, a merge and a load disarm it too). */
  armMergeOverlay: (on: boolean): void => fire(TRIGGER.armMergeOverlay, on),
  /** Open (true) or close (false) the Sync card for an area (Entity.Null = Not linked). C# draws the world rings while it is open. */
  syncCard: (sign: Entity, open: boolean): void => fire(TRIGGER.syncCard, wire(sign), open),
  /** A Sync card row's check box: false skips the object in the next Sync. */
  syncInclude: (entity: Entity, on: boolean): void => fire(TRIGGER.syncInclude, wire(entity), on),
  /** Keep as is: C# stamps the object current; it leaves the list. */
  syncKeep: (entity: Entity): void => fire(TRIGGER.syncKeep, wire(entity)),
  /** Sync the checked rows of the area. Free, no undo. */
  syncRun: (sign: Entity): void => fire(TRIGGER.syncRun, wire(sign)),
  /** Set the lift ticket price (the Options setting, one price for every ski area). C# snaps it to 0-500 in steps of 5, saves the
   *  options file and sends it back in city$.ticketPrice. */
  setTicketPrice: (price: number): void => fire(TRIGGER.setTicketPrice, price),
  /** Set the season pass price in money (the Options setting SeasonPassPrice, 20-3,000 step 20, 0 = automatic). C# snaps and clamps it, saves the
   *  options file and sends it back in city$.passPrice. */
  setPassPrice: (price: number): void => fire(TRIGGER.setPassPrice, price),
  /** The area's own day ticket. C# snaps it (0-500 step 5) and stores it on the sign. */
  setAreaTicket: (sign: Entity, price: number): void => fire(TRIGGER.setAreaTicket, wire(sign), Math.round(price)),
  /** The area's own lesson price in money. C# snaps it (step 5, at most twice the default price) and stores it on the sign. */
  setAreaLesson: (sign: Entity, price: number): void => fire(TRIGGER.setAreaLesson, wire(sign), Math.round(price)),
  /** The area's season months, one int (hubRules.seasonArg: opening month | last month << 4). The map's own months make it automatic again. */
  setAreaSeason: (sign: Entity, months: number): void => fire(TRIGGER.setAreaSeason, wire(sign), Math.round(months)),
  /** The area's own early pass price (20-3,000 step 20). It starts the area's own plan from the plan it has now. */
  setAreaPassEarly: (sign: Entity, price: number): void => fire(TRIGGER.setAreaPassEarly, wire(sign), Math.round(price)),
  /** The area's rise per step (0-50 %, step 5). */
  setAreaPassRise: (sign: Entity, pct: number): void => fire(TRIGGER.setAreaPassRise, wire(sign), Math.round(pct)),
  /** The area's months: the sale months and the rise months, one int (saleMask | riseMask << 12: hubRules.planMonthsArg). C# sanitizes
   *  them (SkiPassPlanRules.Sanitize). */
  setAreaPassMonths: (sign: Entity, masks: number): void => fire(TRIGGER.setAreaPassMonths, wire(sign), Math.round(masks)),
  /** Back to the Options default: part 1 the ticket, 2 the pass plan (from the next season once this season's plan is locked), 3 the lesson price. */
  setAreaUseDefault: (sign: Entity, part: 1 | 2 | 3): void => fire(TRIGGER.setAreaUseDefault, wire(sign), part),
  /** List this lift's riders in liftRiders$ (a lift row's entity = its base station). Null = none (the view unmounts). */
  ridersOpen: (lift: Entity): void => fire(TRIGGER.ridersOpen, wire(lift)),
  /** Select a rider (RiderRow.entity): the game's citizen panel opens. C# refuses a creature that is gone. */
  selectRider: (creature: Entity): void => fire(TRIGGER.selectRider, wire(creature)),
  /** Select a citizen, and the game's camera follows it: to its body, or to the building it is in. */
  selectSkier: (citizen: Entity): void => fire(TRIGGER.selectSkier, wire(citizen)),
  openTrail: (trail: Entity): void => fire(TRIGGER.openTrail, wire(trail)),
  openLift: (lift: Entity, top: Entity): void => fire(TRIGGER.openLift, wire(lift), wire(top)),
  /** Select a random rider on a lift of the area and follow it with the game's camera (any camera move ends the follow). */
  followSkier: (lift: Entity): void => fire(TRIGGER.followSkier, wire(lift)),
  /** The Close lift check box of a lift (its base station). The choice goes into the custody core's close queue. */
  setLiftClosed: (lift: Entity, closed: boolean): void => fire(TRIGGER.setLiftClosed, wire(lift), closed),
  setLiftSummer: (lift: Entity, open: boolean): void => fire(TRIGGER.setLiftSummer, wire(lift), open),
  /** Buy (true) or sell (false) a groomer of a grooming shed or a pump of a pump house. C# checks the count and the city's money. */
  operationsUnits: (building: Entity, buy: boolean): void => fire(TRIGGER.operationsUnits, wire(building), buy),
  busUnits: (stop: Entity, buy: boolean): void => fire(TRIGGER.busUnits, wire(stop), buy),
  busRoute: (stop: Entity, home: Entity): void => fire(TRIGGER.busRoute, wire(stop), wire(home)),
  /** Move a trail in its ski area's snowmaking order. */
  snowOrderMove: (trail: Entity, step: number): void => fire(TRIGGER.snowOrderMove, wire(trail), step),
  addAreaGuns: (sign: Entity): void => fire(TRIGGER.addAreaGuns, wire(sign)),
  /** Put a hint of a ski area aside: until its next ski season opens, avalanche rows for today. `id`: letters and digits (overviewRules.ts hintId),
   *  `count`: the trails or buildings it counts, -1 = none (hintCount). */
  hideHint: (sign: Entity, id: string, count: number): void => fire(TRIGGER.hideHint, wire(sign), id, count),
  showHint: (sign: Entity, id: string): void => fire(TRIGGER.showHint, wire(sign), id),
  newsSeen: (): void => fire(TRIGGER.newsSeen),
  closeRecordNews: (sign: Entity, key: number): void => fire(TRIGGER.closeRecordNews, wire(sign), key),
  /** Blast, Wait or Closed for the trails of a ski area that wait for the patrol. C# checks the time and the money. */
  avalancheMorning: (sign: Entity, choice: number): void => fire(TRIGGER.avalancheMorning, wire(sign), choice),
  /** Blast a trail with a high snow load (Ordered) or keep it closed (Kept). C# checks the money and what lies in the way. */
  snowLoad: (trail: Entity, choice: number): void => fire(TRIGGER.snowLoad, wire(trail), choice),
  /** Close the free season's notice. The save keeps it closed. */
  operationsNoticeClose: (): void => fire(TRIGGER.operationsNoticeClose),
  /** Show (true) or hide (false) the conversion card. C# draws the map preview only while it shows. */
  convertCard: (open: boolean): void => fire(TRIGGER.convertCard, open),
  /** Convert the old runs (a backup save first; after a failed backup, without one). */
  convertRun: (): void => fire(TRIGGER.convertRun),
  /** Keep trails: the hidden old runs are deleted, the lost ones paid back. */
  convertKeep: (): void => fire(TRIGGER.convertKeep),
  /** Undo conversion: the trails go, the old runs come back as they were. */
  convertUndo: (): void => fire(TRIGGER.convertUndo),
  /** A trail's Snow guns on / off. C# queues TrailSystem.RequestFeatures (the one-time step billed there). */
  setTrailGuns: (trail: Entity, on: boolean): void => fire(TRIGGER.setTrailGuns, wire(trail), on),
  /** A trail's Lights on / off (as setTrailGuns). */
  setTrailLights: (trail: Entity, on: boolean): void => fire(TRIGGER.setTrailLights, wire(trail), on),
  /** A trail's generated signs on / off. C# queues TrailSystem.RequestFeatures on FlagSignsOff (free, undoable). */
  setTrailSigns: (trail: Entity, on: boolean): void => fire(TRIGGER.setTrailSigns, wire(trail), on),
  setTrailPark: (trail: Entity, on: boolean): void => fire(TRIGGER.setTrailPark, wire(trail), on),
  editParkFeatures: (trail: Entity): void => fire(TRIGGER.editParkFeatures, wire(trail)),
  parkAutoLine: (trail: Entity): void => fire(TRIGGER.parkAutoLine, wire(trail)),
  parkClear: (trail: Entity): void => fire(TRIGGER.parkClear, wire(trail)),
  /** Delete a trail (its row's trash, after the second click). C# queues TrailSystem.RequestDelete: refunded, Ctrl+Z in the tool undoes it. */
  deleteTrail: (trail: Entity): void => fire(TRIGGER.deleteTrail, wire(trail)),
  /** Edit a trail: C# opens the trail tool in the trail's mode and flies to it; again closes the tool. */
  editTrail: (trail: Entity): void => fire(TRIGGER.editTrail, wire(trail)),
  /** A lift's Delete lift (after the second click). C# queues SkiLiftDeleteSystem.Request: the line and its stations, refunded, no undo. */
  deleteLift: (lift: Entity, top: Entity): void => fire(TRIGGER.deleteLift, wire(lift), wire(top)),
  /** A lift's Edit. C# opens THE lift tool for the row's lift type (the lift-line tile's entry: its first step
   *  is the section redo) and flies to the lift as focusLift. Closing it again is liftLineToggle. */
  editLift: (lift: Entity, top: Entity): void => fire(TRIGGER.editLift, wire(lift), wire(top)),
  /** A trail's Closed check. C# queues TrailSystem.RequestClosed (FlagClosed only: free, undoable) and answers by pushing
   *  RunRow.closed. */
  setTrailClosed: (trail: Entity, closed: boolean): void => fire(TRIGGER.setTrailClosed, wire(trail), closed),
  /** A trail's Join loose end. C# queues TrailSystem.RequestJoinLooseEnds (free, one undo step) and answers by pushing the new
   *  RunRow.joinTop / joinBottom. */
  joinLooseEnd: (trail: Entity): void => fire(TRIGGER.joinLooseEnd, wire(trail)),
  setTrailGround: (trail: Entity, ground: number): void => fire(TRIGGER.setTrailGround, wire(trail), ground),
  undoTrail: (trail: Entity): void => fire(TRIGGER.undoTrail, wire(trail)),
  /** Arm the vanilla object tool with a sign kind (SignToolState.kinds). The active kind again or "" stops (the
   *  default tool). C# answers through signTool$.active. */
  placeSign: (id: string): void => fire(TRIGGER.placeSign, id),
  /** Open (true) or close (false) the trail map. C# owns the value (trailMap$.open). */
  trailMapOpen: (open: boolean): void => fire(TRIGGER.trailMapOpen, open),
  /** The relief image did not show. C# logs one line and sends "" for the rest of the load: the map draws its cells. */
  trailMapReliefFailed: (): void => fire(TRIGGER.trailMapReliefFailed),
  /** The map's view (TRAIL_MAP_VIEW). C# owns the value (trailMap$.view). */
  trailMapView: (view: number): void => fire(TRIGGER.trailMapView, view),
  /** The panorama image did not show. C# logs one line and switches the map to Plan for the rest of the load. */
  trailMapPanoFailed: (): void => fire(TRIGGER.trailMapPanoFailed),
  /** Save the map as a PNG in the game's Screenshots folder (TRAIL_MAP_EXPORT_SIZE; labels false = the painting only).
   *  C# reports through trailMap$.exportState / exportFile / exportFail; a second press while one is saving does nothing. */
  trailMapExport: (size: number, labels: boolean): void => fire(TRIGGER.trailMapExport, size, labels),
  /** Paint one area (TrailMapArea.id), 0 = the whole mountain; switches to the painted view. */
  trailMapArea: (id: number): void => fire(TRIGGER.trailMapArea, id),
  /** Rename an area; "" gives it its automatic name back. C# saves this and the changes below with the city. */
  trailMapAreaName: (id: number, name: string): void => fire(TRIGGER.trailMapAreaName, id, name),
  /** Put an area's picture on the poster or leave it out. */
  trailMapAreaPoster: (id: number, on: boolean): void => fire(TRIGGER.trailMapAreaPoster, id, on),
  /** Turn an area's view by one step of TrailMapArea.view. */
  trailMapAreaTurn: (id: number, right: boolean): void => fire(TRIGGER.trailMapAreaTurn, id, right),
  /** Move a lift with its trails into an area. */
  trailMapAreaLift: (lift: Entity, id: number): void => fire(TRIGGER.trailMapAreaLift, wire(lift), id),
  /** Undo every change of the areas. */
  trailMapAreaReset: (): void => fire(TRIGGER.trailMapAreaReset),
  trailMapStyle: (style: number): void => fire(TRIGGER.trailMapStyle, style),
} as const;
