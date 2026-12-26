/*
 * src/hub/sideRules.ts - the side view of the trail being drawn: from C#'s heights and ratings (ToolFacts) to polygons.
 * Pure: test-hub-rules T-side. Values only from ./trailMapRules (the rating's color key, one rule for the map and this picture).
 */
import { mapColorKey } from "./trailMapRules";
import type { MapColorKey } from "./trailMapRules";

/** The picture in viewBox units. It is drawn as wide as the card and SIDE_H rem high. */
export const SIDE_W = 400;
export const SIDE_H = 76;
/** Free space over the top and under the lowest point, so the line is never cut. */
const PAD = 5;
/** The height is stretched at most this much against the length: a flat trail stays flat in the picture. */
export const STRETCH = 3;

/** The colors on the card's dark ground: the line is the sign's color, and a black trail has the light edge of its sign. Each is the
 *  value of a hub.module.scss token (SIDE_TOKEN), because an SVG attribute takes no CSS variable. */
export const SIDE_LINE: Readonly<Partial<Record<MapColorKey, string>>> = {
  flat: "rgba(170, 180, 190, 1)", green: "rgba(76, 175, 80, 1)", blue: "rgba(70, 140, 240, 1)", red: "rgba(235, 70, 60, 1)", route: "rgba(240, 130, 20, 1)", black: "rgba(240, 251, 255, 1)",
};
/** The ground under a black part (--hubDiffBlack): dark with a light line, as its sign, so it is never taken for a flat part. */
export const SIDE_BLACK = "rgba(14, 14, 18, 1)";
export const SIDE_TOKEN: Readonly<Partial<Record<MapColorKey, string>>> = {
  flat: "--hubDiffFlat", green: "--hubOnDarkGreen", blue: "--hubOnDarkBlue", red: "--hubOnDarkRed", route: "--hubOnDarkOrange", black: "--hubOnDarkEdge",
};

export interface SidePart {
  color: MapColorKey;
  /** "x,y x,y ..." of the surface line, and of the ground under it. */
  line: string;
  fill: string;
}

/** Neighboring parts of one color are one part. [] without a trail. */
export function sideParts(ground: readonly number[], grades: readonly number[], bands: readonly number[], lengthM: number, scheme: number): SidePart[] {
  const n = bands.length;
  if (n < 1 || ground.length !== n + 1 || grades.length !== n || !(lengthM > 0)) return [];
  const top = Math.max(...ground) / 10;
  const unit = top > 0 ? Math.min((SIDE_H - 2 * PAD) / top, STRETCH * SIDE_W / lengthM) : 0;
  const r = (v: number): number => Math.round(v * 10) / 10;
  const x = (i: number): number => r(i * SIDE_W / n), y = (i: number): number => r(SIDE_H - PAD - ground[i] / 10 * unit);
  const parts: SidePart[] = [];
  let from = 0;
  for (let i = 1; i <= n; i++) {
    const key = mapColorKey(bands[from], scheme, grades[from]);
    if (i < n && mapColorKey(bands[i], scheme, grades[i]) === key) continue;
    const pts: string[] = [];
    for (let k = from; k <= i; k++) pts.push(`${x(k)},${y(k)}`);
    const line = pts.join(" ");
    parts.push({ color: key, line, fill: `${line} ${x(i)},${SIDE_H} ${x(from)},${SIDE_H}` });
    from = i;
  }
  return parts;
}
