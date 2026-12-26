/*
 * src/hub/newsRules.ts - the news (binding `news`): which entries the hub draws, how many are new, and the ski season each stands under.
 * The season of an entry that is about a season is that season, but never one that had not begun. Every other entry stands in the season of its month.
 * Pure (test-hub-rules T-news).
 */
import { NEWS, sameEntity } from "../bindings";
import type { NewsRow, ResortRow } from "../bindings";
import { seasonOf } from "./historyRules";

const KNOWN: readonly number[] = Object.values(NEWS);

/** News of the city, not of a ski area. */
const OF_CITY: readonly number[] = [NEWS.FirstRide, NEWS.BuildingsNeeded, NEWS.TrailsLost];
/** The key is a ski season. */
const OF_SEASON: readonly number[] = [NEWS.SeasonResult, NEWS.Goals, NEWS.Danger, NEWS.NoPower];

type Areas = ReadonlyArray<Pick<ResortRow, "sign">>;

/** A later build's kinds have no text here. News of a ski area that is gone would read as another one's. */
export function knownNews(rows: readonly NewsRow[], areas: Areas): readonly NewsRow[] {
  return rows.filter((n) => n && KNOWN.indexOf(n.kind) >= 0 && (OF_CITY.indexOf(n.kind) >= 0 || areas.some((a) => sameEntity(a.sign, n.sign))));
}

export function freshNews(rows: readonly NewsRow[], areas: Areas): number {
  return knownNews(rows, areas).filter((n) => n.fresh).length;
}

/** A goal of a coming season can be reached before that season begins. */
export function newsSeason(n: NewsRow): number {
  return OF_SEASON.indexOf(n.kind) >= 0 ? Math.min(n.key, seasonOf(n.month)) : seasonOf(n.month);
}

export interface NewsSeason { season: number; rows: NewsRow[] }

/** The seasons with news, the newest first. The entries of a season keep their order (the newest first). */
export function newsSeasons(rows: readonly NewsRow[], areas: Areas): NewsSeason[] {
  const out: NewsSeason[] = [];
  for (const n of knownNews(rows, areas)) {
    const season = newsSeason(n), at = out.find((x) => x.season === season);
    if (at) at.rows.push(n);
    else out.push({ season, rows: [n] });
  }
  return out.sort((a, b) => b.season - a.season);
}

/** The fold of a season. The newest one keeps its state when the next season begins. */
export function newsFold(season: number, first: boolean): string {
  return first ? "now" : `s${season}`;
}

/** The open folds of the News page with every fold that has a new entry: the number on the link must be on the page. */
export function withFreshFolds(open: string, seasons: readonly NewsSeason[]): string {
  const ids = open === "" ? [] : open.split(",");
  seasons.forEach((s, i) => {
    const id = newsFold(s.season, i === 0);
    if (ids.indexOf(id) < 0 && s.rows.some((n) => n.fresh)) ids.push(id);
  });
  return ids.join(",");
}
