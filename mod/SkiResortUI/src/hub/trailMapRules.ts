/*
 * src/hub/trailMapRules.ts - pure display rules of the trail map (1.1 T6, contract 70) and the lift rows' "Last ride" clock.
 * The map draws C#'s map units (TRAIL_MAP_UNITS per side, north up). Everything here is pure: tools/test-hub-rules.js (T-map) holds its
 * literal oracles. Values only from ../bindings and ./units.
 * Colors: an SVG attribute takes no CSS variable, so the map's colors are literals here. Each one mirrors a hub.module.scss token, and
 * test-hub-rules checks that every MAP_COLOR value equals its token (MAP_COLOR_TOKEN), so the palette keeps one definition in effect.
 */
import { BAND, TRAIL_KIND, TRAIL_MAP_UNITS } from "../bindings";
import { EU_CLASS, euClassOf, isEuropean } from "./units";

/** The map's colors, each the value of the token named in MAP_COLOR_TOKEN (test-hub-rules T-map.1). */
export const MAP_COLOR = {
  flat: "rgba(170, 180, 190, 1)",
  green: "rgba(76, 175, 80, 1)",
  blue: "rgba(52, 120, 220, 1)",
  red: "rgba(214, 48, 40, 1)",
  route: "rgba(240, 130, 20, 1)",
  black: "rgba(14, 14, 18, 1)",
  paper: "rgba(232, 237, 242, 1)",
  lift: "rgba(64, 68, 78, 1)",
  thin: "rgba(150, 105, 60, 1)",
  icy: "rgba(120, 210, 250, 1)",
  edge: "rgba(255, 255, 255, 0.85)",
} as const;

export type MapColorKey = keyof typeof MAP_COLOR;

/** The token each MAP_COLOR value mirrors (hub.module.scss). */
export const MAP_COLOR_TOKEN: Readonly<Record<MapColorKey, string>> = {
  flat: "--hubDiffFlat",
  green: "--hubDiffGreen",
  blue: "--hubDiffBlue",
  red: "--hubDiffRed",
  route: "--hubDiffRoute",
  black: "--hubDiffBlack",
  paper: "--hubMapPaper",
  lift: "--hubMapLift",
  thin: "--hubMapThin",
  icy: "--hubMapIcy",
  edge: "--hubDiffEdge",
};

/** The hillshade digit of flat ground (C# TrailMapRules.ShadeFlat: floor(cos 45 degrees x 10)). */
export const SHADE_FLAT = 7;

/** The color of a run on the map: its band in the grading the player sees (North American: green, blue, black; European: the class of
 *  the band and its crux). Pending and cannot-be-rated runs draw flat gray. */
export function mapColorKey(band: number, scheme: number, gradePct: number): MapColorKey {
  if (!(band >= BAND.Flat && band <= BAND.DoubleBlack)) return "flat";
  if (isEuropean(scheme)) {
    switch (euClassOf(band, gradePct)) {
      case EU_CLASS.Green: return "green";
      case EU_CLASS.Blue: return "blue";
      case EU_CLASS.Red: return "red";
      case EU_CLASS.Black: return "black";
      case EU_CLASS.Route: return "route";
      default: return "flat";
    }
  }
  switch (band) {
    case BAND.Green: return "green";
    case BAND.Blue: return "blue";
    case BAND.Black:
    case BAND.DoubleBlack: return "black";
    default: return "flat";
  }
}

/** One hillshade rect: row r, columns c0 .. c1 - 1, one digit. */
export interface ShadeRun { r: number; c0: number; c1: number; d: number }

/** The hillshade as runs of equal digits per row, flat ground left out (the paper shows through). A string of the wrong length or a
 *  non-digit yields nothing for those cells. */
export function shadeRuns(shade: string, grid: number): ShadeRun[] {
  const out: ShadeRun[] = [];
  if (!shade || !(grid > 0) || shade.length < grid * grid) return out;
  for (let r = 0; r < grid; r++) {
    let c = 0;
    while (c < grid) {
      const d = shade.charCodeAt(r * grid + c) - 48;
      let e = c + 1;
      while (e < grid && shade.charCodeAt(r * grid + e) - 48 === d) e++;
      if (d >= 0 && d <= 9 && d !== SHADE_FLAT) out.push({ r, c0: c, c1: e, d });
      c = e;
    }
  }
  return out;
}

/** The fill of a hillshade digit: darker below flat (slopes away from the light), lighter above. */
export function shadeFill(d: number): string {
  if (d < SHADE_FLAT) return `rgba(40, 52, 70, ${((SHADE_FLAT - d) * 0.07).toFixed(2)})`;
  return `rgba(255, 255, 255, ${((d - SHADE_FLAT) * 0.3).toFixed(2)})`;
}

/** "x,y x,y ..." for an SVG polyline from flat (x, y) pairs. */
export function pointsAttr(pts: readonly number[]): string {
  const parts: string[] = [];
  for (let i = 0; i + 1 < pts.length; i += 2) parts.push(`${pts[i]},${pts[i + 1]}`);
  return parts.join(" ");
}

function lengths(pts: readonly number[]): number[] {
  const acc = [0];
  for (let i = 2; i + 1 < pts.length; i += 2) {
    acc.push(acc[acc.length - 1] + Math.hypot(pts[i] - pts[i - 2], pts[i + 1] - pts[i - 1]));
  }
  return acc;
}

function pointAt(pts: readonly number[], acc: readonly number[], d: number): [number, number] {
  const n = acc.length;
  if (n === 0) return [0, 0];
  if (d <= 0 || n === 1) return [pts[0], pts[1]];
  if (d >= acc[n - 1]) return [pts[2 * (n - 1)], pts[2 * (n - 1) + 1]];
  let k = 1;
  while (k < n && acc[k] < d) k++;
  const seg = acc[k] - acc[k - 1];
  const f = seg > 0 ? (d - acc[k - 1]) / seg : 0;
  return [pts[2 * (k - 1)] + (pts[2 * k] - pts[2 * (k - 1)]) * f, pts[2 * (k - 1) + 1] + (pts[2 * k + 1] - pts[2 * (k - 1) + 1]) * f];
}

/** The part of a spine between two shares of its length (permille, 0..1000), as flat (x, y) pairs. Empty for an empty range. */
export function subPolyline(pts: readonly number[], fromPm: number, toPm: number): number[] {
  const acc = lengths(pts);
  const total = acc[acc.length - 1] ?? 0;
  const a = Math.max(0, Math.min(1000, fromPm)) / 1000 * total;
  const b = Math.max(0, Math.min(1000, toPm)) / 1000 * total;
  if (!(b > a) || pts.length < 4) return [];
  const out: number[] = [...pointAt(pts, acc, a)];
  for (let k = 1; k < acc.length; k++) if (acc[k] > a && acc[k] < b) out.push(pts[2 * k], pts[2 * k + 1]);
  out.push(...pointAt(pts, acc, b));
  return out;
}

/** A natural trail's dashes: pieces `dash` long with `gap` between them, along the spine (map units). SVG dash arrays are left alone
 *  (not proven in Gameface), so the dashes are separate polylines. */
export function dashes(pts: readonly number[], dash: number, gap: number): number[][] {
  const acc = lengths(pts);
  const total = acc[acc.length - 1] ?? 0;
  const out: number[][] = [];
  if (!(dash > 0) || total <= 0) return out;
  for (let s = 0; s < total; s += dash + gap) {
    const e = Math.min(total, s + dash);
    out.push(subPolyline(pts, (s / total) * 1000, (e / total) * 1000));
  }
  return out;
}

/** Where a run's name sits: a spine's middle by length, an outline's vertex mean. */
export function labelAnchor(pts: readonly number[], loop: boolean): [number, number] {
  if (pts.length < 2) return [0, 0];
  if (loop) {
    let x = 0, y = 0, n = 0;
    for (let i = 0; i + 1 < pts.length; i += 2) { x += pts[i]; y += pts[i + 1]; n++; }
    return [x / n, y / n];
  }
  const acc = lengths(pts);
  return pointAt(pts, acc, (acc[acc.length - 1] ?? 0) / 2);
}

/** A label to place: its anchor (map units), text length in characters and priority (higher first). */
export interface LabelCand { x: number; y: number; chars: number; prio: number }

/** Map units per character and per line of a label (the map draws LABEL_FONT text on a TRAIL_MAP_UNITS square of MAP_SIDE_REM). */
export const LABEL_CHAR_U = 13;
export const LABEL_LINE_U = 30;

/** Greedy placement: labels by priority, each centered on its anchor and kept inside the map, skipped when it overlaps one already
 *  placed. Returns the kept indices with their box's top-left corner. */
export function placeLabels(cands: readonly LabelCand[]): { i: number; x: number; y: number; w: number }[] {
  const order = cands.map((_, i) => i).sort((a, b) => cands[b].prio - cands[a].prio || a - b);
  const kept: { i: number; x: number; y: number; w: number }[] = [];
  for (const i of order) {
    const c = cands[i];
    const w = Math.max(1, c.chars) * LABEL_CHAR_U + 12;
    const x = Math.max(0, Math.min(TRAIL_MAP_UNITS - w, c.x - w / 2));
    const y = Math.max(0, Math.min(TRAIL_MAP_UNITS - LABEL_LINE_U, c.y - LABEL_LINE_U / 2));
    const hit = kept.some((k) => x < k.x + k.w && k.x < x + w && y < k.y + LABEL_LINE_U && k.y < y + LABEL_LINE_U);
    if (!hit) kept.push({ i, x, y, w });
  }
  return kept;
}

/** A spine's stroke width in map units: its mean width at the map's scale, never under `min` (a narrow trail still reads). */
export function strokeWidthU(widthM: number, sizeM: number, min: number): number {
  if (!(sizeM > 0) || !(widthM > 0)) return min;
  return Math.max(min, Math.min(60, (widthM / sizeM) * TRAIL_MAP_UNITS));
}

/** Corridor trails draw as spines; a bowl, an old run area and anything sent as a loop draw as outlines. */
export function isSpine(trailKind: number, loop: boolean): boolean {
  return !loop && (trailKind === TRAIL_KIND.Groomed || trailKind === TRAIL_KIND.Natural || trailKind === TRAIL_KIND.CatTrack);
}

/** A clock time from minutes after midnight in the game's time format (InterfaceSettings: 24 h, or 12 h with AM / PM, the vanilla
 *  clock's letters). Null for a negative minute (none shown). */
export function clockText(minutes: number, twelveHour: boolean): string | null {
  if (!(minutes >= 0) || !Number.isFinite(minutes)) return null;
  const m = Math.floor(minutes) % 1440;
  const h = Math.floor(m / 60), mm = String(m % 60).padStart(2, "0");
  if (!twelveHour) return `${String(h).padStart(2, "0")}:${mm}`;
  const h12 = h % 12 === 0 ? 12 : h % 12;
  return `${h12}:${mm} ${h < 12 ? "AM" : "PM"}`;
}
