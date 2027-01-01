/*
 * src/hub/parts.tsx - small building blocks shared by the hub sections.
 * Relies on engine facts of the installed 1.6.2f1 UI bundle (Cities2_Data/Content/Game/UI/index.js / index.css):
 * - PanelSectionRow renders its `left` / `right` slots only when truthy. Never pass a bare 0: pass an element or a non-empty string.
 * - LocalizedNumber is the unit formatter; LocalizedString substitutes {NAME} placeholders also in the fallback.
 * - The stable-width idiom is vanilla's FullWidthDigits.
 * - Use Tooltip, not a Button's `tooltipLabel`, for every hint.
 * - Glyphs are masked.
 * Engine notes: EngineNotes/parts.tsx.md
 */
import { isValidElement, useCallback, useEffect, useMemo, useRef, useState } from "react";
import type { MouseEvent, ReactNode } from "react";
import { useValue } from "cs2/api";
import type { Entity } from "cs2/utils";
import { Button, Tooltip } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit, useLocalization } from "cs2/l10n";
import type { LocStringRenderer, Localization, LocalizedNumberProps, LocalizedStringProps, PropsAreEqual } from "cs2/l10n";
import { LocalizedNumber, LocalizedString } from "../cs2shim";
import { displayUnits$, gradeScheme$, hubTriggers } from "../bindings";
import type { LocEntry } from "../l10n";
import { GLYPH_INFO, columnLength, moneyShort, moneySign, percentTight, unitNbsp } from "./hubRules";
import { EU_TEXT, HUB_FMT } from "./hubText";
import { areaHa, bandShape, euClassShape, imperialMiles, imperialYards, isEuropean, labelMeters, schemeEntry, slopeValue, speed, unitSettingsFor, unpackUnits } from "./units";
import type { DisplayUnits } from "./units";
import { snowVolume } from "./recordRules";
import { IconKey, iconKeyOf } from "./iconKey";
import { CLICK_SOUND } from "./sounds";
import styles from "./hub.module.scss";

/** The resolved unit and slope choices (Options > Lengths and elevation, Weather, Slope; binding displayUnits, units.ts unpackUnits).
 *  Re-renders the caller when one changes. Snow depth has no vanilla format: depthImperial picks whole inches (SNOW_DEPTH_IN). */
export function useUnits(): DisplayUnits {
  return unpackUnits(useValue(displayUnits$));
}

/** The game's clock option: true = 12 hours (TimeFormat.TwelveHours = 1; the enum is not a cs2/l10n runtime export). */
export function twelveHour(loc: Localization | null | undefined): boolean {
  return !!loc && !!loc.unitSettings && loc.unitSettings.timeFormat === 1;
}

/** twelveHour of the game's localization. */
export function useTwelveHour(): boolean {
  return twelveHour(useLocalization());
}

/** Calls `onFall` when `on` goes from true to false (a tool closed by any path). */
export function useFalling(on: boolean, onFall: () => void): void {
  const was = useRef(on);
  useEffect(() => {
    if (was.current && !on) onFall();
    was.current = on;
  }, [on]);
}

/** While `on`, calls `fire` (the latest one passed) once after `ms`: a notice that goes away, an armed button that disarms. The timer
 *  starts again when `on` or a value of `deps` changes, and a change or an unmount clears it. */
export function useResetAfter(on: boolean, fire: () => void, ms: number, deps: readonly unknown[] = []): void {
  const latest = useRef(fire);
  latest.current = fire;
  useEffect(() => {
    if (!on) return undefined;
    const id = window.setTimeout(() => latest.current(), ms);
    return () => window.clearTimeout(id);
  }, [on, ms, ...deps]);
}

/** The localization vanilla's number formatter reads for one unit: the game's, with the unit system (lengths, heights, areas) or the
 *  temperature unit of the mod's Options (units.ts unitSettingsFor). Vanilla formats by loc.unitSettings (installed index.js unit
 *  table reads the unit system and the temperature unit from its loc argument), so a derived object with only unitSettings replaced keeps
 *  every other lookup (Object.create: the prototype is the game's object). Reads the binding's current value (render time, like
 *  stringProps); cached per localization and choice. */
const unitLocCache = new WeakMap<Localization, Map<string, Localization>>();
export function unitLoc(loc: Localization, unit: string): Localization {
  const game = loc && loc.unitSettings;
  if (!game) return loc;
  const settings = unitSettingsFor(game, unit, unpackUnits(displayUnits$.value));
  if (settings === game) return loc;
  const key = settings.unitSystem + "|" + settings.temperatureUnit;
  let byKey = unitLocCache.get(loc);
  if (!byKey) unitLocCache.set(loc, (byKey = new Map()));
  let out = byKey.get(key);
  if (!out) {
    out = Object.create(loc) as Localization;
    Object.defineProperty(out, "unitSettings", { value: settings });
    byKey.set(key, out);
  }
  return out;
}

/** The snow depth number in the shown unit: cm, or whole inches (1 in = 2.54 cm) when `inches` */
export function depthValue(cm: number, inches: boolean): number {
  return inches ? Math.round(cm / 2.54) : cm;
}

/** Vanilla's mile text (Common.VALUE_MILE, its {SIGN} as installed index.js eu: "-", or "+" when signed; never 0 here), for the imperial lengths
 *  from 500 yd that vanilla would still show in yards (units.ts imperialMiles). */
function mileText(loc: Localization, miles: number, signed?: boolean): string {
  const sign = miles < 0 ? "-" : signed ? "+" : "";
  const value = LocalizedNumber.renderString(loc, { value: Math.abs(miles), unit: Unit.FloatSingleFraction });
  return LocalizedString.renderString(loc, { id: "Common.VALUE_MILE", fallback: "{SIGN}{VALUE} mi", args: { SIGN: sign, VALUE: value } });
}

/** Vanilla's yard text (Common.VALUE_YARD, the same {SIGN} rule as mileText) with whole yards, for the imperial lengths under 500 yd
 *  (units.ts imperialYards: vanilla keeps one decimal there). */
function yardText(loc: Localization, yards: number, signed?: boolean): string {
  const sign = yards < 0 ? "-" : signed && yards > 0 ? "+" : "";
  const value = LocalizedNumber.renderString(loc, { value: Math.abs(yards), unit: Unit.Integer });
  return LocalizedString.renderString(loc, { id: "Common.VALUE_YARD", fallback: "{SIGN}{VALUE} yd", args: { SIGN: sign, VALUE: value } });
}

/** The Trails list's length column: miles (imperial) or kilometers, two decimals, one unit for every row (hubRules.columnLength).
 *  Vanilla's mile and kilometer texts and decimal separator; "–" for a bad length. */
function columnLengthText(loc: Localization, m: number, imperial: boolean): string {
  const v = columnLength(m, imperial);
  if (!Number.isFinite(v)) return "–";
  const sep = LocalizedString.renderString(loc, { id: "Common.DECIMAL_SEPARATOR", fallback: ".", args: {} });
  const value = v.toFixed(2).replace(".", sep || ".");
  return LocalizedString.renderString(loc, imperial
    ? { id: "Common.VALUE_MILE", fallback: "{SIGN}{VALUE} mi", args: { SIGN: "", VALUE: value } }
    : { id: "Common.VALUE_KILOMETER", fallback: "{SIGN}{VALUE} km", args: { SIGN: "", VALUE: value } });
}

/** The Trails list's length cell (columnLengthText), with the number-unit space as U+00A0. */
export function ColumnLength({ m }: { m: number }): JSX.Element {
  const loc = useLocalization();
  const imperial = unpackUnits(useValue(displayUnits$)).lengthImperial;   // re-renders when the unit choice changes
  return <>{unitNbsp(columnLengthText(loc, m, imperial))}</>;
}

/** THE number render of the hub: vanilla's formatter on unitLoc, except the imperial lengths: whole yards under 500 yd (yardText) and
 *  miles from 500 yd (mileText), and percentages: "60%", never vanilla's "60 %" (hubRules.percentTight). */
function renderNumber(loc: Localization, p: LocalizedNumberProps): string {
  return percentTight(renderNumberRaw(loc, p));
}

function renderNumberRaw(loc: Localization, p: LocalizedNumberProps): string {
  if (p.unit === Unit.Length && typeof p.value === "number") {
    const imperial = unpackUnits(displayUnits$.value).lengthImperial;
    const miles = imperialMiles(p.value, imperial);
    if (Number.isFinite(miles)) return mileText(loc, miles, p.signed);
    const yards = imperialYards(p.value, imperial);
    if (Number.isFinite(yards)) return yardText(loc, yards, p.signed);
  }
  return LocalizedNumber.renderString(unitLoc(loc, p.unit as string), p);
}

/** LocalizedNumber's text with the number-unit space as U+00A0 (hubRules unitNbsp): vanilla writes "376 m" with an ASCII space. A
 *  LocComponent renders exactly its renderString in a fragment (installed index.js@434221 createLocComponent), so this is the same
 *  text node with one character changed. */
function NumText({ value, unit, signed }: { value: number; unit: Unit; signed?: boolean }): JSX.Element {
  const loc = useLocalization();
  useValue(displayUnits$);   // re-render when a unit choice changes (unitLoc reads it)
  return <>{unitNbsp(renderNumber(loc, { value, unit, signed }))}</>;
}

/** LocalizedNumber in the mod's unit choices: the same renderString on unitLoc. A LocComponent, so it may be a <LocText> argument. */
const renderUnitNumber: LocStringRenderer<LocalizedNumberProps> = (loc, p) => renderNumber(loc, p);
const unitNumberPropsEqual: PropsAreEqual<LocalizedNumberProps> = (a, b) => LocalizedNumber.propsAreEqual(a, b);
function UnitNumberView(p: LocalizedNumberProps): JSX.Element {
  const loc = useLocalization();
  useValue(displayUnits$);
  return <>{renderUnitNumber(loc, p)}</>;
}
const UnitNumber = Object.assign(UnitNumberView, { renderString: renderUnitNumber, propsAreEqual: unitNumberPropsEqual });

/** A number with its unit. A value that is not finite shows "–" (never "NaN m"). */
export function Num({ value, unit, signed }: { value: number; unit: Unit; signed?: boolean }): JSX.Element {
  if (typeof value !== "number" || !Number.isFinite(value)) return <span>{"–"}</span>;
  return <NumText value={value} unit={unit} signed={signed} />;
}

type LocTextProps = { entry: LocEntry; args: Record<string, string | JSX.Element> };

/** The run grading reads the binding's current value here (renderString runs outside a component); LocTextView subscribes. */
function stringProps(p: LocTextProps): LocalizedStringProps {
  const e = schemeEntry(p.entry, gradeScheme$.value, EU_TEXT);
  return { id: e[0], fallback: e[1], args: p.args };
}

/** LocalizedString's own text (its component renders exactly its renderString, index.js@434221), with every number kept on one line
 *  with its unit (hubRules unitNbsp, render time only: the locale string stays ASCII). */
function LocTextView(p: LocTextProps): JSX.Element {
  const loc = useLocalization();
  useValue(gradeScheme$);   // re-render when the run grading changes (stringProps reads it)
  useValue(displayUnits$);   // and when a unit choice changes (its number arguments read it, unitLoc)
  return <>{renderLocText(loc, p)}</>;
}

const renderLocText: LocStringRenderer<LocTextProps> = (loc, p) => unitNbsp(LocalizedString.renderString(loc, stringProps(p)));
const locTextPropsEqual: PropsAreEqual<LocTextProps> = (a, b) => LocalizedString.propsAreEqual(stringProps(a), stringProps(b));

/** A placeholder entry ("... {N} ...") rendered through LocalizedString with its arguments.
 *  The only way to render an entry of HUB_FMT (src/l10n.ts header, gate rule 5). It may also be an argument of another LocText.
 *  The game turns an element argument into text through its type's renderString (index.js renderLocElement). Any other
 *  component prints "[name/]" (the Guests view showed "Car spaces at [_i/]" for a numbered lodge). So LocText carries
 *  LocalizedString's renderString and propsAreEqual. */
export const LocText = Object.assign(LocTextView, { renderString: renderLocText, propsAreEqual: locTextPropsEqual });

/** Join class names, skipping false/undefined (the gate allows only react) */
export function cx(...names: Array<string | false | null | undefined>): string {
  let out = "";
  for (const n of names) if (n) out = out ? `${out} ${n}` : n;
  return out;
}

/** A prefab icon (assetdb:// URL). If the image fails to load, a neutral CSS square is drawn instead. */
export function AssetIcon({ src, className }: { src: string; className: string }): JSX.Element {
  const [failed, setFailed] = useState(false);
  if (failed) return <div className={cx(className, styles.iconFallback)} />;
  return <img src={src} className={className} onError={() => setFailed(true)} />;
}

/**
 * A game glyph (Media/Glyphs/*.svg) drawn as a mask, colored by `className`'s background. A path with a space (vanilla's
 * "Media/Tools/Net Tool/...", hubIcons TOOL_GLYPH) is quoted: an unquoted url() with a space is invalid CSS. Every other path keeps the
 * unquoted form that vanilla's TintedIcon writes (index.js tinted-icon.tsx).
 */
export function Glyph({ src, className }: { src: string; className?: string }): JSX.Element {
  return <div className={cx(styles.glyph, className)} style={{ maskImage: src.indexOf(" ") >= 0 ? `url("${src}")` : `url(${src})` }} />;
}

/**
 * Wraps `child` in a cs2/ui Tooltip when `tip` is set. The child must be ONE host element (<div>) or a cs2/ui component,
 * not one of our own function components. Reason: the Tooltip attaches its mouse listeners through DOMNodeModifier (installed
 * index.js@529099 `Su`). DOMNodeModifier clones a host element with a merged ref (DOMNodeProvider `ju`). It hands a function
 * component the ref only through DOMNodeContext, which our components do not read. A memo component gets the ref by
 * cloneElement and drops it. So a component that needs a tooltip takes a `tip` prop and puts the Tip around its own
 * root div (InfoLine, SubLine, FlexBar).
 * A body that shows icon images gets the icon key under it (iconKey.tsx): the legend at the point of use.
 * `up`: the balloon opens above its control, used by the build strip's tools so it does not cover the strip's tiles and status line,
 * the things the player reads next.
 * `off` keeps the Tooltip around the child with its balloon disabled (cs2/ui Tooltip `disabled`). A control whose tip comes and goes
 * passes the tip always and `off` instead: dropping the wrapper would remount the child (AreaNameButton when the area list opens).
 */
export function Tip({ tip, children, up, off }: { tip?: ReactNode; children: JSX.Element; up?: boolean; off?: boolean }): JSX.Element {
  if (tip === undefined || tip === null || tip === "" || tip === false) return children;
  const keyRows = iconKeyOf(tip);
  const body = keyRows.length ? <div className={styles.tipStack}>{tip}<IconKey rows={keyRows} /></div> : tip;
  return up ? <Tooltip tooltip={body} direction="up" disabled={off || undefined}>{children}</Tooltip> : <Tooltip tooltip={body} disabled={off || undefined}>{children}</Tooltip>;
}

/** One tooltip line: a plain text, ONE element (a <LocText>: one text node), or a label (a string or ONE <LocText>) with a value */
export type TipLine = string | JSX.Element | { label: string | JSX.Element; value: ReactNode } | false | null | undefined;

export function isPair(l: string | JSX.Element | { label: string | JSX.Element; value: ReactNode }): l is { label: string | JSX.Element; value: ReactNode } {
  return typeof l === "object" && l !== null && !isValidElement(l) && "label" in l;
}

/** Multi-line tooltip body. The first line is the title. Empty entries are skipped. */
export function TipLines({ lines }: { lines: ReadonlyArray<TipLine> }): JSX.Element {
  const shown = lines.filter((l) => !!l) as Array<string | JSX.Element | { label: string | JSX.Element; value: ReactNode }>;
  return (
    <div className={styles.tipLines}>
      {shown.map((line, i) => {
        const cls = i === 0 ? styles.tipTitle : styles.tipLine;
        if (!isPair(line)) return <div key={i} className={cls}>{line}</div>;
        return (
          <div key={i} className={cx(cls, styles.tipPair)}>
            <div className={styles.tipLabel}>{line.label}</div>
            <div className={styles.tipValue}>{line.value}</div>
          </div>
        );
      })}
    </div>
  );
}

/**
 * A cell as wide as the widest of `samples` (plus its own content), so nothing beside it moves when the content
 * changes. The samples are blind children (height 0, hidden, nowrap, no pointer events). `align` is where the visible
 * content sits.
 */
export function StableWidth({ samples, align, className, children }: {
  /** Strings, or one-text-node elements such as a <LocText> ("{MONTH}: {N}" for every month) */
  samples: readonly ReactNode[] | null;
  align?: "start" | "center" | "end";
  className?: string;
  children: ReactNode;
}): JSX.Element {
  const alignCls = align === "end" ? styles.stableEnd : align === "center" ? styles.stableCenter : styles.stableStart;
  return (
    <div className={cx(styles.stable, alignCls, className)}>
      <div className={styles.stableValue}>{children}</div>
      {samples && samples.map((s, i) => <div key={i} className={styles.blind}>{s}</div>)}
    </div>
  );
}

/** The width samples of the number columns. If ok=false, renderString threw, and the cells fall back to em min-widths. */
export interface NumberSamples {
  ok: boolean;
  length: readonly string[];
  height: readonly string[];
  area: readonly string[];
  percent: readonly string[];
  /** Two-digit counts (legend). */
  count2: readonly string[];
  /** Signed money up to 6 digits (Guests / Money columns) */
  money: readonly string[];
  /** Counts up to 5 digits (Guests columns, guest bars) */
  count: readonly string[];
}

const NO_SAMPLES: NumberSamples = { ok: false, length: [], height: [], area: [], percent: [], count2: ["00"], money: ["-000,000"], count: ["00,000"] };

/** Digits -> "0" (vanilla FullWidthDigits takes '0' as the widest digit. This is unverified for Overpass / Noto Sans) */
function zeroDigits(s: string): string {
  return s.replace(/[0-9]/g, "0");
}

/**
 * Calls `LocalizedNumber.renderString(loc, {value, unit})` on the widest plausible values and zeroes the digits. The result
 * is memoized on the localization context. Samples:
 * - length: 457 m (the widest yards, 500 yd), 999 m, 1,608 m (vanilla's yard/mile switch) and 99,900 m ("99.9 km": 99,000 would print
 *   "99 km")
 * - height: 999 and 2,999 m (real drops are below 3 km)
 * - area: 99,999 m^2 and 9,900,000 m^2
 * - percent: 199
 */
export function useNumberSamples(): NumberSamples {
  const loc = useLocalization();
  const units = useValue(displayUnits$);   // the samples follow the unit choices (unitLoc)
  return useMemo(() => {
    try {
      if (typeof LocalizedNumber.renderString !== "function") return NO_SAMPLES;
      const r = (value: number, unit: Unit, signed?: boolean): string => zeroDigits(String(renderNumber(loc, { value, unit, signed })));
      const uniq = (xs: string[]): string[] => xs.filter((x, i) => xs.indexOf(x) === i);
      return {
        ok: true,
        // the Trails list's length column (ColumnLength): "00.00 km" / "0.00 mi" up to a 15 km trail
        length: [zeroDigits(unitNbsp(columnLengthText(loc, 15000, unpackUnits(units).lengthImperial)))],
        height: uniq([r(999, Unit.Height), r(2999, Unit.Height)]),
        area: uniq([r(99999, Unit.Area), r(9900000, Unit.Area)]),
        percent: [r(199, Unit.Percentage)],
        count2: ["00"],
        money: uniq([r(-999999, Unit.Money, true), r(999999, Unit.Money, true)]),
        count: [r(99999, Unit.Integer)],
      };
    } catch {
      return NO_SAMPLES;
    }
  }, [loc, units]);
}

export type SampleKind = "length" | "height" | "area";

/**
 * A right-aligned number cell of a list column. Every cell of a column, rows and header label alike, carries the same
 * blinds, so all cells resolve to the same width and the columns line up.
 */
export function NumCell({ samples, kind, fallbackClass, className, children }: {
  samples: NumberSamples;
  kind: SampleKind;
  /** The em min-width class, used only when samples.ok is false */
  fallbackClass: string;
  className?: string;
  children: ReactNode;
}): JSX.Element {
  return (
    <div className={cx(styles.num, !samples.ok && fallbackClass, className)}>
      <StableWidth samples={samples.ok ? samples[kind] : null} align="end">{children}</StableWidth>
    </div>
  );
}

/**
 * Difficulty marker: CSS shapes in em, outlines with border longhands. Flat = hollow gray circle, green circle, blue
 * square, black diamond (rotated square with a light outline), double black = two diamonds, pending (-1) = hollow at
 * 0.4 opacity, cannot be rated (-2) = a hollow circle in the warning color. European grading: green,
 * blue, red and black discs by the class of the band and the crux, and an orange diamond for the ski route.
 */
export function BandMarker({ band, gradePct, euClass, catTrack }: {
  band: number;
  /** a cat track (a way, a promenade): the cat-track bar, never a difficulty disc */
  catTrack?: boolean;
  /** The run's crux, %: European grading splits the Green band into green and blue by it (units.ts euClassOf). Left out = both discs. */
  gradePct?: number;
  /** A European class to show as is (the legend), in place of the band. */
  euClass?: number;
}): JSX.Element {
  const scheme = useValue(gradeScheme$);
  if (catTrack) return <div className={styles.bandMarker}><div className={styles.bandCatTrack} /></div>;
  let inner: JSX.Element;
  switch (euClass !== undefined && isEuropean(scheme) ? euClassShape(euClass) : bandShape(band, scheme, gradePct)) {
    case "flat": inner = <div className={cx(styles.bandShape, styles.bandFlat)} />; break;
    case "green": inner = <div className={cx(styles.bandShape, styles.bandGreen)} />; break;
    case "blue": inner = <div className={cx(styles.bandShape, styles.bandBlue)} />; break;
    case "black": inner = <div className={cx(styles.bandShape, styles.bandBlack)} />; break;
    case "dblack":
      inner = (
        <>
          <div className={cx(styles.bandShape, styles.bandBlack, styles.bandSmall)} />
          <div className={cx(styles.bandShape, styles.bandBlack, styles.bandSmall, styles.bandSecond)} />
        </>
      );
      break;
    case "euGreen": inner = <div className={cx(styles.bandShape, styles.bandEuGreen)} />; break;
    case "euBlue": inner = <div className={cx(styles.bandShape, styles.bandEuBlue)} />; break;
    case "euGreenBlue":
      inner = (
        <>
          <div className={cx(styles.bandShape, styles.bandEuGreen, styles.bandSmall)} />
          <div className={cx(styles.bandShape, styles.bandEuBlue, styles.bandSmall, styles.bandSecond)} />
        </>
      );
      break;
    case "euRed": inner = <div className={cx(styles.bandShape, styles.bandEuRed)} />; break;
    case "euBlack": inner = <div className={cx(styles.bandShape, styles.bandEuBlack)} />; break;
    case "euRoute": inner = <div className={cx(styles.bandShape, styles.bandEuRoute)} />; break;
    case "unrateable": inner = <div className={cx(styles.bandShape, styles.bandUnrateable)} />; break;
    default: inner = <div className={cx(styles.bandShape, styles.bandPending)} />; break;
  }
  return <div className={styles.bandMarker}>{inner}</div>;
}


/**
 * A number as a <LocText> ARGUMENT. LocalizedString renders an argument through renderLocElement (installed
 * index.js@433704 `mc`). A LocComponent (LocalizedNumber) becomes its string, a plain string stays, and any other
 * element prints "[Name/]". So never pass <Num/> as an argument. A value that is not finite, or is negative when
 * `minusIsUnknown`, gives "–". The function applies `signed` only to a non-zero value, because the game prints a signed 0
 * as "±" (index.js@509409 `ed`).
 */
export function numArg(value: number, unit: Unit, signed?: boolean, minusIsUnknown = true): JSX.Element | string {
  if (typeof value !== "number" || !Number.isFinite(value) || (minusIsUnknown && value < 0 && !signed)) return "–";
  return <UnitNumber value={value} unit={unit} signed={!!signed && value !== 0} />;
}

/** Moved earth as a <LocText> argument, m³ or yd³ with three digits that count. The game's own volume unit reads gallons. `feet`: useUnits().lengthImperial. */
export function volumeArg(m3: number, feet: boolean): JSX.Element {
  const N = numArg(snowVolume(m3, feet), Unit.Integer);
  return feet ? <LocText entry={HUB_FMT.cubicYards} args={{ N }} /> : <LocText entry={HUB_FMT.cubicMeters} args={{ N }} />;
}

/** A planner length or height in meters as a <LocText> argument, rounded as the planner's map labels round it (units.ts labelMeters):
 *  never a whole-meter value converted to feet. `imperial`: useUnits().lengthImperial. */
export function meterArg(m: number, unit: Unit.Length | Unit.Height, imperial: boolean): JSX.Element | string {
  return numArg(labelMeters(m, imperial), unit);
}

/** A percent grade (25 = 25 %) as the shown slope, a value or a <LocText> argument: degrees with one decimal (Unit.Angle), or whole
 *  percent grade (Unit.Percentage) under Options > Slope > Percent. Unknown (negative) gives "–". */
export function slopeArg(pct: number, u: DisplayUnits): JSX.Element | string {
  return numArg(slopeValue(pct, u.slopePercent), u.slopePercent ? Unit.Percentage : Unit.Angle);
}

/** "{N} of {TOTAL}" */
export function ofTotal(N: JSX.Element | string, TOTAL: JSX.Element | string): JSX.Element {
  return <LocText entry={HUB_FMT.todayOfTotal} args={{ N, TOTAL }} />;
}

/** An area in hectares as a value or a <LocText> argument: "3.2 ha", or "7.9 acres" when `imperial` (DisplayUnits.lengthImperial;
 *  vanilla's own area unit would show m² / ft² for a run). Unknown (negative, missing) gives "–". */
export function areaArg(ha: number | undefined, imperial: boolean): JSX.Element | string {
  const v = ha ?? -1;
  if (typeof v !== "number" || !Number.isFinite(v) || v < 0) return "–";
  const HA = numArg(areaHa(v, imperial), Unit.FloatSingleFraction);
  // "1 acre", never "1 acres" (the number as shown, one decimal)
  const one = imperial && Math.round(areaHa(v, true) * 10) === 10;
  if (!imperial) return <LocText entry={HUB_FMT.areaHa} args={{ HA }} />;
  return one ? <LocText entry={HUB_FMT.areaAcre} args={{ HA }} /> : <LocText entry={HUB_FMT.areaAcres} args={{ HA }} />;
}

/** A lift's line speed as a <LocText> argument: "5 m/s", or "984 ft/min" when `imperial` (DisplayUnits.lengthImperial; US lifts quote
 *  ft/min, vanilla has no speed unit). Not positive gives "–". */
export function speedArg(mps: number, imperial: boolean): JSX.Element | string {
  if (typeof mps !== "number" || !Number.isFinite(mps) || mps <= 0) return "–";
  const N = numArg(speed(mps, imperial), imperial ? Unit.Integer : Unit.FloatSingleFraction);
  return imperial ? <LocText entry={HUB_FMT.speedFpm} args={{ N }} /> : <LocText entry={HUB_FMT.speedMps} args={{ N }} />;
}

/** The short money form of a large amount ("+¢1.2M", "-¢123M"): the game's own parts. Unit.IntegerRounded writes the number with the locale's
 *  k / M word (Common.VALUE_THOUSAND / VALUE_MILLION), Common.VALUE_MONEY wraps it with the currency mark (the {SIGN} rule is
 *  hubRules.moneySign, as mileText's). Used by the Finances tile above hubRules.MONEY_SHORT_FROM. */
function shortMoneyText(loc: Localization, value: number, signed: boolean): string {
  const n = LocalizedNumber.renderString(loc, { value: Math.abs(value), unit: Unit.IntegerRounded });
  return LocalizedString.renderString(loc, { id: "Common.VALUE_MONEY", fallback: "{SIGN}{VALUE}", args: { SIGN: moneySign(value, signed), VALUE: n } });
}

/** A money amount for a tight slot: the full number, or the short form from hubRules.MONEY_SHORT_FROM. */
export function ShortMoney({ value, signed }: { value: number; signed?: boolean }): JSX.Element {
  const loc = useLocalization();
  if (typeof value !== "number" || !Number.isFinite(value)) return <span>{"–"}</span>;
  if (!moneyShort(value)) return <NumText value={value} unit={Unit.Money} signed={!!signed && value !== 0} />;
  return <>{shortMoneyText(loc, value, !!signed)}</>;
}

/** A display number (not an argument): like Num, with the signed-zero rule of numArg */
export function SignedNum({ value, unit }: { value: number; unit: Unit }): JSX.Element {
  if (typeof value !== "number" || !Number.isFinite(value)) return <span>{"–"}</span>;
  return <NumText value={value} unit={unit} signed={value !== 0} />;
}

/** A net result that stands as a headline: green for a profit, red for a loss, on every page. Tooltips and change columns use SignedNum. */
export function NetNum({ value }: { value: number }): JSX.Element {
  const n = Math.round(value);
  return <span className={n > 0 ? styles.scoreGood : n < 0 ? styles.scoreBad : undefined}><SignedNum value={n} unit={Unit.Money} /></span>;
}

/** The "≈" / "…" slot before a value (fixed width, and an empty slot keeps its width) */
export function MarkSlot({ mark }: { mark: "≈" | "…" | null }): JSX.Element {
  return <div className={styles.markSlot}>{mark ?? ""}</div>;
}

/** One label / value row with the vanilla InfoRow metrics (28.2 / 39.7 / 47.3 rem at 100 / 130 / 150 %) */
export function InfoLine({ label, value, tip, mark, header, sub, total, info, flag, flagDim, flagShapes, op, className }: {
  label: string | JSX.Element;
  value?: ReactNode;
  tip?: ReactNode;
  /** Render the "≈" slot. null = an empty slot of the same width. undefined = no slot. */
  mark?: "≈" | "…" | null;
  header?: boolean;
  sub?: boolean;
  /** A section's total (the Attraction result row). Label and value in bold, the label in the text color
   *  (DESIGN-SYSTEM section 2: bold marks a total). */
  total?: boolean;
  /** A dim Info glyph right after the label text (not at the row end, where it would push the value column). The row's
   *  `tip` carries the notes. The label is then a flex row [text (shrinks, ellipsis) | glyph | rest], never inline-block
   *  (unproven in Gameface). */
  info?: boolean;
  /** A row whose 0 has a cause says it after the label: the problem band's Warning glyph + a short warning-colored word
   *  ("No ski school"), instead of a tooltip sentence. Same flex box as `info`. */
  flag?: string;
  /** The flag is a state, not a fault ("No run counts yet"): the dim Info glyph and dim text */
  flagDim?: boolean;
  /** A flag drawn as shapes instead of a word (icon scheme: the Variety row's missing ratings, BandMarker elements). Same flex box as
   *  `flag`: the Warning glyph, then the shapes. The row stays one text node (the label). */
  flagShapes?: ReactNode;
  /** The receipt term's operator ("+", "×") in a fixed-width cell before the label, so the terms read as the equation they
   *  are. Symbols only (nothing to translate). */
  op?: string;
  /** An extra class on the row (a pager marker, fit.tsx keepTailClass). */
  className?: string;
}): JSX.Element {
  return (
    <Tip tip={tip}>
      <div className={cx(styles.infoLine, header && styles.infoHeader, sub && styles.infoSub, total && styles.infoTotal, className)}>
        {op !== undefined && <div className={styles.infoOp}>{op}</div>}
        {flag || flagShapes ? (
          <div className={styles.infoLabelBox}>
            <div className={styles.infoLabelText}>{label}</div>
            {flagDim
              ? <Glyph src={GLYPH_INFO} className={cx(styles.infoMark, styles.glyphDimTone)} />
              : <Glyph src="Media/Glyphs/Warning.svg" className={cx(styles.infoMark, styles.glyphWarnTone)} />}
            {flagShapes
              ? <div className={styles.flagShapes}>{flagShapes}</div>
              : <div className={cx(styles.flagText, flagDim && styles.flagTextDim)}>{flag}</div>}
          </div>
        ) : info ? (
          <div className={styles.infoLabelBox}>
            <div className={styles.infoLabelText}>{label}</div>
            <Glyph src={GLYPH_INFO} className={cx(styles.infoMark, styles.glyphDimTone)} />
          </div>
        ) : (
          <div className={styles.infoLabel}>{label}</div>
        )}
        {mark !== undefined && <MarkSlot mark={mark} />}
        {value !== undefined && <div className={styles.infoValue}>{value}</div>}
      </div>
    </Tip>
  );
}

/** A name that goes somewhere (a trail, a lift, a person): the accent color. A long one is cut. */
export function NameButton({ name, onSelect }: { name: string | JSX.Element; onSelect: () => void }): JSX.Element {
  return (
    <Button focusKey={FOCUS_DISABLED} theme={{ button: styles.nameButton }} onSelect={onSelect}>
      <div className={styles.infoValueName}>{name}</div>
    </Button>
  );
}

/** A dim XS sub-line under a receipt row (one text node: a string or one <LocText>) */
export function SubLine({ children, tip }: { children: string | JSX.Element; tip?: ReactNode }): JSX.Element {
  return (
    <Tip tip={tip}>
      <div className={styles.subLine}>{children}</div>
    </Tip>
  );
}

/** A row that opens in place has its arrow at the end, down or up. A row that goes to a page has one to the right. */
export const GLYPH_MAP = "Media/Game/Icons/MapMarker.svg";
export const GLYPH_MORE = "Media/Glyphs/ThickStrokeArrowDown.svg";
export const GLYPH_LESS = "Media/Glyphs/ThickStrokeArrowUp.svg";

export function Divider(): JSX.Element {
  return <div className={styles.divider} />;
}

/** A marker row, no height, that starts a named part of a paged view. The pager's forward button shows
 *  the name of the part the next page starts in (fit.tsx, hubRules.nextPageTitleRow). Put it before the part's divider, so a page that
 *  starts at that divider gets the part's name. `name` = a PAGE_NAME text (1 to 3 words, no months, numbers or area names). */
export function PagePart({ name }: { name: string }): JSX.Element {
  return <div className={styles.pagePart} data-page-title={name} />;
}

/** The half-filled caution dot of the run and lift rows (icon scheme): a patchy run, a lift without power. It matches the patchy icon of
 *  hub text, and it differs from the filled dot by shape, not by color alone. CSS only (hub.module.scss .liftDotHalf*). */
export function HalfDot(): JSX.Element {
  return (
    <div className={cx(styles.liftDot, styles.liftDotRing, styles.liftRingWarn, styles.liftDotHalf)}>
      <div className={styles.liftDotHalfClip}>
        <div className={styles.liftDotHalfDisc} />
      </div>
    </div>
  );
}

/** A bar of integer flex-grow parts (the proven difficulty-bar technique). The bar does not draw 0 parts.
 *  `tip` is the bar's tooltip, attached to its own root div (see Tip). */
export function FlexBar({ parts, className, tip }: {
  parts: ReadonlyArray<{ grow: number; className: string }>;
  className: string;
  tip?: ReactNode;
}): JSX.Element {
  return (
    <Tip tip={tip}>
      <div className={className}>
        {parts.map((p, i) => (p.grow > 0 ? <div key={i} className={cx(styles.barPart, p.className)} style={{ flexGrow: Math.round(p.grow) }} /> : null))}
      </div>
    </Tip>
  );
}

export function CheckBox({ on }: { on: boolean }): JSX.Element {
  return (
    <div className={cx(styles.checkBox, on && styles.checkBoxOn)}>
      {on && <Glyph src="Media/Glyphs/Checkmark.svg" className={styles.checkGlyph} />}
    </div>
  );
}

/** The header buttons' guard (HubHeader noDrag, the vanilla close button's own, index.js@686490). On the pen,
*  preventDefault keeps the input focused. So a second click closes the field through the toggle (the unmount commits,
*  RenameField header). The alternative is a blur that commits, re-renders and lets the click land elsewhere. */
export function keepFocus(e: MouseEvent): void {
  e.preventDefault();
  e.stopPropagation();
}

/** A list row's two click targets (the lift and run rows): the fly part, a Button in its Tip that calls onPick, and the pen beside it,
 *  never nested. While the row renames, the fly part is a plain div (an <input> is never inside a <button>) and `tip` is not read. */
export function RowShell({ renaming, flyClass, tip, onPick, penLines, onPen, children, extra }: {
  renaming: boolean; flyClass: string; tip: ReactNode; onPick: () => void; penLines: ReadonlyArray<TipLine>; onPen: () => void; children: ReactNode;
  /** The row's own controls between the fly part and the pen (the trail row's toggles), siblings, never nested. */
  extra?: ReactNode;
}): JSX.Element {
  return (
    <>
      {renaming ? (
        <div className={flyClass}>{children}</div>
      ) : (
        <Tip tip={tip}>
          <Button focusKey={FOCUS_DISABLED} theme={{ button: flyClass }} onSelect={onPick}>
            {children}
          </Button>
        </Tip>
      )}
      {extra}
      <Tip tip={<TipLines lines={penLines} />}>
        <Button
          focusKey={FOCUS_DISABLED}
          variant="icon"
          src="Media/Glyphs/Pen.svg"
          tinted
          className={styles.rowPen}
          onMouseDown={keepFocus}
          onSelect={onPen}
        />
      </Tip>
    </>
  );
}

/** A list's rename state: the id (idOf) of the row whose name field is open, and its rows' stable callbacks. The pen toggles the field,
 *  a commit closes it and sends rename(row.entity, text). `idOf` must be stable (a module function). */
export function useRowRename<R extends { entity: Entity }>(idOf: (row: R) => string): {
  renaming: string | null; onPen: (row: R) => void; onRename: (row: R, text: string) => void; onRenameClose: () => void;
} {
  const [renaming, setRenaming] = useState<string | null>(null);
  const onPen = useCallback((row: R) => {
    const id = idOf(row);
    setRenaming((r) => (r === id ? null : id));
  }, []);
  const onRename = useCallback((row: R, text: string) => {
    setRenaming(null);
    hubTriggers.rename(row.entity, text);
  }, []);
  const onRenameClose = useCallback(() => setRenaming(null), []);
  return { renaming, onPen, onRename, onRenameClose };
}

/** Delete of a picked trail (deleteTrail), an old cat track (deleteCatTrack) or a lift (deleteLift).
 *  The first click arms (red, the label asks again). The second click calls onDelete. 4 s disarm. A plain two-click confirm: the hub
 *  has no modal confirm. `lines` = the tooltip. `labels` = the button's word, the armed one. It is as wide as the longer one, so it stays under the mouse. Always visible, never .rowPen. */
export function DeleteButton({ labels, lines, armed, setArmed, onDelete }: {
  labels: readonly [string, string]; lines: readonly TipLine[]; armed: boolean; setArmed: (on: boolean) => void; onDelete: () => void;
}): JSX.Element {
  useResetAfter(armed, () => setArmed(false), 4000);
  return (
    <Tip tip={<TipLines lines={[...lines]} />}>
      <Button
        focusKey={FOCUS_DISABLED}
        variant="flat"
        className={cx(styles.segButton, armed && styles.deleteArmed)}
        onSelect={() => {
          if (!armed) {
            setArmed(true);
            return;
          }
          setArmed(false);
          onDelete();
        }}
      >
        <StableWidth samples={labels} align="center">{armed ? labels[1] : labels[0]}</StableWidth>
      </Button>
    </Tip>
  );
}

/** The mark at the end of a row that opens something: the map pin flies the camera to a place, the arrow opens a hub page. */
export function GoMark({ open, map }: { open: boolean; map: boolean }): JSX.Element {
  return (
    <div className={styles.lookGo}>
      {open && <Glyph src={map ? GLYPH_MAP : "Media/Glyphs/ThickStrokeArrowRight.svg"} className={map ? styles.lookPin : styles.lookGoGlyph} />}
    </div>
  );
}

export function Act({ label, tip, on, disabled, onSelect, next }: {
  label: string; tip?: ReactNode; on?: boolean; disabled?: boolean; onSelect: () => void; next?: boolean;
}): JSX.Element {
  return (
    <Tip tip={tip}>
      <Button
        focusKey={FOCUS_DISABLED}
        variant="flat"
        className={cx(styles.segButton, next && styles.segButtonNext, on && styles.buttonOn)}
        disabled={!!disabled}
        selected={!!on}
        onSelect={onSelect}
      >
        {label}
      </Button>
    </Tip>
  );
}

/* An on / off feature: a check box and its label, the plan rows' idiom. The button
   has its own Tip, like Act. */
export function ToggleAct({ label, tip, on, disabled, onSelect }: {
  label: string; tip?: ReactNode; on: boolean; disabled?: boolean; onSelect: () => void;
}): JSX.Element {
  return (
    <Tip tip={tip}>
      <Button focusKey={FOCUS_DISABLED} theme={{ button: styles.toggleAct }} disabled={!!disabled} selected={on} selectSound={CLICK_SOUND.toggle} onSelect={onSelect}>
        <CheckBox on={on} />
        <div className={styles.toggleLabel}>{label}</div>
      </Button>
    </Tip>
  );
}

export function Caption({ text }: { text: string }): JSX.Element {
  return <div className={styles.quickCaption}>{text}</div>;
}

/** A game notification icon (<img>). On a load error it shows the masked Warning glyph. */
export function NotifIcon({ src, className }: { src: string; className: string }): JSX.Element {
  const [failed, setFailed] = useState(false);
  if (failed) return <Glyph src="Media/Glyphs/Warning.svg" className={cx(className, styles.glyphWarnTone)} />;
  return <img src={src} className={className} onError={() => setFailed(true)} />;
}
