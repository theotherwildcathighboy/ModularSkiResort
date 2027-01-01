/*
 * src/hub/historyRules.ts - pure rules of the History view: the whole-city sum, the range windows, the month and season
 * buckets, the year-on-year headline and the axis scale. It has no React, no binding and no text. tools/test-history-rules.js holds its oracles.
 * Month keys are C# SkiMoneyRules.MonthKey (year x 12 + month 0..11). A season is 12 months, keyed by the year of its first month (SeasonKeyOf).
 * Months before the area existed and GAP months are empty buckets (`none`), never zeros. Sums leave out unknown (-1) parts. Season
 * averages leave out the month in progress and GAP months, so a season with missing months is not drawn as a slump.
 */
import { HISTORY_FLAG } from "../bindings";
import type { HistoryArea, SeasonWatchMonth } from "../bindings";

export type HistoryRange = "months12" | "seasonVs" | "bySeason";
export const HISTORY_RANGES: readonly HistoryRange[] = ["months12", "seasonVs", "bySeason"];


/** July as a calendar month 0..11 (C# SkiMoneyRules.SeasonFirstMonth 7, 1-based): a map with a December winter. */
export const SEASON_FIRST_MONTH0 = 6;

/** This map's first month of the season, from HistoryArea.seasonFirstMonth0 (C# SkiMoneyRules.SeasonFirstMonthOf). HistoryView sets it. */
let seasonFirstMonth0 = SEASON_FIRST_MONTH0;
export function setSeasonFirstMonth0(month0: number): void {
  seasonFirstMonth0 = Number.isInteger(month0) && month0 >= 0 && month0 <= 11 ? month0 : SEASON_FIRST_MONTH0;
}

const PARTIAL_BITS = HISTORY_FLAG.Partial | HISTORY_FLAG.Short | HISTORY_FLAG.SnapshotMissing | HISTORY_FLAG.SkiDaysPartial |
  HISTORY_FLAG.First | HISTORY_FLAG.Current;

export function yearOfKey(key: number): number {
  return Math.floor(key / 12);
}

/** Calendar month 0..11 of a key (Common.MONTH:<n> / Common.MONTH_SHORT:<n> index) */
export function monthOfKey(key: number): number {
  return key - yearOfKey(key) * 12;
}

export function seasonOf(key: number): number {
  return monthOfKey(key) >= seasonFirstMonth0 ? yearOfKey(key) : yearOfKey(key) - 1;
}

export function seasonFirstKey(season: number): number {
  return season * 12 + seasonFirstMonth0;
}

/** A season that starts in January is one calendar year: its name is "2037", not "2037/38". */
export function seasonIsOneYear(): boolean {
  return seasonFirstMonth0 === 0;
}

export function lastKeyOf(area: HistoryArea): number {
  return area.firstMonthKey + lengthOf(area) - 1;
}

/** Entries the area carries (the shortest array, so a malformed row never reads past an end) */
export function lengthOf(area: HistoryArea | null | undefined): number {
  if (!area) return 0;
  const a = area;
  return Math.min(a.flags.length, a.tourists.length, a.residents.length, a.skiDays.length, a.ticketIncome.length, a.lodgeIncome.length,
    a.passIncome.length, a.lessonIncome.length, a.liftCost.length, a.runCost.length, a.buildingsCost.length, a.wagesCost.length,
    a.attraction.length, a.snowPct.length, a.ticketsPaid.length);
}

/** One drawn bucket: a month or a season. Money in credits. Costs are positive. -1 = unknown where noted. */
export interface HistoryBucket {
  kind: "month" | "season";
  key: number;
  firstKey: number;
  lastKey: number;
  months: number;
  /** No data at all (a gap, or before the area existed): drawn empty */
  none: boolean;
  /** Empty because a month inside the area's range recorded nothing (GAP): drawn as a hatched band */
  gap: boolean;
  /** Empty because it lies after the area's last month (the rest of this season, "seasonVs") */
  future: boolean;
  /** 0 = the flows are sums. N > 0 = a season drawn as the monthly average over N whole months ("bySeason") */
  perMonth: number;
  /** Guests and net over the bucket's counted months (= guests / net for a sum, average x perMonth for a season average) */
  totalGuests: number;
  totalNet: number;
  current: boolean;
  /** Not a whole, measured month / season (drawn hollow) */
  partial: boolean;
  tourists: number;
  residents: number;
  guests: number;
  skiDays: number;
  ticketsPaid: number;
  ticketIncome: number;
  lodgeIncome: number;
  passIncome: number;
  lessonIncome: number;
  income: number;
  liftCost: number;
  runCost: number;
  /** Buildings + wages (the game's bill). -1 when neither is known */
  staffCost: number;
  costs: number;
  net: number;
  attraction: number;
  snowPct: number;
  /** Mean snow depth on the runs at the rolls, in cm. -1 = unknown (snow is shown only as depth and coverage together) */
  snowDepthCm: number;
}

interface Acc {
  months: number; current: boolean; partial: boolean;
  tourists: number; residents: number; skiDays: number; skiKnown: number; ticketsPaid: number;
  ticketIncome: number; lodgeIncome: number; passIncome: number; lessonIncome: number; liftCost: number; runCost: number;
  staff: number; staffKnown: number; attr: number; attrKnown: number; snow: number; snowKnown: number; depth: number; depthKnown: number;
}

function acc(): Acc {
  return { months: 0, current: false, partial: false, tourists: 0, residents: 0, skiDays: 0, skiKnown: 0, ticketsPaid: 0, ticketIncome: 0,
    lodgeIncome: 0, passIncome: 0, lessonIncome: 0, liftCost: 0, runCost: 0, staff: 0, staffKnown: 0, attr: 0, attrKnown: 0, snow: 0, snowKnown: 0,
    depth: 0, depthKnown: 0 };
}

const num = (v: number | undefined): number => (typeof v === "number" && Number.isFinite(v) ? v : 0);

/** The depth of entry i, -1 when unknown. It is not part of lengthOf. A short or missing snowDepthCm array reads unknown and never cuts
 *  the money and guest series. */
export function depthAt(area: HistoryArea, i: number): number {
  const d = area.snowDepthCm ? area.snowDepthCm[i] : undefined;
  return typeof d === "number" && Number.isFinite(d) && d >= 0 ? d : -1;
}

function addMonth(a: Acc, area: HistoryArea, i: number): void {
  const f = area.flags[i] | 0;
  a.months++;
  if (f & HISTORY_FLAG.Current) a.current = true;
  if (f & PARTIAL_BITS) a.partial = true;
  a.tourists += Math.max(0, num(area.tourists[i]));
  a.residents += Math.max(0, num(area.residents[i]));
  a.ticketsPaid += Math.max(0, num(area.ticketsPaid[i]));
  if (area.skiDays[i] >= 0) { a.skiDays += area.skiDays[i]; a.skiKnown++; }
  // A term below 0 is unknown and reads 0, as in C# HubRules.NetMonth (sum of max(0, term))
  a.ticketIncome += Math.max(0, num(area.ticketIncome[i]));
  a.lodgeIncome += Math.max(0, num(area.lodgeIncome[i]));
  a.passIncome += Math.max(0, num(area.passIncome[i]));
  a.lessonIncome += Math.max(0, num(area.lessonIncome[i]));
  a.liftCost += Math.max(0, num(area.liftCost[i]));
  a.runCost += Math.max(0, num(area.runCost[i]));
  const b = area.buildingsCost[i], w = area.wagesCost[i];
  if (b >= 0 || w >= 0) { a.staff += Math.max(0, b) + Math.max(0, w); a.staffKnown++; }
  if (b < 0 || w < 0) a.partial = true;
  if (area.attraction[i] >= 0) { a.attr += area.attraction[i]; a.attrKnown++; }
  if (area.snowPct[i] >= 0) { a.snow += area.snowPct[i]; a.snowKnown++; }
  const d = depthAt(area, i);
  if (d >= 0) { a.depth += d; a.depthKnown++; }
}

function finish(kind: "month" | "season", key: number, firstKey: number, lastKey: number, a: Acc, expected: number): HistoryBucket {
  const income = a.ticketIncome + a.lodgeIncome + a.passIncome + a.lessonIncome;
  const staff = a.staffKnown > 0 ? a.staff : -1;
  const costs = a.liftCost + a.runCost + Math.max(0, staff);
  const guests = a.tourists + a.residents;
  return {
    kind, key, firstKey, lastKey, months: a.months, none: a.months === 0, gap: false, future: false, perMonth: 0, current: a.current,
    partial: a.months > 0 && (a.partial || a.months < expected),
    tourists: a.tourists, residents: a.residents, guests, skiDays: a.skiKnown > 0 ? a.skiDays : -1,
    ticketsPaid: a.ticketsPaid, ticketIncome: a.ticketIncome, lodgeIncome: a.lodgeIncome, passIncome: a.passIncome, lessonIncome: a.lessonIncome,
    income, liftCost: a.liftCost, runCost: a.runCost, staffCost: staff, costs, net: income - costs,
    attraction: a.attrKnown > 0 ? a.attr / a.attrKnown : -1, snowPct: a.snowKnown > 0 ? a.snow / a.snowKnown : -1,
    snowDepthCm: a.depthKnown > 0 ? a.depth / a.depthKnown : -1,
    totalGuests: guests, totalNet: income - costs,
  };
}

/** Sums the area's months [firstKey, lastKey] into one bucket (GAP and absent months count nothing). `expected` = the
 *  number of months in a whole bucket. A bucket with data for fewer months is partial: a season that the area entered or left partway
 *  is not whole. `skipCurrent` leaves the month in progress out (a season average counts whole months only). */
export function sumRange(area: HistoryArea, kind: "month" | "season", key: number, firstKey: number, lastKey: number, skipCurrent = false): HistoryBucket {
  const a = acc();
  const n = lengthOf(area);
  const lo = Math.max(firstKey, area.firstMonthKey), hi = Math.min(lastKey, area.firstMonthKey + n - 1);
  let gapSeen = false, currentSeen = false;
  for (let k = lo; k <= hi; k++) {
    const i = k - area.firstMonthKey;
    const f = area.flags[i] | 0;
    if (f & HISTORY_FLAG.Gap) { gapSeen = true; continue; }
    if (skipCurrent && (f & HISTORY_FLAG.Current)) { currentSeen = true; continue; }
    addMonth(a, area, i);
  }
  const b = finish(kind, key, firstKey, lastKey, a, lastKey - firstKey + 1);
  b.gap = b.none && gapSeen;
  b.future = b.none && firstKey > area.firstMonthKey + n - 1;
  if (currentSeen) b.current = true;
  return b;
}

export function monthBuckets(area: HistoryArea, firstKey: number, lastKey: number): HistoryBucket[] {
  const out: HistoryBucket[] = [];
  for (let k = firstKey; k <= lastKey; k++) out.push(sumRange(area, "month", k, k, k));
  return out;
}

/** One July-June season as the monthly average of its whole months with data. It leaves out the month in progress and GAP
 *  months. Flows, costs and the net are the season's sums over those months, divided by their count (perMonth). Ski
 *  days are their sum divided by the number of months that know them. Attraction and snow are the mean. totalGuests / totalNet keep
 *  the sums. No whole month: empty. */
export function seasonAverage(area: HistoryArea, season: number): HistoryBucket {
  const b = sumRange(area, "season", season, seasonFirstKey(season), seasonFirstKey(season) + 11, true);
  if (b.none) return b;
  const m = b.months;
  let skiKnown = 0;
  const n = lengthOf(area);
  for (let k = Math.max(b.firstKey, area.firstMonthKey); k <= Math.min(b.lastKey, area.firstMonthKey + n - 1); k++) {
    const i = k - area.firstMonthKey;
    const f = area.flags[i] | 0;
    if (!(f & (HISTORY_FLAG.Gap | HISTORY_FLAG.Current)) && area.skiDays[i] >= 0) skiKnown++;
  }
  const per = (v: number): number => v / m;
  return {
    ...b, perMonth: m,
    tourists: per(b.tourists), residents: per(b.residents), guests: per(b.guests), skiDays: skiKnown > 0 ? b.skiDays / skiKnown : -1,
    ticketsPaid: per(b.ticketsPaid), ticketIncome: per(b.ticketIncome), lodgeIncome: per(b.lodgeIncome), passIncome: per(b.passIncome),
    lessonIncome: per(b.lessonIncome), income: per(b.income), liftCost: per(b.liftCost), runCost: per(b.runCost),
    staffCost: b.staffCost >= 0 ? per(b.staffCost) : -1, costs: per(b.costs), net: per(b.net),
  };
}

/** Is the range worth offering for this area? 12 months is always offered. The two season ranges need data in an earlier season */
export function rangeEnabled(area: HistoryArea | null, range: HistoryRange): boolean {
  if (range === "months12") return true;
  const n = lengthOf(area);
  if (!area || n === 0) return false;
  return area.firstMonthKey < seasonFirstKey(seasonOf(lastKeyOf(area)));
}

export function effectiveRange(area: HistoryArea | null, range: HistoryRange): HistoryRange {
  return rangeEnabled(area, range) ? range : "months12";
}

export function windowOf(area: HistoryArea | null, range: HistoryRange): HistoryBucket[] {
  const n = lengthOf(area);
  if (!area || n === 0) return [];
  const last = lastKeyOf(area);
  switch (effectiveRange(area, range)) {
    case "seasonVs": return monthBuckets(area, seasonFirstKey(seasonOf(last)), seasonFirstKey(seasonOf(last)) + 11);
    case "bySeason": {
      const out: HistoryBucket[] = [];
      for (let s = seasonOf(area.firstMonthKey); s <= seasonOf(last); s++) out.push(seasonAverage(area, s));
      return out;
    }
    default: return monthBuckets(area, last - 11, last);
  }
}

/** "seasonVs": last season's same 12 months (July-June), drawn gray behind this season's. null for the other ranges */
export function compareOf(area: HistoryArea | null, range: HistoryRange): HistoryBucket[] | null {
  if (!area || lengthOf(area) === 0 || effectiveRange(area, range) !== "seasonVs") return null;
  const s = seasonOf(lastKeyOf(area)) - 1;
  return monthBuckets(area, seasonFirstKey(s), seasonFirstKey(s) + 11);
}

/** The twelve months of the season before `season`, drawn gray behind it on the season page. null without a month of it. */
export function compareSeason(area: HistoryArea | null, season: number): HistoryBucket[] | null {
  if (!area) return null;
  const first = seasonFirstKey(season - 1);
  const b = monthBuckets(area, first, first + 11);
  return b.every((x) => x.none) ? null : b;
}

/** A line's points: `pick` of each bucket. A point is null where the line has none. That is an empty bucket, the month in progress (so
 *  the line ends at the last whole month), or an unknown value */
export function linePoints(buckets: readonly HistoryBucket[], pick: (b: HistoryBucket) => number): Array<number | null> {
  return buckets.map((b) => {
    if (b.none || (b.current && b.kind === "month")) return null;
    const v = pick(b);
    return typeof v === "number" && Number.isFinite(v) ? v : null;
  });
}

/** Whole city: the areas summed month by month over the union of their ranges (null without data). Flags: the OR of the
 *  months that have data, and GAP where none has. Attraction and snow (coverage, depth): the mean of the areas that know them.
 *  -1 parts stay -1 only when no area knows them (then SnapshotMissing / SkiDaysPartial mark the month). */
export function sumAreas(areas: readonly HistoryArea[]): HistoryArea | null {
  const rows = areas.filter((a) => a && lengthOf(a) > 0);
  if (rows.length === 0) return null;
  let first = Infinity, last = -Infinity;
  for (const a of rows) { first = Math.min(first, a.firstMonthKey); last = Math.max(last, lastKeyOf(a)); }
  const n = last - first + 1;
  const z = (): number[] => new Array<number>(n).fill(0);
  const out: HistoryArea = {
    sign: { index: 0, version: 0 }, firstMonthKey: first, seasonFirstMonth0: seasonFirstMonth0, flags: z(), tourists: z(), residents: z(), skiDays: z(), ticketsPaid: z(),
    ticketIncome: z(), lodgeIncome: z(), passIncome: z(), lessonIncome: z(), liftCost: z(), runCost: z(), buildingsCost: z(), wagesCost: z(),
    attraction: z(), snowPct: z(), snowDepthCm: z(),
  };
  for (let i = 0; i < n; i++) {
    const k = first + i;
    let flags = 0, has = 0, ski = 0, skiK = 0, bld = 0, bldK = 0, wag = 0, wagK = 0, attr = 0, attrK = 0, snow = 0, snowK = 0, depth = 0, depthK = 0;
    for (const a of rows) {
      const j = k - a.firstMonthKey;
      if (j < 0 || j >= lengthOf(a)) continue;
      const f = a.flags[j] | 0;
      if (f & HISTORY_FLAG.Gap) continue;
      has++;
      flags |= f;
      out.tourists[i] += num(a.tourists[j]); out.residents[i] += num(a.residents[j]); out.ticketsPaid[i] += num(a.ticketsPaid[j]);
      out.ticketIncome[i] += num(a.ticketIncome[j]); out.lodgeIncome[i] += num(a.lodgeIncome[j]); out.passIncome[i] += num(a.passIncome[j]);
      out.lessonIncome[i] += num(a.lessonIncome[j]); out.liftCost[i] += num(a.liftCost[j]); out.runCost[i] += num(a.runCost[j]);
      if (a.skiDays[j] >= 0) { ski += a.skiDays[j]; skiK++; } else flags |= HISTORY_FLAG.SkiDaysPartial;
      if (a.buildingsCost[j] >= 0) { bld += a.buildingsCost[j]; bldK++; } else flags |= HISTORY_FLAG.SnapshotMissing;
      if (a.wagesCost[j] >= 0) { wag += a.wagesCost[j]; wagK++; } else flags |= HISTORY_FLAG.SnapshotMissing;
      if (a.attraction[j] >= 0) { attr += a.attraction[j]; attrK++; }
      if (a.snowPct[j] >= 0) { snow += a.snowPct[j]; snowK++; }
      const d = depthAt(a, j);
      if (d >= 0) { depth += d; depthK++; }
    }
    if (has === 0) flags = HISTORY_FLAG.Gap;
    // First is per area. In a city sum it would mark every month in which an area started. Keep it only if every area starts there
    else if ((flags & HISTORY_FLAG.First) && rows.some((a) => a.firstMonthKey < k)) flags &= ~HISTORY_FLAG.First;
    out.flags[i] = flags;
    out.skiDays[i] = skiK > 0 ? ski : -1;
    out.buildingsCost[i] = bldK > 0 ? bld : -1;
    out.wagesCost[i] = wagK > 0 ? wag : -1;
    out.attraction[i] = attrK > 0 ? attr / attrK : -1;
    out.snowPct[i] = snowK > 0 ? snow / snowK : -1;
    out.snowDepthCm[i] = depthK > 0 ? depth / depthK : -1;
  }
  return out;
}

/** The guests of the newest month with this name (0..11), tourists and residents. Null: not on record in the last twelve months. */
export function guestSplit(area: HistoryArea | null, month: number): { tourists: number; residents: number } | null {
  const n = lengthOf(area);
  if (!area) return null;
  for (let i = n - 1; i >= 0 && i >= n - 12; i--) {
    if ((area.firstMonthKey + i) % 12 !== month) continue;
    return (area.flags[i] | 0) & HISTORY_FLAG.Gap ? null : { tourists: Math.max(0, num(area.tourists[i])), residents: Math.max(0, num(area.residents[i])) };
  }
  return null;
}

/** The headline pair: the last whole month (before the month in progress) and the same month a year earlier (null = no data then) */
export interface YearOnYear {
  now: HistoryBucket | null;
  before: HistoryBucket | null;
}

export function yearOnYear(area: HistoryArea | null): YearOnYear {
  const n = lengthOf(area);
  if (!area || n === 0) return { now: null, before: null };
  let key = lastKeyOf(area);
  if ((area.flags[n - 1] | 0) & HISTORY_FLAG.Current) key--;
  if (key < area.firstMonthKey) return { now: null, before: null };
  const now = sumRange(area, "month", key, key, key);
  const before = key - 12 >= area.firstMonthKey ? sumRange(area, "month", key - 12, key - 12, key - 12) : null;
  return { now: now.none ? null : now, before: before && !before.none ? before : null };
}

/** One season's totals, and the season before over the same months. The season in progress counts to its newest month. */
export interface SeasonTotals {
  /** The season key (the year of its first month). */
  season: number;
  /** The season from its first month to the newest on record, the month in progress included (sums). */
  now: HistoryBucket;
  /** The season's whole months (the month in progress left out). null = none yet. */
  nowWhole: HistoryBucket | null;
  /** The season before over the same calendar months as nowWhole. null = no data for all of them (a partial season does not compare). */
  before: HistoryBucket | null;
  /** The month with the most guests (the month in progress counts). null = none. */
  best: HistoryBucket | null;
  /** The first and the last month with a ski-day trip (its key). -1 = none. */
  firstTrips: number;
  lastTrips: number;
  /** The season's buildings and wages apart (the bucket has only their sum). -1 = unknown in every month. */
  buildings: number;
  wages: number;
}

/** The seasons an area has a month of, first and last. null without data. */
export function seasonsOf(area: HistoryArea | null): { first: number; last: number } | null {
  return area && lengthOf(area) > 0 ? { first: seasonOf(area.firstMonthKey), last: seasonOf(lastKeyOf(area)) } : null;
}

export function seasonTotals(area: HistoryArea | null, season: number): SeasonTotals | null {
  const n = lengthOf(area);
  if (!area || n === 0) return null;
  const first = seasonFirstKey(season);
  const last = Math.min(lastKeyOf(area), first + 11);
  if (last < first) return null;
  const now = sumRange(area, "season", season, first, last);
  if (now.none) return null;
  const wholeLast = ((area.flags[last - area.firstMonthKey] | 0) & HISTORY_FLAG.Current) ? last - 1 : last;
  const whole = wholeLast >= first ? sumRange(area, "season", season, first, wholeLast) : null;
  const nowWhole = whole && !whole.none ? whole : null;
  const prev = nowWhole ? sumRange(area, "season", season - 1, first - 12, wholeLast - 12) : null;
  const before = prev && nowWhole && !prev.none && prev.months >= nowWhole.months ? prev : null;
  let best: HistoryBucket | null = null, firstTrips = -1, lastTrips = -1;
  for (let k = Math.max(first, area.firstMonthKey); k <= last; k++) {
    const m = sumRange(area, "month", k, k, k);
    if (!m.none && (best === null || m.guests > best.guests)) best = m;
    if (!m.none && m.skiDays > 0) { if (firstTrips < 0) firstTrips = k; lastTrips = k; }
  }
  let buildings = 0, wages = 0, bKnown = 0, wKnown = 0;
  for (let k = Math.max(first, area.firstMonthKey); k <= last; k++) {
    const i = k - area.firstMonthKey;
    if ((area.flags[i] | 0) & HISTORY_FLAG.Gap) continue;
    if (area.buildingsCost[i] >= 0) { buildings += area.buildingsCost[i]; bKnown++; }
    if (area.wagesCost[i] >= 0) { wages += area.wagesCost[i]; wKnown++; }
  }
  return { season, now, nowWhole, before, best, firstTrips, lastTrips, buildings: bKnown > 0 ? buildings : -1, wages: wKnown > 0 ? wages : -1 };
}

/** The lift hours of a season (bindings.ts SeasonWatchMonth): the whole percent with no open trail, with a storm hold, without power or
 *  a complete lift, and the rest. C# leaves out the lifts the player closed. null = none counted. */
export function liftHours(watch: readonly SeasonWatchMonth[], season: number): { snowPct: number; stormPct: number; offPct: number; openPct: number } | null {
  const first = seasonFirstKey(season);
  let day = 0, snow = 0, storm = 0, off = 0;
  for (const m of watch) if (m.key >= first && m.key < first + 12) { day += m.dayMin; snow += m.snowMin; storm += m.stormMin; off += m.offMin; }
  if (!(day > 0)) return null;
  const [snowPct, stormPct, offPct, openPct] = sharesPct([snow, storm, off, Math.max(0, day - snow - storm - off)]);
  return { snowPct, stormPct, offPct, openPct };
}

/** The months of a finding (bits 0..11 = January..) in the season's order: one, two, a run without a gap, else (and for all twelve) their number. */
export function monthSpan(mask: number): { kind: "one" | "two" | "run" | "count"; a: number; b: number; n: number } {
  const m: number[] = [];
  for (let i = 0; i < 12; i++) if (mask & (1 << ((seasonFirstMonth0 + i) % 12))) m.push(i);
  const month = (i: number): number => (seasonFirstMonth0 + i) % 12;
  const n = m.length, a = n > 0 ? month(m[0]) : -1, b = n > 0 ? month(m[n - 1]) : -1;
  return { kind: n <= 1 ? "one" : n === 2 ? "two" : n < 12 && m[n - 1] - m[0] === n - 1 ? "run" : "count", a, b, n };
}

/** Whole percents of each part (largest remainder, so they add up to 100; ties go to the earlier part). Parts below 0 read 0.
 *  All 0: all 0. */
export function sharesPct(values: readonly number[]): number[] {
  const v = values.map((x) => (Number.isFinite(x) && x > 0 ? x : 0));
  const total = v.reduce((a, b) => a + b, 0);
  if (!(total > 0)) return v.map(() => 0);
  const raw = v.map((x) => (x * 100) / total);
  const out = raw.map((x) => Math.floor(x));
  let left = 100 - out.reduce((a, b) => a + b, 0);
  const order = raw.map((x, i) => ({ i, r: x - Math.floor(x) })).sort((a, b) => b.r - a.r || a.i - b.i);
  for (let j = 0; left > 0 && j < order.length; j++, left--) out[order[j].i]++;
  return out;
}

export function pctChange(now: number | null | undefined, before: number | null | undefined): number | null {
  if (typeof now !== "number" || typeof before !== "number" || !Number.isFinite(now) || !Number.isFinite(before) || before <= 0) return null;
  return Math.round(((now - before) / before) * 100);
}

/** The headline's year-on-year change in money: now - before, or null without both months */
export function netChange(y: YearOnYear): number | null {
  return y.now && y.before ? y.now.net - y.before.net : null;
}

const NICE = [1, 2, 2.5, 5, 10], NICE_FINE = [1, 1.2, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10];

/** The scale's end for a largest value `v`. `fine` = more steps, so the bars fill more of one large chart (132,000 ends at 150,000, not 200,000). */
export function niceMax(v: number, fine = false): number {
  if (!(v > 0) || !Number.isFinite(v)) return 1;
  const p = Math.pow(10, Math.floor(Math.log10(v)));
  for (const m of fine ? NICE_FINE : NICE) if (m * p >= v - 1e-9) return m * p;
  return 10 * p;
}

export const YEAR_H_MIN = 110, YEAR_H_MAX = 230;

/** The plot height (rem) of the season page's year chart: what the first page has left beside the blocks that fit it with the chart at its
 *  least height. The findings always count, then the totals, then the skiing. The text heights are the hub's own (a row = its padding + a
 *  130 % line at `fs`), as Gameface draws them, a little taller than the harness: a wrong one moves a block to the next page and cuts nothing. `room` = the page (viewRoom$). */
export function yearChartHeight(room: number, fs: number, scope: boolean, findings: number, skiRows: number, links = 0): number {
  const k = fs + 1.15 * Math.max(0, fs - 1);   // how the hub's text sizes grow with the text scale
  const row = 12.5 + 18.5 * k;
  let left = room - (scope ? 38 + 31 * k : 20 + 17 * k) - 36 * k - 10 - links * row - (findings > 0 ? row + findings * (11 + 38 * k) : 0);
  for (const b of [4 * row, (1 + skiRows) * row]) {
    if (left - b < YEAR_H_MIN) break;
    left -= b;
  }
  return Math.round(Math.max(YEAR_H_MIN, Math.min(YEAR_H_MAX, left)));
}

export function bucketAt(x: number, count: number): number {
  if (!(count > 0) || !(x >= 0) || x > 1) return -1;
  return Math.min(count - 1, Math.floor(x * count));
}

export function labelStep(count: number, kind: "month" | "season"): number {
  if (kind === "season") return count <= 12 ? 1 : Math.ceil(count / 12);
  if (count <= 12) return 1;
  if (count <= 24) return 3;
  return 6;
}
