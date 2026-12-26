/*
 * src/hub/recordRules.ts - the books of records (binding `records`): which rows the Records block shows and in what order.
 * A ski area shows its own book, the whole city the best of all areas, both the avalanches outside the ski areas. The number of first rows stays the
 * same when a kind has no value yet: the next one takes its place.
 * Pure (test-hub-rules T-record).
 */
import type { Entity } from "cs2/utils";
import { RECORD, sameEntity } from "../bindings";
import type { NewsRow, RecordRow } from "../bindings";
import { seasonOf } from "./historyRules";

const ORDER: readonly number[] = [
  RECORD.BusiestDay, RECORD.SeasonGuests, RECORD.Rides, RECORD.Depth, RECORD.Avalanche, RECORD.NoInjury,
  RECORD.SeasonNet, RECORD.Line, RECORD.Vertical, RECORD.NewSnow, RECORD.SeasonMonths, RECORD.AvalanchesDay, RECORD.BuildingsLost,
];

/** Rows in sight when the block opens, the rest is under More. */
export const FIRST_RECORDS = 6;

/** The kinds whose date is a season, not a month. */
export const OF_SEASON: readonly number[] = [RECORD.SeasonGuests, RECORD.SeasonNet, RECORD.SeasonMonths];

/** Its news line has the sign of an avalanche, not the trophy. */
export const ofAvalanches = (kind: number): boolean => kind === RECORD.Avalanche || kind === RECORD.AvalanchesDay || kind === RECORD.BuildingsLost;

/** `now`: the run without an injured skier still goes on. */
export interface RecordLine { row: RecordRow; value: number; now: boolean }

export interface RecordBook { top: RecordLine[]; more: RecordLine[]; outside: RecordLine[] }

const isCity = (r: RecordRow): boolean => r.sign.index === 0;

function lineOf(r: RecordRow, nowKey: number): RecordLine {
  const run = r.kind === RECORD.NoInjury ? nowKey - r.extra : 0, now = run > 0 && run >= r.value;
  return { row: r, value: now ? run : r.value, now };
}

function linesOf(rows: readonly RecordRow[], nowKey: number): RecordLine[] {
  const out: RecordLine[] = [];
  for (const kind of ORDER) {
    let best: RecordLine | null = null;
    for (const r of rows) {
      if (!r || r.kind !== kind) continue;
      const l = lineOf(r, nowKey);
      if (l.value > 0 && (!best || l.value > best.value || (l.value === best.value && kind === RECORD.Avalanche && r.extra > best.row.extra))) best = l;
    }
    if (best) out.push(best);
  }
  return out;
}

/** `sign`: one ski area, null = the best of all. `nowKey`: the month in progress. */
export function recordBook(rows: readonly RecordRow[], sign: Entity | null, nowKey: number): RecordBook {
  const own = linesOf(rows.filter((r) => r && !isCity(r) && (!sign || sameEntity(r.sign, sign))), nowKey);
  return { top: own.slice(0, FIRST_RECORDS), more: own.slice(FIRST_RECORDS), outside: linesOf(rows.filter((r) => r && isCity(r)), nowKey) };
}

/** The guests by which a season beats every other one in the area's book, 0 = it is not the best, or there is no other one. */
export function seasonAhead(rows: readonly RecordRow[], sign: Entity, season: number, guests: number): number {
  const best = rows.find((r) => r && r.kind === RECORD.SeasonGuests && sameEntity(r.sign, sign));
  if (!best) return 0;
  const other = seasonOf(best.month) === season ? best.before : best.value;
  return other > 0 ? Math.max(0, guests - other) : 0;
}

/** The record a news entry is about, as a row of the book. Its key is the season times 32 plus the kind (C# SkiRecordRules.NewsKey). */
export function recordOfNews(n: NewsRow): RecordRow {
  return { sign: n.sign, kind: n.key % 32, month: n.month, value: n.count, extra: n.total, before: 0, name: "" };
}
