/*
 * src/hub/trailMapRules.ts - pure display rules of the trail map and the lift rows' "Last ride" clock.
 * The map draws C#'s map units (TRAIL_MAP_UNITS per side, north up). Everything here is pure: tools/test-hub-rules.js (T-map) holds its
 * literal oracles. Values only from ../bindings and ./units.
 * Colors: an SVG attribute takes no CSS variable, so the map's colors are literals here. Each one mirrors a hub.module.scss token, and
 * test-hub-rules checks that every MAP_COLOR value equals its token (MAP_COLOR_TOKEN), so the palette keeps one definition in effect.
 */
import { BAND, OPEN_STATE, TRAIL_KIND, TRAIL_MAP_EXPORT, TRAIL_MAP_EXPORT_FAIL, TRAIL_MAP_SPOT, TRAIL_MAP_UNITS } from "../bindings";
import type { TrailMapBase, TrailMapLift, TrailMapSpot, TrailMapState, TrailMapTrail } from "../bindings";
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
  base: "rgba(118, 82, 190, 1)",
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
  base: "--hubMapBase",
  edge: "--hubDiffEdge",
};

/** The terrain codes: one base-36 character per cell = tone x SHADE_BANDS + band (C# TrailMapRules.ShadeChar).
 *  Tone 0 (shadow) .. SHADE_TONES - 1 (snow) in steps centered on flat ground (SHADE_FLAT_TONE = relief TONE_FLAT); band 0 valley ..
 *  SHADE_BANDS - 1 summit. test-hub-rules T-map.3 reads these values out of TrailMapRules.cs. */
export const SHADE_TONES = 12;
export const SHADE_BANDS = 3;
export const SHADE_FLAT_TONE = 9;
export const TONE_FLAT = 0.86;

/** The shadow hue every tone blends from, and each band's snow tint it blends to (valley, middle, summit snow). The middle is the
 *  valley-to-summit mix at 0.5 ^ 0.8 (the research mock's height curve), so the valley is the one tuned value: lighter than
 *  [206, 214, 225], which read darker than the paper strip on flat valley ground. C# TrailMapRules ShadowR.. / ValleyR.. /
 *  MiddleR.. / SummitR.. hold the same numbers for the relief texture: test-hub-rules T-map.3 reads them. */
export const SHADE_SHADOW: readonly [number, number, number] = [62, 78, 104];
export const SHADE_SNOW: readonly (readonly [number, number, number])[] = [[240, 244, 250], [247, 249, 253], [252, 253, 255]];

/** The shadow floor (C# TrailMapRules.ToneFloor / ToneKnee / ShadowCurve, test-hub-rules T-map.3 reads them): tones under the knee
 *  bend up toward the floor, so the steepest face is slate, not navy; tones from the knee up are unchanged. */
export const TONE_FLOOR = 0.25;
export const TONE_KNEE = 0.55;

/** The relief tone after the shadow floor: floor + (knee - floor) x (t / knee)^p, p = knee / (knee - floor), under the knee (continuous,
 *  slope 1 at the knee, rising); t itself from the knee up. t is clamped to 0..1 first. */
export function shadeTone(t: number): number {
  const s = Math.max(0, Math.min(1, t));
  if (s >= TONE_KNEE) return s;
  return TONE_FLOOR + (TONE_KNEE - TONE_FLOOR) * Math.pow(s / TONE_KNEE, TONE_KNEE / (TONE_KNEE - TONE_FLOOR));
}

/** How long the relief image may take to show before the map falls back to its cells (ms). A live:// texture loads in a
 *  frame or two; the margin covers a slow first frame after a load. */
export const RELIEF_LOAD_MS = 5000;

/** Whether the map shows the relief image: C# sent a URL (`relief`) and the UI has not seen that URL fail. Otherwise the
 *  cells draw (shadeRuns), never a blank map. */
export function reliefShown(relief: string | undefined, failedUrl: string): boolean {
  return !!relief && relief !== failedUrl;
}

/** Where the relief image sits in the map box, in percent of the box side (left, top, size), from the box the texture
 *  holds (reliefMinX / reliefMinZ / reliefSizeM, world meters, north up). Null while the texture holds no box yet (size 0: the map draws plain
 *  paper, not the cells, so nothing flashes) or the map has no size. After a box change the old image stays in place, cut by the box,
 *  until the new one lands. */
export function reliefRect(minX: number, minZ: number, sizeM: number, rMinX: number, rMinZ: number, rSizeM: number): { left: number; top: number; size: number } | null {
  if (!(sizeM > 0) || !(rSizeM > 0)) return null;
  return {
    left: ((rMinX - minX) / sizeM) * 100,
    top: ((minZ + sizeM - (rMinZ + rSizeM)) / sizeM) * 100,
    size: (rSizeM / sizeM) * 100,
  };
}

/** The relief's layer bits (C# TrailMapReliefSystem.LayerForest / LayerWater, bindings TRAIL_MAP_LAYER). */
export function reliefHas(layers: number, bit: number): boolean {
  return ((layers | 0) & bit) !== 0;
}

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

/** One terrain rect: rows r .. r + h - 1, columns c0 .. c1 - 1, one code (d). */
export interface ShadeRun { r: number; h: number; c0: number; c1: number; d: number }

/** A terrain character's code 0 .. SHADE_TONES x SHADE_BANDS - 1, -1 for anything else (C# TrailMapRules.ShadeCode). */
export function shadeCode(ch: number): number {
  if (ch >= 48 && ch <= 57) return ch - 48;
  if (ch >= 97 && ch <= 122) return ch - 97 + 10;
  return -1;
}

/** The most common code of a full grid (the lowest on a tie), -1 for a short string: the map paints it once as the background, and
 *  shadeRuns leaves it out (flat ground is not paper, so the skip is the commonest code, not a fixed one). */
export function shadeBase(shade: string, grid: number): number {
  if (!shade || !(grid > 0) || shade.length < grid * grid) return -1;
  const counts = new Array<number>(SHADE_TONES * SHADE_BANDS).fill(0);
  for (let i = 0; i < grid * grid; i++) { const d = shadeCode(shade.charCodeAt(i)); if (d >= 0) counts[d]++; }
  let best = -1;
  for (let d = 0; d < counts.length; d++) if (counts[d] > 0 && (best < 0 || counts[d] > counts[best])) best = d;
  return best;
}

/** The terrain as rects of equal codes, `skip` left out (the background shows through): equal codes merge along a row, and a run equal to
 *  the one above it (same columns, same code) grows that rect down. A string of the wrong length or a bad character yields nothing
 *  for those cells. */
export function shadeRuns(shade: string, grid: number, skip = -1): ShadeRun[] {
  const out: ShadeRun[] = [];
  if (!shade || !(grid > 0) || shade.length < grid * grid) return out;
  let above = new Map<string, ShadeRun>();
  for (let r = 0; r < grid; r++) {
    const row = new Map<string, ShadeRun>();
    let c = 0;
    while (c < grid) {
      const d = shadeCode(shade.charCodeAt(r * grid + c));
      let e = c + 1;
      while (e < grid && shadeCode(shade.charCodeAt(r * grid + e)) === d) e++;
      if (d >= 0 && d !== skip) {
        const key = `${c},${e},${d}`;
        const up = above.get(key);
        if (up) { up.h++; row.set(key, up); } else { const run = { r, h: 1, c0: c, c1: e, d }; out.push(run); row.set(key, run); }
      }
      c = e;
    }
    above = row;
  }
  return out;
}

/** The fill of a terrain code: the shadow hue blended toward the band's snow tint by the tone, TONE_FLAT + (step - SHADE_FLAT_TONE) /
 *  (SHADE_TONES - 1) clamped to 0..1 (the C# steps are centered on flat ground), through the shadow floor (shadeTone). Opaque. */
export function shadeFill(code: number): string {
  const c = Math.max(0, Math.min(SHADE_TONES * SHADE_BANDS - 1, Math.floor(code)));
  const step = Math.floor(c / SHADE_BANDS), band = c % SHADE_BANDS;
  const t = shadeTone(TONE_FLAT + (step - SHADE_FLAT_TONE) / (SHADE_TONES - 1));
  const snow = SHADE_SNOW[band];
  const ch = (k: number) => Math.round(SHADE_SHADOW[k] * (1 - t) + snow[k] * t);
  return `rgba(${ch(0)}, ${ch(1)}, ${ch(2)}, 1)`;
}

/** The characters a spot height is placed as ("4,747 ft", "1,447 m" is shorter). */
export const SPOT_CHARS = 8;

/** Where a spot height's text may sit around its point (map units): right of it first, then left, above, below, then above right and above
 *  left. The text box is `w` x `h`; `gap` clears the point's own mark.
 *  `side` "above" (the summit and the secondary peaks) is an above-only fan: straight above, then a quarter and a half
 *  box width to either side, then one ring higher; "below" (the base) is the same fan under the point. Both end with the old order as the last
 *  resort. `side` "right" (the default) is the old order. */
export type SpotSide = "right" | "above" | "below";
export const SPOT_FAN_SPOTS = 12;
export function spotSpots(x: number, y: number, w: number, h: number, gap = 14, side: SpotSide = "right"): [number, number][] {
  const old: [number, number][] = [[x + gap + w / 2, y], [x - gap - w / 2, y], [x, y - gap - h / 2], [x, y + gap + h / 2],
    [x + gap + w / 2, y - gap - h / 2], [x - gap - w / 2, y - gap - h / 2]];
  if (side === "right") return old;
  const dir = side === "above" ? -1 : 1;
  const fan: [number, number][] = [];
  for (let ring = 0; ring < 2; ring++) {
    const dy = dir * (gap + h / 2 + ring * (h + gap * 0.5));
    for (const dx of [0, -0.25, 0.25, -0.5, 0.5]) fan.push([x + dx * w, y + dy]);
  }
  return [...fan, ...old];
}

/** Chaikin corner cutting on a trail or cat track line (flat x, y pairs), the
 *  two end points pinned (trails still meet lifts, junctions and terminals; a point two trails share at an end stays shared). Each pass replaces
 *  every inner corner by two points at 1/4 and 3/4 of its two segments. 3 passes turn the Corwen sources' sharpest corner (61 deg) into 18 deg or
 *  less. The point count is capped: a line stops smoothing once another pass would pass MAP_SMOOTH_MAX_PTS points. Lifts are never passed here
 *  (a lift is a straight cable). */
export const MAP_SMOOTH_PASSES = 3;

/** A trail's label with its saved number before the name ("12 Falcon Plunge"). A number under 1 or no name gives the
 *  name alone. Total: any input answers. */
export function trailLabel(number: number | null | undefined, name: string | null | undefined): string {
  const n = name ?? "";
  return typeof number === "number" && number >= 1 && n !== "" ? `${Math.floor(number)} ${n}` : n;
}

/** The map as the Plan labels it. While Options "Trail numbers" is on (numbersOn), every numbered trail carries "12 Falcon Plunge" as its
 *  name, so the label fit counts the digits too; a trail named by the fallback "Trail N" already holds its number (defaultName). The number
 *  field stays the saved number. The same object when the switch is off or nothing carries a number. */
export function numberedMap(map: TrailMapState): TrailMapState {
  const prefixed = (t: TrailMapTrail): boolean => t.number >= 1 && !!t.name && !t.defaultName;
  if (!map.numbersOn || !(map.trails ?? []).some(prefixed)) return map;
  return { ...map, trails: map.trails.map((t) => (prefixed(t) ? { ...t, name: trailLabel(t.number, t.name) } : t)) };
}
export const MAP_SMOOTH_MAX_PTS = 800;
export function smoothLine(pts: readonly number[], passes: number = MAP_SMOOTH_PASSES): number[] {
  let cur = Array.from(pts);
  for (let p = 0; p < passes; p++) {
    const n = cur.length / 2;
    if (n < 3 || (2 * n - 2) > MAP_SMOOTH_MAX_PTS) break;
    const out: number[] = [cur[0], cur[1]];
    for (let i = 0; i + 1 < n; i++) {
      const ax = cur[2 * i], ay = cur[2 * i + 1], bx = cur[2 * i + 2], by = cur[2 * i + 3];
      if (i > 0) out.push(0.75 * ax + 0.25 * bx, 0.75 * ay + 0.25 * by);
      if (i + 2 < n) out.push(0.25 * ax + 0.75 * bx, 0.25 * ay + 0.75 * by);
    }
    out.push(cur[2 * n - 2], cur[2 * n - 1]);
    cur = out;
  }
  return cur;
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

/** A label to place: its anchor (map units), text length in characters and priority (higher first). `alt` are more spots to try, in
 *  order, when the anchor overlaps a placed label (`labelSpots`); `mark` = the chip carries a rating mark. */
export interface LabelCand {
  x: number; y: number; chars: number; prio: number; alt?: readonly (readonly [number, number])[]; mark?: boolean;
  /** Leader spots [x, y, pinX, pinY] after the near spots (labelLeadSpots). */
  lead?: readonly (readonly [number, number, number, number])[];
  /** How many near spots to try (default LABEL_MAX_SPOTS); the summit, base and peak fans try SPOT_FAN_SPOTS. */
  max?: number;
  /** The index of the label's own line in placeLabels' `lines` (the one line it may touch in the clean pass); none = -1 / absent. */
  line?: number;
  /** The number disc this label falls back to when its name finds no spot (a numbered
   *  trail): the number's digit count and the spots to try, on the label's own line (placeDiscSpots). Absent = the label drops as before. */
  disc?: { chars: number; spots: readonly (readonly [number, number])[] };
}

/** Map units per character and per line of a label (the map draws LABEL_FONT text on a TRAIL_MAP_UNITS square of MAP_SIDE_REM). The line
 *  is the chip's height with its 1 rem border. */
export const LABEL_CHAR_U = 13.5;
export const LABEL_LINE_U = 34;
/** A chip's padding and border width (each side) in map units, and the extra width of the rating mark in front of the name. */
export const LABEL_PAD_U = 16;
export const LABEL_MARK_U = 40;
/** Candidate spots per label (the anchor and its alternatives). */
export const LABEL_MAX_SPOTS = 6;

/** The width of a chip in map units at text scale `scale` (the game's --fontScale; the text and the mark grow with it, the border does not). */
export function labelWidthU(chars: number, mark: boolean, scale = 1): number {
  return Math.max(1, chars) * LABEL_CHAR_U * scale + LABEL_PAD_U + (mark ? LABEL_MARK_U * scale : 0);
}

/** The height of a chip in map units at text scale `scale`: LABEL_LINE_U is the line (30) plus the border (4) at scale 1. */
export function labelLineU(scale = 1): number {
  return (LABEL_LINE_U - 4) * scale + 4;
}

/** A rectangle in map units that no label may cover (the scale bar, the north mark). */
export interface MapRect { x: number; y: number; w: number; h: number }

/** The point `d` along a line (flat x, y pairs; acc = lengths(pts), total = its last entry) and the unit normal of the local direction
 *  (over 8 units on either side; straight up when that degenerates), turned to the side that lies higher on the page. */
function sideNormal(pts: readonly number[], acc: readonly number[], total: number, d: number): [number, number, number, number] {
  const [x, y] = pointAt(pts, acc, d);
  const [x0, y0] = pointAt(pts, acc, Math.max(0, d - 8));
  const [x1, y1] = pointAt(pts, acc, Math.min(total, d + 8));
  const len = Math.hypot(x1 - x0, y1 - y0);
  let nx = len > 0 ? -(y1 - y0) / len : 0, ny = len > 0 ? (x1 - x0) / len : -1;
  if (ny > 0 || (ny === 0 && nx < 0)) { nx = -nx; ny = -ny; }
  return [x, y, nx, ny];
}

/** Up to LABEL_MAX_SPOTS places for a name along a spine (flat x, y pairs): at each share of its length in `fractions` the point on the
 *  line moved off it to either side, just far enough that the chip box clears the line. The side that lies higher on the page comes first.
 *  A short line (under two points) gives its one point. */
export function labelSpots(pts: readonly number[], fractions: readonly number[], w: number, h = LABEL_LINE_U): [number, number][] {
  if (pts.length < 2) return [];
  if (pts.length < 4) return [[pts[0], pts[1]]];
  const acc = lengths(pts);
  const total = acc[acc.length - 1] ?? 0;
  const out: [number, number][] = [];
  for (const f of fractions) {
    const [x, y, nx, ny] = sideNormal(pts, acc, total, total * f);
    const off = Math.abs(nx) * (w / 2) + Math.abs(ny) * (h / 2) + 4;
    out.push([x + nx * off, y + ny * off], [x - nx * off, y - ny * off]);
  }
  return out.slice(0, LABEL_MAX_SPOTS);
}

/** Up to LABEL_MAX_SPOTS places for a name inside an outline: the middle, then above and below it, then to either side. */
export function loopLabelSpots(cx: number, cy: number, w: number, h = LABEL_LINE_U): [number, number][] {
  return [[cx, cy], [cx, cy - h], [cx, cy + h], [cx - w / 2, cy], [cx + w / 2, cy], [cx, cy - 2 * h]];
}

/** Leader spots per label, tried after its LABEL_MAX_SPOTS near spots (a crowded summit), and how far past a near spot they sit. */
export const LABEL_LEAD_SPOTS = 6;
export const LABEL_LEAD_GAP_U = 44;
/** The size (map units) of a station or summit mark that no name may cover (the base square is 14 + 2 casing, the top dot 14 + 2). */
export const MARK_KEEP_U = 20;

/** Leader spots for a name along a line, for when every near spot is taken: at each share in `fractions`, LABEL_LEAD_GAP_U farther
 *  out than labelSpots' spot on either side (the upper side first), each with its pin, the point on the line the leader runs to. Up to
 *  LABEL_LEAD_SPOTS entries [x, y, pinX, pinY]. */
export function labelLeadSpots(pts: readonly number[], fractions: readonly number[], w: number, h = LABEL_LINE_U): [number, number, number, number][] {
  if (pts.length < 4) return [];
  const acc = lengths(pts);
  const total = acc[acc.length - 1] ?? 0;
  const out: [number, number, number, number][] = [];
  for (const f of fractions) {
    const [x, y, nx, ny] = sideNormal(pts, acc, total, total * f);
    const off = Math.abs(nx) * (w / 2) + Math.abs(ny) * (h / 2) + 4 + LABEL_LEAD_GAP_U;
    out.push([x + nx * off, y + ny * off, x, y], [x - nx * off, y - ny * off, x, y]);
  }
  return out.slice(0, LABEL_LEAD_SPOTS);
}

/** A line's length in map units (flat x, y pairs); `loop` adds the closing side (an outline's perimeter). The trail map ranks names by it. */
export function polyLength(pts: readonly number[], loop = false): number {
  const acc = lengths(pts);
  let total = acc[acc.length - 1] ?? 0;
  if (loop && pts.length >= 4) total += Math.hypot(pts[0] - pts[pts.length - 2], pts[1] - pts[pts.length - 1]);
  return total;
}

/** The summit, base and peak heights are placed before every name (the names then keep off them). */
export const SPOT_FIRST_PRIO = 1e9;
/** A name's rank on the map. Lifts first (the skeleton a skier reads the map by), then trails by their length on the map (the long
 *  ones carry the map; a closed trail counts half), spot heights last. */
export function labelPriority(kind: "lift" | "trail" | "cat" | "spot", lengthU: number, closed = false): number {
  if (kind === "spot") return -1;
  const len = Math.max(0, lengthU);
  // A cat track ranks below
  // every trail, so a trail gets its room first (a cat track is a connector, a trail is what a skier looks up)
  if (kind === "cat") return len * CAT_PRIO_SCALE;
  return kind === "lift" ? 100000 + len : closed ? len * 0.5 : len;
}
/** A cat track's priority is its map length times this (under any trail's: a trail is at least a few map units long). */
export const CAT_PRIO_SCALE = 0.001;

/** The width of a number disc in map units at text scale `scale`: the chip's height (a circle for one digit), wider for more digits. */
export function discWidthU(digits: number, scale = 1): number {
  return Math.max(labelLineU(scale), Math.max(1, digits) * LABEL_CHAR_U * scale + LABEL_PAD_U);
}

/** A key row's number disc (.mapDiscSwatch) in rem, set inline as the map disc's width
 *  is (discWidthU). Height = the XS line (1.2 x xsFontRem) plus the 1 rem border on each side; width = height for one digit (a circle),
 *  wider for more digits (a capsule of the same height). Gameface did not honor the old min-width: the disc's width followed its digit
 *  (22.4-24.4 x 29.9 px at 1080, text scale 1.5), so the shape must never rest on min-width (gate: harness mapPass disc check). */
export const DISC_SWATCH_LINE_EM = 1.2;
export const DISC_SWATCH_DIGIT_EM = 0.6;
export function discSwatchRem(digits: number, fs: number): { w: number; h: number } {
  const f = xsFontRem(fs);
  const h = Math.round((DISC_SWATCH_LINE_EM * f + 2) * 100) / 100;
  const w = Math.max(h, Math.round((Math.max(1, digits) * DISC_SWATCH_DIGIT_EM * f + 0.3 * f + 2) * 100) / 100);
  return { w, h };
}

/** The spots a number disc tries along a spine (flat x, y pairs): ON the line (a trail map's disc sits on its trail), the middle first,
 *  then either side of it. A disc is small, so a line crossing it is a clean spot's only fault (placeLabels' `lines`). */
export function discSpots(pts: readonly number[], scale = 1): [number, number][] {
  if (pts.length < 4) return pts.length >= 2 ? [[pts[0], pts[1]]] : [];
  const acc = lengths(pts);
  const total = acc[acc.length - 1] ?? 0;
  const out: [number, number][] = DISC_SHARES.map((f) => pointAt(pts, acc, total * f));
  // then just beside the line (either side, the upper first), for a crowded summit where every point of the line is under a name
  const off = discWidthU(1, scale) / 2 + 6;
  for (const f of DISC_SIDE_SHARES) {
    const d = total * f;
    const [x, y] = pointAt(pts, acc, d), [x0, y0] = pointAt(pts, acc, Math.max(0, d - 8)), [x1, y1] = pointAt(pts, acc, Math.min(total, d + 8));
    const len = Math.hypot(x1 - x0, y1 - y0);
    let nx = len > 0 ? -(y1 - y0) / len : 0, ny = len > 0 ? (x1 - x0) / len : -1;
    if (ny > 0 || (ny === 0 && nx < 0)) { nx = -nx; ny = -ny; }
    out.push([x + nx * off, y + ny * off], [x - nx * off, y - ny * off]);
  }
  return out;
}
export const DISC_SIDE_SHARES: readonly number[] = [0.5, 0.35, 0.65, 0.2, 0.8, 0.1, 0.9];
/** A ringed disc's far spots (placeLabels, only when every near spot meets another disc): DISC_FAR_STEPS disc widths off the line, either
 *  side (the upper first), at DISC_FAR_SHARES of its length. A disc there still sits next to its own line, closer than to any other line's
 *  far side, and the legend lists it ("N Name"). */
export function discFarSpots(pts: readonly number[], w: number): [number, number][] {
  if (pts.length < 4) return [];
  const acc = lengths(pts);
  const total = acc[acc.length - 1] ?? 0;
  const out: [number, number][] = [];
  for (const k of DISC_FAR_STEPS)
    for (const f of DISC_FAR_SHARES) {
      const d = total * f;
      const [x, y] = pointAt(pts, acc, d), [x0, y0] = pointAt(pts, acc, Math.max(0, d - 8)), [x1, y1] = pointAt(pts, acc, Math.min(total, d + 8));
      const len = Math.hypot(x1 - x0, y1 - y0);
      let nx = len > 0 ? -(y1 - y0) / len : 0, ny = len > 0 ? (x1 - x0) / len : -1;
      if (ny > 0 || (ny === 0 && nx < 0)) { nx = -nx; ny = -ny; }
      out.push([x + nx * k * w, y + ny * k * w], [x - nx * k * w, y - ny * k * w]);
    }
  return out;
}
export const DISC_FAR_STEPS: readonly number[] = [1.25, 2, 3];
export const DISC_FAR_SHARES: readonly number[] = [0.5, 0.3, 0.7, 0.15, 0.85];
/** The cost a far spot adds (above any overlap with names, below any overlap with a disc), so a ringed disc leaves its line only to
 *  clear another disc. */
export const DISC_FAR_COST = 1e5;
export const DISC_SHARES: readonly number[] = [0.5, 0.4, 0.6, 0.3, 0.7, 0.2, 0.8, 0.1, 0.9, 0.05, 0.95];

/** A placed label: the candidate index, its box's top-left corner and width, and the pin its leader line runs to (leader spots only). `disc`:
 *  the number alone in a disc on the line (the name did not fit; the legend lists "N Name"). `halo`: a last-resort disc set over other labels (no free spot on its line was left): it carries a paper ring. */
export interface PlacedLabel { i: number; x: number; y: number; w: number; pin?: [number, number]; disc?: boolean; halo?: boolean }

/** Whether the segment (x0, y0)-(x1, y1) crosses or lies in rectangle r (Liang-Barsky clipping). */
export function segmentHitsRect(x0: number, y0: number, x1: number, y1: number, r: MapRect): boolean {
  let t0 = 0, t1 = 1;
  const dx = x1 - x0, dy = y1 - y0;
  const p = [-dx, dx, -dy, dy], q = [x0 - r.x, r.x + r.w - x0, y0 - r.y, r.y + r.h - y0];
  for (let k = 0; k < 4; k++) {
    if (p[k] === 0) { if (q[k] < 0) return false; continue; }
    const t = q[k] / p[k];
    if (p[k] < 0) { if (t > t1) return false; if (t > t0) t0 = t; } else { if (t < t0) return false; if (t < t1) t1 = t; }
  }
  return true;
}

/** Whether polyline `pts` (flat x, y pairs) crosses rectangle r. */
export function lineHitsRect(pts: readonly number[], r: MapRect): boolean {
  for (let i = 0; i + 3 < pts.length; i += 2) if (segmentHitsRect(pts[i], pts[i + 1], pts[i + 2], pts[i + 3], r)) return true;
  return false;
}

/** Greedy placement: labels by priority, each centered on a spot (the anchor, then its alternatives, then its leader spots) and kept inside
 *  the map. A spot must overlap no label already placed and no reserved rectangle (a leader spot also needs a free leader: no placed box on
 *  the line from the pin to the chip, and the leader is kept free for later labels); a label with no free spot is dropped. With
 *  `lines` (the drawn trails and lifts): then, by priority, each kept name that covers a line not its own moves to the first clean free spot
 *  (near spots, then leader spots) if it has one, and a dropped name tries again in the room the moves left. So a name sits beside its line
 *  where it can, on a leader next, over a crossing line last, and the clean-up never drops a name the first pass kept. Returns the kept
 *  indices with their box's top-left corner. */
export function placeLabels(cands: readonly LabelCand[], reserved: readonly MapRect[] = [], scale = 1, lines: readonly (readonly number[])[] = []): PlacedLabel[] {
  const lineU = labelLineU(scale);
  const order = cands.map((_, i) => i).sort((a, b) => cands[b].prio - cands[a].prio || a - b);
  const fixed: MapRect[] = reserved.map((r) => ({ ...r }));
  const placed = new Map<number, { at: PlacedLabel; boxes: MapRect[] }>();
  const free = (r: MapRect, skip: number): boolean => {
    const clash = (k: MapRect) => r.x < k.x + k.w && k.x < r.x + r.w && r.y < k.y + k.h && k.y < r.y + r.h;
    if (fixed.some(clash)) return false;
    for (const [j, p] of placed) if (j !== skip && p.boxes.some(clash)) return false;
    return true;
  };
  const covers = (own: number, r: MapRect): boolean => lines.some((l, j) => j !== own && lineHitsRect(l, r));
  const spotsOf = (c: LabelCand): (readonly number[])[] => [
    ...([[c.x, c.y], ...(c.alt ?? [])] as (readonly number[])[]).slice(0, c.max ?? LABEL_MAX_SPOTS),
    ...((c.lead ?? []).slice(0, LABEL_LEAD_SPOTS) as (readonly number[])[]),
  ];
  /** The first free spot of label i (clean: covering no line but its own), or null. */
  const find = (i: number, clean: boolean): { at: PlacedLabel; boxes: MapRect[] } | null => {
    const c = cands[i];
    const w = labelWidthU(c.chars, !!c.mark, scale);
    const own = c.line ?? -1;
    for (const s of spotsOf(c)) {
      const x = Math.max(0, Math.min(TRAIL_MAP_UNITS - w, s[0] - w / 2));
      const y = Math.max(0, Math.min(TRAIL_MAP_UNITS - lineU, s[1] - lineU / 2));
      const box = { x, y, w, h: lineU };
      if (!free(box, i) || (clean && covers(own, box))) continue;
      if (s.length < 4) return { at: { i, x, y, w }, boxes: [box] };
      const pin: [number, number] = [s[2], s[3]];
      const leader = leaderBoxes(pin, x, y, w, lineU);
      if (!leader.every((b) => free(b, i))) continue;
      return { at: { i, x, y, w, pin }, boxes: [box, ...leader] };
    }
    return null;
  };
  for (const i of order) {
    const got = find(i, false);
    if (got) placed.set(i, got);
  }
  if (lines.length > 0) {
    for (const i of order) {
      const cur = placed.get(i);
      if (!cur || !covers(cands[i].line ?? -1, cur.boxes[0])) continue;
      const better = find(i, true);
      if (better) placed.set(i, better);
    }
    for (const i of order) {
      if (placed.has(i)) continue;
      const got = find(i, false);
      if (got) placed.set(i, got);
    }
  }
  // A name that found no spot falls back to its number alone in a disc ON its line (as a printed trail map does), the legend listing
  // "N Name". By priority, after every name (a disc never takes a name's room); a spot that crosses no other line first, then any free spot.
  for (const clean of [true, false]) {
    for (const i of order) {
      const c = cands[i];
      if (placed.has(i) || !c.disc) continue;
      const w = discWidthU(c.disc.chars, scale);
      for (const s of c.disc.spots) {
        const x = Math.max(0, Math.min(TRAIL_MAP_UNITS - w, s[0] - w / 2));
        const y = Math.max(0, Math.min(TRAIL_MAP_UNITS - lineU, s[1] - lineU / 2));
        const box = { x, y, w, h: lineU };
        if (!free(box, i) || (clean && covers(c.line ?? -1, box))) continue;
        placed.set(i, { at: { i, x, y, w, disc: true }, boxes: [box] });
        break;
      }
    }
  }
  // A numbered trail never vanishes. Its disc
  // tries every point along its own line (the middle first) over any ink, free of the other labels; then, for those still without one,
  // the first point along the line off the reserved corners and marks, over the other labels, with a paper ring (halo); the line's middle
  // as the last resort. The legend lists every disc ("N Name"), so the number always leads to the name.
  const forced = order.filter((i) => !placed.has(i) && !!cands[i].disc);
  const along = (i: number): readonly (readonly number[])[] => {
    const li = cands[i].line ?? -1;
    const own = li >= 0 ? lines[li] : undefined;
    return own && own.length >= 4 ? discAlong(own) : (cands[i].disc?.spots ?? []);
  };
  const boxAt = (s: readonly number[], w: number): MapRect => ({
    x: Math.max(0, Math.min(TRAIL_MAP_UNITS - w, s[0] - w / 2)), y: Math.max(0, Math.min(TRAIL_MAP_UNITS - lineU, s[1] - lineU / 2)), w, h: lineU });
  const meets = (r: MapRect, k: MapRect): boolean => r.x < k.x + k.w && k.x < r.x + r.w && r.y < k.y + k.h && k.y < r.y + r.h;
  for (const i of forced) {
    const w = discWidthU(cands[i].disc!.chars, scale);
    for (const s of along(i)) {
      const box = boxAt(s, w);
      if (!free(box, i)) continue;
      placed.set(i, { at: { i, x: box.x, y: box.y, w, disc: true }, boxes: [box] });
      break;
    }
  }
  // The ringed disc takes
  // the spot (along its line, then just beside it) that covers the least of another DISC first and of the other labels second, off the
  // reserved corners and marks when it can; the first such spot (the middle first) on a tie. Before, it took the first spot off the
  // reserved boxes, wherever the other discs stood, so two last-resort discs on close parallel lines stacked. Gate: test-hub-rules
  // T-map.17 and the harness map pass ("covers the disc").
  const area = (r: MapRect, k: MapRect): number =>
    Math.max(0, Math.min(r.x + r.w, k.x + k.w) - Math.max(r.x, k.x)) * Math.max(0, Math.min(r.y + r.h, k.y + k.h) - Math.max(r.y, k.y));
  const ringed = forced.filter((i) => !placed.has(i) && along(i).length + (cands[i].disc?.spots.length ?? 0) > 0);
  const costAt = (i: number, box: MapRect): number => {
    let discs = 0, names = 0;
    for (const [j, p] of placed) {
      if (j === i) continue;
      for (const k of p.boxes) {
        const a = area(box, k);
        if (p.at.disc) discs += a;
        else names += a;
      }
    }
    return (fixed.some((k) => meets(box, k)) ? 1e12 : 0) + discs * 1e6 + names;
  };
  const pick = (i: number): { box: MapRect; cost: number } => {
    const w = discWidthU(cands[i].disc!.chars, scale);
    const near: (readonly number[])[] = [...along(i), ...(cands[i].disc?.spots ?? [])];
    const li = cands[i].line ?? -1;
    const far = li >= 0 && lines[li] ? discFarSpots(lines[li], w) : [];
    let best = boxAt(near[0], w), bestCost = Infinity;
    near.forEach((s) => {
      const box = boxAt(s, w), cost = costAt(i, box);
      if (cost < bestCost - 1e-9) { best = box; bestCost = cost; }
    });
    if (bestCost >= 1e6)
      for (const s of far) {
        const box = boxAt(s, w), cost = costAt(i, box) + DISC_FAR_COST;
        if (cost < bestCost - 1e-9) { best = box; bestCost = cost; }
      }
    return { box: best, cost: bestCost };
  };
  for (const i of ringed) {
    const { box } = pick(i);
    placed.set(i, { at: { i, x: box.x, y: box.y, w: box.w, disc: true, halo: true }, boxes: [box] });
  }
  // A ringed disc placed early did not see the ones after it: up to RINGED_PASSES more passes, each ringed disc that still meets another
  // disc moves to its cheapest spot now that every disc stands (only when that is cheaper, so the passes settle).
  for (let pass = 0; pass < RINGED_PASSES; pass++) {
    let moved = false;
    for (const i of ringed) {
      const cur = placed.get(i)!;
      const now = costAt(i, cur.boxes[0]);
      if (now < 1e6) continue;
      const { box, cost } = pick(i);
      if (cost < now - 1e-9) { placed.set(i, { at: { ...cur.at, x: box.x, y: box.y }, boxes: [box] }); moved = true; }
    }
    if (!moved) break;
  }
  return order.filter((i) => placed.has(i)).map((i) => placed.get(i)!.at);
}

/** The order the Plan paints its labels in. A ringed disc (halo) sits over other
 *  labels by design, so it paints after every other label, never under a name that comes later in priority order. Else the priority order. */
export function paintOrder<T extends { halo?: boolean }>(labels: readonly T[]): T[] {
  return [...labels.filter((k) => !k.halo), ...labels.filter((k) => !!k.halo)];
}

/** The last-resort disc spots along a line (flat x, y pairs): DISC_ALONG_STEPS + 1 points evenly along it, the middle first,
 *  then outward alternating (the first point's side first). */
export function discAlong(pts: readonly number[]): [number, number][] {
  if (pts.length < 4) return pts.length >= 2 ? [[pts[0], pts[1]]] : [];
  const acc = lengths(pts);
  const total = acc[acc.length - 1] ?? 0;
  const out: [number, number][] = [];
  const half = DISC_ALONG_STEPS / 2;
  for (let k = 0; k <= half; k++)
    for (const s of k === 0 ? [0] : [-k, k]) out.push(pointAt(pts, acc, (total * (half + s)) / DISC_ALONG_STEPS));
  return out;
}
export const DISC_ALONG_STEPS = 40;
/** The extra passes that move a ringed disc off another disc once every disc stands (placeLabels). */
export const RINGED_PASSES = 3;

/** The priority of a lift's lead trail, above every other trail and under every lift (labelPriority "lift"
 *  is 100000 + length). */
export const LEAD_TRAIL_PRIO = 50000;

/** The lead trail of each lift. Every trail with a top goes to the lift whose top is nearest its own top (the first lift on
 *  a tie); per lift the longest such trail (the first on a tie) leads. `tops` null = no top (a bowl outline, a cat track: never a lead).
 *  Returns the lead trails' indices. The Plan (planLabels) uses this rule. */
export function leadTrails(tops: readonly (readonly [number, number] | null)[], lens: readonly number[], liftTops: readonly (readonly [number, number])[]): Set<number> {
  const best = new Map<number, number>();
  tops.forEach((p, i) => {
    if (!p || liftTops.length === 0) return;
    let j = 0, d = Infinity;
    liftTops.forEach((q, k) => {
      const dd = Math.hypot(q[0] - p[0], q[1] - p[1]);
      if (dd < d) { d = dd; j = k; }
    });
    const cur = best.get(j);
    if (cur === undefined || lens[i] > lens[cur]) best.set(j, i);
  });
  return new Set(best.values());
}

/** The Plan's north mark zone (top right; no name covers it). */
export const PLAN_NORTH_ZONE: MapRect = { x: 925, y: 0, w: 75, h: 75 };

/** A Plan trail carries a number disc (its fallback when the name finds no spot): Options "Trail numbers" on, a saved number, a name,
 *  a spine. */
export function planDiscOn(r: TrailMapTrail, numbersOn: boolean): boolean {
  return numbersOn && r.number >= 1 && !!r.name && isSpine(r.trailKind, r.loop);
}

/** What the Plan's label placement reads (TrailMap.tsx): the trails as drawn (smoothed spines), the lifts, the spot heights, the "Trail
 *  numbers" switch, the chip scale (the xsFontRem ratio) and the scale bar's length in map units (null: none). */
export interface PlanLabelIn {
  trails: readonly TrailMapTrail[]; lifts: readonly TrailMapLift[]; spots: readonly TrailMapSpot[]; numbersOn: boolean; scale: number; barU: number | null;
}

/** The Plan's labels: placeLabels over the Plan's candidates (the trails, then the lifts, then the spot heights, in that index order).
 *  The spot heights first, then the lift names, each lift's lead trail (leadTrails: a spine's first point is its top, a lift's
 *  top is x1, y1), the rest of the trails by length, the cat tracks last. */
export function planLabels(p: PlanLabelIn): PlacedLabel[] {
  const fs = p.scale, lineU = labelLineU(fs);
  const lens = p.trails.map((r) => polyLength(r.pts, r.loop));
  const lead = leadTrails(p.trails.map((r) => (isSpine(r.trailKind, r.loop) && r.trailKind !== TRAIL_KIND.CatTrack && r.pts.length >= 2 ? [r.pts[0], r.pts[1]] as const : null)),
    lens, p.lifts.map((l) => [l.x1, l.y1] as const));
  const cands: LabelCand[] = [
    ...p.trails.map((r, i) => {
      const [x, y] = labelAnchor(r.pts, r.loop);
      const w = labelWidthU(r.name.length, true, fs);
      const alt = r.loop ? loopLabelSpots(x, y, w, lineU).slice(1) : labelSpots(r.pts, [0.5, 0.35, 0.65], w, lineU);
      const leadSpots = r.loop ? [] : labelLeadSpots(r.pts, [0.5, 0.3, 0.7], w, lineU);
      const lenU = lens[i];
      const prio = r.trailKind === TRAIL_KIND.CatTrack ? labelPriority("cat", lenU)
        : lead.has(i) ? LEAD_TRAIL_PRIO + lenU : labelPriority("trail", lenU, r.openState === OPEN_STATE.Closed);
      // A numbered trail whose name finds no spot keeps its number in a disc on its line (the legend lists "N Name")
      const disc = planDiscOn(r, p.numbersOn) ? { chars: String(r.number).length, spots: discSpots(r.pts, fs) } : undefined;
      return { x, y, chars: r.name.length, prio, alt, lead: leadSpots, mark: true, line: i, disc };
    }),
    ...p.lifts.map((l, j) => {
      const w = labelWidthU(l.name.length, false, fs);
      const line = [l.x0, l.y0, l.x1, l.y1];
      return { x: (l.x0 + l.x1) / 2, y: (l.y0 + l.y1) / 2, chars: l.name.length, prio: labelPriority("lift", polyLength(line)),
        alt: labelSpots(line, [0.5, 0.3, 0.7], w, lineU), lead: labelLeadSpots(line, [0.5, 0.3, 0.7], w, lineU), mark: false, line: p.trails.length + j };
    }),
    // spot heights: the summit and the secondary peaks above their point, the base below it, all placed BEFORE every name
    // (an above or below fan first, the old order after); the lowest point's quiet height last (right of it first)
    ...p.spots.map((s) => {
      const side = s.kind === TRAIL_MAP_SPOT.Summit || s.kind === TRAIL_MAP_SPOT.LiftTop ? "above" : s.kind === TRAIL_MAP_SPOT.Base ? "below" : "right";
      const [first, ...alt] = spotSpots(s.x, s.y, labelWidthU(SPOT_CHARS, false, fs), lineU, 14, side);
      return { x: first[0], y: first[1], chars: SPOT_CHARS, prio: side === "right" ? -1 : SPOT_FIRST_PRIO, alt, mark: false, max: side === "right" ? undefined : SPOT_FAN_SPOTS };
    }),
  ];
  const reserved: MapRect[] = [PLAN_NORTH_ZONE];
  if (p.barU !== null) reserved.push({ x: 0, y: 915, w: Math.max(p.barU, 70) + 60, h: 85 });
  // No name on a station or the summit mark (they are what a name points at)
  const keep = (x: number, y: number): MapRect => ({ x: x - MARK_KEEP_U / 2, y: y - MARK_KEEP_U / 2, w: MARK_KEEP_U, h: MARK_KEEP_U });
  for (const l of p.lifts) reserved.push(keep(l.x0, l.y0), keep(l.x1, l.y1));
  for (const s of p.spots) if (s.kind === TRAIL_MAP_SPOT.Summit) reserved.push(keep(s.x, s.y));
  // No name on a terrain park's badge
  for (const r of p.trails) {
    const at = isSpine(r.trailKind, r.loop) ? parkBadgeAt(r.park ?? 0, r.pts) : null;
    if (at) reserved.push(parkBadgeRect(at));
  }
  // the drawn lines a name should not cover (trails, closed outlines too, then lifts), in candidate order
  const lines: number[][] = [...p.trails.map((r) => (!isSpine(r.trailKind, r.loop) && r.pts.length >= 2 ? [...r.pts, r.pts[0], r.pts[1]] : [...r.pts])),
    ...p.lifts.map((l) => [l.x0, l.y0, l.x1, l.y1])];
  return placeLabels(cands, reserved, fs, lines);
}

/** The Plan's "N names not shown" count: the named trails and lifts without a label; a numbered trail never counts (its disc
 *  always shows), and the base names without a spot (`bases`, `basesPlaced`: planBaseNames). */
export function planDropped(trails: readonly TrailMapTrail[], lifts: readonly TrailMapLift[], placed: readonly PlacedLabel[], numbersOn: boolean,
  bases: readonly TrailMapBase[] = [], basesPlaced = 0): number {
  const shown = new Set(placed.map((k) => k.i));
  let n = Math.max(0, bases.filter((b) => !!b.name).length - basesPlaced);
  trails.forEach((r, i) => { if (r.name && !planDiscOn(r, numbersOn) && !shown.has(i)) n++; });
  lifts.forEach((l, j) => { if (l.name && !shown.has(trails.length + j)) n++; });
  return n;
}

/** Small boxes along a leader from `pin` to the chip box's center, outside the chip and outside the pin's own mark (the line it names). */
function leaderBoxes(pin: readonly [number, number], x: number, y: number, w: number, h: number): MapRect[] {
  const cx = x + w / 2, cy = y + h / 2;
  const len = Math.hypot(cx - pin[0], cy - pin[1]);
  const out: MapRect[] = [];
  const step = 10, half = 3;
  for (let d = step; d < len; d += step) {
    const px = pin[0] + ((cx - pin[0]) * d) / len, py = pin[1] + ((cy - pin[1]) * d) / len;
    if (px >= x && px <= x + w && py >= y && py <= y + h) break;   // inside the chip: the rest is under it
    out.push({ x: px - half, y: py - half, w: 2 * half, h: 2 * half });
  }
  return out;
}

/** The longest round scale bar that fits `maxU` map units on a map `sizeM` meters wide: the length in meters (round in the player's
 *  unit: 100, 200, 500 m ... or 100 yd, 440 yd, 0.5 mi ...) and its length in map units. Null for a map without a size. */
export function scaleBar(sizeM: number, imperial: boolean, maxU: number): { m: number; u: number } | null {
  if (!(sizeM > 0)) return null;
  const metric = [20, 50, 100, 200, 500, 1000, 2000, 5000, 10000];
  const yd = 0.9144, mi = 1609.344;
  const imp = [20 * yd, 50 * yd, 100 * yd, 200 * yd, 440 * yd, 0.5 * mi, 1 * mi, 2 * mi, 5 * mi, 10 * mi];
  let best: { m: number; u: number } | null = null;
  for (const m of imperial ? imp : metric) {
    const u = (m / sizeM) * TRAIL_MAP_UNITS;
    if (u <= maxU) best = { m, u };
  }
  return best;
}

/** The widest a spine is drawn, map units: a face wider than this is a poor picture as one stroke with ends. */
export const STROKE_MAX_U = 28;

/** A spine's stroke width in map units: its mean width at the map's scale, never under `min` (a narrow trail still reads), never over
 *  STROKE_MAX_U. */
export function strokeWidthU(widthM: number, sizeM: number, min: number): number {
  if (!(sizeM > 0) || !(widthM > 0)) return min;
  return Math.max(min, Math.min(STROKE_MAX_U, (widthM / sizeM) * TRAIL_MAP_UNITS));
}

/** A natural trail's dash and gap for a stroke `w` wide, map units: the pattern grows with the stroke so a gap never closes (butt caps). */
export function dashPattern(w: number): { dash: number; gap: number } {
  return { dash: Math.max(16, 1.5 * w), gap: Math.max(10, w) };
}

/** A closed trail's two strokes: the rating color at the outer width, paper over it narrower (hollow, not dim). The rim is 4 units a side on
 *  a wide stroke (a 2 unit rim made the wide dashed trails read as stray white boxes), 2 on a narrow one. */
export function hollowWidths(w: number): { outer: number; inner: number } {
  const outer = Math.max(w, 8);
  return { outer, inner: outer - (outer >= 16 ? 8 : 4) };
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

// ---- the painted map ----------------------------------------------------------------------------------------------
// C# paints the picture with its lines, names, pictograms and heights (PanoramaSystem). The UI adds what is not part of it: the compass,
// a click box over every printed name (TrailMapPanoName), and the view buttons.

/** Rem per map unit of the 520 rem map box. */
export const PANO_REM_PER_U = 520 / TRAIL_MAP_UNITS;
/** The panorama's compass (top right inside the map box, a fixed size: the view turns, so north needs a mark): its
 *  diameter and inset in rem. */
export const PANO_COMPASS_REM = 36;
export const PANO_COMPASS_INSET_REM = 8;

/** The compass rose inside its disc. The disc has a 1 rem
 *  border, so its inner radius is (PANO_COMPASS_REM - 2) / 2. The rose box is PANO_ROSE_REM across, the N glyph box PANO_N_REM tall and
 *  PANO_N_WIDE_REM wide, its top PANO_ROSE_PAD_REM below the rose box top. The farthest point of the N from the disc center, at any turn,
 *  is hypot(the N's distance from the center + half its height, half its width): panoCompassNReach. test-hub-rules T-slot3.7 keeps it
 *  inside the inner radius with a margin. */
export const PANO_ROSE_REM = 34;
export const PANO_ROSE_PAD_REM = 4;
export const PANO_N_REM = 8;
export const PANO_N_WIDE_REM = 7;
export function panoCompassNReach(): { reach: number; inner: number } {
  const center = PANO_ROSE_REM / 2;
  const nMid = PANO_ROSE_PAD_REM + PANO_N_REM / 2;          // the N glyph's middle, from the rose top
  const dist = center - nMid;                               // its distance from the rose center (the rotation center)
  const reach = Math.hypot(dist + PANO_N_REM / 2, PANO_N_WIDE_REM / 2);
  return { reach, inner: (PANO_COMPASS_REM - 2) / 2 };
}

/** The line under "Save as picture": nothing before the first export of a load, "saving" while C# makes one,
 *  "saved" with the file's name, or why it failed (the Screenshots folder, or anything else). A saved state without a name says nothing. */
export type ExportNote = "" | "saving" | "saved" | "failFolder" | "fail";

export function exportNote(state: number, fail: number, file: string): ExportNote {
  if (state === TRAIL_MAP_EXPORT.Saving) return "saving";
  if (state === TRAIL_MAP_EXPORT.Saved) return file ? "saved" : "";
  if (state === TRAIL_MAP_EXPORT.Failed) return fail === TRAIL_MAP_EXPORT_FAIL.Folder ? "failFolder" : "fail";
  return "";
}

/** The compass needle's turn (degrees, clockwise) for a view looking `azDeg` (0 = north, 90 = east): north lies -azDeg from screen up. */
export function compassTurn(azDeg: number): number {
  const a = -(Number.isFinite(azDeg) ? azDeg : 0);
  return ((a % 360) + 540) % 360 - 180;
}

/** The view buttons of the map: Plan, then the whole mountain and its areas. Rows of buttons, by the estimated widths legendRows uses. A long
 *  area name (the player's) counts up to VIEW_NAME_CHARS and is cut there with an ellipsis (.mapViewName). */
export const VIEW_NAME_CHARS = 22;
export const VIEW_CHIP_EXTRA_REM = 26;   // padding, border and the gap to the next button
export const VIEW_PEN_REM = 28;          // the pen at the right end, at text scale 1
export function viewRows(chars: readonly number[], fs: number, pen: boolean): number[] {
  return legendRows(chars.map((c) => Math.min(c, VIEW_NAME_CHARS)), fs, chars.map(() => VIEW_CHIP_EXTRA_REM), MAP_SIDE_REM - (pen ? VIEW_PEN_REM * fs : 0));
}

/** Whole percents of the counts that add up to 100: largest remainder, at equal remainders the larger count, then the earlier one
 *  (C# PrintSheet.Percents, the poster's). All zero without a count. */
export function sharePercents(counts: readonly number[]): number[] {
  const n = counts.map((c) => Math.max(0, c | 0)), total = n.reduce((a, b) => a + b, 0);
  if (total === 0) return n;
  const rest = n.map((c) => (100 * c) % total), pct = n.map((c, i) => (100 * c - rest[i]) / total);
  for (let given = pct.reduce((a, b) => a + b, 0); given < 100; given++) {
    let best = -1;
    for (let i = 0; i < n.length; i++) if (rest[i] > 0 && (best < 0 || rest[i] > rest[best] || (rest[i] === rest[best] && n[i] > n[best]))) best = i;
    pct[best]++;
    rest[best] = 0;
  }
  return pct;
}

// ---- the paper frame ---------------------------------------------------------------------------------------
// The trail map reads like a paper map: under the picture a share bar of the trails by rating, a stats block of two lines of four cells
// (value over a small caps label), the legend with the map words of the ratings, and a services row. The layout is data: mapFrame returns
// the cells in their order, so the poster can lay out the same frame. Facts only, each from a field the hub already sends.

/** One stats cell: an id (TrailMap's FRAME_LABEL names it), its value (-1 = none: a dash) and how the value reads. */
export type FrameUnit = "height" | "length" | "count" | "pct" | "perHour";
export interface FrameCell { id: string; value: number; unit: FrameUnit }
/** A share bar segment: the segment class (hub.module.scss seg*), the count, the rating it stands for (bindings BAND, or the European
 *  class under European grading). */
export interface FrameShare { seg: string; n: number; rating: number }
export interface MapFrame { shares: FrameShare[]; cells: FrameCell[][]; services: FrameCell[] }

/** What the frame is made of (each -1 when unknown). counts: trails by rating, North American bands 0..4 (flat, green, blue, black,
 *  double black) or European classes 0..5 (units.euCounts). */
export interface MapFrameIn {
  summitM: number; baseM: number; verticalM: number; longestM: number; trails: number; lifts: number; capacity: number; snowPct: number;
  lodges: number; lit: number; counts: readonly number[]; eu: boolean;
}

/** The share bar's segment classes by North American band and by European class (the Overview's difficulty bar). */
export const FRAME_BAND_SEG = ["segFlat", "segGreen", "segBlue", "segBlack", "segDoubleBlack"] as const;
export const FRAME_EU_SEG = ["segFlat", "segGreen", "segBlue", "segRed", "segBlack", "segRoute"] as const;

/** The stats block: summit, base, vertical, longest trail; trails, lifts, uphill capacity, snowmaking share. */
export const FRAME_ROWS = [["summit", "base", "vertical", "longest"], ["trails", "lifts", "capacity", "snowmaking"]] as const;

/** The frame for a ski area. Services hold only what is there (lodges, lit trails: a count of 0 is left out). */
export function mapFrame(f: MapFrameIn): MapFrame {
  const segs: readonly string[] = f.eu ? FRAME_EU_SEG : FRAME_BAND_SEG;
  const shares: FrameShare[] = [];
  f.counts.forEach((n, k) => { if (n > 0 && k < segs.length) shares.push({ seg: segs[k], n, rating: k }); });
  const num = (v: number): number => (Number.isFinite(v) && v >= 0 ? v : -1);
  const value: Record<string, FrameCell> = {
    summit: { id: "summit", value: num(f.summitM), unit: "height" },
    base: { id: "base", value: num(f.baseM), unit: "height" },
    vertical: { id: "vertical", value: num(f.verticalM), unit: "height" },
    longest: { id: "longest", value: num(f.longestM), unit: "length" },
    trails: { id: "trails", value: num(f.trails), unit: "count" },
    lifts: { id: "lifts", value: num(f.lifts), unit: "count" },
    capacity: { id: "capacity", value: num(f.capacity), unit: "perHour" },
    snowmaking: { id: "snowmaking", value: num(f.snowPct), unit: "pct" },
  };
  const cells = FRAME_ROWS.map((row) => row.map((id) => value[id]));
  const services: FrameCell[] = [];
  if (f.lodges > 0) services.push({ id: "lodges", value: f.lodges, unit: "count" });
  if (f.lit > 0) services.push({ id: "lit", value: f.lit, unit: "count" });
  return { shares, cells, services };
}


// ---- one source for the frame's numbers, and a panel that fits the screen ----------------------------------------------

/** What the frame's height, count and trail cells read, all from the hub's own values:
 *  - Summit, Base: the area's summit and base (trailMap.summitM / baseM, C# ResortStats.SummitM / BaseM: the hub's one definition).
 *  - Vertical: the frame's Summit minus its Base (frameVerticalM), shown only while the hub has a Vertical drop (ResortRow.verticalM).
 *    The Mountain fold's Vertical drop starts at the lowest trail point and can read a few feet more.
 *  - Trails: every trail without the cat tracks (hubRules.trailsOf), the sum the Trails tile and the share bar's counts use.
 *  - Lifts: the Lifts tile's total, the larger of the census rows (ResortRow.liftRows) and the complete lifts (liftsComplete).
 *  Summit, base and vertical are all -1 together unless the hub has a vertical. */
export interface FrameRowIn { runs: number; catTracks?: number; liftRows: number; verticalM: number }
export interface FrameFacts { summitM: number; baseM: number; verticalM: number; trails: number; lifts: number }
/** The map's base is the base area (where most lifts start, C# TrailMapRules.BaseArea), not the lowest trail point the hub's
 *  Vertical drop starts from, so the poster printed Summit 2,976 ft, Base 1,761 ft beside Vertical 1,223 ft. The frame's vertical is now
 *  its own Summit minus its own Base, in the unit it shows (whole feet with `imperial`, else whole meters), so the printed numbers
 *  subtract exactly; vanilla's Unit.Height rounds the result back to the same whole number. */
export function frameVerticalM(summitM: number, baseM: number, imperial: boolean): number {
  if (!Number.isFinite(summitM) || !Number.isFinite(baseM) || summitM < 0 || baseM < 0 || summitM < baseM) return -1;
  const f = imperial ? FEET_PER_METER : 1;
  return (Math.round(summitM * f) - Math.round(baseM * f)) / f;
}
/** Vanilla's feet per meter (installed index.js; units.ts names the same factor). */
export const FEET_PER_METER = 3.28084;

export function frameFacts(row: FrameRowIn | null | undefined, liftsComplete: number, summitM: number, baseM: number, imperial = false): FrameFacts {
  if (!row) return { summitM: -1, baseM: -1, verticalM: -1, trails: -1, lifts: -1 };
  const ok = (v: number): boolean => Number.isFinite(v) && v >= 0;
  const hub = ok(row.verticalM) && ok(summitM) && ok(baseM) && summitM >= baseM;
  return {
    summitM: hub ? summitM : -1, baseM: hub ? baseM : -1, verticalM: hub ? frameVerticalM(summitM, baseM, imperial) : -1,
    trails: Math.max(0, (row.runs | 0) - ((row.catTracks ?? 0) | 0)),
    lifts: Math.max(row.liftRows | 0, ok(liftsComplete) ? liftsComplete | 0 : 0),
  };
}

/** The game's text sizes for the map panel (index.css, modern interface): --fontSizeXS = 12rem * s + (s - 1) * 1.15 * 12rem, --fontSizeM =
 *  14rem * s + 2rem + (s - 1) * 1.05 * 14rem (s = --fontScale, 1.0 to 1.5 in the options: InterfaceSettings.textScale 100 to 150 percent). */
export function xsFontRem(fs: number): number { const s = fs > 0 ? fs : 1; return 12 * s + (s - 1) * 1.15 * 12; }

/** The panel's parts at a large text scale. The stack is ONE fixed-height box (the game's cs2/ui Panel holds
 *  ONE fixed-height box), so every part's height is a formula of the text scale and of what the panel shows, never a
 *  measured size (Gameface size reads lag a drawn frame):
 *  - the stats: four cells in a row up to text scale 1.05, three cells in a row above it (three rows), so every value and label shows whole
 *    with a gap (no fitText: its shrink is unverified in game, the harness is the gate);
 *  - the legend: the items flow into as many rows as their estimated widths need (legendRows), no empty row under them;
 *  - the count lines: one line for each count that is not zero;
 *  - the note under Save as picture: two lines, as before.
 *  The harness measures the real result: test-hub-layout mapPass. */
export const MAP_SIDE_REM = 520;
export const MAP_SIDE_MIN_REM = 150;
/** the panel's most height: the screen less this margin (the harness's .h-panel max-height: 100% - 120rem, the model of the game's panel) */
export const MAP_PANEL_MARGIN_REM = 120;
export const MAP_INNER_REM = 536;                 // the stack is 548 rem wide, the frame and the legend pad 6 rem on each side
export const STAT_COLS_WIDE = 4;
export const STAT_COLS_NARROW = 3;
export const STAT_WIDE_MAX_FS = 1.05;             // above this text scale the stats take two columns
export const STAT_ROW_EM_WIDE = 3;                // value 1.4em x 1.3 plus label 0.85em x 1.3 (.mapStatRow)
export const STAT_ROW_EM_NARROW = 2.4;            // value 1.2em x 1.2 plus label 0.75em x 1.2 (.mapStatRowNarrow)
export const SHARE_ROW_EM = 1.5;                  // .mapShareRow, the percents under the share bar
export const LEGEND_ROW_EM = 1.5;                 // .mapLegendRow
export const VIEW_ROW_REM = 22;                   // .mapBar, a row of view buttons, at text scale 1
export const VIEW_ROW_GAP_REM = 4;                // between two rows of view buttons
export const MORE_LINE_EM = 1.6;                  // .mapMoreItem
export const NOTE_EM = 3.4;                       // .mapExportNote, two lines of 1.7em
export const MAP_CELLS = 8;
export function mapStatCols(fs: number): number { return fs > STAT_WIDE_MAX_FS ? STAT_COLS_NARROW : STAT_COLS_WIDE; }
export function mapStatRows(fs: number): number { return Math.ceil(MAP_CELLS / mapStatCols(fs)); }
export function mapStatRowEm(fs: number): number { return mapStatCols(fs) === STAT_COLS_WIDE ? STAT_ROW_EM_WIDE : STAT_ROW_EM_NARROW; }

/** The legend's rows: the items (their text lengths in characters) flow into rows by an estimated width, 0.52 em a character (a little more
 *  than the measured 0.42 to 0.55 of the harness font: a row that is too full cuts a word, a row that is too empty costs a line) plus 33 rem for the swatch, its
 *  gap and the gap to the next item. Returns the item count of each row. */
export const LEGEND_CHAR_EM = 0.52;
export const LEGEND_ITEM_EXTRA_REM = 33;
export const LEGEND_EU_MARK_EXTRA_REM = 48;     // the European class marks are wider than the other swatches
export function legendRows(chars: readonly number[], fs: number, extras?: readonly number[], innerRem: number = MAP_INNER_REM, breaks?: readonly boolean[]): number[] {
  const xs = xsFontRem(fs);
  const rows: number[] = [];
  let used = 0;
  for (let i = 0; i < chars.length; i++) {
    const w = (extras && extras[i] > 0 ? extras[i] : LEGEND_ITEM_EXTRA_REM) + Math.max(0, chars[i]) * LEGEND_CHAR_EM * xs;
    // A text-only item (Lodges, Lit trails, Parking) starts its own row, so it never reads as part of the swatch item before it
    if (rows.length === 0 || used + w > innerRem || (breaks && breaks[i])) { rows.push(1); used = w; } else { rows[rows.length - 1]++; used += w; }
  }
  return rows;
}

/** What the panel shows besides the picture: the legend's row count, the number of count lines (0 to 2) and the rows of view buttons (1 when
 *  left out). */
export interface MapLayout { legendRows: number; moreLines: number; viewRows?: number }
function moreViewRows(lay: MapLayout): number { return Math.max(0, (lay.viewRows ?? 1) - 1); }
/** The stack's parts: rem + em * (the stack's text size) + 74 rem * the text scale (a view button row and the two Save as picture rows)
 *  = the stack's height without the picture. rem: 6 gap under the view buttons, 17 frame (border, padding, share bar, gap), 7 legend (border,
 *  padding), 4 slack, 12 the two Save as picture row gaps, 4 above the count lines when there are any. */
export function mapStackParts(fs: number, lay: MapLayout, note: boolean = true): { rem: number; em: number; fsRem: number } {
  return {
    rem: 6 + moreViewRows(lay) * VIEW_ROW_GAP_REM + 17 + 7 + 4 + 12 + (lay.moreLines > 0 ? 4 : 0),
    em: SHARE_ROW_EM + mapStatRows(fs) * mapStatRowEm(fs) + lay.legendRows * LEGEND_ROW_EM + lay.moreLines * MORE_LINE_EM + (note ? NOTE_EM : 0),
    fsRem: 74 + moreViewRows(lay) * VIEW_ROW_REM,
  };
}
export function mapStackOtherRem(fs: number, lay: MapLayout): number {
  const s = fs > 0 ? fs : 1;
  const p = mapStackParts(s, lay);
  return p.rem + p.em * xsFontRem(s) + p.fsRem * s;
}
/** The panel header: 16 rem of padding and one line of the title (measured in the harness: 39, 50, 59 rem at 1.0, 1.25, 1.5), with 2 rem spare. */
export function mapHeaderRem(fs: number): number { const s = fs > 0 ? fs : 1; return 18 + 28.5 * s; }
export function mapPanelOtherRem(fs: number, lay: MapLayout): number { return mapHeaderRem(fs) + mapStackOtherRem(fs, lay); }
/** The picture's side in rem, 520 at most: what the panel's cap (the screen less MAP_PANEL_MARGIN_REM) leaves. At least MAP_SIDE_MIN_REM so
 *  the picture stays a picture. viewRem is the screen height in rem (innerHeight / the root font size: the game's rem follows the screen
 *  WIDTH, so a wide screen has less). */
export function mapSideRem(viewRem: number, fs: number, lay: MapLayout): number {
  if (!(viewRem > 0)) return MAP_SIDE_REM;
  const side = viewRem - MAP_PANEL_MARGIN_REM - mapPanelOtherRem(fs, lay);
  return Math.floor(Math.max(MAP_SIDE_MIN_REM, Math.min(MAP_SIDE_REM, side)));
}


// ---- no dead bars, no empty band ------------------------------------------------------------------------------------------
// Without this, at text scale 1.5 the picture (a square) is 70 percent of the frame's width (white bars left and right), and about 100 to 150 px
// stay empty under Save as picture (the note's two reserved lines, empty until a picture is saved).
//  - The note takes its lines only while it shows (mapStackParts' `note`). mapSideRem still reserves them in the panel's cap, so the picture never
//    changes size when a note appears and the panel always fits the screen.
//  - When the stacked layout cannot give the picture its full 520 rem (mapSideRem < MAP_SIDE_REM), the panel lays out side by side: the picture
//    on the left (it fills its frame: no bars), the facts, the legend and the Save as picture rows in a column of MAP_COL_REM on
//    the right. The picture keeps its full 520 rem. The stack is as tall as the taller column. The facts column spreads its blocks over any
//    extra height (space-between), so neither column leaves an empty band.
export const MAP_COL_REM = 400;
export const MAP_COL_INNER_REM = MAP_COL_REM - 20;   // the legend's text width in the column (a narrow column cuts a word sooner than the estimate says)
export const MAP_COL_STAT_COLS = 2;
/** The panel is side by side when the stacked layout would shrink the picture AND the side-by-side one fits the screen (the note is a plate on the picture: no height). stackedLay is the
 *  stacked legend's layout, colLay the one in the facts column. On a very wide, low screen (rem follows the width: an ultrawide at text scale 1.5) neither
 *  fits at 520 rem: the stacked layout then shrinks the picture as before (bars at its sides) rather than run off the screen. */
export function mapSideBySide(viewRem: number, fs: number, stackedLay: MapLayout, colLay: MapLayout): boolean {
  return viewRem > 0 && mapSideRem(viewRem, fs, stackedLay) < MAP_SIDE_REM
    && mapSbsHeightRem(fs, colLay, false) + mapHeaderRem(fs) + MAP_PANEL_MARGIN_REM <= viewRem + 1;
}
export function mapColStatRows(): number { return Math.ceil(MAP_CELLS / MAP_COL_STAT_COLS); }
/** The side-by-side stack. The picture column holds the view chips and the 520 rem picture at its
 *  top. The facts column holds the frame and the legend at its top. Two movable blocks, the count lines ("N names not shown") and the Save as
 *  picture block (two rows, the note), go under the picture or under the facts, whichever pairing leaves the two columns closest in height
 *  (mapSbsPlace). The stack is as tall as the taller column. A column's movable blocks sit at its bottom (margin-top: auto), the facts column
 *  spreads its blocks over any difference (space-between), the picture column leaves the difference between its picture and its blocks. Both
 *  heights are formulas of the same form as mapStackParts. */
export interface MapParts { rem: number; em: number; fsRem: number }
export interface MapSbsPlace { exportRight: boolean; moreRight: boolean }
/** One text row of the stack (layout-check: 1.7 em of the XS text), the empty band the picture column may show. */
export const MAP_SBS_ROW_EM = 1.7;
export function mapSbsPicParts(lay: MapLayout): MapParts {
  return { rem: 6 + moreViewRows(lay) * VIEW_ROW_GAP_REM + MAP_SIDE_REM, em: 0, fsRem: VIEW_ROW_REM * (1 + moreViewRows(lay)) };
}
/** The frame and the legend (the facts column's fixed top). */
export function mapSbsFactsParts(lay: MapLayout): MapParts {
  return { rem: 17 + 7 + 4, em: SHARE_ROW_EM + mapColStatRows() * STAT_ROW_EM_NARROW + lay.legendRows * LEGEND_ROW_EM, fsRem: 0 };
}
/** The count lines (zero when there are none). */
export function mapSbsMoreParts(lay: MapLayout): MapParts { return { rem: lay.moreLines > 0 ? 4 : 0, em: lay.moreLines * MORE_LINE_EM, fsRem: 0 }; }
export function mapSbsExportParts(note: boolean): MapParts { return { rem: 12 + 4, em: note ? NOTE_EM : 0, fsRem: 52 }; }
export function partsAdd(a: MapParts, b: MapParts): MapParts { return { rem: a.rem + b.rem, em: a.em + b.em, fsRem: a.fsRem + b.fsRem }; }
export function partsRem(p: MapParts, fs: number): number { const s = fs > 0 ? fs : 1; return p.rem + p.em * xsFontRem(s) + p.fsRem * s; }
function sbsColumns(fs: number, lay: MapLayout, note: boolean, place: MapSbsPlace): { left: MapParts; right: MapParts } {
  const more = mapSbsMoreParts(lay), exp = mapSbsExportParts(note);
  let left = mapSbsPicParts(lay), right = mapSbsFactsParts(lay);
  if (place.moreRight) right = partsAdd(right, more); else left = partsAdd(left, more);
  if (place.exportRight) right = partsAdd(right, exp); else left = partsAdd(left, exp);
  return { left, right };
}
/** Where the two movable blocks go: of the four pairings, the one that leaves the columns closest in height (so neither shows an empty band),
 *  then the shorter stack, then the first listed (Save as picture under the picture, count lines under the facts: the default). Decided
 *  without a note, so a note never moves a block. Without count lines the count lines have no place to choose (they stay right).
 *  The facts column spreads a difference over its blocks, the picture column cannot (an empty band under the
 *  picture), so a pairing that leaves the facts column more than one text row taller is taken only when every pairing does. */
export function mapSbsPlace(fs: number, lay: MapLayout): MapSbsPlace {
  const options: MapSbsPlace[] = [
    { exportRight: false, moreRight: true }, { exportRight: true, moreRight: true },
    { exportRight: false, moreRight: false }, { exportRight: true, moreRight: false },
  ].filter((o) => lay.moreLines > 0 || o.moreRight);
  const row = xsFontRem(fs) * MAP_SBS_ROW_EM;
  const heights = options.map((o) => { const c = sbsColumns(fs, lay, false, o); return { o, l: partsRem(c.left, fs), r: partsRem(c.right, fs) }; });
  const noBand = heights.filter((h) => h.r - h.l <= row);
  let best = options[0], bestDiff = Infinity, bestMax = Infinity;
  for (const { o, l, r } of noBand.length > 0 ? noBand : heights) {
    const diff = Math.abs(l - r), max = Math.max(l, r);
    if (diff < bestDiff - 0.5 || (Math.abs(diff - bestDiff) <= 0.5 && max < bestMax - 0.5)) { best = o; bestDiff = diff; bestMax = max; }
  }
  return best;
}
/** The taller column's parts: the stack's height. */
export function mapSbsParts(fs: number, lay: MapLayout, note: boolean): MapParts {
  const c = sbsColumns(fs, lay, note, mapSbsPlace(fs, lay));
  return partsRem(c.right, fs) > partsRem(c.left, fs) ? c.right : c.left;
}
export function mapSbsHeightRem(fs: number, lay: MapLayout, note: boolean): number { return partsRem(mapSbsParts(fs, lay, note), fs); }

/** The stack's height as ONE length in rem. The stack's own height had its text parts in em. The game drew it
 *  36 rem too tall at text scale 1.0 (1080: stack 784 px, content 744 px): 9 em x (16 - 12) rem = 36 rem and 3.4 em x 4 rem = 13.6 rem with a note
 *  (measured 13.5), so Gameface resolved the em of this one height against the PARENT's font size (the panel's M text, 16 rem), not the stack's
 *  own XS text (12 rem). The harness resolves it against the stack's own, so it never saw it. So the height has no em: the parts in em become rem
 *  here, with the same xsFontRem the formulas use. Layout gate: the stack's inline height has no em unit. */
export function mapStackHeightCss(parts: MapParts, fs: number, sideRem: number): string {
  const rem = Math.round((parts.rem + sideRem + parts.em * xsFontRem(fs)) * 100) / 100;
  return `calc(${rem}rem + ${parts.fsRem}rem * var(--fontScale))`;
}

/** The map's left edge starts right of the game's top-left button row (the (i) button and up to two
 *  mod buttons, 3 buttons and their gaps: about 150 rem), so the panel never covers our own hub button or another mod's. The game puts a
 *  panel's left edge at x * (screen width - panel width), so x is this offset over that free width. */
export const MAP_PANEL_LEFT_REM = 150;
/** The panel's width in rem, stacked and side by side (.mapPanel / .mapPanelWide in hub.module.scss). */
export const MAP_PANEL_REM = 548;
export const MAP_PANEL_SBS_REM = 960;
export const MAP_PANEL_TOP = 0.12;
export function mapInitialX(screenWidthRem: number, panelRem: number): number {
  const free = screenWidthRem - panelRem;
  if (!(free > 0)) return 0;
  return Math.round(Math.max(0, Math.min(1, MAP_PANEL_LEFT_REM / free)) * 1000) / 1000;
}

/** The game's draggable panel keeps initialPosition from its mount (index.js DraggablePanel: useState(initialPosition)) and puts its top at
 *  y * (screen height - panel height), so a fixed y = 0.12 gives a tall panel a top of 0.12 x its free height. The top-left buttons end
 *  MAP_TOP_BUTTONS_REM down (measured 4K: 20..100 px, rem 2 px); the panel's top stays MAP_TOP_CLEAR_REM down: y is that over the free height
 *  the panel leaves (its predicted height plus MAP_TOP_SLACK_REM for a legend row or count line that comes later; never less free than the
 *  cap's MAP_PANEL_MARGIN_REM), rounded up, at least MAP_PANEL_TOP, at most 0.5. TrailMap remounts the panel when its layout mode changes
 *  (text scale, side by side, screen), so the game takes the new position. Layout gate: test-hub-layout mapPass "top-left buttons". */
export const MAP_TOP_BUTTONS_REM = 50;
export const MAP_TOP_CLEAR_REM = 60;
export const MAP_TOP_SLACK_REM = 24;
export function mapInitialY(viewRem: number, panelHeightRem: number): number {
  if (!(viewRem > 0) || !(panelHeightRem > 0)) return MAP_PANEL_TOP;
  const free = Math.max(MAP_PANEL_MARGIN_REM, viewRem - panelHeightRem - MAP_TOP_SLACK_REM);
  return Math.ceil(Math.max(MAP_PANEL_TOP, Math.min(0.5, MAP_TOP_CLEAR_REM / free)) * 1000) / 1000;
}
/** The panel's predicted height in rem: the header and the stack (with the note's lines reserved, as the cap does). */
export function mapPanelHeightRem(fs: number, parts: MapParts, sideRem: number): number { return mapHeaderRem(fs) + partsRem(parts, fs) + sideRem; }

/** The card that changes the areas takes the place of the frame and the legend, so the panel keeps its size: its height in rem, and the
 *  number of list rows (a lift and its area). sbs: one column, the list between the area's own three rows and the buttons; else the
 *  list stands beside them. The whole mountain (own false) has one row, the art style, over its list. */
export const AREA_ROW_REM = 28;          // .mapAreaRow, at text scale 1
export const AREA_LINE_REM = 22;         // .mapAreaLine, a list row, at text scale 1
export const AREA_PAD_REM = 14;          // .mapAreaCard, top and bottom
export const AREA_BUTTONS_REM = 32;      // .mapAreaButtons with its gap, at text scale 1
export function areaCardRem(fs: number, lay: MapLayout, sbs: boolean): number {
  const s = fs > 0 ? fs : 1;
  if (sbs) return partsRem(mapSbsFactsParts(lay), s) - 4;
  return partsRem({ rem: 17 + 7, em: SHARE_ROW_EM + mapStatRows(s) * mapStatRowEm(s) + lay.legendRows * LEGEND_ROW_EM, fsRem: 0 }, s);
}
export function areaListRows(fs: number, lay: MapLayout, sbs: boolean, own: boolean): number {
  const s = fs > 0 ? fs : 1, over = own && !sbs ? 0 : ((own ? 3 : sbs ? 2 : 1) * AREA_ROW_REM + AREA_BUTTONS_REM) * s;
  return Math.max(1, Math.floor((areaCardRem(s, lay, sbs) - AREA_PAD_REM - over) / (AREA_LINE_REM * s)) - 1);
}

// ---- the place pictograms ----------------------------------------------------------------
// Our own glyphs: a white glyph on a rounded badge with a thin paper keyline. The table is C#'s Pictos table number for number
// (PosterPictos.cs; test-hub-rules PICTO-twin). Ops in a unit square (y down): 1 polygon (n, n x/y), 2 disc (cx, cy, r), 3 butt stroke
// (w, n, n x/y), 4 round stroke (w, n, n x/y); op + 10 = a cut (the badge's color, drawn after the glyph); 0 ends a glyph.

/** Glyph ids; the building glyphs 0..8 are the fact bits 0..8. */
export const PICTO = { Tickets: 0, Food: 1, School: 2, FirstAid: 3, Restroom: 4, Lodging: 5, Medical: 6, Bus: 7, Train: 8, Parking: 9, PaidParking: 10 } as const;
export const PICTO_COUNT = 11;
export const PICTO_BUILDING_GLYPHS = 9;
export const PICTO_FACT_PARKING = 512;
export const PICTO_FACT_PAID = 1024;
/** The badge colors (C# Pictos.Ink / Aid / Blue): the panel's ink, the safety green of first aid (never a red cross), the road sign blue. */
export const PICTO_BG = ["rgb(34,42,60)", "rgb(0,122,77)", "rgb(22,82,160)"] as const;
export const PICTO_GLYPH = "rgb(255,255,255)";
export const PICTO_KEYLINE = "rgb(244,239,226)";
export function pictoBg(id: number): number { return id === PICTO.FirstAid ? 1 : id === PICTO.Medical || id === PICTO.Parking || id === PICTO.PaidParking ? 2 : 0; }
/** C# Pictos sizes in badge sides, and the caps per surface. */
export const PICTO_GAP_SHARE = 0.14;
export const PICTO_CORNER_SHARE = 0.2;
export const PICTO_GLYPH_SHARE = 0.72;
export const PICTO_KEYLINE_SHARE = 0.06;
export const PICTO_OFFSET_SHARE = 0.6;
export const PICTO_RING_SHARE = 1.2;
export const PICTO_LEADER_SHARE = 1.0;
/** A row's leader (C# Pictos.LeaderMaxShare) is at most this many badge sides long; a spot farther away is not taken. */
export const PICTO_LEADER_MAX_SHARE = 4;
export const PICTO_RINGS = 3;
/** The merge radius in badge sides (C# Pictos.MergeShare): a row's painted cluster is every building box this near its anchor. */
export const PICTO_MERGE_SHARE = 2.5;
export const PICTO_ROW_MAX = 5;
export const PICTO_PLAN_ROWS = 10;
export const PICTO_PLAN_LOTS = 6;
/** The badge side on the Plan (rem). */
export const PICTO_PLAN_REM = 16;

/** The glyph shapes (PosterPictos.cs Shapes, the same numbers). */
export const PICTO_SHAPES: readonly number[] = [
  // PICTO-SHAPES-BEGIN
  // Tickets
  1, 30, 0.127, 0.382, 0.818, 0.272, 0.833, 0.368, 0.814, 0.374, 0.797, 0.385, 0.783, 0.399, 0.773, 0.417,
  0.768, 0.437, 0.769, 0.457, 0.774, 0.477, 0.785, 0.494, 0.8, 0.508, 0.818, 0.518, 0.838, 0.523, 0.858, 0.522,
  0.873, 0.618, 0.182, 0.728, 0.167, 0.632, 0.186, 0.626, 0.203, 0.615, 0.217, 0.601, 0.227, 0.583, 0.232, 0.563,
  0.231, 0.543, 0.226, 0.523, 0.215, 0.506, 0.2, 0.492, 0.182, 0.482, 0.162, 0.477, 0.142, 0.478, 0,
  // Food
  3, 0.075, 2, 0.165, 0.08, 0.165, 0.4, 3, 0.075, 2, 0.28, 0.08, 0.28, 0.4, 3, 0.075,
  2, 0.395, 0.08, 0.395, 0.4, 1, 6, 0.13, 0.38, 0.43, 0.38, 0.405, 0.48, 0.345, 0.53, 0.215,
  0.53, 0.155, 0.48, 4, 0.1, 2, 0.28, 0.5, 0.28, 0.92, 1, 7, 0.6, 0.08, 0.66, 0.08,
  0.76, 0.15, 0.82, 0.27, 0.84, 0.4, 0.82, 0.55, 0.6, 0.55, 4, 0.1, 2, 0.655, 0.52, 0.655,
  0.92, 0,
  // School
  1, 4, 0.5, 0.04, 0.94, 0.25, 0.5, 0.46, 0.06, 0.25, 1, 10, 0.24, 0.36, 0.5, 0.49,
  0.76, 0.36, 0.76, 0.53, 0.68, 0.57, 0.59, 0.59, 0.5, 0.595, 0.41, 0.59, 0.32, 0.57, 0.24, 0.53,
  4, 0.1, 3, 0.05, 0.76, 0.82, 0.9, 0.9, 0.76, 1, 4, 0.46, 0.72, 0.54, 0.72, 0.54,
  0.84, 0.46, 0.84, 0,
  // FirstAid
  1, 4, 0.37, 0.12, 0.63, 0.12, 0.63, 0.88, 0.37, 0.88, 1, 4, 0.12, 0.37, 0.88, 0.37,
  0.88, 0.63, 0.12, 0.63, 0,
  // Restroom
  2, 0.22, 0.16, 0.095, 1, 4, 0.11, 0.3, 0.33, 0.3, 0.33, 0.62, 0.11, 0.62, 1, 4,
  0.125, 0.6, 0.21, 0.6, 0.21, 0.92, 0.125, 0.92, 1, 4, 0.23, 0.6, 0.315, 0.6, 0.315, 0.92,
  0.23, 0.92, 2, 0.77, 0.16, 0.095, 1, 4, 0.69, 0.3, 0.85, 0.3, 0.97, 0.7, 0.57, 0.7,
  1, 4, 0.665, 0.68, 0.75, 0.68, 0.75, 0.92, 0.665, 0.92, 1, 4, 0.79, 0.68, 0.875, 0.68,
  0.875, 0.92, 0.79, 0.92, 0,
  // Lodging
  1, 4, 0.06, 0.16, 0.17, 0.16, 0.17, 0.84, 0.06, 0.84, 1, 4, 0.06, 0.55, 0.94, 0.55,
  0.94, 0.71, 0.06, 0.71, 1, 4, 0.83, 0.62, 0.94, 0.62, 0.94, 0.84, 0.83, 0.84, 2, 0.3,
  0.41, 0.105, 1, 6, 0.45, 0.33, 0.82, 0.33, 0.94, 0.44, 0.94, 0.56, 0.43, 0.56, 0.43, 0.37,
  0,
  // Medical
  1, 4, 0.22, 0.13, 0.38, 0.13, 0.38, 0.87, 0.22, 0.87, 1, 4, 0.62, 0.13, 0.78, 0.13,
  0.78, 0.87, 0.62, 0.87, 1, 4, 0.37, 0.42, 0.63, 0.42, 0.63, 0.58, 0.37, 0.58, 0,
  // Bus
  1, 6, 0.16, 0.12, 0.84, 0.12, 0.92, 0.2, 0.92, 0.78, 0.08, 0.78, 0.08, 0.2, 1, 4,
  0.16, 0.74, 0.34, 0.74, 0.34, 0.9, 0.16, 0.9, 1, 4, 0.66, 0.74, 0.84, 0.74, 0.84, 0.9,
  0.66, 0.9, 11, 4, 0.15, 0.22, 0.85, 0.22, 0.85, 0.5, 0.15, 0.5, 12, 0.25, 0.64, 0.065,
  12, 0.75, 0.64, 0.065, 0,
  // Train
  1, 6, 0.36, 0.02, 0.64, 0.02, 0.77, 0.14, 0.77, 0.63, 0.23, 0.63, 0.23, 0.14, 11, 4,
  0.29, 0.17, 0.71, 0.17, 0.71, 0.36, 0.29, 0.36, 12, 0.35, 0.5, 0.055, 12, 0.65, 0.5, 0.055,
  3, 0.1, 2, 0.37, 0.63, 0.15, 0.97, 3, 0.1, 2, 0.63, 0.63, 0.85, 0.97, 3, 0.1,
  2, 0.25, 0.83, 0.75, 0.83, 0,
  // Parking
  1, 4, 0.27, 0.12, 0.43, 0.12, 0.43, 0.88, 0.27, 0.88, 1, 13, 0.27, 0.12, 0.518, 0.12,
  0.595, 0.132, 0.664, 0.168, 0.72, 0.223, 0.755, 0.293, 0.768, 0.37, 0.755, 0.447, 0.72, 0.517, 0.664, 0.572,
  0.595, 0.608, 0.518, 0.62, 0.27, 0.62, 11, 11, 0.43, 0.272, 0.518, 0.272, 0.555, 0.279, 0.587, 0.301,
  0.608, 0.332, 0.616, 0.37, 0.608, 0.408, 0.587, 0.439, 0.555, 0.461, 0.518, 0.468, 0.43, 0.468, 0,
  // PaidParking
  1, 4, 0.05, 0.12, 0.185, 0.12, 0.185, 0.88, 0.05, 0.88, 1, 13, 0.05, 0.12, 0.257, 0.12,
  0.32, 0.13, 0.377, 0.159, 0.423, 0.205, 0.452, 0.262, 0.462, 0.325, 0.452, 0.388, 0.423, 0.445, 0.377, 0.491,
  0.32, 0.52, 0.257, 0.53, 0.05, 0.53, 11, 11, 0.185, 0.248, 0.257, 0.248, 0.286, 0.254, 0.311, 0.271,
  0.328, 0.296, 0.333, 0.325, 0.328, 0.354, 0.311, 0.379, 0.286, 0.396, 0.257, 0.402, 0.185, 0.402, 3, 0.115,
  21, 0.851, 0.333, 0.82, 0.299, 0.778, 0.28, 0.732, 0.28, 0.69, 0.299, 0.659, 0.333, 0.644, 0.377, 0.649,
  0.423, 0.672, 0.463, 0.71, 0.49, 0.755, 0.5, 0.8, 0.51, 0.838, 0.537, 0.861, 0.577, 0.866, 0.623, 0.851,
  0.667, 0.82, 0.701, 0.778, 0.72, 0.732, 0.72, 0.69, 0.701, 0.659, 0.667, 3, 0.085, 2, 0.755, 0.1,
  0.755, 0.24, 3, 0.085, 2, 0.755, 0.76, 0.755, 0.9, 0,
  // PICTO-SHAPES-END
];

function pictoSize(op: number, p: number): number {
  const b = op > 10 ? op - 10 : op;
  return b === 1 ? 2 + 2 * PICTO_SHAPES[p + 1] : b === 2 ? 4 : 3 + 2 * PICTO_SHAPES[p + 2];
}
/** Where each glyph starts in PICTO_SHAPES. */
export function pictoStarts(): number[] {
  const out: number[] = [];
  let p = 0;
  for (let g = 0; g < PICTO_COUNT && p < PICTO_SHAPES.length; g++) {
    out.push(p);
    while (p < PICTO_SHAPES.length && PICTO_SHAPES[p] !== 0) p += pictoSize(PICTO_SHAPES[p], p);
    p++;
  }
  return out;
}
const PICTO_AT = pictoStarts();

/** The glyphs of a row's facts: the P or P$ badge for a parking row, else bits 0..8 in order, at most PICTO_ROW_MAX. */
export function pictoIds(facts: number): number[] {
  if ((facts & PICTO_FACT_PARKING) !== 0) return [(facts & PICTO_FACT_PAID) !== 0 ? PICTO.PaidParking : PICTO.Parking];
  const out: number[] = [];
  for (let b = 0; b < PICTO_BUILDING_GLYPHS && out.length < PICTO_ROW_MAX; b++) if ((facts & (1 << b)) !== 0) out.push(b);
  return out;
}

/** A row of n badges of side s: its box with the keyline (C# Pictos.RowSize). */
export function pictoRowSize(n: number, s: number): { w: number; h: number } {
  const k = Math.max(s * PICTO_KEYLINE_SHARE, 0.5);
  return { w: n * s + Math.max(0, n - 1) * s * PICTO_GAP_SHARE + 2 * k, h: s + 2 * k };
}

/** One SVG primitive of a badge, in the caller's units. */
export type PictoEl =
  | { t: "poly"; pts: string; fill: string }
  | { t: "circle"; cx: number; cy: number; r: number; fill: string }
  | { t: "line"; pts: string; stroke: string; w: number; round: boolean };

const r3 = (v: number): number => Math.round(v * 1000) / 1000;

/** A rounded rectangle as a polygon (Gameface draws polygons; no rx, no path arcs needed). */
export function roundRectPts(x: number, y: number, w: number, h: number, r: number): string {
  const rr = Math.max(0, Math.min(r, w / 2, h / 2));
  const pts: string[] = [];
  const corner = (cx: number, cy: number, a0: number): void => {
    for (let i = 0; i <= 4; i++) {
      const a = ((a0 + (90 * i) / 4) * Math.PI) / 180;
      pts.push(`${r3(cx + rr * Math.cos(a))},${r3(cy + rr * Math.sin(a))}`);
    }
  };
  corner(x + w - rr, y + rr, 270);
  corner(x + w - rr, y + h - rr, 0);
  corner(x + rr, y + h - rr, 90);
  corner(x + rr, y + rr, 180);
  return pts.join(" ");
}

/** A badge of glyph `id` with its top-left corner at x, y (the badge proper, the keyline around it) and side s: the keyline, the
 *  badge, the glyph, the cuts. */
export function pictoBadge(id: number, x: number, y: number, s: number): PictoEl[] {
  const bg = PICTO_BG[pictoBg(id)];
  const k = Math.max(s * PICTO_KEYLINE_SHARE, 0.5), r = s * PICTO_CORNER_SHARE;
  const out: PictoEl[] = [
    { t: "poly", pts: roundRectPts(x - k, y - k, s + 2 * k, s + 2 * k, r + k), fill: PICTO_KEYLINE },
    { t: "poly", pts: roundRectPts(x, y, s, s, r), fill: bg },
  ];
  const g = s * PICTO_GLYPH_SHARE, o = (s - g) / 2;
  const P = (vx: number, vy: number): string => `${r3(x + o + vx * g)},${r3(y + o + vy * g)}`;
  const cuts: PictoEl[] = [];
  let p = PICTO_AT[id] ?? PICTO_SHAPES.length;
  while (p < PICTO_SHAPES.length && PICTO_SHAPES[p] !== 0) {
    const op = PICTO_SHAPES[p], cut = op > 10, b = cut ? op - 10 : op, fill = cut ? bg : PICTO_GLYPH;
    const dst = cut ? cuts : out;
    if (b === 1) {
      const n = PICTO_SHAPES[p + 1], pts: string[] = [];
      for (let j = 0; j < n; j++) pts.push(P(PICTO_SHAPES[p + 2 + 2 * j], PICTO_SHAPES[p + 3 + 2 * j]));
      dst.push({ t: "poly", pts: pts.join(" "), fill });
    } else if (b === 2) {
      dst.push({ t: "circle", cx: r3(x + o + PICTO_SHAPES[p + 1] * g), cy: r3(y + o + PICTO_SHAPES[p + 2] * g), r: r3(PICTO_SHAPES[p + 3] * g), fill });
    } else {
      const n = PICTO_SHAPES[p + 2], pts: string[] = [];
      for (let j = 0; j < n; j++) pts.push(P(PICTO_SHAPES[p + 3 + 2 * j], PICTO_SHAPES[p + 4 + 2 * j]));
      dst.push({ t: "line", pts: pts.join(" "), stroke: fill, w: r3(PICTO_SHAPES[p + 1] * g), round: b === 4 });
    }
    p += pictoSize(op, p);
  }
  return [...out, ...cuts];
}

/** A row's badges (ids) in a box centered at cx, cy with side s (pictoRowSize's box). */
export function pictoRow(ids: readonly number[], cx: number, cy: number, s: number): PictoEl[] {
  const { w, h } = pictoRowSize(ids.length, s);
  const k = (h - s) / 2;
  const out: PictoEl[] = [];
  ids.forEach((id, j) => out.push(...pictoBadge(id, cx - w / 2 + k + j * s * (1 + PICTO_GAP_SHARE), cy - h / 2 + k, s)));
  return out;
}

/** One merged row of places: x, y in map units, the fact bits, car spaces, members, kind, rank. */
export interface PlaceRow { x: number; y: number; facts: number; spaces: number; members: number; kind: number; rank: number }

/** The rows of a binding field (`places` / `panoPlaces`) read defensively: an array of rows, else none. An older
 *  C# side may not send the field. */
export function placeRowsOf(raw: unknown): PlaceRow[] {
  if (!Array.isArray(raw)) return [];
  const num = (v: unknown): number => (typeof v === "number" && Number.isFinite(v) ? v : 0);
  return raw.filter((r) => r && typeof r === "object").map((r) => {
    const o = r as Record<string, unknown>;
    return { x: num(o.x), y: num(o.y), facts: num(o.facts) | 0, spaces: num(o.spaces), members: num(o.members), kind: num(o.kind) | 0, rank: num(o.rank) };
  });
}

/** The spots of a row box (w x h) around its anchor, ring by ring: above, above-left, above-right, left, right (C# PosterPaint PlaceBadges). */
export function badgeSpots(ax: number, ay: number, w: number, h: number, s: number): [number, number][] {
  const out: [number, number][] = [];
  for (let ring = 1; ring <= PICTO_RINGS; ring++) {
    const gap = s * (PICTO_OFFSET_SHARE + (ring - 1) * PICTO_RING_SHARE);
    const up = ay - gap - h / 2, side = s * 0.3;
    out.push([ax, up], [ax - w / 2 - side, up], [ax + w / 2 + side, up], [ax - gap - w / 2, ay - h / 2], [ax + gap + w / 2, ay - h / 2]);
  }
  return out;
}

/** Whether segments a-b and c-d cross (C# PosterPaint.SegsCross). */
export function segsCross(ax: number, ay: number, bx: number, by: number, cx: number, cy: number, dx: number, dy: number): boolean {
  const rx = bx - ax, ry = by - ay, qx = dx - cx, qy = dy - cy, den = rx * qy - ry * qx;
  if (Math.abs(den) < 1e-6) return false;
  const ex = cx - ax, ey = cy - ay, t = (ex * qy - ey * qx) / den, u = (ex * ry - ey * rx) / den;
  return t >= 0 && t <= 1 && u >= 0 && u <= 1;
}

/** Whether any of `segs` ([x0, y0, x1, y1], the visible trail and lift lines) runs between a and b (C# PosterPaint.LineBetween). */
export function lineBetween(ax: number, ay: number, bx: number, by: number, segs: readonly (readonly number[])[]): boolean {
  return segs.some((q) => segsCross(ax, ay, bx, by, q[0], q[1], q[2], q[3]));
}

/** A placed row of badges: the row's index, its glyphs, its box (center, size) and the leader's end on the box (from the row's anchor). */
export interface BadgePlaced { i: number; ids: number[]; x: number; y: number; w: number; h: number; ax: number; ay: number; lead: [number, number] | null }

/** Greedy badge placement (rows in priority order, building rows and P badges each to their cap): the first spot `ok` accepts (with its
 *  leader when one is needed). `ok` checks the box and the leader against what the surface already holds and keeps the box when it fits.
 *  A row's body is the painted building box under its anchor (badgeBodyOf;
 *  a lot or no box: the anchor), its cluster every box within PICTO_MERGE_SHARE sides (badgeClusterOf). Each ring tries 8 spots: above,
 *  above-left, above-right, left, right of the anchor, then left and right of the cluster at the body's height and under the cluster. The
 *  first pass takes only spots with no line in `segs` between the body and the row, so a row stays on its place's side of a trail or lift
 *  line; only when none is free, the second pass takes any spot. A row across a line, or farther than PICTO_LEADER_SHARE sides from its
 *  cluster, gets a leader from the anchor. `boxes` are the visible building boxes (none on the Plan: body and cluster are the anchor). */
export function placeBadges(rows: readonly PlaceRow[], s: number, capRows: number, capLots: number,
  ok: (x: number, y: number, w: number, h: number, lead: [number, number] | null, ax: number, ay: number, lot: boolean) => boolean,
  segs: readonly (readonly number[])[] = [], boxes: readonly MapRect[] = [], lots: readonly MapRect[] = []): { placed: BadgePlaced[]; dropped: number } {
  const placed: BadgePlaced[] = [];
  const clamp = (v: number, lo: number, hi: number): number => Math.max(lo, Math.min(v, hi));
  let nRows = 0, nLots = 0, dropped = 0;
  rows.forEach((r, i) => {
    const lot = (r.facts & PICTO_FACT_PARKING) !== 0;
    if (lot ? nLots >= capLots : nRows >= capRows) return;
    const ids = pictoIds(r.facts);
    if (ids.length === 0) return;
    const { w, h } = pictoRowSize(ids.length, s);
    const own = lot ? { x: r.x, y: r.y, w: 0, h: 0 } : badgeBodyOf(r.x, r.y, boxes, s);
    const cl = lot ? own : badgeClusterOf(r.x, r.y, own, boxes, PICTO_MERGE_SHARE * s);
    const bx = own.x + own.w / 2, by = own.y + own.h / 2;
    // A lot row whose lot is painted sits on the patch's middle (its anchor), no leader
    if (lot && lots.some((q) => r.x >= q.x && r.x <= q.x + q.w && r.y >= q.y && r.y <= q.y + q.h) && ok(r.x, r.y, w, h, null, r.x, r.y, true)) {
      placed.push({ i, ids, x: r.x, y: r.y, w, h, ax: r.x, ay: r.y, lead: null });
      nLots++;
      return;
    }
    for (let pass = 0; pass < 2; pass++) {
      for (let ring = 1; ring <= PICTO_RINGS; ring++) {
        const gap = s * (PICTO_OFFSET_SHARE + (ring - 1) * PICTO_RING_SHARE), up = r.y - gap - h / 2, side = s * 0.3;
        // 8-9 beside the cluster at its middle
        for (let c = 0; c < 10; c++) {
          const x = c === 0 || c === 7 ? r.x : c === 1 ? r.x - w / 2 - side : c === 2 ? r.x + w / 2 + side
            : c === 3 ? r.x - gap - w / 2 : c === 4 ? r.x + gap + w / 2 : c === 5 || c === 8 ? cl.x - gap - w / 2 : cl.x + cl.w + gap + w / 2;
          const y = c < 3 ? up : c < 5 ? r.y - h / 2 : c < 7 ? by : c === 7 ? cl.y + cl.h + gap + h / 2 : cl.y + cl.h / 2;
          const ex = clamp(r.x, x - w / 2, x + w / 2), ey = clamp(r.y, y - h / 2, y + h / 2);
          const across = lineBetween(bx, by, clamp(bx, x - w / 2, x + w / 2), clamp(by, y - h / 2, y + h / 2), segs);
          if (pass === 0 && across) continue;
          const far = Math.hypot(clamp(ex, cl.x, cl.x + cl.w) - ex, clamp(ey, cl.y, cl.y + cl.h) - ey) > s * PICTO_LEADER_SHARE;
          const lead: [number, number] | null = far || across ? [ex, ey] : null;
          if (lead && Math.hypot(ex - r.x, ey - r.y) > PICTO_LEADER_MAX_SHARE * s) continue;
          if (!ok(x, y, w, h, lead, r.x, r.y, lot)) continue;
          placed.push({ i, ids, x, y, w, h, ax: r.x, ay: r.y, lead });
          if (lot) nLots++; else nRows++;
          return;
        }
      }
    }
    dropped++;
  });
  return { placed, dropped };
}

/** The building box under an anchor (C# PosterPaint.BodyOf twin: the anchor within its x span, between its top less 0.1 side
 *  and its bottom; the nearest in x wins), else the anchor as an empty box. */
export function badgeBodyOf(ax: number, ay: number, boxes: readonly MapRect[], s: number): MapRect {
  let body: MapRect = { x: ax, y: ay, w: 0, h: 0 }, best = Infinity;
  for (const q of boxes) {
    const dx = Math.abs(q.x + q.w / 2 - ax);
    if (ax >= q.x - s * 0.05 && ax <= q.x + q.w + s * 0.05 && ay >= q.y - s * 0.1 && ay <= q.y + q.h + s * 0.05 && dx < best) {
      best = dx;
      body = q;
    }
  }
  return body;
}

/** The union of a row's own box and every building box within `radius` of its anchor (C# PosterPaint.ClusterOf twin). */
export function badgeClusterOf(ax: number, ay: number, own: MapRect, boxes: readonly MapRect[], radius: number): MapRect {
  let x0 = own.x, y0 = own.y, x1 = own.x + own.w, y1 = own.y + own.h;
  for (const q of boxes) {
    const nx = Math.max(q.x, Math.min(ax, q.x + q.w)), ny = Math.max(q.y, Math.min(ay, q.y + q.h));
    if (Math.hypot(nx - ax, ny - ay) > radius) continue;
    x0 = Math.min(x0, q.x); y0 = Math.min(y0, q.y); x1 = Math.max(x1, q.x + q.w); y1 = Math.max(y1, q.y + q.h);
  }
  return { x: x0, y: y0, w: x1 - x0, h: y1 - y0 };
}

/** The glyphs of a drawn set (TrailMapState.panoMask, one bit each), in id order. */
export function pictoOfMask(mask: number): number[] {
  return Array.from({ length: PICTO_COUNT }, (_, id) => id).filter((id) => (mask & (1 << id)) !== 0);
}

/** The glyphs a set of placed rows shows, in id order (the legend's and the key's items: only what the picture shows). */
export function pictoShown(placed: readonly { ids: readonly number[] }[]): number[] {
  const seen = new Set<number>();
  for (const b of placed) for (const id of b.ids) seen.add(id);
  return [...seen].sort((a, b) => a - b);
}

/** Slot 6 (4K, Plan, text scale 1.5): a saved or failed note goes away after this long; "Saving" stays while it saves. */
export const EXPORT_NOTE_MS = 10000;
export function exportNoteVisible(note: ExportNote, ageMs: number): boolean {
  if (note === "") return false;
  return note === "saving" || ageMs < EXPORT_NOTE_MS;
}

/** The base names on the Plan, after every trail and lift name (they never move one): under the outline, above it, at its sides, then in
 *  its middle. A spot is inside the map, off every box and every name before it; one that covers no drawn line first. A name without a spot
 *  is left out (its outline still draws). `boxes`: the placed names and the reserved rectangles. */
export function planBaseNames(bases: readonly TrailMapBase[], boxes: readonly MapRect[], lines: readonly (readonly number[])[], scale = 1): PlacedLabel[] {
  const h = labelLineU(scale), gap = 4;
  const taken: MapRect[] = [...boxes];
  const out: PlacedLabel[] = [];
  bases.forEach((b, i) => {
    let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
    for (const l of b.lines) for (let k = 0; k + 1 < l.length; k += 2) {
      x0 = Math.min(x0, l[k]); x1 = Math.max(x1, l[k]); y0 = Math.min(y0, l[k + 1]); y1 = Math.max(y1, l[k + 1]);
    }
    if (!b.name || !(x1 >= x0)) return;
    const w = labelWidthU(b.name.length, false, scale), cx = (x0 + x1) / 2 - w / 2, cy = (y0 + y1) / 2 - h / 2;
    const spots: [number, number][] = [];
    for (const dx of [0, -w / 2, w / 2]) spots.push([cx + dx, y1 + gap], [cx + dx, y0 - gap - h]);
    spots.push([x1 + gap, cy], [x0 - gap - w, cy], [cx, cy]);
    const free = spots.filter(([x, y]) => x >= 0 && y >= 0 && x + w <= TRAIL_MAP_UNITS && y + h <= TRAIL_MAP_UNITS
      && !taken.some((k) => x < k.x + k.w && k.x < x + w && y < k.y + k.h && k.y < y + h));
    const at = free.find(([x, y]) => !lines.some((l) => lineHitsRect(l, { x, y, w, h }))) ?? free[0];
    if (!at) return;
    taken.push({ x: at[0], y: at[1], w, h });
    out.push({ i, x: at[0], y: at[1], w });
  });
  return out;
}

/** The Plan's badge side in map units (PICTO_PLAN_REM over the 520 rem picture). */
export const PICTO_PLAN_U = PICTO_PLAN_REM / PANO_REM_PER_U;
/** The Plan's badge rows, placed after the names (placeLabels): each row in priority order takes the first spot around its place
 *  (badgeSpots) inside the map that covers no name box, no reserved box, no badge placed before it and no drawn line (the trails and the
 *  lifts); a row away from its place gets a leader that crosses no name box and no badge. `boxes` are the placed names and the reserved
 *  rectangles (map units, top-left corner). */
export function planBadges(rows: readonly PlaceRow[], boxes: readonly MapRect[], lines: readonly (readonly number[])[], s: number = PICTO_PLAN_U): BadgePlaced[] {
  const taken: MapRect[] = boxes.map((r) => ({ ...r }));
  const clash = (r: MapRect): boolean => taken.some((k) => r.x < k.x + k.w && k.x < r.x + r.w && r.y < k.y + k.h && k.y < r.y + r.h);
  const segs: number[][] = [];
  for (const l of lines) for (let i = 0; i + 3 < l.length; i += 2) segs.push([l[i], l[i + 1], l[i + 2], l[i + 3]]);
  return placeBadges(rows, s, PICTO_PLAN_ROWS, PICTO_PLAN_LOTS, (x, y, w, h, lead, ax, ay) => {
    const r = { x: x - w / 2, y: y - h / 2, w, h };
    if (r.x < 0 || r.y < 0 || r.x + w > TRAIL_MAP_UNITS || r.y + h > TRAIL_MAP_UNITS) return false;
    if (clash(r) || lines.some((l) => lineHitsRect(l, r))) return false;
    if (lead && taken.some((k) => segmentHitsRect(ax, ay, lead[0], lead[1], k))) return false;
    taken.push(r);
    return true;
  }, segs).placed;
}

/* ---- The terrain park badge. NA maps mark freestyle terrain with an orange oval;
 * both gradings use it here, with the size letter (TrailMapTrail.park: 1 S, 2 M, 3 L). It sits at the trail's middle point. */

/** The badge's orange. */
export const PARK_ORANGE = "#ef7d1a";
/** The oval's half axes in map units (the lift top disc is r 7). */
export const PARK_BADGE_RX = 15, PARK_BADGE_RY = 10;

/** The badge's point: half way along a spine's map points (x, y pairs), the mid arc of the line (not the middle vertex
 *  of the simplified points). Null without a park or a spine of under 2 points. */
export function parkBadgeAt(park: number, pts: readonly number[]): [number, number] | null {
  const n = Math.floor(pts.length / 2);
  if (!(park >= 1 && park <= 3) || n < 2) return null;
  const acc = lengths(pts);
  return pointAt(pts, acc, (acc[acc.length - 1] ?? 0) / 2);
}

/** The room a badge keeps free of names (placeLabels' reserved rectangles): the oval plus its keyline and 3 units. */
export function parkBadgeRect(at: readonly [number, number]): MapRect {
  const rx = PARK_BADGE_RX + 3, ry = PARK_BADGE_RY + 3;
  return { x: at[0] - rx, y: at[1] - ry, w: 2 * rx, h: 2 * ry };
}

/** The oval as a 20-gon (SVG points text; Gameface draws polygons, and the hub never uses SVG <text>: HistoryChart.tsx). */
export function parkOvalPoints(cx: number, cy: number, rx: number = PARK_BADGE_RX, ry: number = PARK_BADGE_RY): string {
  const out: string[] = [];
  for (let k = 0; k < 20; k++) {
    const a = (k / 20) * Math.PI * 2;
    out.push(`${(cx + rx * Math.cos(a)).toFixed(1)},${(cy + ry * Math.sin(a)).toFixed(1)}`);
  }
  return out.join(" ");
}

/** The size letters as strokes in a box of half width 4 and half height 6 map units around the badge's center (index = park size). */
export const PARK_GLYPH: readonly (readonly (readonly number[])[])[] = [
  [],
  [[4, -5, 2, -6, -2, -6, -4, -4, -4, -2, 4, 2, 4, 4, 2, 6, -2, 6, -4, 5]],   // S
  [[-4, 6, -4, -6, 0, 1, 4, -6, 4, 6]],                                       // M
  [[-3, -6, -3, 6, 4, 6]],                                                   // L
];

/** A glyph stroke's SVG points text at the badge center. */
export function parkGlyphPoints(stroke: readonly number[], cx: number, cy: number): string {
  const out: string[] = [];
  for (let i = 0; i + 1 < stroke.length; i += 2) out.push(`${cx + stroke[i]},${cy + stroke[i + 1]}`);
  return out.join(" ");
}
