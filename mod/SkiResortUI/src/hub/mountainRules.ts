/*
 * src/hub/mountainRules.ts - the pure rules of the Overview's painted mountain (Mountain.tsx, mountainMotion.ts): where the chairs stand on a
 * rope, which layer the hour and the weather put over the picture, which lift is at fault. Tested by tools/test-hub-rules.js (T-mountain).
 * Units: rem in the picture's box MOUNTAIN_W x MOUNTAIN_H. C# sends the picture's points in 1/10,000 of its width and height.
 */
import { LIFT_CLOSED_WHY, LIFT_STATUS, SNOW_NOW } from "../bindings";
import type { LiftRow, MountainState, ResortLive } from "../bindings";
import { nightWhy } from "./hubRules";

/** The picture at text scale 1 (the panel's width). C# paints it at twice this size. */
export const MOUNTAIN_W = 440, MOUNTAIN_H = 240;
/** The box shows this much of its height, so three hints and the whole month fit under it: most of what is missing is sky. */
export const BOX_H = 220;
const BOX_AT = 0.8;
/** From this text scale on the box is a strip that shows the middle of the picture, or the page below it would have no room. */
export const STRIP_SCALE = 1.25, STRIP_H = 150;
/** Free sky over the ski area in every box, and where its top is without a lift (PrintRules.MountainSky). */
const TOP_AIR = 16, TOP_Y = 0.2 * 240;
const UNITS = 10000;

/** The panel's width at a text scale (hub.module.scss .panel), in rem. */
export function mountainWidth(scale: number): number {
  return MOUNTAIN_W * (1 / 3 + scale / 1.5) + 300 * (scale - 1);
}

/** The top of the ski area in the picture: its highest rope point. */
export function skiTop(m: MountainState): number {
  let y = MOUNTAIN_H;
  for (const l of m.lifts) for (let i = 1; i < l.pts.length; i += 3) y = Math.min(y, l.pts[i] / UNITS * MOUNTAIN_H);
  return y < MOUNTAIN_H ? Math.max(0, y) : TOP_Y;
}

/** The box: its height, the zoom of the picture in it and how far the picture is moved up. The top of the ski area stays in the box with some
 *  sky over it; a low strip loses the rest of the sky and the foreground. */
export function mountainBox(scale: number, top = TOP_Y): { h: number; zoom: number; up: number } {
  const zoom = mountainWidth(scale) / MOUNTAIN_W, full = MOUNTAIN_H * zoom;
  const h = scale < STRIP_SCALE ? BOX_H * zoom : STRIP_H;
  return { h, zoom, up: Math.max(0, Math.min((full - h) * (scale < STRIP_SCALE ? BOX_AT : 1), top * zoom - TOP_AIR)) };
}

/** The Overview shows the mountain while something stands on it, in winter and in summer. */
export function mountainOn(l: ResortLive | null, runs: number, lifts: number): boolean {
  return !!l && (runs > 0 || lifts > 0);
}

// ---- the rope -------------------------------------------------------------------------------------------------------------------------

/** A rope in the picture, from the base up: its points, the way to each along the rope, and whether each is seen (not behind a ridge). */
export interface Rope {
  x: number[];
  y: number[];
  seen: boolean[];
  at: number[];
  /** the direction to the side the chairs go up on */
  sideX: number;
  sideY: number;
}

/** The painter draws a rope straight past bends of less than this (rem): C# PrintRules.LiftStraightEm times the lift's type size, at half size.
 *  The rope here is the painted one, or the chairs would ride beside it. */
export const ROPE_TOL = 2.2 * 13 * 1.08 / 2;

/** Marks the points a line through `from` and `to` needs so that no point is further than `tol` from it. */
function thin(x: readonly number[], y: readonly number[], from: number, to: number, tol: number, keep: boolean[]): void {
  let worst = -1, far = tol;
  const dx = x[to] - x[from], dy = y[to] - y[from], len = Math.hypot(dx, dy);
  for (let i = from + 1; i < to; i++) {
    const d = len > 0 ? Math.abs((x[i] - x[from]) * dy - (y[i] - y[from]) * dx) / len : Math.hypot(x[i] - x[from], y[i] - y[from]);
    if (d > far) { far = d; worst = i; }
  }
  if (worst < 0) return;
  keep[worst] = true;
  thin(x, y, from, worst, tol, keep);
  thin(x, y, worst, to, tol, keep);
}

/** The rope of one lift (`pts`: x, y, seen for each station and tower), or null with fewer than two points. */
export function ropeOf(pts: readonly number[]): Rope | null {
  const n = Math.floor(pts.length / 3);
  if (n < 2) return null;
  const x: number[] = [], y: number[] = [], seen: boolean[] = [];
  for (let i = 0; i < n; i++) {
    x.push(pts[3 * i] / UNITS * MOUNTAIN_W);
    y.push(pts[3 * i + 1] / UNITS * MOUNTAIN_H);
    seen.push(pts[3 * i + 2] === 1);
  }
  const keep = x.map((_, i) => i === 0 || i === n - 1);
  thin(x, y, 0, n - 1, ROPE_TOL, keep);
  // where the rope goes behind a ridge stays a point of it, moved onto the straight line
  for (let a = 0, b = 1; b < n; b++) {
    if (!keep[b]) continue;
    const dx = x[b] - x[a], dy = y[b] - y[a], len2 = Math.max(dx * dx + dy * dy, 1e-4);
    for (let i = a + 1, u = 0; i < b; i++) {
      if (seen[i] === seen[i - 1] && seen[i] === seen[i + 1]) continue;
      u = Math.min(1, Math.max(u, ((x[i] - x[a]) * dx + (y[i] - y[a]) * dy) / len2));
      x[i] = x[a] + dx * u;
      y[i] = y[a] + dy * u;
      keep[i] = true;
    }
    a = b;
  }
  const rope: Rope = { x: [], y: [], seen: [], at: [], sideX: 0, sideY: 0 };
  for (let i = 0; i < n; i++) {
    if (!keep[i]) continue;
    const k = rope.x.length;
    rope.at.push(k === 0 ? 0 : rope.at[k - 1] + Math.hypot(x[i] - rope.x[k - 1], y[i] - rope.y[k - 1]));
    rope.x.push(x[i]);
    rope.y.push(y[i]);
    rope.seen.push(seen[i]);
  }
  const dx = x[n - 1] - x[0], dy = y[n - 1] - y[0], len = Math.hypot(dx, dy);
  rope.sideX = len > 0 ? -dy / len : 1;
  rope.sideY = len > 0 ? dx / len : 0;
  return rope;
}

export function ropeLength(r: Rope): number {
  return r.at[r.at.length - 1];
}

/** How far a chair stands beside the rope. */
const SIDE = 2;

/** Where a chair is: `turn` counts whole ways, 0..1 up on one side, 1..2 down on the other. A tram cabin (`side` given) keeps its side. */
export function chairAt(r: Rope, turn: number, side = 0): { x: number; y: number; seen: boolean } {
  const u = ((turn % 2) + 2) % 2;
  const s = (u < 1 ? u : 2 - u) * ropeLength(r);
  let i = 0;
  while (i < r.at.length - 2 && r.at[i + 1] < s) i++;
  const span = r.at[i + 1] - r.at[i], f = span > 0 ? (s - r.at[i]) / span : 0;
  const off = (side !== 0 ? side : u < 1 ? 1 : -1) * SIDE;
  return {
    x: r.x[i] + (r.x[i + 1] - r.x[i]) * f + r.sideX * off,
    y: r.y[i] + (r.y[i + 1] - r.y[i]) * f + r.sideY * off,
    seen: r.seen[i] && r.seen[i + 1],
  };
}

/** The shift of a chair's middle, as the inline transform (the box of .mtChair stands around its zero point). */
export function chairStyle(x: number, y: number): string {
  return `translate3d(${x.toFixed(2)}rem, ${y.toFixed(2)}rem, 0)`;
}

/** The side a tram cabin keeps; a chair changes it at the stations. */
export function sideOf(tram: boolean, i: number): number {
  return !tram ? 0 : i % 2 === 0 ? 1 : -1;
}

// ---- the chairs ------------------------------------------------------------------------------------------------------------------------

export const CHAIRS_MAX = 40;
/** The rope between two chairs on one side when the picture has room for all (rem). */
const CHAIR_GAP = 20;

/** Chairs per lift: two on a tram, else by the rope's length, at least two, at most CHAIRS_MAX together. More than CHAIRS_MAX / 2 lifts: the
 *  shortest ones get none. */
export function chairCounts(lengths: readonly number[], trams: readonly boolean[]): number[] {
  const order = lengths.map((_, i) => i).sort((a, b) => lengths[b] - lengths[a] || a - b).slice(0, CHAIRS_MAX / 2);
  const count = lengths.map(() => 0);
  let left = CHAIRS_MAX, long = 0;
  for (const i of order) { count[i] = 2; left -= 2; if (!trams[i]) long += lengths[i]; }
  if (long <= 0) return count;
  const share = Math.min(1, left / Math.max(1, order.reduce((s, i) => s + (trams[i] ? 0 : Math.max(0, wanted(lengths[i]) - 2)), 0)));
  for (const i of order) if (!trams[i]) count[i] += 2 * Math.floor(Math.max(0, wanted(lengths[i]) - 2) * share / 2);
  return count;
}

function wanted(length: number): number {
  return 2 * Math.max(1, Math.round(length / CHAIR_GAP));
}

/** The picture's pace: a chair goes up in an eighth of the real ride. All lifts share it, so a fast lift still passes a slow one. */
const PACE = 8;

/** Seconds for one way in the picture. */
export function wayS(l: LiftRow | null): number {
  const ride = l && l.rideTimeS > 0 ? l.rideTimeS : l && l.lengthM > 0 && l.speedMps > 0 ? l.lengthM / l.speedMps : 240;
  return Math.max(4, ride / PACE);
}

// ---- the state ------------------------------------------------------------------------------------------------------------------------

type LiftWhy = { closed: boolean; closedWhy: number } | null | undefined;

/** The lift is broken, so it gets the red lamp: no power (not on a lift that is closed for the night anyway), a gap in the line, chairs
 *  that hang still, a slide's debris, a ruined station. */
export function liftFaulty(l: LiftRow | null, why: LiftWhy): boolean {
  if (!l) return false;
  if (l.status === LIFT_STATUS.SectionMissing || l.status === LIFT_STATUS.ChairsStopped || l.status === LIFT_STATUS.Destroyed) return true;
  if (l.status === LIFT_STATUS.NoPower) return !(why && !why.closed && nightWhy(why.closedWhy));
  return !!why && (why.closedWhy === LIFT_CLOSED_WHY.Debris || why.closedWhy === LIFT_CLOSED_WHY.Destroyed);
}

/** A storm lies over the mountain: it holds a lift, or it snows hard at the top. */
export function mountainStorm(l: ResortLive | null, whys: readonly LiftWhy[]): boolean {
  return (!!l && !!l.snowReport && l.snowReport.summitSnowNow === SNOW_NOW.Heavy) || whys.some((w) => !!w && w.closedWhy === LIFT_CLOSED_WHY.Storm);
}

/** The painted parts of a rope as lines to lay over it: start, length (rem) and turn (degrees) of each part that is seen. */
export function ropeLines(r: Rope): { x: number; y: number; w: number; deg: number }[] {
  const out: { x: number; y: number; w: number; deg: number }[] = [];
  for (let i = 0; i + 1 < r.x.length; i++) {
    if (!r.seen[i] || !r.seen[i + 1]) continue;
    out.push({ x: r.x[i], y: r.y[i], w: r.at[i + 1] - r.at[i], deg: Math.atan2(r.y[i + 1] - r.y[i], r.x[i + 1] - r.x[i]) * 180 / Math.PI });
  }
  return out;
}

// ---- falling snow ---------------------------------------------------------------------------------------------------------------------

/** One flake: where it starts across the picture (0 to 1), how far it is on its way down now, its way's seconds, its drift and size (rem). */
export interface Flake { x: number; at: number; s: number; drift: number; size: number }

/** The flakes over the picture while it snows at the top: more and faster in heavy snow, none without. The same ones each time. */
export function flakesOf(snowNow: number): Flake[] {
  const n = snowNow === SNOW_NOW.Heavy ? 30 : snowNow === SNOW_NOW.Steady ? 24 : snowNow === SNOW_NOW.Light ? 20 : 0;
  const part = (i: number, k: number): number => (Math.sin((i + 1) * k) * 43758.5453 % 1 + 1) % 1;
  return Array.from({ length: n }, (_, i) => ({
    x: (i + part(i, 12.9898)) / n, at: part(i, 78.233), s: (n === 30 ? 9 : 13) * (0.8 + 0.5 * part(i, 37.719)), drift: 6 + 16 * part(i, 93.989), size: 1.3 + 1.1 * part(i, 54.123),
  }));
}

/** Where a flake is after `turn` whole ways (its own `at` included). It fades in above the picture's top and is gone below its foot. */
export function flakeAt(f: Flake, turn: number): { x: number; y: number } {
  const u = ((turn % 1) + 1) % 1;
  return { x: f.x * (MOUNTAIN_W + 20) - 10 - f.drift * u, y: -6 + (MOUNTAIN_H + 12) * u };
}

// ---- the light ------------------------------------------------------------------------------------------------------------------------

/** The light over the picture by the game's hour of the day (cs2/bindings LightingState: Dawn, Sunrise, Day, Sunset, Dusk, Night), 0 to 1. */
export function mountainLight(state: number): { warm: number; night: number; lamps: boolean } {
  switch (state) {
    case 0: case 4: return { warm: 0.9, night: 0.32, lamps: true };
    case 1: case 3: return { warm: 1, night: 0, lamps: false };
    case 5: return { warm: 0, night: 1, lamps: true };
    default: return { warm: 0, night: 0, lamps: false };
  }
}

/** The lamps of the night: each station that is seen, and the lodges (x, y in rem). */
export function lampsOf(m: MountainState): { x: number; y: number }[] {
  const out: { x: number; y: number }[] = [];
  for (const l of m.lifts) for (const k of [0, l.pts.length - 3]) if (k >= 0 && l.pts[k + 2] === 1) out.push({ x: l.pts[k] / UNITS * MOUNTAIN_W, y: l.pts[k + 1] / UNITS * MOUNTAIN_H });
  for (let i = 0; i + 1 < m.lodges.length; i += 2) out.push({ x: m.lodges[i] / UNITS * MOUNTAIN_W, y: m.lodges[i + 1] / UNITS * MOUNTAIN_H });
  return out;
}
