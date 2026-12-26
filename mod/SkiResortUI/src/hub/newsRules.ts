/*
 * src/hub/newsRules.ts - the news (binding `news`): which entries the hub draws, how many are new, and the ski season each stands under.
 * The season of an entry that is about a season is that season. Every other entry stands in the season of its month. Pure (test-hub-rules T-news).
 */
import { NEWS } from "../bindings";
import type { NewsRow } from "../bindings";
import { seasonOf } from "./historyRules";

const KNOWN: readonly number[] = Object.values(NEWS);

/** A later build's kinds have no text here. */
export function knownNews(rows: readonly NewsRow[]): readonly NewsRow[] {
  return rows.filter((n) => n && KNOWN.indexOf(n.kind) >= 0);
}

export function freshNews(rows: readonly NewsRow[]): number {
  return knownNews(rows).filter((n) => n.fresh).length;
}

export function newsSeason(n: NewsRow): number {
  return n.kind === NEWS.SeasonResult || n.kind === NEWS.Goals || n.kind === NEWS.Danger ? n.key : seasonOf(n.month);
}

export interface NewsSeason { season: number; rows: NewsRow[] }

/** The seasons with news, the newest first. The entries of a season keep their order (the newest first). */
export function newsSeasons(rows: readonly NewsRow[]): NewsSeason[] {
  const out: NewsSeason[] = [];
  for (const n of knownNews(rows)) {
    const season = newsSeason(n), at = out.find((x) => x.season === season);
    if (at) at.rows.push(n);
    else out.push({ season, rows: [n] });
  }
  return out.sort((a, b) => b.season - a.season);
}
