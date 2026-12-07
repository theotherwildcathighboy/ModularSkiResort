/*
 * src/hub/trailMapRules.ts - pure display rules of the trail map (1.1 T6, contract 70) and the lift rows' "Last ride" clock.
 * The map draws C#'s map units (TRAIL_MAP_UNITS per side, north up). Everything here is pure: tools/test-hub-rules.js (T-map) holds its
 * literal oracles. Values only from ../bindings and ./units.
 * Colors: an SVG attribute takes no CSS variable, so the map's colors are literals here. Each one mirrors a hub.module.scss token, and
 * test-hub-rules checks that every MAP_COLOR value equals its token (MAP_COLOR_TOKEN), so the palette keeps one definition in effect.
 */
import { BAND, OPEN_STATE, TRAIL_KIND, entityId, TRAIL_MAP_EXPORT, TRAIL_MAP_EXPORT_FAIL, TRAIL_MAP_PANO_LINE, TRAIL_MAP_SPOT, TRAIL_MAP_UNITS } from "../bindings";
import type { TrailMapLift, TrailMapSpot, TrailMapState, TrailMapTrail } from "../bindings";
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

/** The terrain codes (contract 73, wave 4 R1): one base-36 character per cell = tone x SHADE_BANDS + band (C# TrailMapRules.ShadeChar).
 *  Tone 0 (shadow) .. SHADE_TONES - 1 (snow) in steps centered on flat ground (SHADE_FLAT_TONE = relief TONE_FLAT); band 0 valley ..
 *  SHADE_BANDS - 1 summit. test-hub-rules T-map.3 reads these values out of TrailMapRules.cs. */
export const SHADE_TONES = 12;
export const SHADE_BANDS = 3;
export const SHADE_FLAT_TONE = 9;
export const TONE_FLAT = 0.86;

/** The shadow hue every tone blends from, and each band's snow tint it blends to (valley, middle, summit snow). The middle is the
 *  valley-to-summit mix at 0.5 ^ 0.8 (the research mock's height curve), so the valley is the one tuned value: T328 lightened it from
 *  [206, 214, 225] (flat valley ground read darker than the paper strip, WAVE4 open call 6). C# TrailMapRules ShadowR.. / ValleyR.. /
 *  MiddleR.. / SummitR.. hold the same numbers for the relief texture: test-hub-rules T-map.3 reads them. */
export const SHADE_SHADOW: readonly [number, number, number] = [62, 78, 104];
export const SHADE_SNOW: readonly (readonly [number, number, number])[] = [[240, 244, 250], [247, 249, 253], [252, 253, 255]];

/** T337, the shadow floor (C# TrailMapRules.ToneFloor / ToneKnee / ShadowCurve, test-hub-rules T-map.3 reads them): tones under the knee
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

/** Contract 74 (T328): how long the relief image may take to show before the map falls back to its cells (ms). A live:// texture loads in a
 *  frame or two (wave-5 slot); the margin covers a slow first frame after a load. */
export const RELIEF_LOAD_MS = 5000;

/** Whether the map shows the relief image: C# sent a URL (`relief`, contract 74) and the UI has not seen that URL fail. Otherwise the
 *  cells draw (shadeRuns), never a blank map. */
export function reliefShown(relief: string | undefined, failedUrl: string): boolean {
  return !!relief && relief !== failedUrl;
}

/** Contract 75 (T337): where the relief image sits in the map box, in percent of the box side (left, top, size), from the box the texture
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

/** Contract 75 (T337): the relief's layer bits (C# TrailMapReliefSystem.LayerForest / LayerWater, bindings TRAIL_MAP_LAYER). */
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
 *  shadeRuns leaves it out (wave 4: flat ground is no longer paper, so the skip is the commonest code, not a fixed one). */
export function shadeBase(shade: string, grid: number): number {
  if (!shade || !(grid > 0) || shade.length < grid * grid) return -1;
  const counts = new Array<number>(SHADE_TONES * SHADE_BANDS).fill(0);
  for (let i = 0; i < grid * grid; i++) { const d = shadeCode(shade.charCodeAt(i)); if (d >= 0) counts[d]++; }
  let best = -1;
  for (let d = 0; d < counts.length; d++) if (counts[d] > 0 && (best < 0 || counts[d] > counts[best])) best = d;
  return best;
}

/** The terrain as rects of equal codes, `skip` left out (the background shows through): equal codes merge along a row, and a run equal to
 *  the one above it (same columns, same code) grows that rect down (T6b). A string of the wrong length or a bad character yields nothing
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
 *  (SHADE_TONES - 1) clamped to 0..1 (the C# steps are centered on flat ground), through the shadow floor (shadeTone, T337). Opaque. */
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
 *  left (T337: the summit, where lift tops crowd the four sides). The text box is `w` x `h`; `gap` clears the point's own mark.
 *  T353a (calls 1 and 10): `side` "above" (the summit and the secondary peaks) is an above-only fan: straight above, then a quarter and a half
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

/** r11 map-fit item 8 (the owner: green trails still need smoothing): Chaikin corner cutting on a trail or cat track line (flat x, y pairs), the
 *  two end points pinned (trails still meet lifts, junctions and terminals; a point two trails share at an end stays shared). Each pass replaces
 *  every inner corner by two points at 1/4 and 3/4 of its two segments. 3 passes turn the Corwen sources' sharpest corner (61 deg) into 18 deg or
 *  less. The point count is capped: a line stops smoothing once another pass would pass MAP_SMOOTH_MAX_PTS points. Lifts are never passed here
 *  (a lift is a straight cable). */
export const MAP_SMOOTH_PASSES = 3;

/** Contract 87 (T355a): a trail's label with its saved number before the name ("12 Falcon Plunge"). A number under 1 or no name gives the
 *  name alone. Total: any input answers. */
export function trailLabel(number: number | null | undefined, name: string | null | undefined): string {
  const n = name ?? "";
  return typeof number === "number" && number >= 1 && n !== "" ? `${Math.floor(number)} ${n}` : n;
}

/** Contract 87 (T355a): the map as the Plan and the panorama label it. While Options "Trail numbers" is on (numbersOn), every numbered trail
 *  and trail line carries "12 Falcon Plunge" as its name, so the label fit counts the digits too. The number field stays the saved number.
 *  The same object when the switch is off or nothing carries a number. */
export function numberedMap(map: TrailMapState): TrailMapState {
  if (!map.numbersOn) return map;
  const trails = map.trails ?? [];
  const lines = map.panoLines ?? [];
  if (!trails.some((t) => t.number >= 1) && !lines.some((l) => l.number >= 1)) return map;
  // a trail named by the fallback "Trail N" already holds its number (defaultName): no prefix, on the Plan or on its panorama line
  const plain = new Set(trails.filter((t) => t.defaultName).map((t) => entityId(t.entity)));
  return {
    ...map,
    trails: trails.map((t) => (t.number >= 1 && t.name && !t.defaultName ? { ...t, name: trailLabel(t.number, t.name) } : t)),
    panoLines: lines.map((l) => (l.kind === TRAIL_MAP_PANO_LINE.Trail && l.number >= 1 && l.name && !plain.has(entityId(l.entity))
      ? { ...l, name: trailLabel(l.number, l.name) } : l)),
  };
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
  /** T337: leader spots [x, y, pinX, pinY] after the near spots (labelLeadSpots). */
  lead?: readonly (readonly [number, number, number, number])[];
  /** T353a: how many near spots to try (default LABEL_MAX_SPOTS); the summit, base and peak fans try SPOT_FAN_SPOTS. */
  max?: number;
  /** T337: the index of the label's own line in placeLabels' `lines` (the one line it may touch in the clean pass); none = -1 / absent. */
  line?: number;
  /** r14 (test slot 8: "8 names not shown" at text scale 1.5): the number disc this label falls back to when its name finds no spot (a numbered
   *  trail): the number's digit count and the spots to try, on the label's own line (placeDiscSpots). Absent = the label drops as before. */
  disc?: { chars: number; spots: readonly (readonly [number, number])[] };
}

/** Map units per character and per line of a label (the map draws LABEL_FONT text on a TRAIL_MAP_UNITS square of MAP_SIDE_REM). The line
 *  is the chip's height with its 1 rem border (T6b). */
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
    const d = total * f;
    const [x, y] = pointAt(pts, acc, d);
    const [x0, y0] = pointAt(pts, acc, Math.max(0, d - 8));
    const [x1, y1] = pointAt(pts, acc, Math.min(total, d + 8));
    const len = Math.hypot(x1 - x0, y1 - y0);
    // normal of the local direction; a degenerate direction falls back to straight up
    let nx = len > 0 ? -(y1 - y0) / len : 0, ny = len > 0 ? (x1 - x0) / len : -1;
    if (ny > 0 || (ny === 0 && nx < 0)) { nx = -nx; ny = -ny; }   // first side: higher on the page
    const off = Math.abs(nx) * (w / 2) + Math.abs(ny) * (h / 2) + 4;
    out.push([x + nx * off, y + ny * off], [x - nx * off, y - ny * off]);
  }
  return out.slice(0, LABEL_MAX_SPOTS);
}

/** Up to LABEL_MAX_SPOTS places for a name inside an outline: the middle, then above and below it, then to either side. */
export function loopLabelSpots(cx: number, cy: number, w: number, h = LABEL_LINE_U): [number, number][] {
  return [[cx, cy], [cx, cy - h], [cx, cy + h], [cx - w / 2, cy], [cx + w / 2, cy], [cx, cy - 2 * h]];
}

/** T337: leader spots per label, tried after its LABEL_MAX_SPOTS near spots (a crowded summit), and how far past a near spot they sit. */
export const LABEL_LEAD_SPOTS = 6;
export const LABEL_LEAD_GAP_U = 44;
/** The size (map units) of a station or summit mark that no name may cover (the base square is 14 + 2 casing, the top dot 14 + 2). */
export const MARK_KEEP_U = 20;

/** T337: leader spots for a name along a line, for when every near spot is taken: at each share in `fractions`, LABEL_LEAD_GAP_U farther
 *  out than labelSpots' spot on either side (the upper side first), each with its pin, the point on the line the leader runs to. Up to
 *  LABEL_LEAD_SPOTS entries [x, y, pinX, pinY]. */
export function labelLeadSpots(pts: readonly number[], fractions: readonly number[], w: number, h = LABEL_LINE_U): [number, number, number, number][] {
  if (pts.length < 4) return [];
  const acc = lengths(pts);
  const total = acc[acc.length - 1] ?? 0;
  const out: [number, number, number, number][] = [];
  for (const f of fractions) {
    const d = total * f;
    const [x, y] = pointAt(pts, acc, d);
    const [x0, y0] = pointAt(pts, acc, Math.max(0, d - 8));
    const [x1, y1] = pointAt(pts, acc, Math.min(total, d + 8));
    const len = Math.hypot(x1 - x0, y1 - y0);
    let nx = len > 0 ? -(y1 - y0) / len : 0, ny = len > 0 ? (x1 - x0) / len : -1;
    if (ny > 0 || (ny === 0 && nx < 0)) { nx = -nx; ny = -ny; }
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

/** T337: a name's rank on the map. Lifts first (the skeleton a skier reads the map by), then trails by their length on the map (the long
 *  ones carry the map; a closed trail counts half), spot heights last. */
/** T353a: the summit, base and peak heights are placed before every name (the names then keep off them). */
export const SPOT_FIRST_PRIO = 1e9;
export function labelPriority(kind: "lift" | "trail" | "cat" | "spot", lengthU: number, closed = false): number {
  if (kind === "spot") return -1;
  const len = Math.max(0, lengthU);
  // r14 (test slot 8: the cat tracks kept their names at text scale 1.5 while every numbered trail lost its own): a cat track ranks below
  // every trail, so a trail gets its room first (a cat track is a connector, a trail is what a skier looks up)
  if (kind === "cat") return len * CAT_PRIO_SCALE;
  return kind === "lift" ? 100000 + len : closed ? len * 0.5 : len;
}
/** r14: a cat track's priority is its map length times this (under any trail's: a trail is at least a few map units long). */
export const CAT_PRIO_SCALE = 0.001;

/** r14: the width of a number disc in map units at text scale `scale`: the chip's height (a circle for one digit), wider for more digits. */
export function discWidthU(digits: number, scale = 1): number {
  return Math.max(labelLineU(scale), Math.max(1, digits) * LABEL_CHAR_U * scale + LABEL_PAD_U);
}

/** r16 (test slot 10 FAIL 2 = slot 9 FAIL 3 again): a key row's number disc (.mapDiscSwatch) in rem, set inline as the map disc's width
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

/** r14: the spots a number disc tries along a spine (flat x, y pairs): ON the line (a trail map's disc sits on its trail), the middle first,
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
/** r17: a ringed disc's far spots (placeLabels, only when every near spot meets another disc): DISC_FAR_STEPS disc widths off the line, either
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
/** r17: the cost a far spot adds (above any overlap with names, below any overlap with a disc), so a ringed disc leaves its line only to
 *  clear another disc. */
export const DISC_FAR_COST = 1e5;
export const DISC_SHARES: readonly number[] = [0.5, 0.4, 0.6, 0.3, 0.7, 0.2, 0.8, 0.1, 0.9, 0.05, 0.95];

/** A placed label: the candidate index, its box's top-left corner and width, and the pin its leader line runs to (leader spots only). `disc`:
 *  r14, the number alone in a disc on the line (the name did not fit; the legend lists "N Name"). */
/** T352f step 5: `halo`, a last-resort disc set over other labels (no free spot on its line was left): it carries a paper ring. */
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
 *  the line from the pin to the chip, and the leader is kept free for later labels); a label with no free spot is dropped. T337, with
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
  // r14: a name that found no spot falls back to its number alone in a disc ON its line (as a printed trail map does), the legend listing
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
  // T352f step 5 (r14 batch 6 at text scale 1.5: "4 Steep Gullies" got neither name nor disc): a numbered trail never vanishes. Its disc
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
  // r17 (test slot 11, Plan at text scale 1.5: discs 2 and 4 drawn over each other, disc 6 under the Snowdrift name): the ringed disc takes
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

/** r17 (test slot 11: disc 6 drawn under the Snowdrift name): the order the Plan paints its labels in. A ringed disc (halo) sits over other
 *  labels by design, so it paints after every other label, never under a name that comes later in priority order. Else the priority order. */
export function paintOrder<T extends { halo?: boolean }>(labels: readonly T[]): T[] {
  return [...labels.filter((k) => !k.halo), ...labels.filter((k) => !!k.halo)];
}

/** T352f step 5: the last-resort disc spots along a line (flat x, y pairs): DISC_ALONG_STEPS + 1 points evenly along it, the middle first,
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
/** r17: the extra passes that move a ringed disc off another disc once every disc stands (placeLabels). */
export const RINGED_PASSES = 3;

/** T352f step 4 (label hierarchy): the priority of a lift's lead trail, above every other trail and under every lift (labelPriority "lift"
 *  is 100000 + length). */
export const LEAD_TRAIL_PRIO = 50000;

/** T352f step 4: the lead trail of each lift. Every trail with a top goes to the lift whose top is nearest its own top (the first lift on
 *  a tie); per lift the longest such trail (the first on a tie) leads. `tops` null = no top (a bowl outline, a cat track: never a lead).
 *  Returns the lead trails' indices. The Plan (planLabels), the panel (panoLabels) and the poster (C# PosterPaint) use this rule. */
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

/** r14: a Plan trail carries a number disc (its fallback when the name finds no spot): Options "Trail numbers" on, a saved number, a name,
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
 *  T352f step 4: the spot heights first, then the lift names, each lift's lead trail (leadTrails: a spine's first point is its top, a lift's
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
      // r14 (test slot 8): a numbered trail whose name finds no spot keeps its number in a disc on its line (the legend lists "N Name")
      const disc = planDiscOn(r, p.numbersOn) ? { chars: String(r.number).length, spots: discSpots(r.pts, fs) } : undefined;
      return { x, y, chars: r.name.length, prio, alt, lead: leadSpots, mark: true, line: i, disc };
    }),
    ...p.lifts.map((l, j) => {
      const w = labelWidthU(l.name.length, false, fs);
      const line = [l.x0, l.y0, l.x1, l.y1];
      return { x: (l.x0 + l.x1) / 2, y: (l.y0 + l.y1) / 2, chars: l.name.length, prio: labelPriority("lift", polyLength(line)),
        alt: labelSpots(line, [0.5, 0.3, 0.7], w, lineU), lead: labelLeadSpots(line, [0.5, 0.3, 0.7], w, lineU), mark: false, line: p.trails.length + j };
    }),
    // spot heights: T353a (calls 1 and 10) the summit and the secondary peaks above their point, the base below it, all placed BEFORE every name
    // (an above or below fan first, the old order after); the lowest point's quiet height last (right of it first)
    ...p.spots.map((s) => {
      const side = s.kind === TRAIL_MAP_SPOT.Summit || s.kind === TRAIL_MAP_SPOT.LiftTop ? "above" : s.kind === TRAIL_MAP_SPOT.Base ? "below" : "right";
      const [first, ...alt] = spotSpots(s.x, s.y, labelWidthU(SPOT_CHARS, false, fs), lineU, 14, side);
      return { x: first[0], y: first[1], chars: SPOT_CHARS, prio: side === "right" ? -1 : SPOT_FIRST_PRIO, alt, mark: false, max: side === "right" ? undefined : SPOT_FAN_SPOTS };
    }),
  ];
  const reserved: MapRect[] = [PLAN_NORTH_ZONE];
  if (p.barU !== null) reserved.push({ x: 0, y: 915, w: Math.max(p.barU, 70) + 60, h: 85 });
  // T337: no name on a station or the summit mark (they are what a name points at)
  const keep = (x: number, y: number): MapRect => ({ x: x - MARK_KEEP_U / 2, y: y - MARK_KEEP_U / 2, w: MARK_KEEP_U, h: MARK_KEEP_U });
  for (const l of p.lifts) reserved.push(keep(l.x0, l.y0), keep(l.x1, l.y1));
  for (const s of p.spots) if (s.kind === TRAIL_MAP_SPOT.Summit) reserved.push(keep(s.x, s.y));
  // 1.1 T355c (critique v1 M5): no name on a terrain park's badge
  for (const r of p.trails) {
    const at = isSpine(r.trailKind, r.loop) ? parkBadgeAt(r.park ?? 0, r.pts) : null;
    if (at) reserved.push(parkBadgeRect(at));
  }
  // the drawn lines a name should not cover (trails, closed outlines too, then lifts), in candidate order
  const lines: number[][] = [...p.trails.map((r) => (!isSpine(r.trailKind, r.loop) && r.pts.length >= 2 ? [...r.pts, r.pts[0], r.pts[1]] : [...r.pts])),
    ...p.lifts.map((l) => [l.x0, l.y0, l.x1, l.y1])];
  return placeLabels(cands, reserved, fs, lines);
}

/** T352f step 5: the Plan's "N names not shown" count: the named trails and lifts without a label; a numbered trail never counts (its disc
 *  always shows). */
export function planDropped(trails: readonly TrailMapTrail[], lifts: readonly TrailMapLift[], placed: readonly PlacedLabel[], numbersOn: boolean): number {
  const shown = new Set(placed.map((k) => k.i));
  let n = 0;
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

/** The widest a spine is drawn, map units: a face wider than this is a poor picture as one stroke with ends (T6b). */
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

// ---- 1.1 panorama P1 (contract 78): the text layer over the painted panorama -----------------------------------------------------------
// C# bakes the trail and lift lines into the image (PanoramaPasses.BakeLines) and sends each line's points in map units over the image with
// visible / open-snow flags (TrailMapPanoLine.pts: x, y, flags triples). The UI places only text: trail names along a visible open stretch
// (straight text rotated to the stretch's chord, never steeper than PANO_MAX_ANGLE, read left to right; flat beside a visible point when no
// stretch fits), lift names flat beside the line, the summit and base elevations. Gameface draws no textPath, so a name is one rotated box.
// Occupancy: each box is a chain of discs along its axis (a rotated box needs no polygon test), kept inside the map and off reserved rects.

/** Rem per map unit of the 520 rem map box. */
export const PANO_REM_PER_U = 520 / TRAIL_MAP_UNITS;
/** Text sizes in rem (1 rem = 1 px at 1080p): trail names, lift names, elevations. P3a (T347): smaller than the P0 lettering (16, 12.5,
 *  13.6) on tighter plates, so the lift lines stay visible and fewer names drop (test slot 2: "2 names not shown"). */
export const PANO_NAME_REM = 13.5;
export const PANO_LIFT_REM = 11;
export const PANO_SPOT_REM = 12;
/** The width estimate: average glyph width and line height (em), plate padding a side and the trail name's rating mark (rem). */
export const PANO_CHAR_EM = 0.56;
export const PANO_LINE_EM = 1.2;
export const PANO_PAD_REM = 3;
export const PANO_MARK_REM = 15.5;
/** A name never rotates steeper than this (degrees from horizontal); a steeper stretch gets the name flat beside it. */
export const PANO_MAX_ANGLE = 40;
/** A stretch may bend this share of the box height off its chord and still carry a straight name. */
export const PANO_BEND_SHARE = 0.6;
/** Where along a stretch or a lift a name is tried first (shares of its length; P0: lifts' upper third first, the base is crowded). */
export const PANO_TRAIL_SHARES = [0.5, 0.35, 0.65, 0.2, 0.8] as const;
export const PANO_LIFT_SHARES = [0.7, 0.62, 0.78, 0.55, 0.85, 0.45, 0.35, 0.25] as const;
/** Flat fallback: visible points tried per trail, and the gap between a point and the text (map units). */
export const PANO_FLAT_TRIES = 16;
export const PANO_FLAT_GAP_U = 12;
/** The elevation texts' width estimate in characters ("Summit 2,345 m", "Base 1,400 ft"; a placeholder entry fills only in <LocText>). */
export const PANO_SUMMIT_CHARS = 15;
export const PANO_BASE_CHARS = 13;
/** T353a: a secondary peak or the lowest point reads as its height alone ("2,874 ft"). */
export const PANO_PEAK_CHARS = 8;
/** Flag bits of TrailMapPanoLine.pts (bindings TRAIL_MAP_PANO_FLAG). */
export const PANO_VISIBLE = 1;
export const PANO_OPEN = 2;
/** T352d (contract 84): the road lines (TRAIL_MAP_PANO_LINE.Road, band = TRAIL_MAP_ROAD_KIND) and the building boxes (Box). A road's name in
 *  rem, set along the road in capitals with option C's sketch tracking (em); a highway's tag box (rem); the band of a highway. */
export const PANO_ROAD_REM = 10;
export const PANO_TAG_REM = 9.5;
export const PANO_ROAD_TRACK_EM = 0.12;
export const PANO_ROAD_HIGHWAY = 2;
export const PANO_ROAD_ACCESS = 3;
/** T356: a painted map names few roads (PanoramaRoads NamesPanel, NamesPanelLarge, TagsMax): the panel names the access road only, one more
 *  road at 2160; at most one boxed highway tag (the highway's class, never the name's "Highway"). */
export const PANO_ROAD_NAMES = 1;
export const PANO_ROAD_NAMES_LARGE = 2;
export const PANO_ROAD_TAGS_MAX = 1;
/** T356 fix round (critique M6; PanoramaRoads TagRunU): a highway tag needs a clear run of its road this long (map units) through its point:
 *  the points next to it visible and on open snow. */
export const PANO_TAG_RUN_U = 60;
/** T356 fix round (PanoramaRoads.ClearRun twin): the length (map units) of the clear run (visible and open points) of a road line through
 *  point j; 0 when point j is not clear. */
export function panoClearRun(pts: readonly number[], j: number): number {
  const want = PANO_VISIBLE | PANO_OPEN, n = Math.floor(pts.length / 3);
  const ok = (i: number): boolean => (pts[3 * i + 2] & want) === want;
  if (j < 0 || j >= n || !ok(j)) return 0;
  let len = 0;
  for (let i = j; i + 1 < n && ok(i + 1); i++) len += Math.hypot(pts[3 * i + 3] - pts[3 * i], pts[3 * i + 4] - pts[3 * i + 1]);
  for (let i = j; i > 0 && ok(i - 1); i--) len += Math.hypot(pts[3 * i] - pts[3 * i - 3], pts[3 * i + 1] - pts[3 * i - 2]);
  return len;
}
/** T356 fix round (critique open call 1; C# PosterPaint PlainRings): the access road's plain label sits up to this many rings of 0.75 name
 *  heights past its road's edge. */
export const PANO_PLAIN_RINGS = 3;
/** r14 (test slot 8: Lafayette Street stayed unnamed; C# PosterPaint PlainShifts, PlainShiftH): the plain label also tries up to this many steps
 *  along its road either way, each this many name heights, the smallest first. */
export const PANO_PLAIN_SHIFTS = 3;
export const PANO_PLAIN_SHIFT_H = 1.5;
/** T356: the panel takes PANO_ROAD_NAMES_LARGE from this window height (px) up. */
export const PANO_ROAD_LARGE_PX = 1440;
/** T356: the base village cluster rule in map units (PanoramaRoads ClusterSeedU, ClusterGapU, ClusterPadU). */
export const PANO_CLUSTER_SEED_U = 40;
export const PANO_CLUSTER_GAP_U = 12;
export const PANO_CLUSTER_PAD_U = 4;
/** The order a road kind's names are tried in (lower first): the access road, a highway, a major road; -1 = never named (PanoramaRoads NameClass). */
export function panoNameClass(band: number): number {
  return band === PANO_ROAD_ACCESS ? 0 : band === PANO_ROAD_HIGHWAY ? 1 : band === 1 ? 2 : -1;
}
/** T356: the named roads in the order their names are tried (PanoramaRoads RankNames): one entry per name and band, by class, then by the
 *  visible length (segments with both ends visible, map units), then by first appearance. Each entry lists the road's line indices. */
export function panoRankRoads(lines: readonly PanoLineIn[]): { key: string; band: number; len: number; idx: number[] }[] {
  const out: { key: string; band: number; len: number; idx: number[] }[] = [];
  lines.forEach((l, i) => {
    const band = l.band ?? 0;
    if (l.kind !== 2 || !l.name || panoNameClass(band) < 0) return;
    let len = 0;
    const n = Math.floor(l.pts.length / 3);
    for (let k = 0; k + 1 < n; k++)
      if ((l.pts[3 * k + 2] & PANO_VISIBLE) !== 0 && (l.pts[3 * k + 5] & PANO_VISIBLE) !== 0) len += Math.hypot(l.pts[3 * k + 3] - l.pts[3 * k], l.pts[3 * k + 4] - l.pts[3 * k + 1]);
    const key = `${band}|${l.name}`;
    const e = out.find((o) => o.key === key);
    if (e) { e.len += len; e.idx.push(i); } else out.push({ key, band, len, idx: [i] });
  });
  return out.map((e, k) => ({ e, k })).sort((a, b) => panoNameClass(a.e.band) - panoNameClass(b.e.band) || b.e.len - a.e.len || a.k - b.k).map((x) => x.e);
}
/** T356: the base village cluster (map units, x0, y0, x1, y1): the visible building boxes whose center lies within PANO_CLUSTER_SEED_U of the
 *  base point, grown by every box within PANO_CLUSTER_GAP_U of the union, padded by PANO_CLUSTER_PAD_U; null when no box is near the base
 *  (PanoramaRoads BaseCluster). */
export function panoBaseCluster(lines: readonly PanoLineIn[], bx: number, by: number): number[] | null {
  const boxes: number[][] = [];
  for (const l of lines)
    if (l.kind === 3 && l.pts.length >= 12 && (l.pts[2] & PANO_VISIBLE) !== 0)
      boxes.push([Math.min(l.pts[0], l.pts[6]), Math.min(l.pts[1], l.pts[7]), Math.max(l.pts[0], l.pts[6]), Math.max(l.pts[1], l.pts[7])]);
  let box: number[] | null = null;
  const join = (b: number[]): void => { box = box ? [Math.min(box[0], b[0]), Math.min(box[1], b[1]), Math.max(box[2], b[2]), Math.max(box[3], b[3])] : [...b]; };
  for (const b of boxes) if (Math.hypot((b[0] + b[2]) / 2 - bx, (b[1] + b[3]) / 2 - by) <= PANO_CLUSTER_SEED_U) join(b);
  if (!box) return null;
  for (let round = 0; round < 8; round++) {
    let grew = false;
    for (const b of boxes) {
      const u: number[] = box;
      const inside = b[0] >= u[0] && b[1] >= u[1] && b[2] <= u[2] && b[3] <= u[3];
      const gx = Math.max(0, Math.max(u[0] - b[2], b[0] - u[2])), gy = Math.max(0, Math.max(u[1] - b[3], b[1] - u[3]));
      if (inside || Math.max(gx, gy) > PANO_CLUSTER_GAP_U) continue;
      join(b);
      grew = true;
    }
    if (!grew) break;
  }
  const u: number[] = box;
  return [u[0] - PANO_CLUSTER_PAD_U, u[1] - PANO_CLUSTER_PAD_U, u[2] + PANO_CLUSTER_PAD_U, u[3] + PANO_CLUSTER_PAD_U];
}
/** A name set along its line (glyph by glyph): the largest turn of the line between two neighbor spots and over the whole name, the
 *  steepest chord (degrees; PosterPaint PathStepTurn, PathTotalTurn, PathMaxAngle). */
export const PANO_PATH_STEP_TURN = 22;
export const PANO_PATH_TOTAL_TURN = 70;
export const PANO_PATH_MAX_ANGLE = 62;

/** T352d: a glyph's width estimate (em) for text set glyph by glyph: narrow, wide and capital letters apart (PANO_CHAR_EM is the average). */
export function panoCharEm(c: string): number {
  if (c === " ") return 0.3;
  if ("iljI.,:;'!|".includes(c)) return 0.3;
  if ("frt()-".includes(c)) return 0.4;
  if ("mwMW".includes(c)) return 0.86;
  if (c >= "A" && c <= "Z") return 0.66;
  return PANO_CHAR_EM;
}

/** P3a (T347): the panorama's compass (top right inside the map box, a fixed size: the view turns, so north needs a mark): its
 *  diameter and inset in rem. */
export const PANO_COMPASS_REM = 36;
export const PANO_COMPASS_INSET_REM = 8;

/** The compass rose inside its disc (r9 slot3-map: the N sat on the rim at a diagonal turn and drew partly outside). The disc has a 1 rem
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

/** The compass corner (map units): no panorama text may cover it. */
export function panoCompassZone(): MapRect {
  const s = (PANO_COMPASS_REM + 2 * PANO_COMPASS_INSET_REM) / PANO_REM_PER_U;
  return { x: TRAIL_MAP_UNITS - s, y: 0, w: s, h: s };
}

/** 1.1 T346 (contract 81): the line under "Save as picture": nothing before the first export of a load, "saving" while C# makes one,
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

/** A box's size in map units: `chars` characters of text `rem` high, the plate padding, and the rating mark when `mark`. */
export function panoBoxU(chars: number, rem: number, mark: boolean): { w: number; h: number } {
  const w = Math.max(1, chars) * PANO_CHAR_EM * rem + 2 * PANO_PAD_REM + (mark ? PANO_MARK_REM : 0);
  return { w: w / PANO_REM_PER_U, h: (rem * PANO_LINE_EM + 2) / PANO_REM_PER_U };
}

/** The runs of consecutive points whose flags hold every bit of `mask`, as [first, last] point indices (at least two points each), from
 *  x, y, flags triples. */
export function panoWindows(pts: readonly number[], mask: number): [number, number][] {
  const out: [number, number][] = [];
  const n = Math.floor(pts.length / 3);
  let start = -1;
  for (let i = 0; i <= n; i++) {
    const on = i < n && (pts[3 * i + 2] & mask) === mask;
    if (on && start < 0) start = i;
    if (!on && start >= 0) {
      if (i - 1 > start) out.push([start, i - 1]);
      start = -1;
    }
  }
  return out;
}

/** An angle (degrees, y down) turned to read left to right: within -90 .. 90. */
export function readableAngle(deg: number): number {
  let a = deg;
  while (a > 90) a -= 180;
  while (a < -90) a += 180;
  return a;
}

/** A placed panorama label: its kind, the index of its line (TrailMapPanoLine) or spot (TrailMapPanoSpot), its box's center, size (map
 *  units) and rotation (degrees, clockwise, 0 = flat). */
export interface PanoLabel {
  kind: "trail" | "lift" | "spot" | "road" | "tag" | "badge"; i: number; x: number; y: number; w: number; h: number; angle: number;
  /** T353c: a badge row's glyphs (PICTO ids, left to right); its leader starts at ax, ay (the row's anchor) when lead is set. */
  icons?: number[]; lead?: [number, number];
  /** A callout (item 9): the point on the trail's own line its leader starts at (map units), and whether the rating mark sits at the box's right end. */
  ax?: number; ay?: number; markRight?: boolean;
  /** T352d: a name set along its line (a trail or a road): each glyph's character, center (map units from the box's top left, in the
   *  box's frame) and turn (degrees, relative to the box); a trail's rating mark the same way. */
  glyphs?: PanoGlyph[]; mark?: PanoGlyph;
  /** r14: the number alone in a round plate on the line (the name found no spot; the legend lists "N Name"); the number. */
  disc?: number;
  /** T352f step 5: a last-resort plate set over other labels (no free spot on its line was left): it carries a paper ring. */
  halo?: boolean;
  /** T352f (test slot 9 FAIL 4): a plain road name set on two lines: one line's height (each glyph box is one line tall; h is both lines). */
  rowH?: number;
}

/** T352f step 4: the lead trails of the panorama's lines (leadTrails over the overlay, map units over the picture): a trail line's top is
 *  its end higher on the picture (the smaller y), a lift line's top the same; the length is the whole line's (hidden stretches too). The
 *  poster (C# PosterPaint, the same overlay) uses this rule. Returns line indices. */
export function panoLeadTrails(lines: readonly PanoLineIn[]): Set<number> {
  const top = (pts: readonly number[]): [number, number] | null => {
    const n = Math.floor(pts.length / 3);
    if (n < 2) return null;
    const a: [number, number] = [pts[0], pts[1]], b: [number, number] = [pts[3 * n - 3], pts[3 * n - 2]];
    return b[1] < a[1] ? b : a;
  };
  const trailIdx: number[] = [], tops: ([number, number] | null)[] = [], lens: number[] = [], liftTops: [number, number][] = [];
  lines.forEach((l, i) => {
    if (l.kind === 1) {
      const t = top(l.pts);
      if (t) liftTops.push(t);
    } else if (l.kind === 0) {
      trailIdx.push(i);
      tops.push(top(l.pts));
      let len = 0;
      for (let k = 3; k + 1 < l.pts.length; k += 3) len += Math.hypot(l.pts[k] - l.pts[k - 3], l.pts[k + 1] - l.pts[k - 2]);
      lens.push(len);
    }
  });
  return new Set([...leadTrails(tops, lens, liftTops)].map((k) => trailIdx[k]));
}
export interface PanoGlyph { c: string; x: number; y: number; angle: number; w: number }
/** A callout's leader is at most this many name heights long and crosses at most this many other trails' lines. */
export const PANO_LEADER_MAX_H = 9;
export const PANO_LEADER_MAX_CROSS = 1;

/** What panoLabels needs of a line: the kind (bindings TRAIL_MAP_PANO_LINE: 0 trail, 1 lift, 2 road, 3 building box), the name, the x, y,
 *  flags triples and (a road) the band: its road kind. */
export interface PanoLineIn { kind: number; name: string; pts: readonly number[]; band?: number; index?: number; number?: number }

/** r14: the number a panorama trail line shows when its name does not fit: the saved number while the line's label carries it as a prefix
 *  ("12 Falcon Plunge", numberedMap), else 0 (no number, a fallback "Trail N" name that holds its number, or the switch off). */
export function panoDiscNumber(l: { name: string; number?: number }): number {
  const n = typeof l.number === "number" ? Math.floor(l.number) : 0;
  return n >= 1 && l.name.startsWith(n + " ") && l.name.length > String(n).length + 1 ? n : 0;
}
/** What panoLabels needs of a spot: the kind (0 summit, 1 base; T353a: 2 a secondary peak, 3 the lowest point, both height only), the point, whether it shows, and the text length in characters. */
export interface PanoSpotIn { kind: number; x: number; y: number; visible: boolean; chars: number }

interface Disc { x: number; y: number; r: number }

/** The distance from (px, py) to the segment (ax, ay) - (bx, by). */
function segDist(px: number, py: number, ax: number, ay: number, bx: number, by: number): number {
  const dx = bx - ax, dy = by - ay, l2 = dx * dx + dy * dy;
  const t = l2 > 0 ? Math.max(0, Math.min(1, ((px - ax) * dx + (py - ay) * dy) / l2)) : 0;
  return Math.hypot(px - ax - t * dx, py - ay - t * dy);
}

/** Does the segment (ax, ay) - (bx, by) cross the box of half extents hw, hh centered at (cx, cy) and turned `angle` degrees? (Liang-Barsky in the box frame.) */
export function segmentHitsBox(ax: number, ay: number, bx: number, by: number, cx: number, cy: number, hw: number, hh: number, angle: number): boolean {
  const a = (angle * Math.PI) / 180, ux = Math.cos(a), uy = Math.sin(a);
  const px = ax - cx, py = ay - cy, qx = bx - cx, qy = by - cy;
  const x0 = px * ux + py * uy, y0 = -px * uy + py * ux, x1 = qx * ux + qy * uy, y1 = -qx * uy + qy * ux;
  let t0 = 0, t1 = 1;
  const clip = (p: number, q: number): boolean => {
    if (p === 0) return q >= 0;
    const t = q / p;
    if (p < 0) { if (t > t1) return false; t0 = Math.max(t0, t); } else { if (t < t0) return false; t1 = Math.min(t1, t); }
    return true;
  };
  const dx = x1 - x0, dy = y1 - y0;
  return clip(-dx, x0 + hw) && clip(dx, hw - x0) && clip(-dy, y0 + hh) && clip(dy, hh - y0);
}

/** The discs that cover a w x h box centered at (cx, cy), turned `angle` degrees: radius h / 2, spaced h / 2 along the axis. */
export function panoDiscs(cx: number, cy: number, w: number, h: number, angle: number): Disc[] {
  const r = h / 2;
  const span = Math.max(0, w - h);
  const n = Math.max(1, Math.ceil(span / r) + 1);
  const a = (angle * Math.PI) / 180, dx = Math.cos(a), dy = Math.sin(a);
  const out: Disc[] = [];
  for (let k = 0; k < n; k++) {
    const t = n === 1 ? 0 : -span / 2 + (k * span) / (n - 1);
    out.push({ x: cx + dx * t, y: cy + dy * t, r });
  }
  return out;
}

/** The arc lengths along points [first .. last] of x, y, flags triples. */
function arcs(pts: readonly number[], first: number, last: number): number[] {
  const acc = [0];
  for (let i = first + 1; i <= last; i++) acc.push(acc[acc.length - 1] + Math.hypot(pts[3 * i] - pts[3 * i - 3], pts[3 * i + 1] - pts[3 * i - 2]));
  return acc;
}

/** The point at arc length d along points [first .. last] (acc from arcs). */
function arcPoint(pts: readonly number[], first: number, acc: readonly number[], d: number): [number, number] {
  const last = acc.length - 1;
  if (last <= 0) return [pts[3 * first], pts[3 * first + 1]];
  const want = Math.max(0, Math.min(acc[last], d));
  let k = 0;
  while (k < last - 1 && acc[k + 1] < want) k++;
  const seg = acc[k + 1] - acc[k];
  const f = seg > 0 ? (want - acc[k]) / seg : 0;
  const i = first + k;
  return [pts[3 * i] + (pts[3 * i + 3] - pts[3 * i]) * f, pts[3 * i + 1] + (pts[3 * i + 4] - pts[3 * i + 1]) * f];
}

/** Greedy placement of the panorama's text: the elevations first (T353a), then lift names (the skeleton), then trail names by their longest visible open stretch. The
 *  Each label takes the first free spot of its candidates, those off every lift line first (P3a); one with none is
 *  dropped. `reserved` holds the compass corner (panoCompassZone). Returns the placed labels in placement order. */
export function panoLabels(lines: readonly PanoLineIn[], spots: readonly PanoSpotIn[], reserved: readonly MapRect[] = [], places: readonly PlaceRow[] = [], roadCap = PANO_ROAD_NAMES): PanoLabel[] {
  const taken: Disc[] = [];
  const free = (ds: readonly Disc[]): boolean => ds.every((d) =>
    d.x - d.r >= 0 && d.x + d.r <= TRAIL_MAP_UNITS && d.y - d.r >= 0 && d.y + d.r <= TRAIL_MAP_UNITS
    && !taken.some((o) => Math.hypot(o.x - d.x, o.y - d.y) < o.r + d.r)
    && !reserved.some((q) => {
      const nx = Math.max(q.x, Math.min(d.x, q.x + q.w)), ny = Math.max(q.y, Math.min(d.y, q.y + q.h));
      return Math.hypot(nx - d.x, ny - d.y) < d.r;
    }));
  const out: PanoLabel[] = [];
  let clean = false;
  // T352d: the painted buildings near the resort (Box lines: corners 0 and 2); a callout keeps off them when another box is free; T353c: the elevations
  // (but in their very last pass) and the badges too
  // T356 fix round (critique H3): a painted lot is a box line too (index below 0): every badge and name keeps off it as off a roof, but a
  // lot's own P / P$ row (ownLot: its anchor's point) sits on it
  const buildings: MapRect[] = [], lots: MapRect[] = [];
  for (const l of lines)
    if (l.kind === 3 && l.pts.length >= 12 && (l.pts[2] & PANO_VISIBLE) !== 0) {
      const q = { x: Math.min(l.pts[0], l.pts[6]), y: Math.min(l.pts[1], l.pts[7]), w: Math.abs(l.pts[6] - l.pts[0]), h: Math.abs(l.pts[7] - l.pts[1]) };
      buildings.push(q);
      if ((l.index ?? 0) < 0) lots.push(q);
    }
  const inRect = (x: number, y: number, q: MapRect): boolean => x >= q.x && x <= q.x + q.w && y >= q.y && y <= q.y + q.h;
  const onBuilding = (x: number, y: number, w: number, h: number, ownLot: [number, number] | null = null): boolean =>
    buildings.some((q) => x + w / 2 > q.x && x - w / 2 < q.x + q.w && y + h / 2 > q.y && y - h / 2 < q.y + q.h
      && !(ownLot && lots.includes(q) && inRect(ownLot[0], ownLot[1], q)));
  let roofOk = true;
  // T356: the base village cluster (the first base spot's buildings); a road name other than the access road's keeps off it
  const baseSpot = spots.find((p) => p.kind === 1);
  const cluster = baseSpot ? panoBaseCluster(lines, baseSpot.x, baseSpot.y) : null;
  const inCluster = (x: number, y: number, hw: number, hh: number): boolean =>
    !!cluster && x + hw > cluster[0] && x - hw < cluster[2] && y + hh > cluster[1] && y - hh < cluster[3];
  // Falcon Plunge (T353): a trail's name box never covers another trail's painted line (both ends visible and open), and the line nearest its
  // rating mark (the box's left end) is the name's own trail, so the mark never reads as a neighbor's
  const trailSegs: { i: number; s: number[] }[] = [];
  lines.forEach((l, i) => {
    if (l.kind !== 0) return;
    const n = Math.floor(l.pts.length / 3);
    for (let k = 0; k + 1 < n; k++)
      if ((l.pts[3 * k + 2] & (PANO_VISIBLE | PANO_OPEN)) === (PANO_VISIBLE | PANO_OPEN) && (l.pts[3 * k + 5] & (PANO_VISIBLE | PANO_OPEN)) === (PANO_VISIBLE | PANO_OPEN))
        trailSegs.push({ i, s: [l.pts[3 * k], l.pts[3 * k + 1], l.pts[3 * k + 3], l.pts[3 * k + 4]] });
  });
  const trailsClear = (i: number, x: number, y: number, w: number, h: number, angle: number, leader = false, markRight = false): boolean => {
    const a = (angle * Math.PI) / 180;
    const lead = (PANO_PAD_REM + PANO_MARK_REM / 2) / PANO_REM_PER_U;
    const side = markRight ? 1 : -1;
    const mx = x + Math.cos(a) * side * (w / 2 - lead), my = y + Math.sin(a) * side * (w / 2 - lead);
    let own = Infinity, other = Infinity;
    for (const { i: j, s } of trailSegs) {
      if (j === i) { if (!leader) own = Math.min(own, segDist(mx, my, s[0], s[1], s[2], s[3])); continue; }
      if (segmentHitsBox(s[0], s[1], s[2], s[3], x, y, w / 2, h / 2, angle)) return false;
      if (!leader) other = Math.min(other, segDist(mx, my, s[0], s[1], s[2], s[3]));
    }
    return !(own < Infinity && other < own);
  };
  const tryPut = (kind: PanoLabel["kind"], i: number, x: number, y: number, w: number, h: number, angle: number, call?: { ax: number; ay: number; markRight: boolean }, commit = true): boolean => {
    const ds = panoDiscs(x, y, w, h, angle);
    if (!free(ds) || (clean && onLift(ds))) return false;
    // T352d: a clean trail name keeps off the village's roofs; the lift-crossing passes may still take them (every trail named first)
    if (clean && kind === "trail" && ds.some((d) => onBuilding(d.x, d.y, d.r * 1.6, d.r * 1.6))) return false;
    if (kind === "trail" && !trailsClear(i, x, y, w, h, angle, !!call, !!call && call.markRight)) return false;
    if (kind === "spot" && trailSegs.some(({ s }) => segmentHitsBox(s[0], s[1], s[2], s[3], x, y, w / 2, h / 2, 0))) return false;   // T353a: PT-18 for the elevations
    if (kind === "spot" && !roofOk && onBuilding(x, y, w, h)) return false;   // T353c: PT-23, off the painted roofs
    if (kind === "tag" && (trailSegs.some(({ s }) => segmentHitsBox(s[0], s[1], s[2], s[3], x, y, w / 2, h / 2, 0))
      || liftSegs.some((s) => segmentHitsBox(s[0], s[1], s[2], s[3], x, y, w / 2, h / 2, 0)))) return false;   // T352d: a tag sits on its road only
    if (!commit) return true;
    taken.push(...ds);
    out.push(call ? { kind, i, x, y, w, h, angle, ax: call.ax, ay: call.ay, markRight: call.markRight } : { kind, i, x, y, w, h, angle });
    return true;
  };
  // the elevation points stay clear of every name (they are what the elevation text points at)
  for (const p of spots) if (p.visible) taken.push({ x: p.x, y: p.y, r: 6 });
  // P3a (T347): the visible lift segments; a clean spot keeps every disc off them (so the baked lift lines stay visible), and each name
  // tries its clean spots before the ones that cross a lift line
  const liftSegs: number[][] = [];
  for (const l of lines) {
    if (l.kind !== 1) continue;
    const n = Math.floor(l.pts.length / 3);
    for (let k = 0; k + 1 < n; k++)
      if ((l.pts[3 * k + 2] & PANO_VISIBLE) !== 0 && (l.pts[3 * k + 5] & PANO_VISIBLE) !== 0) liftSegs.push([l.pts[3 * k], l.pts[3 * k + 1], l.pts[3 * k + 3], l.pts[3 * k + 4]]);
  }
  const onLift = (ds: readonly Disc[]): boolean => ds.some((d) => liftSegs.some(([ax, ay, bx, by]) => segDist(d.x, d.y, ax, ay, bx, by) < d.r));

  // T353a (calls 1 and 10): the elevations are placed FIRST, before any name, so no name takes their room. The summit and the secondary peaks
  // take an above-only fan (straight above the point, then a quarter and a half box width to either side, four rings up), the base the same
  // fan below it, the lowest point's quiet height the old order (right, left, below, above). A spot keeps off the lift lines first, and its box
  // never covers a trail's painted line. The other elevation kinds follow the old rule last (right, left) when the fan found no room.
  spots.forEach((p, i) => {
    if (!p.visible) return;
    const { w, h } = panoBoxU(p.chars, PANO_SPOT_REM, false);
    const tries: [number, number][] = [];
    if (p.kind === 0 || p.kind === 1 || p.kind === 2) {
      const dir = p.kind === 1 ? 1 : -1;
      for (let ring = 0; ring < 4; ring++)
        for (const dx of [0, -0.25, 0.25, -0.5, 0.5]) tries.push([p.x + dx * w, p.y + dir * (h / 2 + 8 + ring * (h + 4))]);
      tries.push([p.x, p.y - dir * (h / 2 + 8)]);
    }
    tries.push([p.x + w / 2 + 10, p.y], [p.x - w / 2 - 10, p.y], [p.x, p.y + h / 2 + 8], [p.x, p.y - h / 2 - 8]);
    // T353c: off the lifts and the roofs, then off the roofs, then (the last resort) anywhere free
    for (const [c, roof] of [[true, false], [false, false], [false, true]]) {
      clean = c;
      roofOk = roof;
      for (const [x, y] of tries) if (tryPut("spot", i, x, y, w, h, 0)) { clean = false; roofOk = true; return; }
    }
    clean = false;
    roofOk = true;
  });

  // lift names: flat beside a visible stretch of the line, pushed off it just far enough that the box clears it, the upper side first;
  // off every other lift line first
  const liftName = (l: PanoLineIn, i: number): boolean => {
    const { w, h } = panoBoxU(l.name.length, PANO_LIFT_REM, false);
    const n = Math.floor(l.pts.length / 3);
    if (n < 2) return false;
    const acc = arcs(l.pts, 0, n - 1);
    const total = acc[acc.length - 1];
    for (const f of PANO_LIFT_SHARES) {
      const d = total * f;
      let k = 0;
      while (k < n - 2 && acc[k + 1] < d) k++;
      if ((l.pts[3 * k + 2] & PANO_VISIBLE) === 0 || (l.pts[3 * k + 5] & PANO_VISIBLE) === 0) continue;
      const [x, y] = arcPoint(l.pts, 0, acc, d);
      const dx = l.pts[3 * k + 3] - l.pts[3 * k], dy = l.pts[3 * k + 4] - l.pts[3 * k + 1];
      const len = Math.hypot(dx, dy) || 1;
      let nx = -dy / len, ny = dx / len;
      if (ny > 0 || (ny === 0 && nx < 0)) { nx = -nx; ny = -ny; }
      const off = Math.abs(nx) * (w / 2) + Math.abs(ny) * (h / 2) + 4;
      if (tryPut("lift", i, x + nx * off, y + ny * off, w, h, 0) || tryPut("lift", i, x - nx * off, y - ny * off, w, h, 0)) return true;
    }
    return false;
  };
  lines.forEach((l, i) => {
    if (l.kind !== 1 || !l.name) return;
    // its own line never catches it (the box is pushed off it by its half extent plus 4 units), so a clean spot is one off the others
    clean = true;
    if (liftName(l, i)) return;
    clean = false;
    liftName(l, i);
  });
  // trail names: longest visible open stretch first
  const trails = lines.map((l, i) => ({ l, i, wins: l.kind === 0 && l.name ? panoWindows(l.pts, PANO_VISIBLE | PANO_OPEN) : [] }))
    .filter((t) => t.l.kind === 0 && !!t.l.name)
    .map((t) => ({ ...t, lens: t.wins.map(([a, b]) => { const acc = arcs(t.l.pts, a, b); return acc[acc.length - 1]; }) }));
  // T352f step 4 (label hierarchy): each lift's lead trail first (panoLeadTrails), then the rest; each group by its longest stretch
  const leads = panoLeadTrails(lines);
  trails.sort((p, q) => (leads.has(q.i) ? 1 : 0) - (leads.has(p.i) ? 1 : 0) || Math.max(0, ...q.lens) - Math.max(0, ...p.lens) || p.i - q.i);
  const trailName = (l: PanoLineIn, i: number, wins: [number, number][], lens: number[]): boolean => {
    const { w, h } = panoBoxU(l.name.length, PANO_NAME_REM, true);
    const order = wins.map((_, k) => k).sort((a, b) => lens[b] - lens[a]);
    let done = false;
    for (const k of order) {
      if (done || lens[k] < w) continue;
      const [first, last] = wins[k];
      const acc = arcs(l.pts, first, last);
      for (const f of PANO_TRAIL_SHARES) {
        const c = Math.max(w / 2, Math.min(lens[k] - w / 2, lens[k] * f));
        const a = arcPoint(l.pts, first, acc, c - w / 2), b = arcPoint(l.pts, first, acc, c + w / 2);
        const cx = (a[0] + b[0]) / 2, cy = (a[1] + b[1]) / 2;
        const dx = b[0] - a[0], dy = b[1] - a[1];
        const len = Math.hypot(dx, dy) || 1;
        const ang = readableAngle((Math.atan2(dy, dx) * 180) / Math.PI);
        if (Math.abs(ang) > PANO_MAX_ANGLE) continue;
        // the stretch must be near straight under the box
        let dev = 0;
        for (let j = first; j <= last; j++) {
          const px = l.pts[3 * j] - a[0], py = l.pts[3 * j + 1] - a[1];
          const along = (px * dx + py * dy) / len;
          if (along < 0 || along > len) continue;
          dev = Math.max(dev, Math.abs(px * dy - py * dx) / len);
        }
        if (dev > h * PANO_BEND_SHARE) continue;
        // above the line first (the side that lies higher on the page), then below
        let nx = -dy / len, ny = dx / len;
        if (ny > 0 || (ny === 0 && nx < 0)) { nx = -nx; ny = -ny; }
        const off = h / 2 + 3;
        if (tryPut("trail", i, cx + nx * off, cy + ny * off, w, h, ang) || tryPut("trail", i, cx - nx * off, cy - ny * off, w, h, ang)) { done = true; break; }
      }
    }
    if (done) return true;
    // flat beside a visible point, the middle of the trail first: the text starts right of the point, or ends left of it
    const n = Math.floor(l.pts.length / 3);
    const vis: number[] = [];
    for (let j = 0; j < n; j++) if ((l.pts[3 * j + 2] & PANO_VISIBLE) !== 0) vis.push(j);
    vis.sort((a, b) => Math.abs(a - (n - 1) / 2) - Math.abs(b - (n - 1) / 2) || a - b);
    const step = Math.max(1, Math.ceil(vis.length / PANO_FLAT_TRIES));
    for (let v = 0; v < vis.length && !done; v += step) {
      const x = l.pts[3 * vis[v]], y = l.pts[3 * vis[v] + 1];
      done = tryPut("trail", i, x + PANO_FLAT_GAP_U + w / 2, y, w, h, 0) || tryPut("trail", i, x - PANO_FLAT_GAP_U - w / 2, y, w, h, 0);
    }
    return done;
  };
  // Falcon Plunge (item 9): a trail name no spot beside its line took becomes a callout: the name in the nearest free flat box (no other trail's
  // line under it, off the other names), a thin leader to a point on its own line, the rating mark at the box's end the leader ends at
  const leaderOk = (i: number, ax: number, ay: number, ex: number, ey: number): boolean => {
    let cross = 0;
    for (const { i: j, s } of trailSegs) {
      if (j === i) continue;
      const d = (ex - ax) * (s[3] - s[1]) - (ey - ay) * (s[2] - s[0]);
      if (Math.abs(d) < 1e-9) continue;
      const t = ((s[0] - ax) * (s[3] - s[1]) - (s[1] - ay) * (s[2] - s[0])) / d, u = ((s[0] - ax) * (ey - ay) - (s[1] - ay) * (ex - ax)) / d;
      if (t >= 0 && t <= 1 && u >= 0 && u <= 1 && ++cross > PANO_LEADER_MAX_CROSS) return false;
    }
    for (const o of out) if (segmentHitsBox(ax, ay, ex, ey, o.x, o.y, o.w / 2, o.h / 2, o.angle)) return false;
    return true;
  };
  const trailCallout = (l: PanoLineIn, i: number): boolean => {
    const { w, h } = panoBoxU(l.name.length, PANO_NAME_REM, true);
    const n = Math.floor(l.pts.length / 3);
    const span = (2 * PANO_PAD_REM + PANO_MARK_REM) / PANO_REM_PER_U, maxLen = h * PANO_LEADER_MAX_H, minLen = h * 0.5;
    const vis: number[] = [];
    for (let j = 0; j < n; j++) if ((l.pts[3 * j + 2] & PANO_VISIBLE) !== 0) vis.push(j);
    vis.sort((a, b) => Math.abs(a - (n - 1) / 2) - Math.abs(b - (n - 1) / 2) || a - b);
    const step = Math.max(1, Math.ceil(vis.length / PANO_FLAT_TRIES));
    const sx = Math.max(h * 0.9, w / 8), sy = h * 0.5;
    const nx = Math.ceil((w / 2 + maxLen) / sx), ny = Math.ceil((h / 2 + maxLen) / sy);
    // T352d: a box over the village's buildings is the fallback, taken only when no box off them is free
    let fb: { cx: number; cy: number; call: { ax: number; ay: number; markRight: boolean } } | null = null;
    for (let ring = 0; ring < 9; ring++) {
      const lo = ring === 0 ? minLen : h * (0.9 + ring - 1), hi = h * (0.9 + ring);
      for (let v = 0; v < vis.length; v += step) {
        const px = l.pts[3 * vis[v]], py = l.pts[3 * vis[v] + 1];
        for (let iy = 0; iy <= 2 * ny; iy++) for (let ix = 0; ix <= 2 * nx; ix++) {
          const cx = px + ((ix & 1) === 0 ? ix / 2 : -(ix >> 1) - 1) * sx, cy = py + ((iy & 1) === 0 ? iy / 2 : -(iy >> 1) - 1) * sy;
          const ex = Math.max(cx - w / 2, Math.min(px, cx + w / 2)), ey = Math.max(cy - h / 2, Math.min(py, cy + h / 2));
          const len = Math.hypot(px - ex, py - ey);
          if (len < lo || len >= hi || len > maxLen) continue;
          const leftOk = px <= cx - w / 2 + span;
          if (!leftOk && px < cx + w / 2 - span) continue;
          if (!leaderOk(i, px, py, ex, ey)) continue;
          const call = { ax: px, ay: py, markRight: !leftOk };
          if (onBuilding(cx, cy, w, h)) {
            if (!fb && tryPut("trail", i, cx, cy, w, h, 0, call, false)) fb = { cx, cy, call };
            continue;
          }
          if (tryPut("trail", i, cx, cy, w, h, 0, call)) return true;
        }
      }
    }
    return !!fb && tryPut("trail", i, fb.cx, fb.cy, w, h, 0, fb.call);
  };
  // T352d: the name set along its own line glyph by glyph (PosterPaint PathPut; Gameface has no textPath, so each glyph is its own turned
  // span): a span of lead + text at the shares of the longest windows, walked to read left to right, beside the line (above first); every
  // spot free, off every other trail line, every lift line and the painted buildings, the line turning little; a trail's mark nearer its own line than any other
  const nearLines = (d: Disc, r: number, own: number): boolean =>
    trailSegs.some(({ i: j, s }) => j !== own && segDist(d.x, d.y, s[0], s[1], s[2], s[3]) < r)
    || liftSegs.some(([ax, ay, bx, by]) => segDist(d.x, d.y, ax, ay, bx, by) < r);
  const turnDeg = (a: number[], b: number[]): number => (Math.acos(Math.max(-1, Math.min(1, a[0] * b[0] + a[1] * b[1]))) * 180) / Math.PI;
  const along = (kind: "trail" | "road", i: number, l: PanoLineIn, mask: number, text: string, rem: number, track: number, lead: number): boolean => {
    const chars = [...text];
    const adv = chars.map((c) => ((panoCharEm(c) + track) * rem) / PANO_REM_PER_U);
    const textW = adv.reduce((a, b) => a + b, 0), h = (rem * PANO_LINE_EM + 2) / PANO_REM_PER_U, r = h / 2, off = h / 2 + 2, span = lead + textW;
    const wins = panoWindows(l.pts, mask).map(([a, b]) => { const acc = arcs(l.pts, a, b); return { a, acc, len: acc[acc.length - 1] }; })
      .sort((p, q) => q.len - p.len).slice(0, 4);
    for (const win of wins) {
      if (win.len < span + h) break;
      for (const f of PANO_TRAIL_SHARES) {
        const mid = Math.max(span / 2 + r, Math.min(win.len - span / 2 - r, win.len * f));
        const pa = arcPoint(l.pts, win.a, win.acc, mid - span / 2), pb = arcPoint(l.pts, win.a, win.acc, mid + span / 2);
        const rev = pb[0] < pa[0];
        const chx = rev ? pa[0] - pb[0] : pb[0] - pa[0], chy = rev ? pa[1] - pb[1] : pb[1] - pa[1];
        const cang = (Math.atan2(chy, chx) * 180) / Math.PI;
        if (Math.abs(cang) > PANO_PATH_MAX_ANGLE || Math.hypot(chx, chy) < span * 0.6) continue;
        const s0 = (rev ? win.len - mid : mid) - span / 2;
        const at = (t: number): [number, number] => arcPoint(l.pts, win.a, win.acc, rev ? win.len - t : t);
        const dir = (t: number): number[] => {
          const p = at(Math.min(win.len, t + h * 0.6)), q = at(Math.max(0, t - h * 0.6));
          const n = Math.hypot(p[0] - q[0], p[1] - q[1]) || 1;
          return [(p[0] - q[0]) / n, (p[1] - q[1]) / n];
        };
        const steps = Math.max(2, Math.ceil(span / r));
        const d0 = dir(s0);
        let dp = d0, bent = false;
        for (let k = 1; k <= steps && !bent; k++) {
          const d = dir(s0 + (span * k) / steps);
          bent = turnDeg(dp, d) > PANO_PATH_STEP_TURN || turnDeg(d0, d) > PANO_PATH_TOTAL_TURN;
          dp = d;
        }
        if (bent) continue;
        for (const o of [-off, off]) {
          const pt = (t: number): [number, number] => { const p = at(t), d = dir(t); return [p[0] - d[1] * o, p[1] + d[0] * o]; };
          const ds: Disc[] = [];
          for (let k = 0; k <= steps; k++) { const [x, y] = pt(s0 + (span * k) / steps); ds.push({ x, y, r }); }
          if (!free(ds) || ds.some((d) => nearLines(d, r * 0.9, kind === "trail" ? i : -1) || onBuilding(d.x, d.y, r * 1.6, r * 1.6))) continue;
          if (kind === "road" && (l.band ?? 0) !== PANO_ROAD_ACCESS && ds.some((d) => inCluster(d.x, d.y, d.r, d.r))) continue;   // T356
          const markAt = s0 + lead * 0.45;
          if (kind === "trail" && lead > 0) {
            const [mx, my] = pt(markAt);
            let own = Infinity, other = Infinity;
            for (const { i: j, s } of trailSegs) {
              const dd = segDist(mx, my, s[0], s[1], s[2], s[3]);
              if (j === i) own = Math.min(own, dd); else other = Math.min(other, dd);
            }
            if (own < Infinity && other < own) continue;
          }
          const c = pt(s0 + span / 2), ca = Math.cos((cang * Math.PI) / 180), sa = Math.sin((cang * Math.PI) / 180);
          const local = (t: number, ch: string, gw: number): PanoGlyph => {
            const [x, y] = pt(t), d = dir(t), dx = x - c[0], dy = y - c[1];
            return { c: ch, x: dx * ca + dy * sa + span / 2, y: -dx * sa + dy * ca + h / 2, angle: (Math.atan2(d[1], d[0]) * 180) / Math.PI - cang, w: gw };
          };
          const glyphs: PanoGlyph[] = [];
          let pen = s0 + lead;
          chars.forEach((ch, j) => { glyphs.push(local(pen + adv[j] / 2, ch, adv[j])); pen += adv[j]; });
          taken.push(...ds);
          out.push({ kind, i, x: c[0], y: c[1], w: span, h, angle: cang, glyphs, mark: kind === "trail" && lead > 0 ? local(markAt, "", lead * 0.9) : undefined });
          return true;
        }
      }
    }
    return false;
  };
  const trailAlong = (l: PanoLineIn, i: number): boolean =>
    along("trail", i, l, PANO_VISIBLE | PANO_OPEN, l.name, PANO_NAME_REM, 0, PANO_MARK_REM / PANO_REM_PER_U);
  // P3a: every spot off the lift lines (along the stretch, then flat); T352d: then along its own line; then a callout; a name none of them takes is dropped
  const undone: { l: PanoLineIn; i: number; wins: [number, number][]; lens: number[] }[] = [];
  for (const { l, i, wins, lens } of trails) {
    // no clean spot (off the lifts and off the other trails): the name is dropped ("N names not shown"), never set over a lift or a neighbor's line
    clean = true;
    if (trailName(l, i, wins, lens) || trailAlong(l, i) || trailCallout(l, i)) continue;
    clean = false;
    if (!trailName(l, i, wins, lens) && !trailCallout(l, i)) undone.push({ l, i, wins, lens });
  }
  // r14 (test slot 8, Plan at text scale 1.5): a numbered trail whose name found no spot keeps its number in a small round plate ON its line
  // (as a printed trail map does); the legend lists "N Name". After every name, so a plate never takes a name's room: the middle of the
  // longest visible open stretch first, off the lifts and off the other trails' lines first (the same checks as a name)
  for (const clean2 of [true, false]) {
    for (let u = 0; u < undone.length; u++) {
      const { l, i, wins, lens } = undone[u];
      const n = panoDiscNumber(l);
      if (n < 1 || out.some((o) => o.i === i && o.kind === "trail")) continue;
      const { w: tw, h } = panoBoxU(String(n).length, PANO_NAME_REM, false);
      const w = Math.max(h, tw);
      clean = clean2;
      const order = wins.map((_, k) => k).sort((a, b) => lens[b] - lens[a]);
      let done = false;
      for (const k of order) {
        if (done) break;
        const [first, last] = wins[k];
        const acc = arcs(l.pts, first, last);
        for (const f of DISC_SHARES) {
          const [x, y] = arcPoint(l.pts, first, acc, lens[k] * f);
          if (tryPut("trail", i, x, y, w, h, 0)) { out[out.length - 1].disc = n; done = true; break; }
        }
      }
    }
  }
  clean = false;
  // T352f step 5: a numbered trail with a visible point never vanishes. Its plate tries every visible point of its own line (the middle
  // first) over any ink, off the other labels; then, for those still without one, the visible point nearest the middle that keeps the plate
  // in the picture and off the compass, over the other labels, with a paper ring (halo). The legend lists every plate ("N Name").
  const forced = undone.filter((u) => panoDiscNumber(u.l) >= 1 && !out.some((o) => o.i === u.i && o.kind === "trail"));
  const visMid = (l: PanoLineIn): number[] => {
    const n = Math.floor(l.pts.length / 3), vis: number[] = [];
    for (let j = 0; j < n; j++) if ((l.pts[3 * j + 2] & PANO_VISIBLE) !== 0) vis.push(j);
    return vis.sort((a, b) => Math.abs(a - (n - 1) / 2) - Math.abs(b - (n - 1) / 2) || a - b);
  };
  const plateOf = (l: PanoLineIn): { n: number; w: number; h: number } => {
    const n = panoDiscNumber(l), { w: tw, h } = panoBoxU(String(n).length, PANO_NAME_REM, false);
    return { n, w: Math.max(h, tw), h };
  };
  const putPlate = (u: { l: PanoLineIn; i: number }, x: number, y: number, halo: boolean): void => {
    const { n, w, h } = plateOf(u.l);
    taken.push(...panoDiscs(x, y, w, h, 0));
    out.push(halo ? { kind: "trail", i: u.i, x, y, w, h, angle: 0, disc: n, halo: true } : { kind: "trail", i: u.i, x, y, w, h, angle: 0, disc: n });
  };
  const rest: typeof forced = [];
  for (const u of forced) {
    const { w, h } = plateOf(u.l);
    const at = visMid(u.l).find((j) => free(panoDiscs(u.l.pts[3 * j], u.l.pts[3 * j + 1], w, h, 0)));
    if (at === undefined) rest.push(u);
    else putPlate(u, u.l.pts[3 * at], u.l.pts[3 * at + 1], false);
  }
  for (const u of rest) {
    const { w, h } = plateOf(u.l);
    const vis = visMid(u.l);
    if (vis.length === 0) continue;
    const inside = (x: number, y: number): boolean => x - w / 2 >= 0 && x + w / 2 <= TRAIL_MAP_UNITS && y - h / 2 >= 0 && y + h / 2 <= TRAIL_MAP_UNITS
      && !reserved.some((q) => x + w / 2 > q.x && x - w / 2 < q.x + q.w && y + h / 2 > q.y && y - h / 2 < q.y + q.h);
    const j = vis.find((k) => inside(u.l.pts[3 * k], u.l.pts[3 * k + 1])) ?? vis[0];
    const x = Math.max(w / 2, Math.min(TRAIL_MAP_UNITS - w / 2, u.l.pts[3 * j])), y = Math.max(h / 2, Math.min(TRAIL_MAP_UNITS - h / 2, u.l.pts[3 * j + 1]));
    putPlate(u, x, y, true);
  }

  // T353c: the place badges after the trail names and before the road names (T353-DESIGN 2.4; C# PosterPaint PlaceBadges): each row in
  // priority order takes the first free spot around its anchor, off every name, the trail and lift lines (closed trails too) and the roofs; a
  // row away from its anchor gets a leader crossing at most one trail line and no name
  const visTrail: number[][] = [];
  for (const l of lines) {
    if (l.kind !== 0) continue;
    const n = Math.floor(l.pts.length / 3);
    for (let k = 0; k + 1 < n; k++)
      if ((l.pts[3 * k + 2] & PANO_VISIBLE) !== 0 && (l.pts[3 * k + 5] & PANO_VISIBLE) !== 0) visTrail.push([l.pts[3 * k], l.pts[3 * k + 1], l.pts[3 * k + 3], l.pts[3 * k + 4]]);
  }
  const su = PICTO_PANEL_U, shownSegs = [...visTrail, ...liftSegs];
  // r11 batch 3: a badge never covers an earlier badge's leader, and a leader never runs under an earlier badge (the leader would read as
  // the other badge's). Callout leaders stay out of this test: on the crowded Ash Flat panel it drops the base row.
  const badgeLeads: number[][] = [], badgeBoxes: number[][] = [];
  placeBadges(places, su, PICTO_PANEL_ROWS, PICTO_PANEL_LOTS, (x, y, w, h, lead, ax, ay, lot) => {
    const ds = panoDiscs(x, y, w, h, 0);
    if (!free(ds) || onBuilding(x, y, w, h, lot ? [ax, ay] : null)) return false;
    if (shownSegs.some((s) => segmentHitsBox(s[0], s[1], s[2], s[3], x, y, w / 2, h / 2, 0))) return false;
    if (badgeLeads.some((s) => segmentHitsBox(s[0], s[1], s[2], s[3], x, y, w / 2, h / 2, 0))) return false;
    if (lead && badgeBoxes.some((b) => segmentHitsBox(ax, ay, lead[0], lead[1], b[0], b[1], b[2], b[3], 0))) return false;
    if (lead && !leaderOk(-1, ax, ay, lead[0], lead[1])) return false;
    taken.push(...ds);
    badgeBoxes.push([x, y, w / 2, h / 2]);
    if (lead) badgeLeads.push([ax, ay, lead[0], lead[1]]);
    return true;
  }, shownSegs, buildings.filter((q) => !lots.includes(q)), lots).placed.forEach((b) => out.push({ kind: "badge", i: b.i, x: b.x, y: b.y, w: b.w, h: b.h, angle: 0, icons: b.ids, ax: b.lead ? b.ax : undefined, ay: b.lead ? b.ay : undefined, lead: b.lead ?? undefined }));

  // T352d: the road names last (they drop first when room is short). T356: few names (C#'s rule, PosterPaint PlaceRoads): by class (the
  // access road, a highway, a major road), then the longest visible road; one access name and at most roadCap - 1 more (an access name with no
  // spot frees no slot), PANO_ROAD_TAGS_MAX highway
  // tags; a highway's name in a tag box on a visible point of the road (the middle first), off the roofs; any other road's name in capitals
  // along it; no name but the access road's inside the base village cluster
  // T356 fix round: the visible road segments by line (a tag sits on its own road only, never on a junction; the plain label off every road)
  const roadSegs: { i: number; s: number[] }[] = [];
  lines.forEach((l, i) => {
    if (l.kind !== 2) return;
    const n = Math.floor(l.pts.length / 3);
    for (let k = 0; k + 1 < n; k++)
      if ((l.pts[3 * k + 2] & PANO_VISIBLE) !== 0 && (l.pts[3 * k + 5] & PANO_VISIBLE) !== 0) roadSegs.push({ i, s: [l.pts[3 * k], l.pts[3 * k + 1], l.pts[3 * k + 3], l.pts[3 * k + 4]] });
  });
  const onRoads = (x: number, y: number, w: number, h: number, exceptName: string | null): boolean =>
    roadSegs.some(({ i, s }) => (exceptName === null || lines[i].name !== exceptName) && segmentHitsBox(s[0], s[1], s[2], s[3], x, y, w / 2, h / 2, 0));
  // T356 fix round (critique open call 1; C# PosterPaint RoadPlain): the access road too short for its name along it: the name straight and
  // unboxed beside a visible point of its road (the middle first), the side away from the base village first, nearest the road first
  // T352f (test slot 9 FAIL 4: the panel never named Lafayette Street, the poster did): the panel's name is about three times the poster's
  // share of the map (10 rem on a 520 rem map against RoadPx on 4096 px), so one line found no gap between the village roofs and roads beside
  // the road's 92 visible units. Then the name on two lines (split at the space nearest its middle), beside the road the same way.
  const plain = (i: number, l: PanoLineIn): boolean => {
    const words = l.name.toUpperCase();
    if (plainRows(i, l, [words])) return true;
    const sp = [...words].map((c, k) => (c === " " ? k : -1)).filter((k) => k > 0).sort((a, b) => Math.abs(a - words.length / 2) - Math.abs(b - words.length / 2))[0];
    return sp !== undefined && plainRows(i, l, [words.slice(0, sp), words.slice(sp + 1)]);
  };
  const plainRows = (i: number, l: PanoLineIn, rows: string[]): boolean => {
    const rowAdv = rows.map((r) => [...r].map((c) => ((panoCharEm(c) + PANO_ROAD_TRACK_EM) * PANO_ROAD_REM) / PANO_REM_PER_U));
    const rowW = rowAdv.map((a) => a.reduce((s, b) => s + b, 0));
    const lineH = (PANO_ROAD_REM * PANO_LINE_EM + 2) / PANO_REM_PER_U;
    const w = Math.max(...rowW), h = lineH * rows.length, gap = lineH * 0.36;
    const vx = cluster ? (cluster[0] + cluster[2]) / 2 : baseSpot ? baseSpot.x : TRAIL_MAP_UNITS / 2;
    const vy = cluster ? (cluster[1] + cluster[3]) / 2 : baseSpot ? baseSpot.y : TRAIL_MAP_UNITS / 2;
    const n = Math.floor(l.pts.length / 3), mid = (n - 1) / 2;
    const order = [...Array(n).keys()].filter((j) => (l.pts[3 * j + 2] & PANO_VISIBLE) !== 0).sort((a, b) => Math.abs(a - mid) - Math.abs(b - mid) || a - b);
    for (let side = 0; side < 2; side++)
      for (let ring = 0; ring < PANO_PLAIN_RINGS; ring++)
        for (const j of order) {
          const a = Math.max(0, j - 1), b = Math.min(n - 1, j + 1);
          const dx = l.pts[3 * b] - l.pts[3 * a], dy = l.pts[3 * b + 1] - l.pts[3 * a + 1], dl = Math.hypot(dx, dy) || 1;
          let nx = -dy / dl, ny = dx / dl;
          const px = l.pts[3 * j], py = l.pts[3 * j + 1];
          if ((nx * (px - vx) + ny * (py - vy) < 0) === (side === 0)) { nx = -nx; ny = -ny; }
          const off = Math.abs(nx) * w / 2 + Math.abs(ny) * h / 2 + gap + ring * lineH * 0.75;
          for (let sh = 0; sh <= 2 * PANO_PLAIN_SHIFTS; sh++) {
            const steps = sh === 0 ? 0 : (sh & 1) === 1 ? (sh + 1) / 2 : -(sh / 2);
            const x = px + nx * off + (dx / dl) * steps * lineH * PANO_PLAIN_SHIFT_H, y = py + ny * off + (dy / dl) * steps * lineH * PANO_PLAIN_SHIFT_H;
            if (onBuilding(x, y, w, h) || onRoads(x, y, w, h, null)) continue;
            if (trailSegs.some(({ s }) => segmentHitsBox(s[0], s[1], s[2], s[3], x, y, w / 2, h / 2, 0))
              || liftSegs.some((s) => segmentHitsBox(s[0], s[1], s[2], s[3], x, y, w / 2, h / 2, 0))) continue;
            const ds = panoDiscs(x, y, w, h, 0);
            if (!free(ds)) continue;
            const glyphs: PanoGlyph[] = [];
            rows.forEach((row, r) => {
              let pen = (w - rowW[r]) / 2;   // each line centered
              [...row].forEach((ch, k) => { glyphs.push({ c: ch, x: pen + rowAdv[r][k] / 2, y: lineH * (r + 0.5), angle: 0, w: rowAdv[r][k] }); pen += rowAdv[r][k]; });
            });
            taken.push(...ds);
            out.push(rows.length > 1 ? { kind: "road", i, x, y, w, h, angle: 0, glyphs, rowH: lineH } : { kind: "road", i, x, y, w, h, angle: 0, glyphs });
            return true;
          }
        }
    return false;
  };
  let placed = 0, tags = 0, access = 0;
  for (const r of panoRankRoads(lines)) {
    if (placed - access >= roadCap - 1 && r.band !== PANO_ROAD_ACCESS) continue;
    if (r.band === PANO_ROAD_HIGHWAY && tags >= PANO_ROAD_TAGS_MAX) continue;
    if (r.band === PANO_ROAD_ACCESS && access > 0) continue;
    const put = r.idx.some((i) => {
      const l = lines[i];
      if (r.band !== PANO_ROAD_HIGHWAY) return along("road", i, l, PANO_VISIBLE, l.name.toUpperCase(), PANO_ROAD_REM, PANO_ROAD_TRACK_EM, 0);
      const w = (l.name.length * PANO_CHAR_EM * PANO_TAG_REM + 2 * PANO_PAD_REM) / PANO_REM_PER_U, h = (PANO_TAG_REM * PANO_LINE_EM + 2) / PANO_REM_PER_U;
      const n = Math.floor(l.pts.length / 3);
      const vis: number[] = [];
      for (let j = 0; j < n; j++) if ((l.pts[3 * j + 2] & PANO_VISIBLE) !== 0) vis.push(j);
      vis.sort((a, b) => Math.abs(a - (n - 1) / 2) - Math.abs(b - (n - 1) / 2) || a - b);
      // T356 fix round (M6): on a clear run of its own road, off any other road (no tag on a junction)
      return vis.some((j) => !inCluster(l.pts[3 * j], l.pts[3 * j + 1], w / 2, h / 2) && !onBuilding(l.pts[3 * j], l.pts[3 * j + 1], w, h)
        && panoClearRun(l.pts, j) >= PANO_TAG_RUN_U && !onRoads(l.pts[3 * j], l.pts[3 * j + 1], w + h, h * 2, l.name)
        && tryPut("tag", i, l.pts[3 * j], l.pts[3 * j + 1], w, h, 0));
    }) || r.band === PANO_ROAD_ACCESS && r.idx.some((i) => plain(i, lines[i]));
    if (!put) continue;
    placed++;
    if (r.band === PANO_ROAD_HIGHWAY) tags++;
    if (r.band === PANO_ROAD_ACCESS) access++;
  }
  return out;
}

// ---- 1.1 panorama P3a (T347): the paper frame ---------------------------------------------------------------------------------------
// The trail map reads like a paper map: under the picture a share bar of the trails by rating, a stats block of two lines of four cells
// (value over a small caps label), the legend with the map words of the ratings, and a services row. The layout is data: mapFrame returns
// the cells in their order, so the poster (T346) can lay out the same frame. Facts only, each from a field the hub already sends.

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

/** The stats block: summit, base, vertical, longest trail; trails, lifts, uphill capacity, snowmaking share (DECISIONS 784's order). */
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


// ---- r9 slot3-map: one source for the frame's numbers, and a panel that fits the screen ----------------------------------------------

/** What the frame's height, count and trail cells read, all from the hub's own values (test slot 3 G, DECISIONS 793):
 *  - Summit, Base: the area's summit and base (trailMap.summitM / baseM, C# ResortStats.SummitM / BaseM: the hub's one definition).
 *  - Vertical: the hub's Vertical drop itself (ResortRow.verticalM), so the Mountain fold, the frame, the picture and the poster agree.
 *  - Trails: ResortRow.runs, every trail the hub counts (cat tracks too), the sum the Runs tile and the share bar's counts use.
 *  - Lifts: the Lifts tile's total, the larger of the census rows (ResortRow.liftRows) and the complete lifts (liftsComplete).
 *  Summit, base and vertical are all -1 together unless the hub has a vertical. */
export interface FrameRowIn { runs: number; liftRows: number; verticalM: number }
export interface FrameFacts { summitM: number; baseM: number; verticalM: number; trails: number; lifts: number }
export function frameFacts(row: FrameRowIn | null | undefined, liftsComplete: number, summitM: number, baseM: number): FrameFacts {
  if (!row) return { summitM: -1, baseM: -1, verticalM: -1, trails: -1, lifts: -1 };
  const ok = (v: number): boolean => Number.isFinite(v) && v >= 0;
  const hub = ok(row.verticalM) && ok(summitM) && ok(baseM);
  return {
    summitM: hub ? summitM : -1, baseM: hub ? baseM : -1, verticalM: hub ? row.verticalM : -1,
    trails: Math.max(0, row.runs | 0),
    lifts: Math.max(row.liftRows | 0, ok(liftsComplete) ? liftsComplete | 0 : 0),
  };
}

/** The game's text sizes for the map panel (index.css, modern interface): --fontSizeXS = 12rem * s + (s - 1) * 1.15 * 12rem, --fontSizeM =
 *  14rem * s + 2rem + (s - 1) * 1.05 * 14rem (s = --fontScale, 1.0 to 1.5 in the options: InterfaceSettings.textScale 100 to 150 percent). */
export function xsFontRem(fs: number): number { const s = fs > 0 ? fs : 1; return 12 * s + (s - 1) * 1.15 * 12; }
export function mFontRem(fs: number): number { const s = fs > 0 ? fs : 1; return 14 * s + 2 + (s - 1) * 1.05 * 14; }

/** r9 slot3-map (lead review of 7bd8c80c): the panel's parts at a large text scale. The stack is ONE fixed-height box (PIPELINE "second
 *  cs2/ui Panel holds ONE fixed-height box"), so every part's height is a formula of the text scale and of what the panel shows, never a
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
export const LEGEND_ROW_EM = 1.5;                 // .mapLegendRow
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
    // r14: a text-only item (Lodges, Lit trails, Parking) starts its own row, so it never reads as part of the swatch item before it
    if (rows.length === 0 || used + w > innerRem || (breaks && breaks[i])) { rows.push(1); used = w; } else { rows[rows.length - 1]++; used += w; }
  }
  return rows;
}

/** What the panel shows besides the picture: the legend's row count and the number of count lines (0 to 2). */
export interface MapLayout { legendRows: number; moreLines: number }
/** The stack's parts: rem + em * (the stack's text size) + 74 rem * the text scale (the view chips row and the two Save as picture rows)
 *  = the stack's height without the picture. rem: 6 gap under the chips, 17 frame (border, padding, share bar, gap), 7 legend (border,
 *  padding), 4 slack, 12 the two Save as picture row gaps, 4 above the count lines when there are any. */
export function mapStackParts(fs: number, lay: MapLayout, note: boolean = true): { rem: number; em: number; fsRem: number } {
  return {
    rem: 6 + 17 + 7 + 4 + 12 + (lay.moreLines > 0 ? 4 : 0),
    em: mapStatRows(fs) * mapStatRowEm(fs) + lay.legendRows * LEGEND_ROW_EM + lay.moreLines * MORE_LINE_EM + (note ? NOTE_EM : 0),
    fsRem: 74,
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


// ---- r10 map-fill: no dead bars, no empty band ------------------------------------------------------------------------------------------
// Test slot 4 G: at text scale 1.5 the picture (a square) was 70 percent of the frame's width (white bars left and right), and about 100 to 150 px
// stayed empty under Save as picture (the note's two reserved lines, empty until a picture is saved).
//  - The note takes its lines only while it shows (mapStackParts' `note`). mapSideRem still reserves them in the panel's cap, so the picture never
//    changes size when a note appears and the panel always fits the screen.
//  - When the stacked layout cannot give the picture its full 520 rem (mapSideRem < MAP_SIDE_REM), the panel lays out side by side: the picture
//    on the left (it fills its frame: no bars), the facts, the legend and the Save as picture rows in a column of MAP_COL_REM on
//    the right. The picture keeps its full 520 rem. The stack is as tall as the taller column. The facts column spreads its blocks over any
//    extra height (space-between), so neither column leaves an empty band.
export const MAP_COL_REM = 400;
export const MAP_COL_GAP_REM = 12;
export const MAP_COL_INNER_REM = MAP_COL_REM - 20;   // the legend's text width in the column (a narrow column cuts a word sooner than the estimate says)
export const MAP_COL_STAT_COLS = 2;
/** The panel is side by side when the stacked layout would shrink the picture AND the side-by-side one fits the screen (with a note). stackedLay is the
 *  stacked legend's layout, colLay the one in the facts column. On a very wide, low screen (rem follows the width: an ultrawide at text scale 1.5) neither
 *  fits at 520 rem: the stacked layout then shrinks the picture as before (bars at its sides) rather than run off the screen. */
export function mapSideBySide(viewRem: number, fs: number, stackedLay: MapLayout, colLay: MapLayout): boolean {
  return viewRem > 0 && mapSideRem(viewRem, fs, stackedLay) < MAP_SIDE_REM
    && mapSbsHeightRem(fs, colLay, true) + mapHeaderRem(fs) + MAP_PANEL_MARGIN_REM <= viewRem + 1;
}
export function mapColStatRows(): number { return Math.ceil(MAP_CELLS / MAP_COL_STAT_COLS); }
/** The side-by-side stack (r11 map-fit: both columns start at the top). The picture column holds the view chips and the 520 rem picture at its
 *  top. The facts column holds the frame and the legend at its top. Two movable blocks, the count lines ("N names not shown") and the Save as
 *  picture block (two rows, the note), go under the picture or under the facts, whichever pairing leaves the two columns closest in height
 *  (mapSbsPlace). The stack is as tall as the taller column. A column's movable blocks sit at its bottom (margin-top: auto), the facts column
 *  spreads its blocks over any difference (space-between), the picture column leaves the difference between its picture and its blocks. Both
 *  heights are formulas of the same form as mapStackParts. */
export interface MapParts { rem: number; em: number; fsRem: number }
export interface MapSbsPlace { exportRight: boolean; moreRight: boolean }
/** One text row of the stack (layout-check: 1.7 em of the XS text), the empty band the picture column may show. */
export const MAP_SBS_ROW_EM = 1.7;
export function mapSbsPicParts(): MapParts { return { rem: 6 + MAP_SIDE_REM, em: 0, fsRem: 22 }; }
/** The frame and the legend (the facts column's fixed top). */
export function mapSbsFactsParts(lay: MapLayout): MapParts {
  return { rem: 17 + 7 + 4, em: mapColStatRows() * STAT_ROW_EM_NARROW + lay.legendRows * LEGEND_ROW_EM, fsRem: 0 };
}
/** The count lines (zero when there are none). */
export function mapSbsMoreParts(lay: MapLayout): MapParts { return { rem: lay.moreLines > 0 ? 4 : 0, em: lay.moreLines * MORE_LINE_EM, fsRem: 0 }; }
export function mapSbsExportParts(note: boolean): MapParts { return { rem: 12 + 4, em: note ? NOTE_EM : 0, fsRem: 52 }; }
export function partsAdd(a: MapParts, b: MapParts): MapParts { return { rem: a.rem + b.rem, em: a.em + b.em, fsRem: a.fsRem + b.fsRem }; }
export function partsRem(p: MapParts, fs: number): number { const s = fs > 0 ? fs : 1; return p.rem + p.em * xsFontRem(s) + p.fsRem * s; }
function sbsColumns(fs: number, lay: MapLayout, note: boolean, place: MapSbsPlace): { left: MapParts; right: MapParts } {
  const more = mapSbsMoreParts(lay), exp = mapSbsExportParts(note);
  let left = mapSbsPicParts(), right = mapSbsFactsParts(lay);
  if (place.moreRight) right = partsAdd(right, more); else left = partsAdd(left, more);
  if (place.exportRight) right = partsAdd(right, exp); else left = partsAdd(left, exp);
  return { left, right };
}
/** Where the two movable blocks go: of the four pairings, the one that leaves the columns closest in height (so neither shows an empty band),
 *  then the shorter stack, then the first listed (Save as picture under the picture, count lines under the facts: the r10 default). Decided
 *  without a note, so a note never moves a block. Without count lines the count lines have no place to choose (they stay right).
 *  r12 (slot 7 EU legend): the facts column spreads a difference over its blocks, the picture column cannot (an empty band under the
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
/** True when the Save as picture block goes under the facts. */
export function mapSbsExportRight(fs: number, lay: MapLayout): boolean { return mapSbsPlace(fs, lay).exportRight; }
/** The taller column's parts: the stack's height. */
export function mapSbsParts(fs: number, lay: MapLayout, note: boolean): MapParts {
  const c = sbsColumns(fs, lay, note, mapSbsPlace(fs, lay));
  return partsRem(c.right, fs) > partsRem(c.left, fs) ? c.right : c.left;
}
export function mapSbsHeightRem(fs: number, lay: MapLayout, note: boolean): number { return partsRem(mapSbsParts(fs, lay, note), fs); }

/** r11 map-fit (test slot 5 G2): the stack's height as ONE length in rem. The stack's own height had its text parts in em. The game drew it
 *  36 rem too tall at text scale 1.0 (1080: stack 784 px, content 744 px): 9 em x (16 - 12) rem = 36 rem and 3.4 em x 4 rem = 13.6 rem with a note
 *  (measured 13.5), so Gameface resolved the em of this one height against the PARENT's font size (the panel's M text, 16 rem), not the stack's
 *  own XS text (12 rem). The harness resolves it against the stack's own, so it never saw it. So the height has no em: the parts in em become rem
 *  here, with the same xsFontRem the formulas use. Layout gate: the stack's inline height has no em unit. */
export function mapStackHeightCss(parts: MapParts, fs: number, sideRem: number): string {
  const rem = Math.round((parts.rem + sideRem + parts.em * xsFontRem(fs)) * 100) / 100;
  return `calc(${rem}rem + ${parts.fsRem}rem * var(--fontScale))`;
}

/** r11 map-fit (test slot 5, default position): the map's left edge starts right of the game's top-left button row (the (i) button and up to two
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

/** r12 (test slot 7 FAIL 3: at 4K, Plan, text scale 1.5 the panel's top was 44 rem, over the game's third top-left button, our hub button).
 *  The game's draggable panel keeps initialPosition from its mount (index.js DraggablePanel: useState(initialPosition)) and puts its top at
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

/** r12 (test slot 7 note 5): a content signature of the panorama's overlay (FNV-1a over every field: the lines' kinds, indexes, bands, names,
 *  entities and points, the spots, the place rows). Equal content gives an equal number, so TrailMap keeps the overlay (and its placed labels)
 *  across a push that changes only other fields (the export's status). One pass over the numbers: well under a millisecond for Corwen. */
export function panoOverlaySig(lines: readonly { kind: number; index: number; name: string; band: number; entity?: { index: number; version: number }; pts: readonly number[] }[] | undefined,
  spots: readonly { kind: number; x: number; y: number; m: number; visible: boolean }[] | undefined,
  places: readonly { x: number; y: number; facts: number; spaces: number; members: number; kind: number; rank: number }[] | undefined): number {
  let h = 0x811c9dc5;
  const mix = (v: number): void => { h = Math.imul(h ^ (v | 0), 0x01000193) >>> 0; };
  const num = (v: number): void => mix(Number.isFinite(v) ? Math.round(v * 16) : -1);
  mix(lines ? lines.length : -1);
  for (const l of lines ?? []) {
    mix(l.kind); mix(l.index); mix(l.band);
    if (l.entity) { mix(l.entity.index); mix(l.entity.version); }
    const name = l.name ?? "";
    mix(name.length);
    for (let i = 0; i < name.length; i++) mix(name.charCodeAt(i));
    const pts = l.pts ?? [];
    mix(pts.length);
    for (let i = 0; i < pts.length; i++) num(pts[i]);
  }
  mix(spots ? spots.length : -1);
  for (const s of spots ?? []) { mix(s.kind); num(s.x); num(s.y); num(s.m); mix(s.visible ? 1 : 0); }
  mix(places ? places.length : -1);
  for (const p of places ?? []) { num(p.x); num(p.y); mix(p.facts); mix(p.spaces); mix(p.members); mix(p.kind); mix(p.rank); }
  return h;
}

// ---- 1.1 T353c: the place pictograms (DECISIONS 803, T353-DESIGN section 2) ----------------------------------------------------------------
// Our own glyphs: a white glyph on a rounded badge with a thin paper keyline. The table is C#'s Pictos table number for number
// (PosterPictos.cs; test-hub-rules PICTO-twin). Ops in a unit square (y down): 1 polygon (n, n x/y), 2 disc (cx, cy, r), 3 butt stroke
// (w, n, n x/y), 4 round stroke (w, n, n x/y); op + 10 = a cut (the badge's color, drawn after the glyph); 0 ends a glyph.

/** Glyph ids; the building glyphs 0..8 are the fact bits 0..8 (T353b contract section 1, bindings TRAIL_MAP_FACT in contract 85). */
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
/** C# Pictos sizes in badge sides, and the caps per surface (T353-DESIGN 2.3, 2.4). */
export const PICTO_GAP_SHARE = 0.14;
export const PICTO_CORNER_SHARE = 0.2;
export const PICTO_GLYPH_SHARE = 0.72;
export const PICTO_KEYLINE_SHARE = 0.06;
export const PICTO_OFFSET_SHARE = 0.6;
export const PICTO_RING_SHARE = 1.2;
export const PICTO_LEADER_SHARE = 1.0;
/** T356 fix round (C# Pictos.LeaderMaxShare): a row's leader is at most this many badge sides long; a spot farther away is not taken. */
export const PICTO_LEADER_MAX_SHARE = 4;
export const PICTO_RINGS = 3;
/** The merge radius in badge sides (C# Pictos.MergeShare): a row's painted cluster is every building box this near its anchor. */
export const PICTO_MERGE_SHARE = 2.5;
export const PICTO_ROW_MAX = 5;
export const PICTO_PANEL_ROWS = 6;
export const PICTO_PANEL_LOTS = 4;
export const PICTO_PLAN_ROWS = 10;
export const PICTO_PLAN_LOTS = 6;
/** The badge side on the panel and the Plan view (rem; T353b PanoramaPlaces.PanelPictoRem merges the panel's rows at 2.5 of these). */
export const PICTO_PANEL_REM = 16;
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

/** One merged row of places (T353b contract section 7, TrailMapPlace): x, y in map units, the fact bits, car spaces, members, kind, rank. */
export interface PlaceRow { x: number; y: number; facts: number; spaces: number; members: number; kind: number; rank: number }

/** The rows of a binding field (contract 85 `places` / `panoPlaces`) read defensively: an array of rows, else none. This branch is
 *  contract 84 (T353b adds the fields), so the field may be missing. */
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

/** The leader of a row box: from the anchor to the nearest point of the box, or null when the box is near enough (PICTO_LEADER_SHARE) and no
 *  line in `segs` runs between them (a line between reads as a border: the row gets a leader however near it sits). */
export function badgeLeader(ax: number, ay: number, cx: number, cy: number, w: number, h: number, s: number, segs: readonly (readonly number[])[] = []): [number, number] | null {
  const ex = Math.max(cx - w / 2, Math.min(ax, cx + w / 2)), ey = Math.max(cy - h / 2, Math.min(ay, cy + h / 2));
  return Math.hypot(ex - ax, ey - ay) > s * PICTO_LEADER_SHARE || lineBetween(ax, ay, ex, ey, segs) ? [ex, ey] : null;
}

/** A placed row of badges: the row's index, its glyphs, its box (center, size) and the leader's end on the box (from the row's anchor). */
export interface BadgePlaced { i: number; ids: number[]; x: number; y: number; w: number; h: number; ax: number; ay: number; lead: [number, number] | null }

/** Greedy badge placement (rows in priority order, building rows and P badges each to their cap): the first spot `ok` accepts (with its
 *  leader when one is needed). `ok` checks the box and the leader against what the surface already holds and keeps the box when it fits.
 *  r11 batch 3 (twin of C# PosterPaint PlaceBadges, gate PB-side): a row's body is the painted building box under its anchor (badgeBodyOf;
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
    // T356 fix round (critique M2; C# PosterPaint PlaceBadges): a lot row whose lot is painted sits on the patch's middle (its anchor), no leader
    if (lot && lots.some((q) => r.x >= q.x && r.x <= q.x + q.w && r.y >= q.y && r.y <= q.y + q.h) && ok(r.x, r.y, w, h, null, r.x, r.y, true)) {
      placed.push({ i, ids, x: r.x, y: r.y, w, h, ax: r.x, ay: r.y, lead: null });
      nLots++;
      return;
    }
    for (let pass = 0; pass < 2; pass++) {
      for (let ring = 1; ring <= PICTO_RINGS; ring++) {
        const gap = s * (PICTO_OFFSET_SHARE + (ring - 1) * PICTO_RING_SHARE), up = r.y - gap - h / 2, side = s * 0.3;
        // T356 fix round (C# PlaceBadges): 8-9 beside the cluster at its middle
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

/** r11 batch 3 (C# PosterPaint.BodyOf twin): the building box under an anchor (the anchor within its x span, between its top less 0.1 side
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

/** r11 batch 3 (C# PosterPaint.ClusterOf twin): the union of a row's own box and every building box within `radius` of its anchor. */
export function badgeClusterOf(ax: number, ay: number, own: MapRect, boxes: readonly MapRect[], radius: number): MapRect {
  let x0 = own.x, y0 = own.y, x1 = own.x + own.w, y1 = own.y + own.h;
  for (const q of boxes) {
    const nx = Math.max(q.x, Math.min(ax, q.x + q.w)), ny = Math.max(q.y, Math.min(ay, q.y + q.h));
    if (Math.hypot(nx - ax, ny - ay) > radius) continue;
    x0 = Math.min(x0, q.x); y0 = Math.min(y0, q.y); x1 = Math.max(x1, q.x + q.w); y1 = Math.max(y1, q.y + q.h);
  }
  return { x: x0, y: y0, w: x1 - x0, h: y1 - y0 };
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

/** The Plan's badge side in map units (PICTO_PLAN_REM over the 520 rem picture). */
export const PICTO_PLAN_U = PICTO_PLAN_REM / PANO_REM_PER_U;
/** The panorama panel's badge side in map units. */
export const PICTO_PANEL_U = PICTO_PANEL_REM / PANO_REM_PER_U;
/** T353c: the Plan's badge rows, placed after the names (placeLabels): each row in priority order takes the first spot around its place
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

/* ---- 1.1 T355c (contract 90): the terrain park badge (T355-DESIGN 2.7, owner call 13). NA maps mark freestyle terrain with an orange oval;
 * both gradings use it here, with the size letter (TrailMapTrail.park: 1 S, 2 M, 3 L). It sits at the trail's middle point. */

/** The badge's orange and its letter per park size (index = TrailMapTrail.park). */
export const PARK_ORANGE = "#ef7d1a";
export const PARK_LETTER: readonly string[] = ["", "S", "M", "L"];
/** The oval's half axes in map units (the lift top disc is r 7). */
export const PARK_BADGE_RX = 15, PARK_BADGE_RY = 10;

/** The badge's point: half way along a spine's map points (x, y pairs), the mid arc of the design (critique v1 M5: not the middle vertex
 *  of the simplified points). Null without a park or a spine of under 2 points. */
export function parkBadgeAt(park: number, pts: readonly number[]): [number, number] | null {
  const n = Math.floor(pts.length / 2);
  if (!(park >= 1 && park <= 3) || n < 2) return null;
  const acc = lengths(pts);
  return pointAt(pts, acc, (acc[acc.length - 1] ?? 0) / 2);
}

/** The room a badge keeps free of names (placeLabels' reserved rectangles, critique v1 M5): the oval plus its keyline and 3 units. */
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
