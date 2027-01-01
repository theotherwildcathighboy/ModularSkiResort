/*
 * src/hub/buildingRules.ts - the pure rules of the Buildings view and tile.
 * A row is a BuildingRow (bindings.ts); a lodge row joins its LodgeSeatRow / LodgeParkingRow by entity for the fold. Values only from
 * ../bindings (the hubRules purity rule; tools/test-hub-rules.js TB compiles this file and holds the literal oracles).
 */
import { BUS_WHY_NOT, BUILDING_KIND, BUILDING_STATE, BUS_DAY, BUS_TRIP, CANNON_IDLE, RUN_GUN_WHY, RUN_KIND, TRAIL_KIND, entityId, isNullEntity, sameEntity } from "../bindings";
import type { BuildingRow, BusStopRow, BusTrip, LodgeParkingRow, LodgeSeatRow, OperationsArea, OperationsState, RunLive, RunRow } from "../bindings";
import type { Entity } from "cs2/utils";

/** The word a row shows: the binding's state, and "full" for an open lodge whose people inside reach its seats. */
export type BuildingWord = "open" | "full" | "closed" | "off" | "destroyed" | "notCounted";

/** Every word, in BuildingWord order (the word cell's StableWidth samples). */
export const BUILDING_WORDS: readonly BuildingWord[] = ["open", "full", "closed", "off", "destroyed", "notCounted"];

/** C# MergeRules.State.TooFar (a merged building linked to an area, farther than SkiDayRules.SlopesideMaxM from its trails and stations). */
export const MERGE_TOO_FAR = 2;

/** the state line of a row's tooltip. "closed": the resort's off-season close (BUILDINGS_TIP[Closed]). "tooFar": a merged building out of
 *  the area's reach (BUILDINGS_TIP[TooFar], the reach in the player's unit). "reason": another Not counted merged building (its MERGE_STATE
 *  word: no area, asset changed, checking). null: the word says it all (Open, Full, Deactivated, Destroyed). */
export type BuildingStateTip = "closed" | "tooFar" | "reason" | null;

export function buildingStateTip(r: BuildingRow): BuildingStateTip {
  if (r.state === BUILDING_STATE.Closed) return "closed";
  if (buildingWord(r, null) !== "notCounted" || r.kind !== BUILDING_KIND.Merged) return null;
  return r.merge === MERGE_TOO_FAR ? "tooFar" : "reason";
}

/** The rows of one area (sign), or of none (Entity.Null: the Not linked view), in C#'s order. */
export function buildingsOf(rows: readonly BuildingRow[] | null | undefined, sign: Entity | null | undefined): BuildingRow[] {
  const out: BuildingRow[] = [];
  for (const r of rows ?? []) if (r && sameEntity(r.sign, sign)) out.push(r);
  return out;
}

/** One part of the Buildings list: its build family ("" = no heading) and its rows. */
export interface BuildingSection { id: "" | "lodges" | "services" | "safety"; rows: BuildingRow[] }

/** From this many buildings of two or more families on, the list has a heading per family of the build menu. From BUILDINGS_FOLDED_FROM on they
 *  start closed (the numbers of the Lifts list). */
export const BUILDINGS_BY_FAMILY_FROM = 9;
export const BUILDINGS_FOLDED_FROM = 13;

/** The Buildings list in parts, by the family that builds the row. A merged building stands with the lodges, an unknown kind with the services. */
export function buildingSections(rows: readonly BuildingRow[]): BuildingSection[] {
  const familyOf = (r: BuildingRow): BuildingSection["id"] => r.kind === BUILDING_KIND.Lodge || r.kind === BUILDING_KIND.Merged ? "lodges"
    : r.kind === BUILDING_KIND.Patrol || r.kind === BUILDING_KIND.Cannon ? "safety" : "services";
  const parts = (["lodges", "services", "safety"] as const).map((id) => ({ id, rows: rows.filter((r) => familyOf(r) === id) })).filter((s) => s.rows.length > 0);
  return rows.length >= BUILDINGS_BY_FAMILY_FROM && parts.length >= 2 ? parts : rows.length > 0 ? [{ id: "", rows: [...rows] }] : [];
}

/** The row's word. An unknown state number reads "notCounted" (it counts as not open). */
export function buildingWord(r: BuildingRow, seat: LodgeSeatRow | null | undefined): BuildingWord {
  switch (r.state) {
    case BUILDING_STATE.Open:
      return r.kind === BUILDING_KIND.Lodge && !!seat && seat.seats > 0 && seat.inside >= seat.seats ? "full" : "open";
    case BUILDING_STATE.Closed: return "closed";
    case BUILDING_STATE.Off: return "off";
    case BUILDING_STATE.Destroyed: return "destroyed";
    default: return "notCounted";
  }
}

/** The tile's numbers: the area's buildings open now (Open, full or not), of all; the rest are not open. */
export function buildingsTile(rows: readonly BuildingRow[]): { open: number; total: number; notOpen: number } {
  let open = 0;
  for (const r of rows) if (r.state === BUILDING_STATE.Open) open++;
  return { open, total: rows.length, notOpen: rows.length - open };
}

/** The Buildings tile's numbers, or null (the dash) before C# sent any building row (`all` empty): after a load the tile read "0 / 0"
 *  for a few seconds. Every map with a ski area has its Welcome Sign row, so an empty list is "not known yet". */
export function buildingsTileShown(all: readonly BuildingRow[] | null | undefined, rows: readonly BuildingRow[]): { open: number; total: number; notOpen: number } | null {
  return !all || all.length === 0 ? null : buildingsTile(rows);
}

/** What a row's fold holds: the staff of a building with workplaces, seats and car spaces for an own lodge (each only while C# lists that lodge there), the tier and fee for a merged
 *  building, the units, work and upkeep of a grooming shed or pump house that stands, the buses of a Ski Bus Stop. A row with nothing to fold draws no chevron (a click only flies). */
export function buildingFold(r: BuildingRow, seat: LodgeSeatRow | null | undefined, parking: LodgeParkingRow | null | undefined, stop?: BusStopRow | null): {
  staff: boolean; seats: boolean; carSpaces: boolean; merged: boolean; ops: boolean; cannon: boolean; bus: boolean; any: boolean;
} {
  const lodge = r.kind === BUILDING_KIND.Lodge;
  const merged = r.kind === BUILDING_KIND.Merged;
  const seats = lodge && !!seat;
  const carSpaces = lodge && !!parking;
  const staff = !merged && r.jobs > 0;
  const ops = isOperations(r) && r.state !== BUILDING_STATE.Destroyed;
  const cannon = r.kind === BUILDING_KIND.Cannon && r.state === BUILDING_STATE.Open && r.units >= 0;
  const bus = r.kind === BUILDING_KIND.Depot && !!stop && busStopFolds(stop);
  return { staff, seats, carSpaces, merged, ops, cannon, bus, any: staff || seats || carSpaces || merged || ops || cannon || bus };
}

/** Something of the stop is known that its fold shows (the reason why no bus runs stands under the row). */
export function busStopFolds(s: BusStopRow): boolean {
  return s.dropOff || s.buses >= 0 || !isNullEntity(s.home) || s.nextMin >= 0 || s.lastMin >= 0 || s.onBoard >= 0 || s.brought >= 0 || s.left > 0;
}

/** What one more bus brings: so many more trips to the hill a day at most, 0 = not known (the season is over, or no ride has been timed). Null: no more
 *  bus to buy, or no bus runs: whatever stops the first one stops another one too. */
export function busGain(s: BusStopRow): number | null {
  return s.why !== BUS_WHY_NOT.None || s.buyPrice < 0 || s.buses < 0 || s.buses >= s.maxBuses ? null : Math.max(0, s.dayTrips);
}

/** The buses that would have seated everybody who found no seat today. all = that many fit at the stop, else n is what still fits. Null: nobody was left
 *  behind, or no bus can be bought here. */
export function busesForAll(s: BusStopRow): { n: number; all: boolean } | null {
  const room = s.maxBuses - s.buses;
  if (!(s.left > 0) || busGain(s) === null || !(s.seats > 0)) return null;
  const want = Math.ceil(s.left / (s.seats * Math.max(1, s.dayTrips)));
  return want <= room ? { n: want, all: true } : { n: room, all: false };
}

/** Before this hour it is still the evening of the day before (minutes). */
const NIGHT_END = 300;
/** Where the line of the day begins: nobody rides home earlier. */
const HOME_START = 600;
/** The least distance of two hours on the line of the day, so that their texts do not touch. */
const HOME_GAP = 0.24;
const HOME_EDGE = 0.12;

export interface HomePoint { min: number; x: number; last: boolean }

/** The line of the day of a station at the hill: where the next and the last bus home are on it, 0 to 1. A time after midnight belongs to the evening before.
 *  tomorrow: the next bus home leaves on another day, so there is no "now". Null: no bus home is planned. */
export function homeLine(s: BusStopRow): { now: number; points: HomePoint[]; tomorrow: boolean } | null {
  if (s.nextMin < 0 && s.lastMin < 0) return null;
  const evening = s.nowMin >= NIGHT_END;
  const at = (min: number): number => (min < NIGHT_END ? min + 1440 : min);
  const now = evening ? s.nowMin : s.nowMin + 1440;
  const tomorrow = s.nextMin >= NIGHT_END && s.nextDay === BUS_DAY.Tomorrow;
  const hours = [s.nextMin, ...(tomorrow || s.lastMin === s.nextMin || at(s.lastMin) < now ? [] : [s.lastMin])].filter((m) => m >= 0);
  const end = Math.max(1440, ...hours.map(at));
  const x = (min: number): number => Math.max(0, (min - HOME_START) / (end - HOME_START)) * (1 - 2 * HOME_EDGE) + HOME_EDGE;
  const points = hours.map((min) => ({ min, x: x(at(min)), last: min === s.lastMin }));
  if (points.length === 2 && points[1].x - points[0].x < HOME_GAP) points[0].x = points[1].x - HOME_GAP;
  return points.length === 0 ? null : { now: tomorrow ? -1 : Math.min(x(now), points[0].x - 0.05), points, tomorrow };
}

/** The board's rows, with the one where tomorrow's buses begin. */
export function boardRows(trips: readonly BusTrip[]): { trip: BusTrip; tomorrow: boolean }[] {
  const late = (b: BusTrip | undefined): boolean => !!b && b.state === BUS_TRIP.Leaves && b.day === BUS_DAY.Tomorrow;
  return trips.map((trip, i) => ({ trip, tomorrow: late(trip) && !late(trips[i - 1]) }));
}

/** Why an avalanche cannon that is switched on fires for no trail (CANNON_IDLE). None: it works, or that is not known. */
export function cannonIdle(r: BuildingRow): number {
  return r.kind === BUILDING_KIND.Cannon && r.state === BUILDING_STATE.Open && r.units >= 0 ? r.idle : CANNON_IDLE.None;
}

/** A grooming shed or a pump house. */
export function isOperations(r: BuildingRow): boolean {
  return r.kind === BUILDING_KIND.GroomingShed || r.kind === BUILDING_KIND.PumpHouse;
}

/** The most groomers of a shed and pumps of a pump house (GroomCapacityRules.MaxGroomers, SnowCapacityRules.MaxPumps). */
export const OPS_UNITS_MAX = 4;
/** What one groomer does in a night on trails near the shed, hectares (GroomCapacityRules.NightHa). */
export const GROOMER_HA = 6;
/** What one pump feeds at PUMP_TEMP_C, hectares (SnowCapacityRules.PumpM2). */
export const PUMP_HA = 6;
export const PUMP_TEMP_C = -4;
/** A pump feeds its least at PUMP_WARM and warmer, its most at PUMP_COLD and colder. */
export const PUMP_WARM = 0;
export const PUMP_COLD = -8;
/** About where the snow guns stop at night with the default option (RunSnowRules.DefaultSnowmakingMarginC, 3.3). Only for the words. */
export const PUMP_STOP_C = 3;

/** What one pump feeds in this air, hectares (SnowCapacityRules.ColdFactor). */
export function pumpHaAt(airC: number): number {
  return PUMP_HA * Math.min(1.5, Math.max(0.5, 0.5 - airC / 8));
}

/** The grooming and snowmaking of one ski area (Entity.Null: of none), or null. */
export function operationsAreaOf(state: OperationsState | null | undefined, sign: Entity | null | undefined): OperationsArea | null {
  return state?.areas?.find((a) => sameEntity(a.sign, sign)) ?? null;
}

/** The area has a grooming shed and a pump house, on or off: the notice of the season without them is not about it. */
export function operationsReady(area: OperationsArea | null): boolean {
  return !!area && area.sheds + area.shedsOff > 0 && area.pumpHouses + area.pumpHousesOff > 0;
}

/** What snowmaking misses in this area: a pump house (on or off), or a trail with snowmaking on. null = nothing, or not known. */
export function snowmakingMisses(state: OperationsState | null | undefined, sign: Entity | null | undefined): "pump" | "guns" | null {
  if (!state || !state.needed || state.pumpBuy <= 0 || !sign) return null;
  const area = operationsAreaOf(state, sign);
  if (area && area.gunsCost >= 0 && !area.gunsSome) return "guns";
  if (!area || (!(area.gunsCost >= 0) && area.pumpHouses + area.pumpHousesOff === 0)) return "pump";
  return area.order.length === 0 ? "guns" : null;
}

/** The pump house's offer: the open groomed trails and cat tracks without snow guns, and whether none of the area's trails has any (a run area of an older city
 *  that makes snow counts as one that has). null = no offer. */
export function gunlessOffer(area: OperationsArea | null, runs: readonly RunRow[]): { trails: readonly RunRow[]; none: boolean } | null {
  if (!area || area.gunsCost < 0) return null;
  const byId = new Map(runs.map((r) => [entityId(r.entity), r]));
  return {
    trails: area.gunless.map((e) => byId.get(entityId(e))).filter((r): r is RunRow => !!r),
    none: !area.gunsSome && !runs.some((r) => sameEntity(r.sign, area.sign) && r.trailKind === TRAIL_KIND.Area && r.kind !== RUN_KIND.CatTrack && r.gunSpacingM > 0),
  };
}

/** The snowmaking order shows: a pump house stands there, and there is something to order. */
export function snowOrderShown(area: OperationsArea | null): area is OperationsArea {
  return !!area && area.pumpHouses + area.pumpHousesOff > 0 && area.order.length > 1;
}

/** The most trails the guest loss names in its tooltip. */
export const LOSS_NAMES_MAX = 6;

/** What missed grooming costs an area in guests shows: a loss and the trails it comes from (with or without a shed). */
export function guestLossShown(area: OperationsArea | null): area is OperationsArea {
  return !!area && area.guestLossPct > 0;
}

/** The word of a trail in the snowmaking order. The tooltip has the whole reason (RunList gunLineOf). */
export type OrderWord = "making" | "waiting" | "done" | "warm" | "off";
export const ORDER_WORDS: readonly OrderWord[] = ["making", "waiting", "done", "warm", "off"];

export function orderWord(live: RunLive | null | undefined): OrderWord {
  switch (live ? live.gunWhy : RUN_GUN_WHY.None) {
    case RUN_GUN_WHY.Making: return "making";
    case RUN_GUN_WHY.NoPump: return "waiting";
    case RUN_GUN_WHY.DepthReached: return "done";
    case RUN_GUN_WHY.TooWarm:
    case RUN_GUN_WHY.Held: return "warm";
    default: return "off";
  }
}

/** The fold id of a row (folds$ "buildings"): its entity. */
export function buildingFoldId(r: BuildingRow): string {
  return "b" + entityId(r.building);
}

/** Rows keyed by entity (the seat and parking joins). */
export function byEntity<T>(rows: readonly T[] | null | undefined, key: (r: T) => Entity): Map<string, T> {
  const m = new Map<string, T>();
  for (const r of rows ?? []) if (r) m.set(entityId(key(r)), r);
  return m;
}
