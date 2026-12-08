/*
 * src/hub/buildingRules.ts - r30 buildings (contract 95, DECISIONS 821, OOUX-OBJECT-MAP V1): the pure rules of the Buildings view and tile.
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

/** What a row's fold holds: seats and car spaces for an own lodge (each only while C# lists that lodge there), the tier and fee for a merged
 *  building. A row with nothing to fold draws no chevron (a click only flies). */
export function buildingFold(r: BuildingRow, seat: LodgeSeatRow | null | undefined, parking: LodgeParkingRow | null | undefined): {
  seats: boolean; carSpaces: boolean; merged: boolean; any: boolean;
} {
  const lodge = r.kind === BUILDING_KIND.Lodge;
  const merged = r.kind === BUILDING_KIND.Merged;
  const seats = lodge && !!seat;
  const carSpaces = lodge && !!parking;
  return { seats, carSpaces, merged, any: seats || carSpaces || merged };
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
