/*
 * src/hub/starRules.ts - the pure rules of the resort stars (ResortStars.tsx) and of the season card (SeasonCard.tsx). What a star needs is C#'s
 * (ResortStarRules); here is only what of it the hub draws. The card's numbers come from the history rows and the watched months.
 * tools/test-hub-rules.js holds the oracles.
 */
import { STAR_NEED, sameEntity } from "../bindings";
import type { HistoryArea, ResortStarsArea, SeasonReportArea, SeasonWatchMonth, StarNeed } from "../bindings";
import type { Entity } from "cs2/utils";
import { monthBuckets, seasonFirstKey, seasonTotals, seasonsOf, sumRange } from "./historyRules";
import type { HistoryBucket } from "./historyRules";

export const MAX_STARS = 5;
/** The hint of the Overview that opens the season card (C# HiddenHintRules.IsId: small letters and digits). */
export const CARD_HINT = "seasoncard";

export function starsOf(rows: readonly ResortStarsArea[], sign: Entity | null): ResortStarsArea | null {
  return (sign && rows.find((r) => r && sameEntity(r.sign, sign))) || null;
}

/** Five marks, true = earned. */
export function starMarks(stars: number): boolean[] {
  const n = Number.isFinite(stars) ? stars : 0;
  return [1, 2, 3, 4, 5].map((i) => i <= n);
}

const KINDS: readonly number[] = Object.values(STAR_NEED);

/** What is still missing for the next star. A kind this build does not know draws nothing. */
export function missingNeeds(area: ResortStarsArea | null): StarNeed[] {
  return area ? area.needs.filter((n) => !n.done && KINDS.indexOf(n.kind) >= 0) : [];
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
  /** Riders of the area's lifts. -1 = no month watched. */
  rides: number;
  best: HistoryBucket | null;
  /** The season before over the same months. null = not known. */
  before: { guests: number; net: number; rides: number } | null;
  /** Guests above the best season so far. 0 = no record, or no season to beat. */
  record: number;
  /** Every month with guests, three or more, ended without a loss. */
  noLoss: boolean;
  /** The months from the first to the last one with guests. */
  months: HistoryBucket[];
}

function ridesOf(watch: readonly SeasonWatchMonth[], season: number): number {
  const first = seasonFirstKey(season), rows = watch.filter((m) => m.key >= first && m.key < first + 12);
  return rows.length > 0 ? rows.reduce((sum, m) => sum + Math.max(0, m.rides), 0) : -1;
}

/** The card of one season, null without a guest in it. */
export function seasonCardOf(area: HistoryArea | null, season: number, watch: readonly SeasonWatchMonth[]): SeasonCard | null {
  const totals = seasonTotals(area, season), range = seasonsOf(area);
  if (!area || !totals || !range || !(totals.now.guests > 0)) return null;
  const first = seasonFirstKey(season);
  const year = monthBuckets(area, first, first + 11), withGuests = year.map((m) => !m.none && m.guests > 0);
  const months = year.slice(withGuests.indexOf(true), withGuests.lastIndexOf(true) + 1), known = months.filter((m) => !m.none);
  let most = 0;
  for (let s = range.first; s < season; s++) {
    const old = sumRange(area, "season", s, seasonFirstKey(s), seasonFirstKey(s) + 11);
    if (!old.none) most = Math.max(most, old.guests);
  }
  return {
    season, guests: totals.now.guests, net: totals.now.net, rides: ridesOf(watch, season), best: totals.best,
    before: totals.before ? { guests: totals.before.guests, net: totals.before.net, rides: ridesOf(watch, season - 1) } : null,
    record: most > 0 ? Math.max(0, totals.now.guests - most) : 0,
    noLoss: known.length >= 3 && known.every((m) => m.net >= 0), months,
  };
}

const guestsOf = (area: HistoryArea | null, season: number): number => {
  const x = seasonTotals(area, season);
  return x ? Math.round(x.now.guests) : 0;
};

/** The season whose card waits on the Overview, and its guests: the last one that is over, until a guest of the next one comes. null = none. */
export function cardSeason(area: HistoryArea | null, report: SeasonReportArea | null): { season: number; guests: number } | null {
  if (!report || report.over < 0) return null;
  const guests = guestsOf(area, report.over);
  return guests > 0 && !(report.season > report.over && guestsOf(area, report.season) > 0) ? { season: report.over, guests } : null;
}
