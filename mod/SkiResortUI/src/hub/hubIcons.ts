/*
 * src/hub/hubIcons.ts - the icon table of hub text.
 * A locale string names an icon by its short NAME (`<icon:green>`, `<mark:open>`), never by a path, so art can move without a locale change.
 * Each NAME has its word (SkiResort.Hub.ICON[NAME]): the word form that renderString, the fallback and check-ste use.
 * Every icon is a pre-colored <img>: in Gameface's inline layout a mask or a CSS shape does not draw. Shape plus color, never color alone.
 * Our icons are our own SVGs (src/hub/icons/); vanilla icons are referenced in the installed game, never copied.
 * The box is fixed (`wide` 24 x 16, else 16 x 16), so a tooltip never resizes when the image loads.
 * Gates: tools/test-hub-rules.js T42 (every NAME used in text is here, every word key exists, the SVG colors equal the tokens) and
 * check-bundle R10 (every Media/ path exists in the installed game).
 */
import type { LocEntry } from "../l10n";
import { gradeScheme$ } from "../bindings";
import { EU_TEXT, HUB_LOC } from "./hubText";
import { isEuropean, schemeEntry } from "./units";
import iconGreen from "./icons/green.svg";
import iconBlue from "./icons/blue.svg";
import iconBlack from "./icons/black.svg";
import iconDblack from "./icons/dblack.svg";
import iconOpen from "./icons/open.svg";
import iconPatchy from "./icons/patchy.svg";
import iconClosed from "./icons/closed.svg";
import iconOpenpatchy from "./icons/openpatchy.svg";
import iconLift from "./icons/lift.svg";
import iconSchool from "./icons/school.svg";
import iconEuGreenBlue from "./icons/eugreenblue.svg";
import iconEuRed from "./icons/eured.svg";
import iconEuBlack from "./icons/eublack.svg";
import iconEuRoute from "./icons/euroute.svg";
import iconEuGreen from "./icons/eugreen.svg";
import iconEuBlue from "./icons/eublue.svg";
import glyphPlanner from "./toolGlyphs/planner.svg";
import glyphMerge from "./toolGlyphs/merge.svg";
import glyphTree from "./toolGlyphs/tree.svg";
import glyphSkiWay from "./toolGlyphs/skiway.svg";
import glyphLift from "./toolGlyphs/lifttool.svg";
import glyphParts from "./toolGlyphs/liftparts.svg";
import glyphBowl from "./toolGlyphs/bowl.svg";
import glyphShed from "./toolGlyphs/shed.svg";
import glyphKickS from "./toolGlyphs/parkKickS.svg";
import glyphKickM from "./toolGlyphs/parkKickM.svg";
import glyphKickL from "./toolGlyphs/parkKickL.svg";
import glyphRail from "./toolGlyphs/parkRail.svg";
import glyphRailKink from "./toolGlyphs/parkRailKink.svg";
import glyphBox from "./toolGlyphs/parkBox.svg";
import glyphBoxWide from "./toolGlyphs/parkBoxWide.svg";
import glyphPipe from "./toolGlyphs/parkPipe.svg";
import glyphGroomed from "./toolGlyphs/groomed.svg";
import glyphSnowmaking from "./toolGlyphs/snowmaking.svg";
import glyphLights from "./toolGlyphs/lights.svg";
import glyphSigns from "./toolGlyphs/signs.svg";
import glyphCaution from "./toolGlyphs/caution.svg";
import glyphSlow from "./toolGlyphs/slow.svg";
import glyphSignMerge from "./toolGlyphs/signMerge.svg";
import glyphRope from "./toolGlyphs/rope.svg";
import glyphSkier from "./toolGlyphs/skier.svg";
import glyphTrail from "./toolGlyphs/trail.svg";
import glyphMonthly from "./toolGlyphs/monthly.svg";
import glyphSeat from "./toolGlyphs/seat.svg";
import glyphWait from "./toolGlyphs/wait.svg";
import glyphClock from "./toolGlyphs/clock.svg";
import glyphBus from "./toolGlyphs/bus.svg";
import glyphTown from "./toolGlyphs/town.svg";
import glyphHill from "./toolGlyphs/hill.svg";
import glyphLodge from "./toolGlyphs/lodge.svg";

export interface HubIcon {
  /** The image URL: a webpack asset (coui://ui-mods/SkiResortMod-img/...) or a vanilla Media/ path. */
  src: string;
  /** A 24 x 16 box (two shapes side by side). */
  wide: boolean;
  /** The icon's word (its word form). */
  word: LocEntry;
  /** European grading (units.ts schemeIconName): the art of the same band (the word is word's "@EU" variant, hubText
   *  EU_TEXT). Green = a green and a blue disc (the band is both), blue = the red piste, black = the black piste, double black = the
   *  ski route's orange diamond. */
  eu?: string;
  /** The European art's box (24 x 16 when true). */
  euWide?: boolean;
}

export type HubIconName = "green" | "blue" | "black" | "dblack" | "open" | "patchy" | "closed" | "openpatchy" | "school" | "lift" | "power" | "snow";

export const HUB_ICON: Readonly<Record<HubIconName, HubIcon>> = {
  green: { src: iconGreen, wide: false, word: HUB_LOC.iconGreen, eu: iconEuGreenBlue, euWide: true },
  blue: { src: iconBlue, wide: false, word: HUB_LOC.iconBlue, eu: iconEuRed, euWide: false },
  black: { src: iconBlack, wide: false, word: HUB_LOC.iconBlack, eu: iconEuBlack, euWide: false },
  dblack: { src: iconDblack, wide: true, word: HUB_LOC.iconDblack, eu: iconEuRoute, euWide: false },
  open: { src: iconOpen, wide: false, word: HUB_LOC.iconOpen },
  patchy: { src: iconPatchy, wide: false, word: HUB_LOC.iconPatchy },
  closed: { src: iconClosed, wide: false, word: HUB_LOC.iconClosed },
  openpatchy: { src: iconOpenpatchy, wide: true, word: HUB_LOC.iconOpenpatchy },
  school: { src: iconSchool, wide: false, word: HUB_LOC.iconSchool },
  lift: { src: iconLift, wide: false, word: HUB_LOC.iconLift },
  power: { src: "Media/Game/Icons/Electricity.svg", wide: false, word: HUB_LOC.iconPower },
  snow: { src: "Media/Game/Climate/Snow.svg", wide: false, word: HUB_LOC.iconSnow },
};

/** The order of the pairs in a tooltip's key: ratings, trail states, ski area, city. */
export const HUB_ICON_ORDER: readonly HubIconName[] = ["green", "blue", "black", "dblack", "open", "patchy", "closed", "openpatchy", "school", "lift", "power", "snow"];

/**
 * The build strip's tool glyphs: each strip tool is an icon button like vanilla's tool options (index.css
 * .button_yDV), its name and fact in the tooltip. A vanilla Media/ glyph where one fits (referenced, never copied: check-bundle R10 proves
 * the path), else our own one-color mask in toolGlyphs/ (test-hub-rules T42.21). Every glyph is a mask (parts.tsx Glyph), so the stylesheet
 * gives the color of each state.
 * One family on the 24 grid. Our own tree (one large conifer: the game's Brush showed three small trees that
 * ran together at 18 px), ski way (a two-edged winding track: the game's ComplexCurve is a shaded drawing that flattened to a blob as a
 * mask) and lift (the cabin redrawn with a 2 px rope). The game's Slope stays. The Trail map button left the strip (the header
 * owns it), so the strip has seven tools.
 */
export type ToolGlyphName = "tree" | "planner" | "skiWay" | "slope" | "lift" | "parts" | "merge" | "bowl" | "shed" | "signs";
export const TOOL_GLYPH: Readonly<Record<ToolGlyphName, string>> = {
  tree: glyphTree,
  planner: glyphPlanner,
  skiWay: glyphSkiWay,
  slope: "Media/Glyphs/Slope.svg",
  lift: glyphLift,
  parts: glyphParts,   // the Lifts family's Parts tile (single stations)
  merge: glyphMerge,
  bowl: glyphBowl,   // the Bowl tool tile's glyph card; drawn nowhere (Bowl is a Mode chip), kept in the glyph set
  shed: glyphShed,   // the Hazards family's glyph card; drawn nowhere (Safety shows the Patrol HQ card), kept in the glyph set
  signs: glyphSigns,   // the Safety family's Signs tile (hand-placed trail signs)
};

/** The Signs dock's kinds (bindings.ts SignToolState.kinds, C# PlacedSignRules.Kinds ids). A difficulty marker shows
 *  its rating icon in color (`img`, the hub's own icons; `wide` = a 24 x 16 box); a hazard sign a mask glyph the stylesheet tints. */
export interface SignKindArt {
  src: string;
  /** A one-color mask (a hazard sign), else a colored icon (a marker). */
  mask: boolean;
  wide: boolean;
}
export const SIGN_KIND_ART: Readonly<Record<string, SignKindArt>> = {
  naGreen: { src: iconGreen, mask: false, wide: false },
  naBlue: { src: iconBlue, mask: false, wide: false },
  naBlack: { src: iconBlack, mask: false, wide: false },
  naDouble: { src: iconDblack, mask: false, wide: true },
  euGreen: { src: iconEuGreen, mask: false, wide: false },
  euBlue: { src: iconEuBlue, mask: false, wide: false },
  euRed: { src: iconEuRed, mask: false, wide: false },
  euBlack: { src: iconEuBlack, mask: false, wide: false },
  euRoute: { src: iconEuRoute, mask: false, wide: false },
  caution: { src: glyphCaution, mask: true, wide: false },
  slow: { src: glyphSlow, mask: true, wide: false },
  merge: { src: glyphSignMerge, mask: true, wide: false },
  rope: { src: glyphRope, mask: true, wide: false },
};

/** The symbols of the cards (cardParts.tsx), masks as the tool glyphs. One symbol has one meaning in the whole hub: guests = everybody who comes, skier =
 *  guests on skis, seat = a seat in a bus or a lodge, wait = time in a line, clock = the length of a ride, town = where the guests live, hill = where they ski. */
export const PIC_GLYPH = {
  guests: "Media/Game/Icons/Tourist.svg", parking: "Media/Game/Icons/Parking.svg", warning: "Media/Glyphs/Warning.svg", star: "Media/Glyphs/RatingStar.svg",
  snow: "Media/Game/Climate/Snow.svg", skier: glyphSkier, seat: glyphSeat, wait: glyphWait, clock: glyphClock, bus: glyphBus, town: glyphTown, hill: glyphHill,
  lodge: glyphLodge, lift: glyphLift, trail: glyphTrail, money: glyphMonthly,
} as const;

/** the park dock's palette glyphs, by PARK_PICKS index (kickers S M L, rail, kinked rail, box, wide box, halfpipe). */
export const PARK_GLYPH: readonly string[] = [glyphKickS, glyphKickM, glyphKickL, glyphRail, glyphRailKink, glyphBox, glyphBoxWide, glyphPipe];

/** The Trails view's row toggles, at the right of every trail row: groomed, snowmaking, night lights. */
export const TRAIL_TOGGLE_GLYPH: Readonly<Record<"groomed" | "guns" | "lights", string>> = { groomed: glyphGroomed, guns: glyphSnowmaking, lights: glyphLights };

/** The table entry of a NAME, or null (unknown: the renderer shows the word form and reports it once). A NAME with "/" is a vanilla
 *  path, as in vanilla text: a translator may reuse a vanilla icon. Its word is the file name. */
export function hubIconOf(name: string): HubIcon | null {
  if (!Object.prototype.hasOwnProperty.call(HUB_ICON, name)) return null;
  const ic = HUB_ICON[name as HubIconName];
  const scheme = gradeScheme$.value;
  return ic.eu && isEuropean(scheme) ? { src: ic.eu, wide: ic.euWide === true, word: schemeEntry(ic.word, scheme, EU_TEXT) } : ic;
}

/**
 * The S0 switch (the in-game spike decides it). Three modes:
 * - "inline": everything on. Icons inside a wrapping sentence use Gameface's inline layout (`<p cohinline>`), unproven inside a cs2/ui
 *   Tooltip portal. Hanging marks and one-line structured rows (the missing lines, the legend) are plain flex rows.
 * - "flex": the inline path off. A sentence with icons shows its word form (today's text); marks and structured rows keep their icons.
 * - "words": every icon off, everything in word form.
 * ICON_MODE is the build default. A test flips it live without a rebuild: in the game's UI console (gameface game_eval)
 * `window.skiResortIconMode = "flex"`. The tooltip body is built when the hub renders, not on hover: let the hub re-render (one sim
 * tick, or close and open it) before you hover again.
 * Why "flex" was the default once: inline layout was fine on size, baseline and wrap, but Gameface drops the leading ASCII space of a text
 * run after an inline element ("andone", "runis"). Why "inline" is the default now: the NBSP pass (hubRules iconInlinePieces) renders those
 * spaces as U+00A0. In game, at text scale 1.0 and 1.25: no glued word, no wrapped line that starts with a space, inside the viewport,
 * no content mutation (Variety, Ski school, Vertical, the Ski School and Ski Patrol Hut tiles).
 */
export type IconMode = "inline" | "flex" | "words";
export const ICON_MODE: IconMode = "inline";

export function iconMode(): IconMode {
  try {
    const v = (window as unknown as Record<string, unknown>).skiResortIconMode;
    return v === "inline" || v === "flex" || v === "words" ? v : ICON_MODE;
  } catch {
    return ICON_MODE;
  }
}
