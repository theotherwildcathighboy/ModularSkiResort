/*
 * src/hub/goalRules.ts - the pure rules of the season goals (SeasonGoals.tsx). Which goals there are, when one is reached and what it brings is
 * C#'s (SeasonGoalRules); here is only what of it the hub draws. tools/test-hub-rules.js holds the oracles.
 */
import { SEASON_GOAL, sameEntity } from "../bindings";
import type { SeasonGoalRow, SeasonGoalsArea, SeasonWatchMonth } from "../bindings";
import type { Entity } from "cs2/utils";
import { seasonFirstKey } from "./historyRules";

/** More skiers in the next season for each goal reached, in percent (C# SeasonGoalRules.PerGoalPct). */
export const GOAL_PCT = 3;

const KINDS: readonly number[] = Object.values(SEASON_GOAL);

export function goalsOf(rows: readonly SeasonGoalsArea[], sign: Entity | null): SeasonGoalsArea | null {
  return (sign && rows.find((r) => r && sameEntity(r.sign, sign))) || null;
}

/** The rows this build can name. */
export function knownGoals(goals: readonly SeasonGoalRow[]): SeasonGoalRow[] {
  return goals.filter((g) => KINDS.indexOf(g.kind) >= 0);
}

export function reachedCount(goals: readonly SeasonGoalRow[]): number {
  return goals.filter((g) => g.reached).length;
}

/** A goal about what stands in the area. The others are about the guests, the lift hours and the money of a season. */
export function buildsNow(g: SeasonGoalRow): boolean {
  return g.kind <= SEASON_GOAL.Lifts || (g.kind >= SEASON_GOAL.Trails && g.kind <= SEASON_GOAL.Patrol);
}

/** The goals with the season's result so far for its money goals. C# counts their finished months only, because a month that runs has no result
 *  yet, and the season page beside them counts it. `net`: SeasonReportArea.net, null = not known or another season's. */
export function goalsWithNet(goals: readonly SeasonGoalRow[], net: number | null): SeasonGoalRow[] {
  return goals.map((g) => (net !== null && (g.kind === SEASON_GOAL.Profit || g.kind === SEASON_GOAL.Net) ? { ...g, now: net, holds: g.kind === SEASON_GOAL.Profit ? net > 0 : net >= g.goal } : g));
}

/** The filled part of a goal's bar, 0 to 1. A profit, a season without a loss or one with few avalanche months is either there or not. */
export function goalShare(g: SeasonGoalRow): number {
  if (g.holds || g.reached) return 1;
  if (g.kind === SEASON_GOAL.NoLoss || g.kind === SEASON_GOAL.Avalanches || !(g.goal > 0) || !(g.now > 0)) return 0;
  return Math.min(1, g.now / g.goal);
}

/** The goals of `season` for its card, and whether they are final. A season that is not over yet counts as things stand. null = none on record. */
export function cardGoals(area: SeasonGoalsArea | null, season: number): { goals: SeasonGoalRow[]; done: boolean[]; pct: number; final: boolean } | null {
  if (!area || (season !== area.season && season !== area.season - 1)) return null;
  const final = season !== area.season, goals = knownGoals(final ? area.last : area.goals);
  if (goals.length === 0) return null;
  const done = goals.map((g) => (final ? g.reached : g.holds || g.reached));
  return { goals, done, pct: GOAL_PCT * done.filter(Boolean).length, final };
}

/** The first month of the season with half of its lift hours or more without an open trail, -1 = none. */
export function snowShortMonth(watch: readonly SeasonWatchMonth[], season: number): number {
  const first = seasonFirstKey(season), m = watch.find((w) => w.key >= first && w.key < first + 12 && w.dayMin > 0 && 2 * w.snowMin >= w.dayMin);
  return m ? m.key : -1;
}
