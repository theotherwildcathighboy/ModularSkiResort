/*
 * src/hub/buildingRules.ts - the pure rules of the Buildings view and tile.
 * A row is a BuildingRow (bindings.ts); a lodge row joins its LodgeSeatRow / LodgeParkingRow by entity for the fold. Values only from
 * ../bindings (the hubRules purity rule; tools/test-hub-rules.js TB compiles this file and holds the literal oracles).
 */
import { BUILDING_KIND, BUILDING_STATE, entityId, sameEntity } from "../bindings";
import type { BuildingRow, LodgeParkingRow, LodgeSeatRow } from "../bindings";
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
 *  building. A row with nothing to fold draws no chevron (a click only flies). */
export function buildingFold(r: BuildingRow, seat: LodgeSeatRow | null | undefined, parking: LodgeParkingRow | null | undefined): {
  staff: boolean; seats: boolean; carSpaces: boolean; merged: boolean; any: boolean;
} {
  const lodge = r.kind === BUILDING_KIND.Lodge;
  const merged = r.kind === BUILDING_KIND.Merged;
  const seats = lodge && !!seat;
  const carSpaces = lodge && !!parking;
  const staff = !merged && r.jobs > 0;
  return { staff, seats, carSpaces, merged, any: staff || seats || carSpaces || merged };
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
