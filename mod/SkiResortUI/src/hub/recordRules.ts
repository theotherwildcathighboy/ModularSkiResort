/*
 * src/hub/recordRules.ts - the books of records (binding `records`): which rows the Records block shows and in what order.
 * A ski area shows its own book, the whole city the best of all areas, both the avalanches outside the ski areas. The number of first rows stays the
 * same when a kind has no value yet: the next one takes its place.
 * Pure (test-hub-rules T-record).
 */
import type { Name } from "cs2/l10n";
import type { Entity } from "cs2/utils";
import { RECORD, sameEntity } from "../bindings";
import type { NewsRow, RecordRow } from "../bindings";
import { seasonOf } from "./historyRules";

const ORDER: readonly number[] = [
  RECORD.BusiestDay, RECORD.SeasonGuests, RECORD.Rides, RECORD.Depth, RECORD.NoInjury, RECORD.Avalanche, RECORD.AvalanchesDay, RECORD.BuildingsLost,
  RECORD.SeasonNet, RECORD.Line, RECORD.Vertical, RECORD.NewSnow, RECORD.SeasonMonths,
  RECORD.CloseCall, RECORD.BlastedAvalanche, RECORD.AvalancheCost, RECORD.TreesLost,
];

/** Rows in sight when the block opens, and how many of them can be of avalanches. The rest is under More. */
export const FIRST_RECORDS = 8, FIRST_AVALANCHES = 3;

/** The kinds whose date is a season, not a month. */
export const OF_SEASON: readonly number[] = [RECORD.SeasonGuests, RECORD.SeasonNet, RECORD.SeasonMonths];

/** Its news line has the sign of an avalanche, not the trophy. */
const OF_AVALANCHES: readonly number[] = [RECORD.Avalanche, RECORD.AvalanchesDay, RECORD.BuildingsLost, RECORD.TreesLost, RECORD.AvalancheCost, RECORD.BlastedAvalanche, RECORD.CloseCall];
export const ofAvalanches = (kind: number): boolean => OF_AVALANCHES.indexOf(kind) >= 0;

/** The value is an avalanche's size, and the most snow is the record (C# SkiRecordRules.ByVolume). */
export const bySnow = (kind: number): boolean => kind === RECORD.Avalanche || kind === RECORD.BlastedAvalanche || kind === RECORD.CloseCall;

/** C# SkiRecordRules.Beats: without a volume an avalanche loses to one of its size or larger that has one. */
function beats(a: RecordLine, b: RecordLine): boolean {
  const v = a.row.volume, w = b.row.volume;
  if (!bySnow(a.row.kind) || !(v > 0)) return a.value > b.value;
  return !(w > 0) ? a.value >= b.value : v > w || (v === w && a.value > b.value);
}

const YD3 = 1.3079506;
/** The snow of an avalanche as shown: m³ or yd³ with three digits that count, because it is an estimate. */
export function snowVolume(m3: number, imperial: boolean): number {
  const v = Math.max(1, m3 * (imperial ? YD3 : 1)), step = Math.pow(10, Math.max(0, Math.floor(Math.log10(v)) - 2));
  return Math.round(v / step) * step;
}

/** `now`: the run without an injured skier still goes on. */
export interface RecordLine { row: RecordRow; value: number; now: boolean }

export interface RecordBook { top: RecordLine[]; more: RecordLine[]; outside: RecordLine[] }

const sameSlide = (a: RecordRow, b: RecordRow): boolean =>
  sameEntity(a.sign, b.sign) && a.month === b.month && a.value === b.value && a.extra === b.extra && a.volume === b.volume;

const isCity = (r: RecordRow): boolean => r.sign.index === 0;

const NO_NAME = { __Type: "names.CustomName", name: "" } as Name;

/** What a click on the name under a record goes to, "" = nothing: no name, or a place outside the ski areas. */
export function recordLink(r: RecordRow): "skier" | "lift" | "trail" | "" {
  if (r.subject.index === 0 || isCity(r)) return "";
  return r.kind === RECORD.Vertical ? "skier" : r.name === "" ? "" : r.kind === RECORD.Line ? "lift" : ofAvalanches(r.kind) ? "trail" : "";
}

/** The skier of a record's news line, null when it is another record, or the book has a better skier by now, or the citizen is gone. */
export function skierOfNews(n: NewsRow, rows: readonly RecordRow[]): Name | null {
  const row = rows.find((r) => sameEntity(r.sign, n.sign) && sameEntity(r.subject, n.subject) && r.kind === n.key % 32);
  return row && recordLink(row) === "skier" ? row.skier : null;
}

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
      if (l.value > 0 && (!best || beats(l, best))) best = l;
    }
    if (best) out.push(best);
  }
  return out;
}

/** `sign`: one ski area, null = the best of all. `nowKey`: the month in progress. */
export function recordBook(rows: readonly RecordRow[], sign: Entity | null, nowKey: number): RecordBook {
  const all = linesOf(rows.filter((r) => r && !isCity(r) && (!sign || sameEntity(r.sign, sign))), nowKey);
  const largest = all.find((l) => l.row.kind === RECORD.Avalanche);
  const own = all.filter((l) => !(l.row.kind === RECORD.CloseCall && largest && sameSlide(l.row, largest.row)));   // the largest avalanche again
  const top: RecordLine[] = [], more: RecordLine[] = [];
  let slides = 0;
  for (const l of own) {
    const slide = ofAvalanches(l.row.kind), first = top.length < FIRST_RECORDS && !(slide && slides >= FIRST_AVALANCHES);
    (first ? top : more).push(l);
    if (first && slide) slides++;
  }
  return { top, more, outside: linesOf(rows.filter((r) => r && isCity(r)), nowKey) };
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
  return { sign: n.sign, kind: n.key % 32, month: n.month, value: n.count, extra: n.total, volume: 0, before: 0, name: "", subject: n.subject, skier: NO_NAME };
}
