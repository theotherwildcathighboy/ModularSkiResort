/*
 * src/hub/TrailMap.tsx - the trail map (1.1 T6, contract 70, DECISIONS 691): a second draggable panel beside the hub, the shown area's
 * trails and lifts from above, north up. HubPanel's OkPanel renders it, so it exists only while the hub is open. C# owns `open`
 * (trailMap$, trailMapOpen) and builds the map only while it is open (SkiResortHubUISystem.TrailMap.cs).
 * Drawing (SVG, map units 0..TRAIL_MAP_UNITS): the terrain (contract 73, wave 4 R1: its most common code painted once as the background,
 * then runs of equal codes, each the shadow hue toward its elevation band's snow tint; paper while nothing is built; since contract 74 (T328)
 * the smooth relief image C# makes of the same box replaces the cells when it is there: one <img> under the SVG, the cells again on its
 * error or when it does not load in RELIEF_LOAD_MS, and C# hears it through trailMapReliefFailed), bowls and old run areas
 * as tinted outlines, trails as their spines in the rating colors of the grading in use (North American or European, A13) at their
 * width (at most STROKE_MAX_U), natural trails dashed (separate polylines with butt caps, the pattern scaled to the stroke: dash arrays are
 * not proven in Gameface), a closed trail hollow in its rating color (paper core), thin and icy stretches over the spine, lifts as thin
 * dark lines with a square base station and a round top station. Names are HTML buttons over the SVG (greedy placement with up to six
 * spots each, trailMapRules.placeLabels): a trail chip carries its rating mark and a rating-colored border, a lift chip is the lift
 * line's color; a click flies the camera there (focusRun / focusLift). Spot heights (contract 73, R2: the summit with a triangle, the
 * lowest lift base, the lift tops; at most 3 from C#) are small HTML text placed last, after every name (lowest priority), in the game's
 * height unit (Unit.Height follows its unit setting, as the scale bar's Unit.Length does). The scale bar and the north mark are HTML corners. The legend is
 * a paper strip of fixed rows (T6b, critique T6-LOOK-CRITIQUE; T337: a third for forest and water).
 * T337 (contract 75): the image sits at the box the texture holds (plain paper before the first build, never the cells of a box being
 * built: the old-cells flash), names rank lifts first then trails by map length, keep off station and summit marks, and take a leader
 * line to a spot farther out when every near spot is taken (a crowded summit); the scale bar sits on a label plate.
 * 1.1 panorama P1 (contract 78): a Plan / Panorama toggle top left in the map box (Plan the default each load; trigger trailMapView). The
 * panorama is a painted view of the same area from the valley, looking uphill: one image C# paints off the main thread (PanoramaSystem, a
 * second live:// texture) with the trail and lift lines baked in; the UI places only text over it (trailMapRules panoLabels: names along a
 * visible open stretch, rotated straight text, never steeper than 40 degrees, flat beside the trail otherwise; lift names flat beside the
 * line; the summit and base elevations), at the fixed size of the P0 lettering. A name flies the camera there, as in Plan. No scale bar
 * and no north mark there (a perspective view has neither). An image that errors or does not load in RELIEF_LOAD_MS tells C#
 * (trailMapPanoFailed), which turns the panorama off for the load and shows Plan; the Panorama button is then disabled with its reason.
 * 1.1 panorama P3a (T347 / T348, contract 79): the panel reads like a paper trail map. Under the picture: a share bar of the trails by
 * rating, a stats block (summit, base, vertical, longest trail; trails, lifts, uphill capacity, snowmaking: trailMapRules mapFrame, the
 * layout as data for the T346 poster), the legend in map words (Easy, More difficult, Most difficult, Experts only), a services row
 * (lodges, lit trails, only when there are any). The Plan / Panorama choice is a row of the hub's flat chips above the picture (pickerChip,
 * the chosen one pickerChipOn: the hub's one chosen look), no longer a dark plate over it. The panorama has a small compass top right
 * (the view turns with the lifts, so north needs a mark; contract 79 panoAzDeg) and smaller lettering that keeps off the lift lines.
 * Esc (DECISIONS 483, 745): HubEscape closes the map first, then the hub, only in the plain game view: no tool active, nothing selected
 * in the world, no pause menu or other game screen, no vanilla game panel (those keep the game's own Esc). Panel file (R11): trailMap$,
 * resorts$, selectedResort$, runs$ and lifts$ (the stats line).
 */
import { useEffect, useMemo, useRef, useState } from "react";
import { useValue } from "cs2/api";
import { game, selectedInfo, tool } from "cs2/bindings";
import { Button, Panel } from "cs2/ui";
import { FOCUS_DISABLED, InputActionConsumer } from "cs2/input";
import { Unit } from "cs2/l10n";
import {
  BAND, GRADE_SCHEME, LIFT_STATUS, TRAIL_KIND, LIFT_TYPE_IDS, OPEN_STATE, TRAIL_MAP_LAYER, TRAIL_MAP_PANO_LINE, TRAIL_MAP_PANO_SPOT, TRAIL_MAP_PANO_STATE,
  TRAIL_MAP_EXPORT, TRAIL_MAP_EXPORT_SIZE, TRAIL_MAP_SPOT, TRAIL_MAP_UNITS, TRAIL_MAP_VIEW, displayUnits$, gradeScheme$, hubTriggers, isNullEntity, lifts$, resortLive$, resorts$, runs$, sameEntity,
  selectedResort$, trailMap$,
} from "../bindings";
import type { TrailMapLift, TrailMapTrail } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry, Translate } from "../l10n";
import { BAND_NAME, HUB_FMT, HUB_LOC, LIFT_TYPE, euClassEntry } from "./hubText";
import { liveOf, mountainFacts, rootFontPx } from "./hubRules";
import { BandMarker, LocText, Num, Tip, TipLines, cx, numArg } from "./parts";
import { ToggleAct } from "./QuickRunsControls";
import { currentResort, liftsOf, resortEntries, runsOf } from "./resortData";
import {
  MAP_COLOR, MARK_KEEP_U, PANO_BASE_CHARS, PANO_PEAK_CHARS, PANO_REM_PER_U, PANO_ROAD_LARGE_PX, PANO_ROAD_NAMES, PANO_ROAD_NAMES_LARGE, PANO_SUMMIT_CHARS, SPOT_FIRST_PRIO, SPOT_FAN_SPOTS, RELIEF_LOAD_MS, compassTurn, exportNote, MAP_SIDE_REM, frameFacts, LEGEND_EU_MARK_EXTRA_REM, legendRows, mapFrame, mapSideRem, mapStackParts, mapStatCols, mapSideBySide, mapSbsParts, mapSbsPlace, mapStackHeightCss, mapInitialX, mapInitialY, mapPanelHeightRem, MAP_PANEL_REM, MAP_PANEL_SBS_REM, xsFontRem, MAP_COL_INNER_REM, MAP_COL_STAT_COLS, panoCompassZone, panoLabels, dashPattern,
  dashes, hollowWidths, discSpots,
  PARK_GLYPH, PARK_ORANGE, parkBadgeAt, parkBadgeRect, parkGlyphPoints, parkOvalPoints,
  isSpine, labelAnchor, labelLeadSpots, labelPriority, labelSpots, labelWidthU,
  loopLabelSpots, mapColorKey, placeLabels, pointsAttr, polyLength, reliefHas, reliefRect, reliefShown, SPOT_CHARS, labelLineU, scaleBar, shadeBase, shadeFill,
  shadeRuns, smoothLine, spotSpots, strokeWidthU, subPolyline, numberedMap,
  EXPORT_NOTE_MS, panoOverlaySig, PICTO_PANEL_U, PICTO_PLAN_U, exportNoteVisible, pictoBadge, pictoRow, pictoShown, placeRowsOf, planBadges,
} from "./trailMapRules";
import { textScale } from "./iconKey";
import type { BadgePlaced, FrameCell, MapColorKey, MapFrame, MapRect, PanoGlyph, PictoEl } from "./trailMapRules";
import { EU_CLASS, euClassesShown, euCounts, naBandsShown, unpackUnits } from "./units";
import styles from "./hub.module.scss";

/** At the left screen edge, near the top: the hub takes the right edge (x 0.98) and a click on a name moves the camera pivot to the screen
 *  center, so the middle stays free (T6b, 2026-12-04: a map that touched the hub covered 47 % to 75 % of the width). r11 map-fit (test slot 5):
 *  the left edge starts right of the game's top-left button row (the (i) button and two mod buttons), trailMapRules MAP_PANEL_LEFT_REM, so it
 *  never covers our hub button or another mod's. x is that offset over the free width (screen width less the panel's), see mapInitialX. */
export function trailMapInitialPosition(screenWidthRem: number, panelRem: number, viewRem: number, panelHeightRem: number): { x: number; y: number } {
  return { x: mapInitialX(screenWidthRem, panelRem), y: mapInitialY(viewRem, panelHeightRem) };
}

/** r12: the value of the first render with this signature, as long as the signature stays the same (a push with equal content keeps the old
 *  arrays, so the memos keyed on them do not run again). */
function useStableBy<T>(sig: number, value: T): T {
  const ref = useRef<{ sig: number; value: T } | null>(null);
  if (ref.current === null || ref.current.sig !== sig) ref.current = { sig, value };
  return ref.current.value;
}

/** The chip border class of a rating color (hub.module.scss: the color is the rating token). */
const CHIP_CLASS: Readonly<Record<MapColorKey, string>> = {
  flat: styles.mapChipFlat, green: styles.mapChipGreen, blue: styles.mapChipBlue, red: styles.mapChipRed, route: styles.mapChipRoute,
  black: styles.mapChipBlack, paper: styles.mapChipFlat, lift: styles.mapLabelLift, thin: styles.mapChipFlat, icy: styles.mapChipFlat, edge: styles.mapChipFlat,
};

/** The scale bar may take at most this many map units of width. */
const SCALE_MAX_U = 280;
/** The painted-panorama lettering ink (hub.module.scss --hubPanoInk), for a callout leader. */
const PANO_INK = "rgba(27, 30, 38, 1)";
/** Rem per map unit (the map box is 520 rem for TRAIL_MAP_UNITS). */
const REM_PER_U = 520 / TRAIL_MAP_UNITS;
/** The corner zones no name may cover: the scale bar (bottom left) and the north mark (top right), map units. */
const NORTH_ZONE: MapRect = { x: 925, y: 0, w: 75, h: 75 };

/** T353c: a badge's SVG primitives (trailMapRules pictoBadge / pictoRow), in the enclosing SVG's units. */
function PictoEls({ els, k }: { els: readonly PictoEl[]; k: string }): JSX.Element {
  return (
    <>
      {els.map((e, j) => (e.t === "poly"
        ? <polygon key={`${k}${j}`} points={e.pts} fill={e.fill} />
        : e.t === "circle"
          ? <circle key={`${k}${j}`} cx={e.cx} cy={e.cy} r={e.r} fill={e.fill} />
          : <polyline key={`${k}${j}`} points={e.pts} fill="none" stroke={e.stroke} strokeWidth={e.w} strokeLinecap={e.round ? "round" : "butt"} strokeLinejoin={e.round ? "round" : "miter"} />))}
    </>
  );
}

/** T353c: placed badge rows with their leaders (from the place to the row's box), in map units. */
function BadgeRows({ rows, s, ink }: { rows: readonly BadgePlaced[]; s: number; ink: string }): JSX.Element {
  return (
    <>
      {rows.map((b) => (
        <g key={`b${b.i}`} className={styles.mapBadges}>
          {b.lead && <line x1={b.ax} y1={b.ay} x2={b.lead[0]} y2={b.lead[1]} stroke={MAP_COLOR.edge} strokeWidth={4.5} strokeLinecap="round" />}
          {b.lead && <line x1={b.ax} y1={b.ay} x2={b.lead[0]} y2={b.lead[1]} stroke={ink} strokeWidth={1.8} strokeLinecap="round" />}
          {b.lead && <circle cx={b.ax} cy={b.ay} r={3.4} fill={ink} stroke={MAP_COLOR.edge} strokeWidth={1.5} />}
          <PictoEls k={`b${b.i}_`} els={pictoRow(b.ids, b.x, b.y, s)} />
        </g>
      ))}
    </>
  );
}

/** The legend and the key name each glyph with its place word (LocaleEN TRAIL_MAP_PLACE[...]). */
const PLACE_WORD: readonly LocEntry[] = [HUB_LOC.mapPlaceTickets, HUB_LOC.mapPlaceFood, HUB_LOC.mapPlaceSchool, HUB_LOC.mapPlaceFirstAid,
  HUB_LOC.mapPlaceRestroom, HUB_LOC.mapPlaceLodging, HUB_LOC.mapPlaceMedical, HUB_LOC.mapPlaceBus, HUB_LOC.mapPlaceTrain, HUB_LOC.mapPlaceParking,
  HUB_LOC.mapPlacePaidParking];
/** A legend swatch's badge: 16 rem square in a viewBox of the badge with its keyline. */
function PictoSwatch({ id }: { id: number }): JSX.Element {
  return (
    <svg viewBox="-2 -2 28 28" className={styles.mapSwatchPicto}>
      <PictoEls k="w" els={pictoBadge(id, 0, 0, 24)} />
    </svg>
  );
}

function Spine({ r, color, sizeM }: { r: TrailMapTrail; color: string; sizeM: number }): JSX.Element {
  const w = strokeWidthU(r.widthM, sizeM, 5);
  const natural = r.trailKind === 2;
  const closed = r.openState === OPEN_STATE.Closed;
  const { dash, gap } = dashPattern(w);
  const pieces = natural ? dashes(r.pts, dash, gap) : [r.pts];
  // dash pieces end square (a round cap would add half the stroke to each end and close every gap); a solid trail keeps round ends
  const cap = natural ? "butt" : "round";
  const hollow = hollowWidths(w);
  return (
    <g>
      {closed ? (
        <>
          {pieces.map((p, i) => (
            <polyline key={`h${i}`} points={pointsAttr(p)} fill="none" stroke={color} strokeWidth={hollow.outer} strokeLinecap={cap} strokeLinejoin="round" />
          ))}
          {pieces.map((p, i) => (
            <polyline key={`k${i}`} points={pointsAttr(p)} fill="none" stroke={MAP_COLOR.paper} strokeWidth={hollow.inner} strokeLinecap={cap} strokeLinejoin="round" />
          ))}
        </>
      ) : (
        <>
          {pieces.map((p, i) => (
            <polyline key={`e${i}`} points={pointsAttr(p)} fill="none" stroke={MAP_COLOR.edge} strokeWidth={w + 4} strokeLinecap={cap} strokeLinejoin="round" />
          ))}
          {pieces.map((p, i) => (
            <polyline key={`c${i}`} points={pointsAttr(p)} fill="none" stroke={color} strokeWidth={w} strokeLinecap={cap} strokeLinejoin="round" />
          ))}
        </>
      )}
      {marks(r.thin, r.pts).map((p, i) => (
        <polyline key={`t${i}`} points={pointsAttr(p)} fill="none" stroke={MAP_COLOR.thin} strokeWidth={Math.max(3, w * 0.45)} strokeLinecap="butt" />
      ))}
      {marks(r.icy, r.pts).map((p, i) => (
        <polyline key={`i${i}`} points={pointsAttr(p)} fill="none" stroke={MAP_COLOR.icy} strokeWidth={Math.max(3, w * 0.45)} strokeLinecap="butt" />
      ))}
    </g>
  );
}

/** The (from, to) permille pairs of a mark as spine pieces. */
function marks(pairs: readonly number[], pts: readonly number[]): number[][] {
  const out: number[][] = [];
  for (let i = 0; i + 1 < pairs.length; i += 2) {
    const p = subPolyline(pts, pairs[i], pairs[i + 1]);
    if (p.length >= 4) out.push(p);
  }
  return out;
}

/** A bowl or an old run area: a tinted outline; a closed one is the outline alone, no tint (hollow, like a closed spine). */
function Outline({ r, color }: { r: TrailMapTrail; color: string }): JSX.Element {
  const closed = r.openState === OPEN_STATE.Closed;
  return (
    <polygon points={pointsAttr(r.pts)} fill={closed ? "none" : color} fillOpacity={0.28} stroke={color} strokeWidth={3} strokeLinejoin="round" />
  );
}

/** A lift: a thin dark line in a white casing, a square at the base station and a dot at the top, so the line has a direction. */
function Lift({ l }: { l: TrailMapLift }): JSX.Element {
  const dim = l.status === LIFT_STATUS.Closed || l.status === LIFT_STATUS.Unfinished;
  return (
    <g opacity={dim ? 0.5 : 1}>
      <line x1={l.x0} y1={l.y0} x2={l.x1} y2={l.y1} stroke={MAP_COLOR.edge} strokeWidth={7} strokeLinecap="round" />
      <line x1={l.x0} y1={l.y0} x2={l.x1} y2={l.y1} stroke={MAP_COLOR.lift} strokeWidth={3} strokeLinecap="round" />
      <rect x={l.x0 - 7} y={l.y0 - 7} width={14} height={14} fill={MAP_COLOR.lift} stroke={MAP_COLOR.edge} strokeWidth={2} />
      <circle cx={l.x1} cy={l.y1} r={7} fill={MAP_COLOR.lift} stroke={MAP_COLOR.edge} strokeWidth={2} />
    </g>
  );
}

/** 1.1 T355c: a terrain park's orange oval with its size letter half way along the trail (trailMapRules parkBadgeAt); the names keep off
 *  it (parkBadgeRect in placeLabels' reserved rectangles). */
function ParkBadge({ r }: { r: TrailMapTrail }): JSX.Element | null {
  const at = isSpine(r.trailKind, r.loop) ? parkBadgeAt(r.park ?? 0, r.pts) : null;
  if (!at) return null;
  return (
    <g className={styles.mapParkBadge}>
      <polygon points={parkOvalPoints(at[0], at[1])} fill={PARK_ORANGE} stroke={MAP_COLOR.edge} strokeWidth={2} />
      {PARK_GLYPH[r.park].map((s, k) => (
        <polyline key={k} points={parkGlyphPoints(s, at[0], at[1])} fill="none" stroke={MAP_COLOR.paper} strokeWidth={2.5} strokeLinecap="round" strokeLinejoin="round" />
      ))}
    </g>
  );
}

/** The legend's terrain park swatch: the badge's oval without a letter (the word says what it is). */
function ParkSwatch(): JSX.Element {
  return (
    <svg viewBox="0 0 34 24" className={styles.mapSwatchPark}>
      <polygon points={parkOvalPoints(17, 12)} fill={PARK_ORANGE} stroke={MAP_COLOR.edge} strokeWidth={2} />
    </svg>
  );
}

/** What the map shows that the legend's second and third rows name: only the marks this map draws. */
interface LegendHas { natural: boolean; closed: boolean; bowl: boolean; thin: boolean; icy: boolean; forest: boolean; water: boolean; park: boolean }

/** The panorama's legend: the ratings and the lift only (its other marks are painted, not drawn as the plan draws them). */
const NO_MARKS: LegendHas = { natural: false, closed: false, bowl: false, thin: false, icy: false, forest: false, water: false, park: false };

/** The legend, a paper strip joined to the map (so each swatch looks like its mark). The items, in this order: the rating marks of the
 *  grading in use with their map words, then natural, closed, bowl, too thin, icy (the ones this map has), forest and water (when the relief
 *  image shows and draws them: reliefLayers), the lift, then the services (mapFrame services). They flow into rows by their estimated widths
 *  (trailMapRules legendRows): no word is cut at a large text scale, and no row is left empty (r9 slot3-map). `chars` is the estimate's input. */
interface LegendItem { key: string; el: JSX.Element; chars: number; extra?: number; br?: boolean }
function legendItems({ t, scheme, has, services, picto = [], lotSpaces = 0, streetSpaces = 0, euShown, naShown, discs = [] }: { t: Translate; scheme: number; has: LegendHas;
  services: readonly FrameCell[]; picto?: readonly number[]; lotSpaces?: number; streetSpaces?: number; euShown?: readonly boolean[]; naShown?: readonly boolean[];
  discs?: readonly DiscRow[] }): LegendItem[] {
  const eu = scheme === GRADE_SCHEME.European;
  const out: LegendItem[] = [];
  const add = (key: string, swatch: JSX.Element, word: string, extra?: number, br?: boolean): void => {
    out.push({ key, chars: word.length, extra, br, el: (
      <div key={key} className={styles.mapLegendItem}>
        <div className={styles.mapLegendSwatch}>{swatch}</div>
        <div className={cx(styles.mapLegendText, styles.fitText)}>{word}</div>
      </div>) });
  };
  if (eu) {
    // r12 (test slot 7 idea): only the classes the area's trails have, as the pictogram key (euClassesShown; the poster's PosterRules.EuClassesShown)
    const on = (c: number): boolean => !euShown || euShown[c] !== false;
    if (on(EU_CLASS.Green)) add("g", <BandMarker band={BAND.Green} euClass={EU_CLASS.Green} />, t(HUB_LOC.mapLegendGreen), LEGEND_EU_MARK_EXTRA_REM);
    if (on(EU_CLASS.Blue)) add("b", <BandMarker band={BAND.Green} euClass={EU_CLASS.Blue} />, t(HUB_LOC.mapLegendBlue), LEGEND_EU_MARK_EXTRA_REM);
    if (on(EU_CLASS.Red)) add("r", <BandMarker band={BAND.Green} euClass={EU_CLASS.Red} />, t(HUB_LOC.mapLegendRed), LEGEND_EU_MARK_EXTRA_REM);
    if (on(EU_CLASS.Black)) add("k", <BandMarker band={BAND.Green} euClass={EU_CLASS.Black} />, t(HUB_LOC.mapLegendBlack), LEGEND_EU_MARK_EXTRA_REM);
    if (on(EU_CLASS.Route)) add("o", <BandMarker band={BAND.Green} euClass={EU_CLASS.Route} />, t(HUB_LOC.mapLegendRoute), LEGEND_EU_MARK_EXTRA_REM);
  } else {
    // P3a (T347): the map words of the ratings (DECISIONS 784). r13 batch 4: only the bands the area's trails have (naBandsShown; the
    // poster's PosterRules.NaBandsShown)
    const on = (b: number): boolean => !naShown || naShown[b] !== false;
    if (on(BAND.Green)) add("g", <BandMarker band={BAND.Green} gradePct={0} />, t(HUB_LOC.mapLegendEasy));
    if (on(BAND.Blue)) add("b", <BandMarker band={BAND.Blue} gradePct={0} />, t(HUB_LOC.mapLegendMoreDifficult));
    if (on(BAND.Black)) add("k", <BandMarker band={BAND.Black} gradePct={0} />, t(HUB_LOC.mapLegendMostDifficult));
    if (on(BAND.DoubleBlack)) add("d", <BandMarker band={BAND.DoubleBlack} gradePct={0} />, t(HUB_LOC.mapLegendExperts));
  }
  if (has.natural) add("nat", <div className={styles.mapSwatchDashes}><div className={styles.mapDash} /><div className={styles.mapDash} /><div className={styles.mapDash} /></div>, t(HUB_LOC.mapLegendNatural));
  if (has.closed) add("cl", <div className={styles.mapSwatchClosed} />, t(HUB_LOC.mapLegendClosed));
  if (has.bowl) add("bw", <div className={styles.mapSwatchBowl} />, t(HUB_LOC.mapLegendBowl));
  if (has.thin) add("th", <div className={styles.mapSwatchThin} />, t(HUB_LOC.mapLegendThin));
  if (has.icy) add("ic", <div className={styles.mapSwatchIcy} />, t(HUB_LOC.mapLegendIcy));
  // 1.1 T355c: the terrain park oval, only when a park is on the map (the present-only rule)
  if (has.park) add("pk", <ParkSwatch />, t(HUB_LOC.mapLegendPark));
  if (has.forest) add("fo", <div className={styles.mapSwatchForest} />, t(HUB_LOC.mapLegendForest));
  if (has.water) add("wa", <div className={styles.mapSwatchWater} />, t(HUB_LOC.mapLegendWater));
  add("lift", <div className={styles.mapSwatchLift} />, t(HUB_LOC.mapLegendLift));
  // T353c: the place glyphs the picture shows (pictoShown), each with its word
  for (const id of picto) if (PLACE_WORD[id]) add(`pi${id}`, <PictoSwatch id={id} />, t(PLACE_WORD[id]));
  // T355c critique fix (the park legend item cost a row: an empty band under the picture at text scale 1.5): the text-only items come in two
  // groups, the services (Lodges, Lit trails) and the car spaces. The first item of a group starts its own row (r14: never read as part of the
  // swatch item before it); the second shares that row when both fit. `chars`: the English words ("Lodges: ", "Lit trails: "; a placeholder
  // entry is read only through LocText, rule R13) plus the number's digits.
  const textChars = (words: number, n: number): number => words + String(Math.round(n)).length + (n >= 1000 ? 1 : 0);
  services.forEach((c, si) => {
    out.push({ key: c.id, chars: textChars(c.id === "lodges" ? 8 : 12, c.value), br: si === 0, el: (
      <div key={c.id} className={styles.mapLegendItem}>
        <div className={cx(styles.mapLegendText, styles.fitText)}>
          {c.id === "lodges"
            ? <LocText entry={HUB_FMT.mapServiceLodges} args={{ N: numArg(c.value, Unit.Integer) }} />
            : <LocText entry={HUB_FMT.mapServiceLit} args={{ N: numArg(c.value, Unit.Integer) }} />}
        </div>
      </div>) });
  });
  // T353c (DECISIONS 803): the car spaces as counts, in lots and on the street (contract 85 lotSpaces / streetSpaces)
  const park = (key: string, text: JSX.Element, br: boolean): void => {
    out.push({ key, chars: 24, br, el: (
      <div key={key} className={styles.mapLegendItem}>
        <div className={cx(styles.mapLegendText, styles.fitText)}>{text}</div>
      </div>) });
  };
  if (lotSpaces > 0) park("pkl", <LocText entry={HUB_FMT.mapServiceParkingLots} args={{ N: numArg(lotSpaces, Unit.Integer) }} />, true);
  if (streetSpaces > 0) park("pks", <LocText entry={HUB_FMT.mapServiceParkingStreet} args={{ N: numArg(streetSpaces, Unit.Integer) }} />, lotSpaces <= 0);
  // r14 (test slot 8): the number discs the map shows in place of a name that did not fit: the disc as a swatch, the trail's name beside it
  // T355c fix check: the first disc starts its own row, so it never joins the last text row ("35 on the street  (4) Steep Gullies")
  discs.forEach((d, di) => add(`dn${d.number}`, <div className={styles.mapDiscHold}><div className={cx(styles.mapDiscSwatch, CHIP_CLASS[d.color])}>{d.number}</div></div>, d.name, 40, di === 0));
  return out;
}

/** r14: a trail whose number shows in a disc (its name did not fit): the saved number, its name without the number, its chip color. */
interface DiscRow { number: number; name: string; color: MapColorKey }

function Legend({ items, rows }: { items: readonly LegendItem[]; rows: readonly number[] }): JSX.Element {
  let at = 0;
  return (
    <div className={styles.mapLegend}>
      {rows.map((n, r) => {
        const row = items.slice(at, at + n);
        at += n;
        return <div key={r} className={styles.mapLegendRow}>{row.map((i) => i.el)}</div>;
      })}
    </div>
  );
}

const DASH = "–";

/** The stats cells' labels (trailMapRules FRAME_ROWS ids). */
const FRAME_LABEL: Readonly<Record<string, LocEntry>> = {
  summit: HUB_LOC.mapStatSummit, base: HUB_LOC.mapStatBase, vertical: HUB_LOC.mapStatVertical, longest: HUB_LOC.mountainLongest,
  trails: HUB_LOC.mountainRuns, lifts: HUB_LOC.mountainLifts, capacity: HUB_LOC.mountainCapacity, snowmaking: HUB_LOC.mountainSnowmaking,
};

/** A stats cell's value in its unit (the game's units: Unit.Height and Unit.Length follow the unit settings), a dash without one. */
function frameValue(c: FrameCell): JSX.Element | string {
  if (c.value < 0) return DASH;
  switch (c.unit) {
    case "height": return <Num value={c.value} unit={Unit.Height} />;
    case "length": return <Num value={c.value} unit={Unit.Length} />;
    case "pct": return <Num value={c.value} unit={Unit.Percentage} />;
    case "perHour": return <LocText entry={HUB_FMT.mapStatCapacity} args={{ CAP: numArg(c.value, Unit.Integer) }} />;
    default: return <Num value={c.value} unit={Unit.Integer} />;
  }
}

/** 1.1 T346 (contract 81): Save as picture, under the count line. The size chips (Screen: the game window's size; Poster: 4096 x 2560 with
 *  the printed band), the names check box ("No labels" = the painting only), the button (busy while C# saves one: one at a time), and a
 *  two-line note (exportNote: where the last one went, or why it failed). The choices are this panel's own state for the session, never
 *  saved. Drawn in both views: the picture is always the painted panorama. Not drawn without trails or lifts (nothing to act on). */
function ExportRow({ t, state, file, fail, can }: { t: Translate; state: number; file: string; fail: number; can: boolean }): JSX.Element {
  const [size, setSize] = useState<number>(TRAIL_MAP_EXPORT_SIZE.Poster);
  const [noLabels, setNoLabels] = useState(false);
  const busy = state === TRAIL_MAP_EXPORT.Saving;
  const chip = (s: number, entry: LocEntry, tip: LocEntry, next: boolean): JSX.Element => (
    <Tip tip={t(tip)}>
      <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.pickerChip, styles.mapExportChip, next && styles.mapViewChipNext, size === s && styles.pickerChipOn) }}
        onSelect={() => setSize(s)}>
        <div className={styles.pickerLabel}>{t(entry)}</div>
      </Button>
    </Tip>
  );
  // nothing to act on (no map yet, an empty area): the rows keep their height, nothing is drawn
  if (!can) return <><div className={styles.mapExportRow} /><div className={styles.mapExportRow} /></>;
  return (
    <>
      <div className={styles.mapExportRow}>
        {chip(TRAIL_MAP_EXPORT_SIZE.Screen, HUB_LOC.mapExportScreen, HUB_LOC.mapExportScreenTip, false)}
        {chip(TRAIL_MAP_EXPORT_SIZE.Poster, HUB_LOC.mapExportPoster, HUB_LOC.mapExportPosterTip, true)}
        <div className={styles.mapExportGap} />
        <ToggleAct label={t(HUB_LOC.mapExportNoLabels)} tip={t(HUB_LOC.mapExportNoLabelsTip)} on={noLabels} onSelect={() => setNoLabels(!noLabels)} />
      </div>
      {/* r9 slot3-map: the button has a row of its own, so at text scale 1.5 it keeps its whole label ("Save as pictu" before) */}
      <div className={styles.mapExportRow}>
        <div className={styles.mapExportSpacer} />
        <Tip tip={t(HUB_LOC.mapExportTip)}>
          <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.actionButton, styles.mapExportButton) }} disabled={busy}
            onSelect={() => hubTriggers.trailMapExport(size, !noLabels)}>
            <div className={cx(styles.mapExportLabel, styles.fitText)}>{t(HUB_LOC.mapExport)}</div>
          </Button>
        </Tip>
      </div>
    </>
  );
}

/** Slot 6 (4K, Plan, text scale 1.5: the note pushed the panel's top over the game's third top-left button): the note is a plate over the
 *  picture's bottom edge, out of the stack's flow, so it never changes the panel's height. A saved or failed note goes away after
 *  EXPORT_NOTE_MS (exportNoteVisible); "Saving" stays while it saves. */
function ExportNote({ t, state, file, fail, can }: { t: Translate; state: number; file: string; fail: number; can: boolean }): JSX.Element | null {
  const note = exportNote(state, fail, file);
  const key = `${state}|${fail}|${file}`;
  const [oldKey, setOldKey] = useState("");
  useEffect(() => {
    if (note === "" || note === "saving") return undefined;
    const timer = setTimeout(() => setOldKey(key), EXPORT_NOTE_MS);
    return () => clearTimeout(timer);
  }, [key, note]);
  if (!can || !exportNoteVisible(note, oldKey === key ? EXPORT_NOTE_MS : 0)) return null;
  return (
    <div className={styles.mapExportNote}>
      {note === "saving" && t(HUB_LOC.mapExportSaving)}
      {note === "saved" && <LocText entry={HUB_FMT.mapExportSaved} args={{ FILE: file }} />}
      {note === "failFolder" && t(HUB_LOC.mapExportFailFolder)}
      {note === "fail" && t(HUB_LOC.mapExportFail)}
    </div>
  );
}

/** P3a (T347): the paper frame under the picture: the share bar of the trails by rating (its tooltip counts them) and the stats block,
 *  two lines of four fixed cells (value over a small caps label). `tips` holds a cell's tooltip by id (the longest trail's name, the lifts
 *  by type). */
function Frame({ t, frame, eu, tips, cols }: { t: Translate; frame: MapFrame; eu: boolean; tips: Readonly<Record<string, JSX.Element | null>>; cols: number }): JSX.Element {
  // r9 slot3-map: four cells in a row at text scale 1.05 and below, two in a row above it (the same cells, in the same order)
  const flat = frame.cells.flat();
  const narrow = cols < 4;
  const cellRows = narrow ? Array.from({ length: Math.ceil(flat.length / cols) }, (_, r) => flat.slice(r * cols, r * cols + cols)) : frame.cells;
  const ratingWord = (k: number): string => (eu ? t(euClassEntry(k)) : t([BAND_NAME[0], HUB_LOC.mapLegendEasy, HUB_LOC.mapLegendMoreDifficult,
    HUB_LOC.mapLegendMostDifficult, HUB_LOC.mapLegendExperts][k] ?? HUB_LOC.mapLegendEasy));
  const shareTip = <TipLines lines={[t(HUB_LOC.mapShareTip), ...frame.shares.map((x) => ({ label: ratingWord(x.rating), value: <Num value={x.n} unit={Unit.Integer} /> }))]} />;
  return (
    <div className={styles.mapFrame}>
      <Tip tip={shareTip}>
        <div className={styles.mapShare}>
          {frame.shares.map((x) => <div key={x.seg} className={cx(styles.mapShareSeg, styles[x.seg])} style={{ flexGrow: x.n }} />)}
        </div>
      </Tip>
      {cellRows.map((row, r) => (
        <div key={r} className={cx(styles.mapStatRow, narrow && styles.mapStatRowNarrow)}>
          {row.map((c) => (
            <Tip key={c.id} tip={tips[c.id] ?? undefined}>
              <div className={cx(styles.mapStat, narrow && styles.mapStatNarrow)} style={narrow ? { flexBasis: `${Math.round(100000 / cols) / 1000}%`, maxWidth: `${Math.round(100000 / cols) / 1000}%` } : undefined}>
                <div className={cx(styles.mapStatValue, narrow && styles.mapStatValueNarrow, styles.fitText)}>{frameValue(c)}</div>
                <div className={cx(styles.mapStatLabel, narrow && styles.mapStatLabelNarrow, styles.fitText)}>{t(FRAME_LABEL[c.id])}</div>
              </div>
            </Tip>
          ))}
        </div>
      ))}
    </div>
  );
}

/** The screen height in rem (innerHeight over the root font size; the game's rem follows the screen width). A style read and a window read,
 *  not an element size, so it does not lag a drawn frame. 0 when unknown. */
function screenWidthRem(): number {
  try {
    const w = window.innerWidth, h = window.innerHeight;
    const rem = rootFontPx(getComputedStyle(document.documentElement).fontSize, w, h);
    return w > 0 && rem > 0 ? w / rem : 0;
  } catch { return 0; }
}

/** T356: how many road names the panel takes (PANO_ROAD_NAMES, PANO_ROAD_NAMES_LARGE from PANO_ROAD_LARGE_PX tall up). */
function panoRoadCap(): number {
  try { return window.innerHeight >= PANO_ROAD_LARGE_PX ? PANO_ROAD_NAMES_LARGE : PANO_ROAD_NAMES; } catch { return PANO_ROAD_NAMES; }
}

function screenRem(): number {
  try {
    const w = window.innerWidth, h = window.innerHeight;
    const rem = rootFontPx(getComputedStyle(document.documentElement).fontSize, w, h);
    return h > 0 && rem > 0 ? h / rem : 0;
  } catch { return 0; }
}

export function TrailMapPanel(): JSX.Element | null {
  const t = useT();
  const [, setScreen] = useState(0);
  useEffect(() => {   // a new window size or text scale (the options write the root's style) draws the panel at its new layout
    const on = (): void => setScreen((n) => n + 1);
    window.addEventListener("resize", on);
    let ob: MutationObserver | null = null;
    try {
      ob = new MutationObserver(on);
      ob.observe(document.documentElement, { attributes: true, attributeFilter: ["style", "class"] });
    } catch { ob = null; }
    return () => {
      window.removeEventListener("resize", on);
      try { if (ob) ob.disconnect(); } catch { /* ignore */ }
    };
  }, []);
  const mapRaw = useValue(trailMap$);
  const map = useMemo(() => numberedMap(mapRaw), [mapRaw]);   // contract 87 (T355a): "12 Falcon Plunge" while Options "Trail numbers" is on
  const scheme = useValue(gradeScheme$);
  const units = unpackUnits(useValue(displayUnits$));
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);
  const runs = useValue(runs$);
  const liftRows = useValue(lifts$);
  const liveRows = useValue(resortLive$);

  // Contract 74 (T328): the relief image, or the cells. A URL that errored or did not load in RELIEF_LOAD_MS is not tried again here, and
  // C# hears it (it logs one line and sends "" for the rest of the load). The cells are built only while they draw.
  const relief = map.relief ?? "";
  const [failedUrl, setFailedUrl] = useState("");
  const [loadedUrl, setLoadedUrl] = useState("");
  const reliefImg = useRef<HTMLImageElement>(null);
  // contract 78: not in the Panorama view (no relief <img> there, so no load timer may report it failed)
  const planView = map.view !== TRAIL_MAP_VIEW.Panorama;
  const showRelief = map.open && map.ready && planView && reliefShown(relief, failedUrl);
  // T337: where the image sits (the box the texture holds); null = no texture yet: plain paper, no image, no load timer
  const place = showRelief ? reliefRect(map.minX, map.minZ, map.sizeM, map.reliefMinX ?? 0, map.reliefMinZ ?? 0, map.reliefSizeM ?? 0) : null;
  const imgOn = place !== null;
  const failRelief = (url: string): void => {
    setFailedUrl(url);
    hubTriggers.trailMapReliefFailed();
  };
  // a closed map forgets a failure, so the next open tries again (C# sends "" for the rest of the load when it turned the relief off)
  useEffect(() => {
    if (!map.open && failedUrl) setFailedUrl("");
  }, [map.open, failedUrl]);
  useEffect(() => {
    if (!imgOn || loadedUrl === relief) return undefined;
    const url = relief;
    const timer = setTimeout(() => {
      const img = reliefImg.current;
      if (img && img.complete && img.naturalWidth > 0) setLoadedUrl(url);   // shown without a load event: keep it
      else failRelief(url);
    }, RELIEF_LOAD_MS);
    return () => clearTimeout(timer);
  }, [imgOn, relief, loadedUrl]);
  // Contract 78: the panorama view. The image is C#'s while it shows a build (pano = the URL); a URL that errored or did not load in
  // RELIEF_LOAD_MS is reported once (C# turns the panorama off for the load and answers with Plan).
  const panoView = map.view === TRAIL_MAP_VIEW.Panorama;
  const panoOff = map.panoState === TRAIL_MAP_PANO_STATE.Failed;
  const pano = map.pano ?? "";
  const [panoFailedUrl, setPanoFailedUrl] = useState("");
  const [panoLoadedUrl, setPanoLoadedUrl] = useState("");
  const panoRef = useRef<HTMLImageElement>(null);
  const panoOn = map.open && map.ready && panoView && reliefShown(pano, panoFailedUrl);
  const failPano = (url: string): void => {
    setPanoFailedUrl(url);
    hubTriggers.trailMapPanoFailed();
  };
  useEffect(() => {
    if (!map.open && panoFailedUrl) setPanoFailedUrl("");
  }, [map.open, panoFailedUrl]);
  useEffect(() => {
    if (!panoOn || panoLoadedUrl === pano) return undefined;
    const url = pano;
    const timer = setTimeout(() => {
      const img = panoRef.current;
      if (img && img.complete && img.naturalWidth > 0) setPanoLoadedUrl(url);
      else failPano(url);
    }, RELIEF_LOAD_MS);
    return () => clearTimeout(timer);
  }, [panoOn, pano, panoLoadedUrl]);
  // the cells only when there is no relief at all (off or failed); while the relief is on but holds no box yet, plain paper (T337)
  const shadeBg = useMemo(() => (showRelief || !planView ? -1 : shadeBase(map.shade, map.grid)), [showRelief, planView, map.shade, map.grid]);
  const shade = useMemo(() => (showRelief || !planView ? [] : shadeRuns(map.shade, map.grid, shadeBg)), [showRelief, planView, map.shade, map.grid, shadeBg]);
  const spots = map.spots ?? [];
  // T353c: the merged place rows (contract 85 `panoPlaces` / `places`, T353b; placeRowsOf keeps a malformed row from drawing)
  // r12 (test slot 7 note 5: every Save as picture in Panorama had two 125-177 ms frames, Plan 21-24 ms): C# pushes the whole trailMap state on
  // each export status change (saving, saved), and in Panorama the state carries the shown build's overlay (panoLines, panoSpots, panoPlaces;
  // empty in Plan). Each push gave new arrays, so the panorama's label placement (panoLabels) ran again for the same overlay. The overlay is
  // now kept while its content signature (panoOverlaySig) is the same: a push that changes only the export fields places nothing again.
  const overlay = useStableBy(panoOverlaySig(map.panoLines, map.panoSpots, map.panoPlaces),
    { lines: map.panoLines ?? [], spots: map.panoSpots ?? [], places: map.panoPlaces });
  const panoPlaces = useMemo(() => placeRowsOf(overlay.places), [overlay.places]);
  const planPlaces = useMemo(() => placeRowsOf(map.places), [map.places]);
  // r11 map-fit item 8: trail and cat track lines are drawn (and named) smoothed (corner cutting, ends pinned); lifts stay straight cables
  const trailsS = useMemo(() => map.trails.map((r) => (isSpine(r.trailKind, r.loop) ? { ...r, pts: smoothLine(r.pts) } : r)), [map.trails]);
  const bar = useMemo(() => scaleBar(map.sizeM, units.lengthImperial, SCALE_MAX_U), [map.sizeM, units.lengthImperial]);
  const has = useMemo<LegendHas>(() => ({
    natural: map.trails.some((r) => r.trailKind === 2 && isSpine(r.trailKind, r.loop)),
    closed: map.trails.some((r) => r.openState === OPEN_STATE.Closed),
    bowl: map.trails.some((r) => !isSpine(r.trailKind, r.loop) && r.pts.length >= 6),
    thin: map.trails.some((r) => r.thin.length > 0),
    icy: map.trails.some((r) => r.icy.length > 0),
    park: map.trails.some((r) => (r.park ?? 0) > 0),
    forest: imgOn && reliefHas(map.reliefLayers ?? 0, TRAIL_MAP_LAYER.Forest),
    water: imgOn && reliefHas(map.reliefLayers ?? 0, TRAIL_MAP_LAYER.Water),
  }), [map.trails, imgOn, map.reliefLayers]);
  // The chips grow with the text scale (the map is a fixed square), so the placement estimate does too. A style read at render: a scale
  // change re-renders the hub (the panel remounts its text), so the next render picks it up.
  // r11 map-fit (test slot 5: "Lower Chicka", "Promenad", "Lower Whistle St" cut at the picture's right edge at text scale 1.5): the chips grow with
  // the game's XS font, which grows faster than the text scale (xsFontRem: 24.9 rem at 1.5, not 18), so the estimate's scale is that ratio.
  const fs = xsFontRem(textScale()) / 12;
  const discOn = (r: TrailMapTrail): boolean => !!map.numbersOn && r.number >= 1 && !!r.name && isSpine(r.trailKind, r.loop);
  const labels = useMemo(() => {
    const lineU = labelLineU(fs);
    const cands = [
      ...trailsS.map((r, i) => {
        const [x, y] = labelAnchor(r.pts, r.loop);
        const w = labelWidthU(r.name.length, true, fs);
        const alt = r.loop ? loopLabelSpots(x, y, w, lineU).slice(1) : labelSpots(r.pts, [0.5, 0.35, 0.65], w, lineU);
        const lead = r.loop ? [] : labelLeadSpots(r.pts, [0.5, 0.3, 0.7], w, lineU);
        const lenU = polyLength(r.pts, r.loop);
        const prio = r.trailKind === TRAIL_KIND.CatTrack ? labelPriority("cat", lenU) : labelPriority("trail", lenU, r.openState === OPEN_STATE.Closed);
        // r14 (test slot 8): a numbered trail whose name finds no spot keeps its number in a disc on its line (the legend lists "N Name")
        const disc = discOn(r) ? { chars: String(r.number).length, spots: discSpots(r.pts, fs) } : undefined;
        return { x, y, chars: r.name.length, prio, alt, lead, mark: true, line: i, disc };
      }),
      ...map.lifts.map((l, j) => {
        const w = labelWidthU(l.name.length, false, fs);
        const [x, y] = [(l.x0 + l.x1) / 2, (l.y0 + l.y1) / 2];
        const line = [l.x0, l.y0, l.x1, l.y1];
        return { x, y, chars: l.name.length, prio: labelPriority("lift", polyLength(line)), alt: labelSpots(line, [0.5, 0.3, 0.7], w, lineU),
          lead: labelLeadSpots(line, [0.5, 0.3, 0.7], w, lineU), mark: false, line: map.trails.length + j };
      }),
      // spot heights: T353a (calls 1 and 10) the summit and the secondary peaks above their point, the base below it, all placed BEFORE every name
      // (an above or below fan first, the old order after); the lowest point's quiet height last (right of it first)
      ...spots.map((p) => {
        const side = p.kind === TRAIL_MAP_SPOT.Summit || p.kind === TRAIL_MAP_SPOT.LiftTop ? "above" : p.kind === TRAIL_MAP_SPOT.Base ? "below" : "right";
        const [first, ...alt] = spotSpots(p.x, p.y, labelWidthU(SPOT_CHARS, false, fs), lineU, 14, side);
        return { x: first[0], y: first[1], chars: SPOT_CHARS, prio: side === "right" ? -1 : SPOT_FIRST_PRIO, alt, mark: false, max: side === "right" ? undefined : SPOT_FAN_SPOTS };
      }),
    ];
    const reserved: MapRect[] = [NORTH_ZONE];
    if (bar) reserved.push({ x: 0, y: 915, w: Math.max(bar.u, 70) + 60, h: 85 });
    // T337: no name on a station or the summit mark (they are what a name points at)
    const keep = (x: number, y: number): MapRect => ({ x: x - MARK_KEEP_U / 2, y: y - MARK_KEEP_U / 2, w: MARK_KEEP_U, h: MARK_KEEP_U });
    for (const l of map.lifts) reserved.push(keep(l.x0, l.y0), keep(l.x1, l.y1));
    for (const p of spots) if (p.kind === TRAIL_MAP_SPOT.Summit) reserved.push(keep(p.x, p.y));
    // 1.1 T355c (critique v1 M5): no name on a terrain park's badge
    for (const r of trailsS) {
      const at = isSpine(r.trailKind, r.loop) ? parkBadgeAt(r.park ?? 0, r.pts) : null;
      if (at) reserved.push(parkBadgeRect(at));
    }
    // the drawn lines a name should not cover (trails, closed outlines too, then lifts), in candidate order
    const lines: number[][] = [...trailsS.map((r) => (!isSpine(r.trailKind, r.loop) && r.pts.length >= 2 ? [...r.pts, r.pts[0], r.pts[1]] : r.pts)),
      ...map.lifts.map((l) => [l.x0, l.y0, l.x1, l.y1])];
    return placeLabels(cands, reserved, fs, lines);
  }, [trailsS, map.lifts, spots, bar, fs, map.numbersOn]);
  // T353c: the Plan's badge rows after the names (trailMapRules planBadges): off every name, leader, reserved corner and drawn line
  const planBadgeRows = useMemo(() => {
    if (planPlaces.length === 0) return [];
    const lineU = labelLineU(fs);
    const boxes: MapRect[] = [NORTH_ZONE, ...labels.map((k) => ({ x: k.x, y: k.y, w: k.w, h: lineU }))];
    if (bar) boxes.push({ x: 0, y: 915, w: Math.max(bar.u, 70) + 60, h: 85 });
    const keep = (x: number, y: number): MapRect => ({ x: x - MARK_KEEP_U / 2, y: y - MARK_KEEP_U / 2, w: MARK_KEEP_U, h: MARK_KEEP_U });
    for (const l of map.lifts) boxes.push(keep(l.x0, l.y0), keep(l.x1, l.y1));
    const lines: number[][] = [...trailsS.map((r) => (!isSpine(r.trailKind, r.loop) && r.pts.length >= 2 ? [...r.pts, r.pts[0], r.pts[1]] : r.pts)),
      ...map.lifts.map((l) => [l.x0, l.y0, l.x1, l.y1]),
      ...labels.filter((k) => !!k.pin).map((k) => [k.pin![0], k.pin![1], k.x + k.w / 2, k.y + lineU / 2])];
    return planBadges(planPlaces, boxes, lines);
  }, [planPlaces, labels, trailsS, map.lifts, bar, fs]);
  // Every named trail and lift that found no free spot (the unnamed ones have nothing to show).
  const dropped = useMemo(() => {
    const named = map.trails.filter((r) => !!r.name).length + map.lifts.filter((l) => !!l.name).length;
    const nNames = map.trails.length + map.lifts.length;
    return Math.max(0, named - labels.filter((k) => k.i < nNames && !!(k.i >= map.trails.length ? map.lifts[k.i - map.trails.length].name : map.trails[k.i].name)).length);
  }, [labels, map.trails, map.lifts]);

  // Contract 78: the panorama's text. The toggle's corner follows the text scale; the lettering itself has a fixed size.
  const panoLines = overlay.lines;
  const panoSpots = overlay.spots;
  // the elevation text's width estimate: "Summit 2,345 m" and "Base 1,400 ft" in characters (a placeholder entry fills only in <LocText>)
  const summitChars = PANO_SUMMIT_CHARS, baseChars = PANO_BASE_CHARS;
  // T356: the panel names the access road only, one more road from a 1440 px tall window up (2160)
  const roadCap = panoRoadCap();
  const panoPlaced = useMemo(() => (panoOn
    ? panoLabels(panoLines, panoSpots.map((p) => ({ kind: p.kind, x: p.x, y: p.y, visible: p.visible, chars: p.kind === TRAIL_MAP_PANO_SPOT.Summit ? summitChars : p.kind === TRAIL_MAP_PANO_SPOT.Base ? baseChars : PANO_PEAK_CHARS })),
      [panoCompassZone()], panoPlaces, roadCap)
    : []), [panoOn, panoLines, panoSpots, summitChars, baseChars, panoPlaces, roadCap]);
  // T353c: the badge rows the panorama placed, as BadgePlaced for the drawing (the leader starts at the row's place)
  const panoBadges = useMemo<BadgePlaced[]>(() => panoPlaced.filter((k) => k.kind === "badge" && !!k.icons).map((k) => ({
    i: k.i, ids: k.icons!, x: k.x, y: k.y, w: k.w, h: k.h, ax: k.ax ?? k.x, ay: k.ay ?? k.y, lead: k.lead ?? null })), [panoPlaced]);
  // the named lines with a visible point that found no free spot (a line wholly out of view has nothing to name)
  const panoDropped = useMemo(() => {
    if (!panoOn) return 0;
    const shown = new Set(panoPlaced.filter((k) => k.kind !== "spot" && k.kind !== "badge").map((k) => k.i));
    // T352d: a road's name drops first and silently (roads are not resort names; a road in several lines has one name)
    return panoLines.filter((l, i) => (l.kind === TRAIL_MAP_PANO_LINE.Trail || l.kind === TRAIL_MAP_PANO_LINE.Lift) && !!l.name && !shown.has(i)
      && l.pts.some((v, k) => k % 3 === 2 && (v & 1) !== 0)).length;
  }, [panoOn, panoPlaced, panoLines]);

  if (!map.open) return null;

  const e = resortEntries(resorts);
  const cur = currentResort(e, selected);
  const area = cur.row ? (cur.isUnlinked ? t(HUB_LOC.unlinkedEntry) : cur.row.name) : "";
  const cell = TRAIL_MAP_UNITS / Math.max(1, map.grid);
  const empty = map.ready && map.trails.length === 0 && map.lifts.length === 0;
  const nTrails = map.trails.length;
  const nNames = nTrails + map.lifts.length;
  const lost = panoView ? panoDropped : dropped;
  const R = PANO_REM_PER_U;
  // r9 slot3-map: the picture shrinks to fit the screen (the panel was 2476 px on 2160 at text scale 1.5)
  const tscale = textScale();
  // P3a (T347): the frame's facts, each from a field the hub already sends (the area row, its trails and lifts, the map's summit and base)
  const eu = scheme === GRADE_SCHEME.European;
  const sign = cur.row && !cur.isUnlinked ? cur.row.sign : null;
  const facts = mountainFacts(runsOf(runs, sign), liftsOf(liftRows, sign), LIFT_TYPE_IDS);
  const row = cur.row;
  const bands = row ? [row.flat | 0, row.green | 0, row.blue | 0, row.black | 0, row.doubleBlack | 0] : [0, 0, 0, 0, 0];
  // r9 slot3-map: ONE source for the heights and the counts (trailMapRules frameFacts): the hub's Mountain values and its Runs / Lifts totals
  const live = liveOf(liveRows, sign);
  const ff = frameFacts(row, live ? live.liftsComplete : -1, map.summitM ?? -1, map.baseM ?? -1);
  const unfinishedLifts = live && live.liftsComplete >= 0 ? Math.max(0, ff.lifts - live.liftsComplete) : 0;
  const frame = mapFrame({
    summitM: ff.summitM, baseM: ff.baseM, verticalM: ff.verticalM, longestM: facts.longestM, trails: ff.trails,
    lifts: ff.lifts, capacity: row ? row.capacityPerHour : -1, snowPct: facts.snowmakingPct, lodges: row ? row.lodges | 0 : 0, lit: facts.nightRuns,
    counts: row ? (eu ? euCounts(bands, row.euGreen) : bands) : [], eu,
  });
  const frameTips: Record<string, JSX.Element | null> = {
    longest: facts.longestName ? <TipLines lines={[facts.longestName]} /> : null,
    lifts: facts.liftsByType.length > 0 || unfinishedLifts > 0
      ? <TipLines lines={[...facts.liftsByType.map((x) => ({ label: t(LIFT_TYPE[x.type]), value: <Num value={x.count} unit={Unit.Integer} /> })),
        unfinishedLifts > 0 && <LocText key="u" entry={HUB_FMT.tileTipUnfinished} args={{ N: numArg(unfinishedLifts, Unit.Integer) }} />]} /> : null,
  };

  // r9 slot3-map: what the panel shows besides the picture sets the picture's side (trailMapRules mapStackParts / mapSideRem): the legend's
  // rows by their estimated widths, the count lines that are not zero, the stats in four columns or two
  // T353c: the glyphs this view shows, and the parking counts (structural reads: contract 85 fields, 0 until T353b sends them)
  const numOf = (v: unknown): number => (typeof v === "number" && Number.isFinite(v) ? v : 0);
  // r14: the trails whose number shows in a disc (their name found no spot), by number: the legend lists "N Name" for each
  const discRows: DiscRow[] = (panoView
    ? panoPlaced.filter((k) => !!k.disc).map((k): DiscRow => {
      const l = panoLines[k.i], n = k.disc!, r = map.trails.find((x) => sameEntity(x.entity, l.entity));
      return { number: n, name: l.name.slice(String(n).length + 1), color: mapColorKey(r ? r.band : l.band, scheme, r ? r.gradePct : 0) };
    })
    : labels.filter((k) => !!k.disc && k.i < nTrails).map((k): DiscRow => {
      const r = map.trails[k.i];
      return { number: r.number, name: mapRaw.trails[k.i].name, color: mapColorKey(r.band, scheme, r.gradePct) };
    })).sort((p, q) => p.number - q.number);
  const legend = legendItems({ t, scheme, has: panoView ? NO_MARKS : has, services: frame.services, discs: discRows,
    picto: pictoShown(panoView ? panoBadges : planBadgeRows), lotSpaces: numOf(map.lotSpaces), streetSpaces: numOf(map.streetSpaces),
    euShown: eu ? euClassesShown(row ? euCounts(bands, row.euGreen) : []) : undefined, naShown: eu ? undefined : naBandsShown(row ? bands : []) });
  const legendChars = legend.map((i) => i.chars), legendExtras = legend.map((i) => i.extra ?? 0);
  const moreLines = (lost > 0 ? 1 : 0) + (map.more > 0 ? 1 : 0);
  // r10 map-fill: stacked while the picture keeps its full side, side by side (picture left, facts right) when it would shrink: no bars at the
  // picture's sides. The note takes its two lines only while it shows (the cap still reserves them).
  const viewRem = screenRem();
  const legendBreaks = legend.map((i) => !!i.br);
  const stackedRows = legendRows(legendChars, tscale, legendExtras, undefined, legendBreaks);
  const colRows = legendRows(legendChars, tscale, legendExtras, MAP_COL_INNER_REM, legendBreaks);
  const sbs = mapSideBySide(viewRem, tscale, { legendRows: stackedRows.length, moreLines }, { legendRows: colRows.length, moreLines });
  const lrows = sbs ? colRows : stackedRows;
  const lay = { legendRows: lrows.length, moreLines };
  const canExport = map.ready && !empty;
  // slot 6: the note is a plate over the picture (ExportNote), never a part of the stack: the panel's height does not change with it
  const noteOn = false;
  const side = sbs ? MAP_SIDE_REM : mapSideRem(viewRem, tscale, lay);
  const k = side / MAP_SIDE_REM;
  const parts = sbs ? mapSbsParts(tscale, lay, noteOn) : mapStackParts(tscale, lay, noteOn);
  // r11 map-fit: one length in rem, no em (Gameface resolved the em of this height against the parent's font size: trailMapRules mapStackHeightCss)
  const stackHeight = mapStackHeightCss(parts, tscale, sbs ? 0 : side);
  // r12 (slot 7 FAIL 3): the panel's top below the game's top-left buttons, from its predicted height (with the note's lines, as the cap)
  const panelH = mapPanelHeightRem(tscale, sbs ? mapSbsParts(tscale, lay, true) : mapStackParts(tscale, lay, true), sbs ? 0 : side);
  // the game keeps a panel's initialPosition from its mount: a new layout mode is a new panel, so the game places it again
  const panelKey = `${tscale}|${sbs ? 1 : 0}|${Math.round(viewRem)}`;
  const sbsAt = sbs ? mapSbsPlace(tscale, lay) : { exportRight: true, moreRight: true };
  const exportRight = sbsAt.exportRight, moreRight = sbsAt.moreRight;
  const exportBlock = (
    <div className={styles.mapExportBlock}>
      <ExportRow t={t} state={map.exportState ?? TRAIL_MAP_EXPORT.Idle} file={map.exportFile ?? ""} fail={map.exportFail ?? 0} can={canExport} />
    </div>
  );
  const moreBlock = moreLines > 0 ? (
          <div className={styles.mapMore}>
            {lost > 0 && <div className={styles.mapMoreItem}>{lost === 1 ? <LocText entry={HUB_FMT.mapNamesOne} args={{}} />
              : <LocText entry={HUB_FMT.mapNames} args={{ N: numArg(lost, Unit.Integer) }} />}</div>}
            {map.more > 0 && <div className={styles.mapMoreItem}>{map.more === 1 ? <LocText entry={HUB_FMT.mapMoreOne} args={{}} />
              : <LocText entry={HUB_FMT.mapMore} args={{ N: numArg(map.more, Unit.Integer) }} />}</div>}
          </div>
  ) : null;
  const factsCol = (
    <>
        <Frame t={t} frame={frame} eu={eu} tips={frameTips} cols={sbs ? MAP_COL_STAT_COLS : mapStatCols(tscale)} />
        <Legend items={legend} rows={lrows} />
        {moreRight && moreBlock}
        {exportRight && exportBlock}
    </>
  );

  return (
    <Panel
      key={panelKey}
      draggable
      header={<div className={styles.mapTitle}><LocText entry={HUB_FMT.mapTitle} args={{ NAME: area }} /></div>}
      onClose={() => hubTriggers.trailMapOpen(false)}
      initialPosition={trailMapInitialPosition(screenWidthRem(), sbs ? MAP_PANEL_SBS_REM : MAP_PANEL_REM, viewRem, panelH)}
      className={cx(styles.mapPanel, sbs && styles.mapPanelWide)}
      contentClassName={styles.mapContent}
    >
      <div className={cx(styles.mapStack, sbs && styles.mapStackSbs)} style={{ height: stackHeight }}>
        <div className={cx(styles.mapPicCol, sbs && styles.mapPicColSbs)}>
        <div className={styles.mapBar}>
          <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.pickerChip, styles.mapViewChip, !panoView && styles.pickerChipOn) }}
            onSelect={() => hubTriggers.trailMapView(TRAIL_MAP_VIEW.Plan)}>
            <div className={styles.pickerLabel}>{t(HUB_LOC.mapViewPlan)}</div>
          </Button>
          <Tip tip={panoOff ? t(HUB_LOC.mapViewOff) : undefined}>
            <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.pickerChip, styles.mapViewChip, styles.mapViewChipNext, panoView && styles.pickerChipOn) }}
              disabled={panoOff} onSelect={() => hubTriggers.trailMapView(TRAIL_MAP_VIEW.Panorama)}>
              <div className={styles.pickerLabel}>{t(HUB_LOC.mapViewPanorama)}</div>
            </Button>
          </Tip>
        </div>
        <div className={styles.mapFit} style={{ height: `${side}rem` }}>
        <div className={styles.mapFitInner} style={{ left: `${(MAP_SIDE_REM - side) / 2}rem`, transform: k < 1 ? `scale(${Math.round(k * 1000) / 1000})` : undefined }}>
        <div className={styles.mapBox}>
          {panoView && panoOn && <img ref={panoRef} src={pano} className={styles.mapPano} onLoad={() => setPanoLoadedUrl(pano)} onError={() => failPano(pano)} />}
          {panoView && panoOn && panoPlaced.some((k) => k.ax !== undefined) && (
            <svg viewBox={`0 0 ${TRAIL_MAP_UNITS} ${TRAIL_MAP_UNITS}`} className={styles.mapSvg} style={{ pointerEvents: "none" }}>
              {panoPlaced.map((k) => {
                if (k.ax === undefined || k.ay === undefined) return null;
                const ex = Math.max(k.x - k.w / 2, Math.min(k.ax, k.x + k.w / 2)), ey = Math.max(k.y - k.h / 2, Math.min(k.ay, k.y + k.h / 2));
                return (
                  <g key={`pc${k.i}`}>
                    <line x1={k.ax} y1={k.ay} x2={ex} y2={ey} stroke={MAP_COLOR.edge} strokeWidth={4.5} strokeLinecap="round" />
                    <line x1={k.ax} y1={k.ay} x2={ex} y2={ey} stroke={PANO_INK} strokeWidth={1.8} strokeLinecap="round" />
                    <circle cx={k.ax} cy={k.ay} r={3.4} fill={PANO_INK} stroke={MAP_COLOR.edge} strokeWidth={1.5} />
                  </g>
                );
              })}
            </svg>
          )}
          {/* T353c: the badge rows (their leaders are the callout lines above: a badge with a leader carries ax, ay) */}
          {panoView && panoOn && panoBadges.length > 0 && (
            <svg viewBox={`0 0 ${TRAIL_MAP_UNITS} ${TRAIL_MAP_UNITS}`} className={styles.mapSvg} style={{ pointerEvents: "none" }}>
              <BadgeRows rows={panoBadges.map((b) => ({ ...b, lead: null }))} s={PICTO_PANEL_U} ink={PANO_INK} />
            </svg>
          )}
          {panoView && panoOn && panoPlaced.map((k) => {
            if (k.kind === "badge") return null;
            const style = { left: `${(k.x - k.w / 2) * R}rem`, top: `${(k.y - k.h / 2) * R}rem`, width: `${k.w * R}rem`, height: `${k.h * R}rem`,
              transform: k.angle !== 0 ? `rotate(${Math.round(k.angle * 10) / 10}deg)` : undefined };
            if (k.kind === "spot") {
              const p = panoSpots[k.i];
              return (
                <div key={`ps${k.i}`} className={styles.panoSlot} style={style}>
                  <div className={styles.panoSpot}>
                    {p.kind === TRAIL_MAP_PANO_SPOT.Summit
                      ? <LocText entry={HUB_FMT.mapPanoSummit} args={{ M: numArg(ff.summitM >= 0 ? ff.summitM : p.m, Unit.Height) }} />
                      : p.kind === TRAIL_MAP_PANO_SPOT.Base
                        ? <LocText entry={HUB_FMT.mapPanoBase} args={{ M: numArg(ff.baseM >= 0 ? ff.baseM : p.m, Unit.Height) }} />
                        : <Num value={p.m} unit={Unit.Height} />}
                  </div>
                </div>
              );
            }
            const l = panoLines[k.i];
            // T352d: a highway's tag box on its road; a name set along its line glyph by glyph (each glyph a turned span on its own piece of
            // plate, its center and turn from trailMapRules panoLabels in the box's frame), a trail's rating mark in front
            if (k.kind === "tag")
              return (
                <div key={`pt${k.i}`} className={styles.panoSlot} style={style}>
                  <div className={styles.panoTag}>{l.name}</div>
                </div>
              );
            if (k.disc) {
              // r14: the number alone in a round plate on the trail's line (the legend lists "N Name")
              const dr = map.trails.find((x) => sameEntity(x.entity, l.entity));
              return (
                <div key={`pd${k.i}`} className={styles.panoSlot} style={style}>
                  <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.panoDisc, CHIP_CLASS[mapColorKey(dr ? dr.band : l.band, scheme, dr ? dr.gradePct : 0)]) }}
                    onSelect={() => { if (!isNullEntity(l.entity)) hubTriggers.focusRun(l.entity); }}>
                    <div className={styles.mapLabelDiscRow} style={{ width: `${Math.max(0, k.w * R - 2)}rem` }}>{k.disc}</div>
                  </Button>
                </div>
              );
            }
            if (k.glyphs) {
              const road = k.kind === "road";
              const tr = road ? undefined : map.trails.find((x) => sameEntity(x.entity, l.entity));
              const at = (g: PanoGlyph) => ({ left: `${(g.x - g.w / 2) * R}rem`, top: `${(g.y - k.h / 2) * R}rem`, width: `${g.w * R}rem`, height: `${k.h * R}rem`,
                transform: g.angle !== 0 ? `rotate(${Math.round(g.angle * 10) / 10}deg)` : undefined });
              const glyphs = (
                <>
                  {k.glyphs.map((g, j) => <div key={j} className={cx(styles.panoGlyph, road ? styles.panoGlyphRoad : styles.panoGlyphTrail)} style={at(g)}>{g.c}</div>)}
                  {k.mark && <div className={cx(styles.panoGlyph, styles.panoGlyphTrail)} style={at(k.mark)}><BandMarker band={tr ? tr.band : l.band} gradePct={tr ? tr.gradePct : 0} /></div>}
                </>
              );
              return (
                <div key={`pg${k.i}`} className={styles.panoSlot} style={style}>
                  {road ? <div className={styles.panoAlong}>{glyphs}</div> : (
                    <Button focusKey={FOCUS_DISABLED} theme={{ button: styles.panoAlong }} onSelect={() => { if (!isNullEntity(l.entity)) hubTriggers.focusRun(l.entity); }}>
                      {glyphs}
                    </Button>
                  )}
                </div>
              );
            }
            const isLift = l.kind === TRAIL_MAP_PANO_LINE.Lift;
            // the plan's own row (by entity) for the rating mark's grade and the lift's top station; the line's band without it
            const r = isLift ? undefined : map.trails.find((x) => sameEntity(x.entity, l.entity));
            const lift = isLift ? map.lifts.find((x) => sameEntity(x.entity, l.entity)) : undefined;
            return (
              <div key={`pn${k.i}`} className={styles.panoSlot} style={style}>
                <Button focusKey={FOCUS_DISABLED} theme={{ button: isLift ? styles.panoLift : styles.panoName }}
                  onSelect={() => {
                    if (isNullEntity(l.entity)) return;
                    if (isLift) hubTriggers.focusLift(l.entity, lift ? lift.top : l.entity);
                    else hubTriggers.focusRun(l.entity);
                  }}>
                  <div className={styles.mapLabelRow}>
                    {!isLift && !k.markRight && <BandMarker band={r ? r.band : l.band} gradePct={r ? r.gradePct : 0} />}
                    <div className={styles.mapLabelName}>{l.name}</div>
                    {!isLift && k.markRight && <BandMarker band={r ? r.band : l.band} gradePct={r ? r.gradePct : 0} />}
                  </div>
                </Button>
              </div>
            );
          })}
          {panoView && !panoOn && map.ready && !empty && <div className={styles.mapNote}>{t(HUB_LOC.mapPainting)}</div>}
          {!panoView && place && (
            <img ref={reliefImg} src={relief} className={styles.mapRelief}
              style={{ left: `${place.left * 5.2}rem`, top: `${place.top * 5.2}rem`, width: `${place.size * 5.2}rem`, height: `${place.size * 5.2}rem` }}
              onLoad={() => setLoadedUrl(relief)} onError={() => failRelief(relief)} />
          )}
          {!panoView && <svg viewBox={`0 0 ${TRAIL_MAP_UNITS} ${TRAIL_MAP_UNITS}`} className={styles.mapSvg}>
            {!showRelief && <rect x={0} y={0} width={TRAIL_MAP_UNITS} height={TRAIL_MAP_UNITS} fill={shadeBg >= 0 ? shadeFill(shadeBg) : MAP_COLOR.paper} />}
            {shade.map((s, i) => (
              <rect key={`s${i}`} x={s.c0 * cell} y={s.r * cell} width={(s.c1 - s.c0) * cell + 0.5} height={s.h * cell + 0.5} fill={shadeFill(s.d)} />
            ))}
            {trailsS.map((r, i) => (!isSpine(r.trailKind, r.loop) && r.pts.length >= 6
              ? <Outline key={`o${i}`} r={r} color={MAP_COLOR[mapColorKey(r.band, scheme, r.gradePct)]} /> : null))}
            {trailsS.map((r, i) => (isSpine(r.trailKind, r.loop) && r.pts.length >= 4
              ? <Spine key={`p${i}`} r={r} color={MAP_COLOR[mapColorKey(r.band, scheme, r.gradePct)]} sizeM={map.sizeM} /> : null))}
            {map.lifts.map((l, i) => <Lift key={`l${i}`} l={l} />)}
            {trailsS.map((r, i) => <ParkBadge key={`pk${i}`} r={r} />)}
            {labels.map((k) => (k.pin ? (
              <g key={`ld${k.i}`}>
                <line x1={k.pin[0]} y1={k.pin[1]} x2={k.x + k.w / 2} y2={k.y + labelLineU(fs) / 2} stroke={MAP_COLOR.edge} strokeWidth={5} strokeLinecap="round" />
                <line x1={k.pin[0]} y1={k.pin[1]} x2={k.x + k.w / 2} y2={k.y + labelLineU(fs) / 2} stroke={MAP_COLOR.lift} strokeWidth={2} strokeLinecap="round" />
                <circle cx={k.pin[0]} cy={k.pin[1]} r={4} fill={MAP_COLOR.lift} stroke={MAP_COLOR.edge} strokeWidth={1.5} />
              </g>
            ) : null))}
            {spots.map((p, i) => (p.kind === TRAIL_MAP_SPOT.Summit
              ? <polygon key={`h${i}`} points={`${p.x},${p.y - 9} ${p.x - 8},${p.y + 6} ${p.x + 8},${p.y + 6}`} fill={MAP_COLOR.lift} stroke={MAP_COLOR.edge} strokeWidth={2} />
              : null))}
            <BadgeRows rows={planBadgeRows} s={PICTO_PLAN_U} ink={MAP_COLOR.lift} />
          </svg>}
          {!panoView && labels.map((k) => {
            if (k.i >= nNames) {
              const p = spots[k.i - nNames];
              return (
                <div key={`h${k.i}`} className={styles.mapSpot} style={{ left: `${k.x / 10}%`, top: `${k.y / 10}%` }}>
                  <Num value={p.m} unit={Unit.Height} />
                </div>
              );
            }
            const isLift = k.i >= nTrails;
            const name = isLift ? map.lifts[k.i - nTrails].name : map.trails[k.i].name;
            if (!name) return null;
            const style = { left: `${k.x / 10}%`, top: `${k.y / 10}%` };
            const r = isLift ? null : map.trails[k.i];
            const chip = isLift ? styles.mapLabelLift : CHIP_CLASS[mapColorKey(r!.band, scheme, r!.gradePct)];
            if (k.disc && r) {
              // r14: the number alone in a round plate on the line (the legend lists "N Name")
              return (
                <div key={`n${k.i}`} className={styles.mapLabelSlot} style={style}>
                  <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.mapLabel, styles.mapLabelDisc, chip) }}
                    onSelect={() => { if (!isNullEntity(r.entity)) hubTriggers.focusRun(r.entity); }}>
                    <div className={styles.mapLabelDiscRow} style={{ width: `${Math.max(0, k.w * REM_PER_U - 2)}rem` }}>{r.number}</div>
                  </Button>
                </div>
              );
            }
            return (
              <div key={`n${k.i}`} className={styles.mapLabelSlot} style={style}>
                <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.mapLabel, chip) }}
                  onSelect={() => {
                    if (isLift) {
                      const l = map.lifts[k.i - nTrails];
                      hubTriggers.focusLift(l.entity, l.top);
                    } else if (!isNullEntity(map.trails[k.i].entity)) {
                      hubTriggers.focusRun(map.trails[k.i].entity);
                    }
                  }}>
                  <div className={styles.mapLabelRow}>
                    {r && <BandMarker band={r.band} gradePct={r.gradePct} />}
                    <div className={styles.mapLabelName}>{name}</div>
                  </div>
                </Button>
              </div>
            );
          })}
          {!panoView && bar && map.ready && (
            <div className={styles.mapScale}>
              <div className={styles.mapScaleText}><Num value={bar.m} unit={Unit.Length} /></div>
              <div className={styles.mapScaleBar} style={{ width: `${bar.u * REM_PER_U}rem` }} />
            </div>
          )}
          {!panoView && <div className={styles.mapNorth}><div className={styles.mapNorthText}>{t(HUB_LOC.mapNorth)}</div></div>}
          {panoView && panoOn && (
            <div className={styles.panoCompass}>
              <div className={styles.panoCompassRose} style={{ transform: `rotate(${Math.round(compassTurn(map.panoAzDeg ?? 0))}deg)` }}>
                <div className={styles.panoCompassN}>{t(HUB_LOC.mapNorth)}</div>
                <div className={styles.panoNeedleN} />
                <div className={styles.panoNeedleS} />
              </div>
            </div>
          )}
          {!map.ready && <div className={styles.mapNote}>{t(HUB_LOC.mapLoading)}</div>}
          {empty && <div className={styles.mapNote}>{t(HUB_LOC.mapEmpty)}</div>}
        </div>
        </div>
        {/* slot 6: the Save as picture note over the picture's bottom edge (unscaled: it keeps the panel's text size) */}
        <ExportNote t={t} state={map.exportState ?? TRAIL_MAP_EXPORT.Idle} file={map.exportFile ?? ""} fail={map.exportFail ?? 0} can={canExport} />
        </div>
        {sbs && (!moreRight || !exportRight) && (
          <div className={styles.mapPicLow}>
            {!moreRight && moreBlock}
            {!exportRight && exportBlock}
          </div>
        )}
        </div>
        <div className={cx(styles.mapFactsCol, sbs && styles.mapFactsColSbs)}>
        {factsCol}
        </div>
      </div>
    </Panel>
  );
}

/** The map toggle's tooltip (the header button and the Runs tab chip). */
export function trailMapTip(t: Translate): JSX.Element {
  return <TipLines lines={[t(HUB_LOC.mapOpen), t(HUB_LOC.mapOpenTip)]} />;
}

/** The map's open state for the toggles (header button, Runs tab chip): a panel-file read of trailMap$. */
export function useTrailMapOpen(): boolean {
  return !!useValue(trailMap$).open;
}

/** game.activeGameScreen$ in the plain game view: GameScreen.main (0). GameScreenUISystem.cs:54 (1.7.0f1) binds "game.activeScreen"; the
 *  pause menu (10), Save (11), New game (12), Load (13), Options (14) and the free camera (1) are other screens. A number, not
 *  game.GameScreen.main: the enum is a declaration, not proven at run time. */
const GAME_SCREEN_MAIN = 0;

/** Esc (DECISIONS 483, 745): the open map first, then the hub, like a vanilla panel. It acts only in the plain game view: the game's
 *  default tool active, nothing selected in the world, the main game screen (no pause menu, Options, Save, Load, free camera) and no
 *  vanilla game panel open (game.activeGamePanel$, GamePanelUISystem.cs:94 (1.7.0f1) "game.activePanel": Economy, City info, Statistics, the
 *  infoview menu, ...). Each of those keeps the game's own Esc (wave-2 slot: with the pause menu open, Esc closed our map and hub behind
 *  it). The handler answers false when it passes the key on. */
export function HubEscape({ onCloseHub }: { onCloseHub: () => void }): JSX.Element {
  const open = !!useValue(trailMap$).open;
  const active = useValue(tool.activeTool$);
  const picked = useValue(selectedInfo.selectedEntity$);
  const screen = useValue(game.activeGameScreen$);
  const panel = useValue(game.activeGamePanel$);
  const toolOn = !!active && active.id !== tool.DEFAULT_TOOL;
  const passOn = toolOn || !isNullEntity(picked) || screen !== GAME_SCREEN_MAIN || panel != null;
  return (
    <InputActionConsumer
      ignoreFocusState
      disabled={passOn}
      actions={{
        Back: () => {
          if (passOn) return false;
          if (open) hubTriggers.trailMapOpen(false);
          else onCloseHub();
          return true;
        },
      }}
    />
  );
}

