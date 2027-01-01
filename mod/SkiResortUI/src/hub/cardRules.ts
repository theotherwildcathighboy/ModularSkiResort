/*
 * src/hub/cardRules.ts - the numbers behind the short cards' pictures (pure, no React): the colors of an SVG, and the bars of a lift and a lodge.
 * An SVG attribute reads no variable, so each color is a copy of a token of hub.module.scss (test-hub-rules T-cards.1 compares them).
 */

import { OPEN_STATE } from "../bindings";
import type { BandShape } from "./units";

/** accent = --accentColorNormal, text = --normalTextColor, warn = --hubOnDarkCaution; the rest are the text color in parts. */
export const PIC_COLOR = {
  accent: "rgb(75, 195, 241)", text: "rgb(240, 251, 255)", warn: "rgb(255, 203, 0)",
  hill: "rgba(240, 251, 255, 0.1)", snow: "rgba(240, 251, 255, 0.5)", way: "rgba(240, 251, 255, 0.45)",
} as const;

/** A level's color on a picture, as its mark has it (--hubDiff*). */
export const LEVEL_COLOR: Readonly<Partial<Record<BandShape, string>>> = {
  flat: "rgb(170, 180, 190)", green: "rgb(76, 175, 80)", blue: "rgb(52, 120, 220)", black: "rgb(14, 14, 18)", dblack: "rgb(14, 14, 18)",
  euGreen: "rgb(76, 175, 80)", euBlue: "rgb(52, 120, 220)", euRed: "rgb(214, 48, 40)", euBlack: "rgb(14, 14, 18)", euRoute: "rgb(240, 130, 20)",
};

/** Both bars of a lift end here, or at the longer of the two times. */
const BAR_MIN = 10;

export interface LiftTimes { waitMin: number; rideMin: number; waitShare: number; rideShare: number }

/** The wait for the last skier in line and the ride, whole minutes and shares of one scale. Null: the ride or the capacity is not known. */
export function liftTimes(line: number, capacityPerHour: number, rideTimeS: number): LiftTimes | null {
  if (!(capacityPerHour > 0) || !(rideTimeS > 0) || !Number.isFinite(rideTimeS)) return null;
  const wait = Math.max(0, line) * 60 / capacityPerHour, ride = rideTimeS / 60, scale = Math.max(BAR_MIN, wait, ride);
  return { waitMin: Math.ceil(wait - 0.05) || 0, rideMin: Math.max(1, Math.round(ride)), waitShare: wait / scale, rideShare: ride / scale };
}

/** The guests of a month. tourists and residents -1 = not known. */
export interface GuestCount { guests: number; tourists: number; residents: number }
export interface GuestMonth extends GuestCount { month: number; /** The month that is still counting. */ now: boolean }

/** The bars of the Guests page, oldest first, at most four: the newest months with guests (ResortStarsArea.months, `split` from the history), the last month
 *  as the area counts it, and the month now. -1 = not counted. */
export function guestMonths(months: readonly { month: number; guests: number }[], month: number, now: GuestCount, lastMonth: GuestCount,
  split: (month: number) => { tourists: number; residents: number } | null): GuestMonth[] {
  const last = (month + 11) % 12, out: GuestMonth[] = [];
  for (const m of months) if (m.month !== month) out.push({ tourists: -1, residents: -1, ...split(m.month), month: m.month, guests: m.guests, now: false });
  if (lastMonth.guests > 0 && !out.some((m) => m.month === last)) out.push({ ...lastMonth, month: last, now: false });
  if (now.guests >= 0) out.push({ ...now, month, now: true });
  return out.slice(-4);
}

export interface MonthChart {
  /** share: the height of the bar. touristShare: how much of it are tourists, the rest are residents. -1 = not known. inside: see monthChart. */
  bars: (GuestMonth & { share: number; touristShare: number; inside: boolean })[];
  /** Where the star's need stands, -1 = there is none. */
  goal: number;
}

/** The heights of the bars and of the star's line, on one scale. inside: the line crosses the place above the bar, so the number stands in it. */
export function monthChart(months: readonly GuestMonth[], goal: number): MonthChart {
  const scale = Math.max(1, goal, ...months.map((m) => m.guests)), line = goal > 0 ? goal / scale : -1;
  return { goal: line, bars: months.map((m) => { const share = m.guests / scale, known = m.tourists >= 0 && m.residents >= 0 && m.tourists + m.residents > 0;
    return { ...m, share, touristShare: known ? m.tourists / (m.tourists + m.residents) : -1, inside: share >= 0.3 && line > share - 0.03 && line < share + 0.3 }; }) };
}

export interface TrailSnowBar { pct: number; share: number; /** OPEN_STATE, -1 = something else keeps the trail shut: the number alone. */ word: number; /** Where a closed trail opens, -1 = no mark. */ mark: number }

/** The bar of the snow on a trail. Null: nothing was measured, or the season is over. shut: closed by the player, a hazard or the night.
 *  openAt: hubRules.TRAIL_OPEN_SHARE_PCT. */
export function trailSnowBar(live: { snowPct: number; snowEstimated: boolean; openState: number }, shut: boolean, seasonOver: boolean, openAt: number): TrailSnowBar | null {
  if (live.snowEstimated || !(live.snowPct >= 0) || live.openState < 0 || (seasonOver && live.openState === OPEN_STATE.Closed)) return null;
  return { pct: live.snowPct, share: Math.min(1, live.snowPct / 100), word: shut ? -1 : live.openState, mark: live.openState === OPEN_STATE.Open ? -1 : openAt / 100 };
}

/** A lodge as its card needs it, from the hub's rows or from the facts of the building card. -1 = not known. */
export interface LodgeFacts {
  seats: number; inside: number; skiers: number;
  /** The most people of today and the minute of the day. */
  fullest: number; fullestMin: number;
  perMonth: number;
  /** Parking spaces within reach, counted only for a lodge with a road. */
  cars: number;
  /** No lift station is so near (m) that skiers come for lunch. -1 = one is, or the lodge has a road. */
  noLinkM: number;
}

export interface LodgeBar { skiers: number; others: number; over: number; peak: number; full: boolean; wasFull: boolean }

/** The bar of the seats: the skiers at lunch, the others, and whoever sits beyond the last seat, as shares. Null: the people inside are not known. */
export function lodgeBar(f: LodgeFacts): LodgeBar | null {
  if (!(f.seats > 0) || f.inside < 0) return null;
  const scale = Math.max(f.seats, f.inside), skiers = Math.max(0, Math.min(f.skiers, f.inside, f.seats)), seated = Math.min(f.inside, f.seats);
  const full = f.inside >= f.seats;
  return {
    skiers: skiers / scale, others: (seated - skiers) / scale, over: (f.inside - seated) / scale,
    peak: f.fullest > f.inside && f.fullestMin >= 0 ? Math.min(1, f.fullest / scale) : -1,
    full, wasFull: !full && f.fullest > f.seats && f.fullestMin >= 0,
  };
}

export interface AttractionBar {
  /** The points that the next star asks for. -1: every star has its points. */
  goal: number;
  /** The whole length of the parts, 0 to 1. */
  share: number;
  /** part = the index of HubRules.AttractionParts. icon: the piece is wide enough for its symbol. */
  parts: { part: number; points: number; from: number; share: number; icon: boolean }[];
  /** A star's points on the bar. */
  stars: { star: number; share: number }[];
  /** There is room for the number beside the last piece. */
  beside: boolean;
}

/** The bar ends at the points of the next star, so it grows toward it. goals: the points of the stars 2 and up. total < 0: not known yet. */
export function attractionBar(points: readonly number[], total: number, goals: readonly number[], max: number): AttractionBar {
  const goal = goals.find((g) => g > total) ?? -1, scale = goal > 0 ? goal : Math.max(max, total);
  const parts: AttractionBar["parts"] = [];
  let from = 0;
  points.forEach((p, part) => {
    if (!(p > 0) || total < 0) return;
    parts.push({ part, points: p, from: from / scale, share: p / scale, icon: p / scale >= 0.06 });
    from += p;
  });
  return { goal, share: from / scale, parts, stars: goals.map((g, i) => ({ star: i + 2, share: g / scale })).filter((s) => s.share <= 1), beside: total >= 0 && from / scale <= 0.66 };
}
