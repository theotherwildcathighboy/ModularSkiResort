/*
 * src/hub/starRules.ts - the pure rules of the resort stars (ResortStars.tsx) and of the season card (SeasonCard.tsx). What a star needs is C#'s
 * (ResortStarRules); here is only what of it the hub draws. The card's numbers come from the history rows and the watched months.
 * tools/test-hub-rules.js holds the oracles.
 */
import { SKI_DAY_LIMIT, STAR_NEED, sameEntity } from "../bindings";
import type { HistoryArea, RecordRow, ResortStarsArea, SeasonReportArea, SeasonWatchMonth, StarMonth, StarNeed, StarUse } from "../bindings";
import type { Entity } from "cs2/utils";
import { monthBuckets, seasonFirstKey, seasonTotals } from "./historyRules";
import type { HistoryBucket } from "./historyRules";
import { seasonAhead } from "./recordRules";

export const MAX_STARS = 5;
/** C# SpecialtyRules: MorePct, ExpertVerticalM, BigVerticalM, SmallVerticalM. */
export const SPECIALTY_PCT = 15, EXPERT_VERTICAL_M = 400, BIG_VERTICAL_M = 600, SMALL_VERTICAL_M = 200;
/** C# ResortStarRules: CountFromM, GoodMonthGuests of the fourth and of the fifth star, GuestGoal by star, LiftOpenPct, FullMaxPct. HotelWalkRules: WalkM. */
export const COUNT_FROM_M = 300, GOOD_GUESTS: readonly number[] = [300, 750], GUEST_GOALS: readonly number[] = [0, 1, 100, 250, 500, 1000], LIFT_OPEN_PCT = 80, FULL_MAX_PCT = 25, HOTEL_WALK_M = 900;
/** The hub shows so many of the open conditions, the others behind a click. */
export const NEEDS_SHOWN = 3;
/** The hint of the Overview that opens the season card (C# HiddenHintRules.IsId: small letters and digits). */
export const CARD_HINT = "seasoncard";

export function starsOf(rows: readonly ResortStarsArea[], sign: Entity | null): ResortStarsArea | null {
  return (sign && rows.find((r) => r && sameEntity(r.sign, sign))) || null;
}

/** What one more `part` (STAR_PART) does for the next star, and which star that is. null = nothing: no line about it. */
export function starUse(area: ResortStarsArea | null, part: number): { use: StarUse; star: number } | null {
  const use = area && area.stars < MAX_STARS ? area.uses.find((u) => u.part === part && KINDS.indexOf(u.need) >= 0) : undefined;
  return area && use ? { use, star: area.stars + 1 } : null;
}

/** What an open need of the next star has and wants, for a card's star line. */
export interface StarGain { kind: number; now: number; goal: number; star: number }

export function starGain(area: ResortStarsArea | null, ...parts: number[]): StarGain | null {
  for (const part of parts) {
    const u = starUse(area, part);
    if (u) return { kind: u.use.need, now: u.use.now, goal: u.use.goal, star: u.star };
  }
  return null;
}

/** The first star whose guests in one month the area did not reach yet. The next star may wait for something else, so it can be a later one. Null: none is left. */
export function guestGain(area: ResortStarsArea | null): StarGain | null {
  const need = area ? area.needs.find((n) => n.kind === STAR_NEED.MonthGuests) : undefined;
  if (!area || !need) return null;
  for (let star = area.stars + 1; star <= MAX_STARS; star++)
    if (need.now < GUEST_GOALS[star]) return { kind: need.kind, now: need.now, goal: GUEST_GOALS[star], star };
  return null;
}

/** Five marks, true = earned. */
export function starMarks(stars: number): boolean[] {
  const n = Number.isFinite(stars) ? stars : 0;
  return [1, 2, 3, 4, 5].map((i) => i <= n);
}

const KINDS: readonly number[] = Object.values(STAR_NEED);
const COUNTED: readonly number[] = [STAR_NEED.Lift, STAR_NEED.Lodge, STAR_NEED.Trail];

/** A need with a number to reach. One ski school or one hotel is there or not, one lift is still "0 of 1". */
export function hasCount(kind: number, goal: number): boolean {
  return goal !== 1 || COUNTED.indexOf(kind) >= 0;
}

const known = (area: ResortStarsArea | null): StarNeed[] => (area ? area.needs.filter((n) => KINDS.indexOf(n.kind) >= 0) : []);

/** A thing that is there or not: its row says "None yet" instead of a number and a bar. */
export function isOneThing(n: StarNeed): boolean {
  return n.goal === 1 && n.monthsNeeded === 0;
}

/** How near a missing condition is, 0 to 1. One thing to build is near, whatever stands today. */
const nearness = (n: StarNeed): number => (isOneThing(n) && n.kind !== STAR_NEED.FirstGuest ? 0.8 : needShare(n));

/** What is still missing for the next star, the nearest first. A kind this build does not know draws nothing. */
export function missingNeeds(area: ResortStarsArea | null): StarNeed[] {
  return known(area).filter((n) => !n.done).map((n, i) => ({ n, i })).sort((a, b) => nearness(b.n) - nearness(a.n) || a.i - b.i).map((x) => x.n);
}

/** What the next star asks for and the area has. */
export function doneNeeds(area: ResortStarsArea | null): StarNeed[] {
  return known(area).filter((n) => n.done);
}

/** What made a month fall short of a good one, by weight. */
export type MonthWhy = "good" | "guests" | "lifts" | "full" | "fullTrails" | "fullLodges" | "fullLifts";
const FULL_WHY: Readonly<Record<number, MonthWhy>> = { [SKI_DAY_LIMIT.Runs]: "fullTrails", [SKI_DAY_LIMIT.Lodges]: "fullLodges", [SKI_DAY_LIMIT.Lifts]: "fullLifts" };
export function monthWhy(m: StarMonth, star: number): MonthWhy {
  if (m.good) return "good";
  if (m.guests < GOOD_GUESTS[star >= MAX_STARS ? 1 : 0]) return "guests";
  return m.open >= 0 && m.open < LIFT_OPEN_PCT ? "lifts" : FULL_WHY[m.fullBy] || "full";
}

/** The filled part of a need's bar, 0 to 1. A profit has twelve months to fill, then the money decides: 0 until it is above zero. */
export function needShare(n: StarNeed): number {
  if (n.done) return 1;
  const clamp = (x: number): number => (x > 0 ? Math.min(1, x) : 0);
  if (n.months < n.monthsNeeded) return clamp(n.months / n.monthsNeeded);
  return n.goal > 0 ? clamp(n.now / n.goal) : 0;
}

export interface SeasonCard {
  season: number;
  guests: number;
  net: number;
  /** Riders of the area's lifts. -1 = not known: the season began before its lifts were watched. */
  rides: number;
  best: HistoryBucket | null;
  /** The season before over the same months, its rides too. null = not known. */
  before: { guests: number; net: number; rides: number } | null;
  /** Guests above the best season so far. 0 = no record, or no season to beat. */
  record: number;
  /** Its full ski months (two or more) ended without a loss, and all their costs are on record. The goal NoLoss counts the same months. */
  noLoss: boolean;
  /** The months from the first to the last one with guests. */
  months: HistoryBucket[];
}

/** The riders of the months of `span`. The watch has no hole: it holds them all when it began by the first month with guests. */
function ridesOf(area: HistoryArea, watch: readonly SeasonWatchMonth[], span: HistoryBucket): number {
  const guests = monthBuckets(area, span.firstKey, span.lastKey).find((m) => !m.none && m.guests > 0);
  if (!guests || !watch.some((m) => m.key <= guests.key)) return -1;
  return watch.reduce((sum, m) => (m.key >= span.firstKey && m.key <= span.lastKey ? sum + Math.max(0, m.rides) : sum), 0);
}

/** The full ski months of `year`: those between its first and its last month with skiers. Two or more, on record with all their costs, none with a loss.
 *  A month that does not know its ski days (-1) has skiers when it has guests. */
function lossless(area: HistoryArea, year: readonly HistoryBucket[]): boolean {
  const at = (row: readonly number[], key: number): number => row[key - area.firstMonthKey];
  const ski = year.map((m) => !m.none && (at(area.skiDays, m.key) > 0 || (at(area.skiDays, m.key) < 0 && m.guests > 0)));
  const full = year.slice(ski.indexOf(true) + 1, Math.max(0, ski.lastIndexOf(true)));
  return full.length >= 2 && full.every((m) => !m.none && m.net >= 0 && at(area.buildingsCost, m.key) >= 0 && at(area.wagesCost, m.key) >= 0);
}

/** The card of one season, null without a guest in it. */
export function seasonCardOf(area: HistoryArea | null, season: number, watch: readonly SeasonWatchMonth[], records: readonly RecordRow[]): SeasonCard | null {
  const totals = seasonTotals(area, season);
  if (!area || !totals || !(totals.now.guests > 0)) return null;
  const first = seasonFirstKey(season);
  const year = monthBuckets(area, first, first + 11), withGuests = year.map((m) => !m.none && m.guests > 0);
  const months = year.slice(withGuests.indexOf(true), withGuests.lastIndexOf(true) + 1);
  return {
    season, guests: totals.now.guests, net: totals.now.net, rides: ridesOf(area, watch, totals.now), best: totals.best,
    before: totals.before ? { guests: totals.before.guests, net: totals.before.net, rides: ridesOf(area, watch, totals.before) } : null,
    record: seasonAhead(records, area.sign, season, totals.now.guests),
    noLoss: lossless(area, year), months,
  };
}

const guestsOf = (area: HistoryArea | null, season: number): number => {
  const x = seasonTotals(area, season);
  return x ? Math.round(x.now.guests) : 0;
};

/** The season whose card waits on the Overview (C# SeasonReportRules.CardSeason) and its guests. `running` = the next one runs already. null = none. */
export function cardSeason(area: HistoryArea | null, report: SeasonReportArea | null): { season: number; guests: number; running: boolean } | null {
  if (!report || report.card < 0) return null;
  const guests = guestsOf(area, report.card);
  return guests > 0 ? { season: report.card, guests, running: report.season > report.card } : null;
}
