/*
 * src/hub/TrailCard.tsx - the card of the picked trail: its slope, a bar of the snow and one of the grooming, what is wrong, and every figure
 * in a fold. RunPropControls.tsx draws the title above it and the Settings fold below it.
 * The slope is one fixed drawing with the trail's own numbers, not its side view.
 * Engine notes: EngineNotes/RunList.tsx.md
 */
import type { ReactNode } from "react";
import { Unit } from "cs2/l10n";
import { useValue } from "cs2/api";
import { OPEN_STATE, RUN_GROOM_WHY, RUN_HAZARD, RUN_KIND, STAR_NEED, TRAIL_KIND, gradeScheme$ } from "../bindings";
import type { RunLive, RunRow } from "../bindings";
import { useT } from "../l10n";
import { isRunKind } from "./buildItems";
import { FiguresFold, IconLine, Lever, Meter, MeterFill, MeterMark, Problem, StarRow } from "./cardParts";
import { LEVEL_COLOR, PIC_COLOR, trailSnowBar } from "./cardRules";
import { PIC_GLYPH, TRAIL_TOGGLE_GLYPH } from "./hubIcons";
import { TRAIL_OPEN_SHARE_PCT, hectares, isCatTrackRow, trailHazardShown } from "./hubRules";
import { HUB_FMT, HUB_LOC, bandEntry, runFeaturesEntry } from "./hubText";
import { LoadLine } from "./LoadRow";
import { BandMarker, ColumnLength, Glyph, InfoLine, LocText, Num, StableWidth, Tip, TipLines, areaArg, cx, numArg, slopeArg, useTwelveHour, useUnits } from "./parts";
import { trailState } from "./RunList";
import type { StarGain } from "./starRules";
import { bandShape } from "./units";
import styles from "./hub.module.scss";

export interface TrailCardProps {
  row: RunRow;
  live: RunLive | undefined;
  /** Name of the lift that serves the trail, or undefined. */
  liftName: string | undefined;
  gating: boolean;
  /** hubRules.trailNightMin */
  night: number;
  /** hubRules.closedTrailsStay */
  closedSeason?: boolean;
  /** What one more trail does for the next star. */
  gain: StarGain | null;
  /** The problems of its terrain park. */
  more?: ReactNode;
}

/** The state with its share, or the share alone while something else keeps the trail shut. */
function snowWord(word: number, PCT: JSX.Element | string): JSX.Element | string {
  return word === OPEN_STATE.Open ? <LocText entry={HUB_FMT.trailBarOpen} args={{ PCT }} /> : word === OPEN_STATE.Partly ? <LocText entry={HUB_FMT.trailBarPatchy} args={{ PCT }} />
    : word === OPEN_STATE.Closed ? <LocText entry={HUB_FMT.trailBarClosed} args={{ PCT }} /> : PCT;
}

const STEEP = "M98 32 C108 39 116 46 128 58";

/** The slope with the drop, the length and the steepest pitch beside the mark of its level. A cat track has no pitch: its slope is gentle. */
function Slope({ row, cat }: { row: RunRow; cat: boolean }): JSX.Element {
  const t = useT();
  const units = useUnits();
  const level = LEVEL_COLOR[bandShape(row.band, useValue(gradeScheme$), row.gradePct)];
  const pitch = !cat && level !== undefined && row.gradePct >= 0;
  const line = cat ? "M40 50 C110 56 180 72 250 84 S340 98 384 102" : "M40 14 C90 22 104 34 128 58 S200 82 250 88 S340 100 384 102", top = cat ? 50 : 14;
  const drop = <Num value={row.dropM} unit={Unit.Height} />, length = <ColumnLength m={row.lengthM} />;
  return (
    <Tip tip={<TipLines lines={[
      { label: t(HUB_LOC.colDrop), value: drop }, { label: t(HUB_LOC.colLength), value: length },
      pitch && { label: t(HUB_LOC.cruxPitch), value: slopeArg(row.gradePct, units) },
    ]} />}>
      <div className={styles.mtRow}>
        <div className={styles.slope}>
          <svg className={styles.slopeSvg} viewBox="14 4 380 112">
            <path d={line + " V112 H40 Z"} fill={PIC_COLOR.hill} />
            <path d={line} fill="none" stroke={PIC_COLOR.text} strokeWidth={4} strokeLinecap="round" />
            {pitch && <path d={STEEP} fill="none" stroke={PIC_COLOR.text} strokeWidth={12} strokeLinecap="round" />}
            {pitch && <path d={STEEP} fill="none" stroke={level} strokeWidth={8} strokeLinecap="round" />}
            <path d={"M26 " + top + " V102 M20 " + top + " H32 M20 102 H32"} fill="none" stroke={PIC_COLOR.way} strokeWidth={2} />
          </svg>
          {row.served && !cat && <div className={cx(styles.mtSpot, styles.slopeLift)}><Glyph src={PIC_GLYPH.lift} className={styles.mtIcon} /></div>}
          {pitch && (
            <div className={cx(styles.mtSpot, styles.slopePitch)}>
              <BandMarker band={row.band} gradePct={row.gradePct} />
              <div className={styles.slopeNumber}>{slopeArg(row.gradePct, units)}</div>
            </div>
          )}
          <div className={cx(styles.mtSpot, styles.slopeDrop)}>{drop}</div>
          <div className={cx(styles.mtSpot, styles.slopeLength)}>{length}</div>
        </div>
      </div>
    </Tip>
  );
}

/** The card below the title of the picked trail. */
export function TrailCard({ row, live, liftName, gating, night, closedSeason = false, gain, more }: TrailCardProps): JSX.Element {
  const t = useT();
  const units = useUnits();
  const scheme = useValue(gradeScheme$);
  const s = trailState(row, live, gating, t, units, useTwelveHour(), night, closedSeason);
  const cat = isCatTrackRow(row), rated = row.band >= 0;
  const shut = !!row.closed || night !== 0 || trailHazardShown(live, night) !== RUN_HAZARD.None;
  const snow = row.bound && gating && live ? trailSnowBar(live, shut, closedSeason, TRAIL_OPEN_SHARE_PCT) : null;
  const groom = live && snow && row.kind !== RUN_KIND.Natural && row.trailKind !== TRAIL_KIND.Bowl && (live.groomWhy === RUN_GROOM_WHY.None || live.groomWhy === RUN_GROOM_WHY.Partly)
    && live.groomPct > 0 ? live.groomPct : 0;
  const pct = (n: number): JSX.Element | string => numArg(n, Unit.Percentage);
  const snowText = snow && snowWord(snow.word, pct(snow.pct));
  const groomText = groom > 0 && <LocText entry={HUB_FMT.trailBarGroomed} args={{ PCT: pct(groom) }} />;
  const wide = [snowText, groomText].filter((x): x is JSX.Element | string => !!x);
  const cost = row.kind !== RUN_KIND.Natural && row.bound ? (live && live.costMonth >= 0 ? <Num value={live.costMonth} unit={Unit.MoneyPerMonth} /> : "–") : null;
  const typeName = isRunKind(row.kind) ? t(runFeaturesEntry(row.kind, row.gunSpacingM, row.lightSpacingM)) : "";
  return (
    <>
      <LoadLine trail={row.entity} t={t} />{/* first: it may ask for a decision */}
      {row.lengthM > 0 && <Slope row={row} cat={cat} />}
      {s.open && s.openAs === "plain" && <IconLine glyph={[night || closedSeason || snow ? PIC_GLYPH.clock : PIC_GLYPH.snow]} label={s.open} />}
      {!!row.closed && <IconLine glyph={[PIC_GLYPH.clock]} label={t(HUB_LOC.liftClosedPlayer)} />}
      {snow && (
        <Meter glyph={PIC_GLYPH.snow} value={<StableWidth samples={wide} align="end">{snowText}</StableWidth>}
          tip={<TipLines lines={[s.openAs === "bar" && !night && s.open, snow.mark >= 0 && t(HUB_LOC.trailSnowMark)]} />}>
          <MeterFill share={snow.share} />
          {snow.mark >= 0 && <MeterMark share={snow.mark} />}
        </Meter>
      )}
      {groomText && (
        <Meter glyph={TRAIL_TOGGLE_GLYPH.groomed} value={<StableWidth samples={wide} align="end">{groomText}</StableWidth>} tip={t(HUB_LOC.trailGroomTip)}>
          <MeterFill share={groom / 100} />
        </Meter>
      )}
      {s.open && s.openAs === "problem" && <Problem>{s.open}</Problem>}
      {s.problems.map((l, i) => <Problem key={"p" + i}>{l}</Problem>)}
      {!row.served && row.member && <Problem><LocText entry={HUB_FMT.runNotServed} args={{ PCT: pct(Math.round(row.servedFactor * 100)) }} /></Problem>}
      {more}
      {s.levers.map((l, i) => <Lever key={"l" + i}>{l}</Lever>)}
      {!cat && gain?.kind === STAR_NEED.Trail && <StarRow gain={gain} />}
      <FiguresFold view="trailCard" id="figures" value={cost ?? areaArg(hectares(row.areaM2), units.lengthImperial)}>
        <InfoLine label={typeName} value={t(bandEntry(row.band, scheme, row.gradePct))} />
        {s.openAs === "bar" && !night && s.open && live?.openState !== OPEN_STATE.Open && <div className={styles.dimLine}>{s.open}</div>}
        {s.facts.map((l, i) => <div key={"f" + i} className={styles.dimLine}>{l}</div>)}
        {s.depth && <InfoLine label={t(HUB_LOC.mountainRunSnowDepth)} value={s.depth} />}
        {row.served && (liftName ? <InfoLine label={t(HUB_LOC.colLift)} value={<div className={styles.infoValueName}>{liftName}</div>} tip={liftName} />
          : row.member && <div className={styles.dimLine}>{t(HUB_LOC.runServedAnon)}</div>)}
        <InfoLine label={t(HUB_LOC.colLength)} value={<ColumnLength m={row.lengthM} />} tip={t(HUB_LOC.colLengthTip)} />
        <InfoLine label={t(HUB_LOC.colDrop)} value={<Num value={row.dropM} unit={Unit.Height} />} tip={t(HUB_LOC.colDropTip)} />
        {/* A cat track's green is the tool's (graded under 25 %), not the rater's: no pitch rows (GradeBatch GR-20). Degrees; the data stays percent. */}
        {rated && row.kind !== RUN_KIND.CatTrack && row.gradePct >= 0 && <InfoLine label={t(HUB_LOC.cruxPitch)} value={slopeArg(row.gradePct, units)} />}
        {rated && row.easier && <div className={styles.dimLine}>{t(HUB_LOC.runEasier)}</div>}
        {rated && row.kind !== RUN_KIND.CatTrack && row.steepestPct > row.gradePct && <InfoLine label={t(HUB_LOC.steepestPatch)} value={slopeArg(row.steepestPct, units)} />}
        <InfoLine label={t(HUB_LOC.colArea)} value={areaArg(hectares(row.areaM2), units.lengthImperial)} />
        {cost && <InfoLine label={t(HUB_LOC.runCost)} value={cost} />}
      </FiguresFold>
    </>
  );
}
