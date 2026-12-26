/*
 * src/hub/AttractionView.tsx - the attraction's page behind the Overview: the score receipt and the Mountain fact sheet.
 * The receipt multiplies nothing: every number is a ResortLive field of C#'s model Result; -1 or a missing live row renders "–" (numArg).
 * While `attractionHeld` the game keeps the saved score, so the result row and the bar show "…".
 * Operators sit in fixed cells ("√" is not on the Gameface font safe list). Fixed heights only, so a value change never changes layout.
 * UnlinkedArea is the Overview of what belongs to no ski area.
 * Panel file: subscribes resorts$, selectedResort$, resortLive$, runs$, lifts$, problems$, city$, build$, convert$.
 * Engine notes: EngineNotes/AttractionView.tsx.md
 */
import { useValue } from "cs2/api";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import { BAND, GRADE_SCHEME, LIFT_TYPE_IDS, PROBLEM, build$, city$, convert$, gradeScheme$, lifts$, problems$, resortLive$, resorts$, runs$, sameEntity, selectedResort$ } from "../bindings";
import type { BuildItem, CityStats, LiftRow, ProblemRow, ResortLive, ResortRow, RunRow, SignPanel } from "../bindings";
import { useT } from "../l10n";
import type { Translate } from "../l10n";
import {
  RULE_DIST_M, bonusCapped, bonusParts, bonusMax, efficiencyAtFloor, factorRowsOf, gainShown, multiplierPct, parkScore, scoreLabelCells, scoreTickRow, receiptMaxed, hotelShown, touristSpendingDrawn, hectares, liftsClosedForDay, liftsMissing, liftsSightseeing, liveOf, mountainFacts, lodgeBaseLabelKey, lodgeExtraShort, receiptPartsVariant, resultVariant, runsMissing, schoolBuiltOf,
  closedWhy, convertWaiting, liftsSeasonKey, lodgesClosedKey, schoolFlagOf, schoolMissingOf, schoolState, scoreBarParts, varietyClosed, varietyMissing, verticalShort,
  PATROL_HUT_HA, PATROL_RADIUS_M, patrolShown, diminishingPct, todaySummer, isCatTrackRow, trailsOf,
} from "./hubRules";
import type { VarietyNeed } from "./hubRules";
import { IconText, MissingLine } from "./iconText";
import { BAND_NAME, EDUCATION_LEVEL, HUB_FMT, HUB_LOC, LIFT_TYPE, LODGE_TIER, euClassEntry, factorEntry } from "./hubText";
import { findBuildItem } from "./buildItems";
import { euCounts } from "./units";
import type { BuildItemId } from "../bindings";
import {
  BandMarker, Divider, FlexBar, Glyph, InfoLine, LocText, Num, PagePart, StableWidth, SubLine, Tip, TipLines, areaArg, cx, depthValue, numArg, useUnits,
} from "./parts";
import { currentResort, liftsOf, resortEntries, runsOf } from "./resortData";
import { Fold } from "./fit";
import { view$ } from "./hubState";
import { CapacityLine } from "./LiftTable";
import { STAR_GLYPH } from "./ResortStars";
import styles from "./hub.module.scss";

const DASH = "–";


const BAND_SEGMENT = ["segFlat", "segGreen", "segBlue", "segBlack", "segDoubleBlack"] as const;
/** European grading, by European class (units.ts EU_CLASS): flat, green, blue, red, black piste, ski route. */
const EU_SEGMENT = ["segFlat", "segGreen", "segBlue", "segRed", "segBlack", "segRoute"] as const;

function bandCounts(row: ResortRow): number[] {
  return [row.flat | 0, row.green | 0, row.blue | 0, row.black | 0, row.doubleBlack | 0];
}

/** The counts the bar and the legend show: by band (North American), or by European class (the Green band split by euGreen). */
function shownCounts(row: ResortRow, eu: boolean): number[] {
  return eu ? euCounts(bandCounts(row), row.euGreen) : bandCounts(row);
}

/** Trails of the shown area whose rating can never finish (band -2). */
function unrateableCount(runs: readonly RunRow[]): number {
  let n = 0;
  for (const r of runs) if (r.band === BAND.Unrateable && !isCatTrackRow(r)) n++;
  return n;
}

/** "Being rated" = trails - rated - unrateable (never negative). */
function pendingCount(row: ResortRow, unrateable: number): number {
  return Math.max(0, trailsOf(row) - (row.rated | 0) - unrateable);
}

/** One segment per non-zero band (flex-grow = count), then being rated, then cannot be rated.
 *  The tooltip sits on the bar's own root div (a Tip around this component would not attach). */
function DifficultyBar({ row, unrateable, tip }: { row: ResortRow; unrateable: number; tip: JSX.Element }): JSX.Element {
  const eu = useValue(gradeScheme$) === GRADE_SCHEME.European;
  const counts = shownCounts(row, eu);
  const pending = pendingCount(row, unrateable);
  const segments: readonly string[] = eu ? EU_SEGMENT : BAND_SEGMENT;
  return (
    <Tip tip={tip}>
      <div className={styles.diffBar}>
        {counts.map((n, band) =>
          n > 0 ? <div key={band} className={cx(styles.diffSeg, styles[segments[band]])} style={{ flexGrow: n }} /> : null)}
        {pending > 0 && <div className={cx(styles.diffSeg, styles.segPending)} style={{ flexGrow: pending }} />}
        {unrateable > 0 && <div className={cx(styles.diffSeg, styles.segUnrateable)} style={{ flexGrow: unrateable }} />}
      </div>
    </Tip>
  );
}

/** Marker + count per band. A "being rated" item and a "cannot be rated" item show only while one exists.
 *  At count 0 the dimmed "being rated" ring looks exactly like Flat's. The legend has no label of its own: the MOUNTAIN header names the block. */
function DifficultyLegend({ row, unrateable, t }: { row: ResortRow; unrateable: number; t: Translate }): JSX.Element {
  const eu = useValue(gradeScheme$) === GRADE_SCHEME.European;
  const counts = shownCounts(row, eu);
  const pending = pendingCount(row, unrateable);
  const item = (key: string, band: number, n: number, tip: string, euClass?: number): JSX.Element => (
    <Tip key={key} tip={tip}>
      <div className={cx(styles.legendItem, n === 0 && styles.legendZero)}>
        <BandMarker band={band} euClass={euClass} />
        <StableWidth samples={["00"]} align="start" className={styles.legendCount}>
          <Num value={n} unit={Unit.Integer} />
        </StableWidth>
      </div>
    </Tip>
  );
  return (
    <div className={styles.legend}>
      {eu
        ? counts.map((n, c) => item(`e${c}`, BAND.Flat, n, t(euClassEntry(c)), c))
        : counts.map((n, band) => item(`b${band}`, band, n, t(BAND_NAME[band])))}
      {pending > 0 && item("pending", BAND.Pending, pending, t(HUB_LOC.pending))}
      {unrateable > 0 && item("unrateable", BAND.Unrateable, unrateable, t(HUB_LOC.unrateable))}
    </div>
  );
}

/** MOUNTAIN: difficulty bar + legend, vertical, skiable area, the fact sheet, snow (sign and Not linked). */
function MountainSection({ row, live, city, unrateable, areaRuns, areaLifts, t, folded }: {
  row: ResortRow; live: ResortLive | null; city: CityStats; unrateable: number; areaRuns: readonly RunRow[]; areaLifts: readonly LiftRow[];
  t: Translate;
  /** Under the receipt the section is a fold (closed by default). Not linked shows it open, because it is the whole view there. */
  folded?: boolean;
}): JSX.Element {
  const pending = pendingCount(row, unrateable);
  const diffTip = (
    <TipLines
      lines={[
        t(HUB_LOC.difficulty),   // the counts are the legend's, right below
        pending > 0 && <LocText key="p" entry={HUB_FMT.diffTipPending} args={{ N: numArg(pending, Unit.Integer) }} />,
        unrateable > 0 && <LocText key="u" entry={HUB_FMT.diffTipUnrateable} args={{ N: numArg(unrateable, Unit.Integer) }} />,
      ]}
    />
  );
  // Snow is always two numbers: depth in cm and run coverage in %. The mark slot shows "≈" when estimated, and the tooltip says
  // measured or estimated. tools/test-hub-rules.js guards it.
  const snowPct = live ? live.snowPct : -1;
  const depthCm = live ? live.snowDepthCm : -1;
  const units = useUnits();
  const inches = units.depthImperial; // snow depth in cm or inches (Options > Weather)
  const snowMark = live && live.snowEstimated && (snowPct >= 0 || depthCm >= 0) ? "≈" : null;
  const how = live && live.snowEstimated && t(HUB_LOC.runEstimated);   // measured is the default: no line
  const snowTip = (head: string, body?: string): JSX.Element => (
    <TipLines lines={[head, body, how, city.snowVisualsOff && t(HUB_LOC.statusTipVisuals)]} />
  );
  // The header's value names itself ("Vertical drop: 4,681 ft"). No "≈" mark: a run is rated within a second of its drawing, so
  // ResortRow.verticalApprox (pending runs on node heights) is never worth a glyph and a tooltip line.
  const vertical = row.verticalM >= 0
    ? <><span className={styles.valueLead}>{t(HUB_LOC.mountainVerticalLabel)}</span><Num value={row.verticalM} unit={Unit.Height} /></> : DASH;
  const f = mountainFacts(areaRuns, areaLifts, LIFT_TYPE_IDS);
  const patrolPct = patrolShown(live, todaySummer(live));   // -1 = the Mountain hazards switch is off, or closed for the summer
  const rows = (
    <>
      <DifficultyBar row={row} unrateable={unrateable} tip={diffTip} />
      <DifficultyLegend row={row} unrateable={unrateable} t={t} />
      <InfoLine
        label={t(HUB_LOC.area)}
        value={areaArg(hectares(row.areaM2), units.lengthImperial)}
        tip={t(HUB_LOC.areaTip)}
      />
      <InfoLine
        label={t(HUB_LOC.mountainRuns)}
        value={<Num value={f.pistes} unit={Unit.Integer} />}
        tip={<TipLines lines={[t(HUB_LOC.mountainTipRuns),
          f.catTracks > 0 && <LocText key="c" entry={HUB_FMT.mountainCatTracks} args={{ N: numArg(f.catTracks, Unit.Integer) }} />]} />}
      />
      <InfoLine
        label={t(HUB_LOC.mountainLongest)}
        value={f.longestM >= 0 ? <Num value={f.longestM} unit={Unit.Length} /> : DASH}
        tip={<TipLines lines={[f.longestName || null, t(HUB_LOC.mountainTipLongest)]} />}
      />
      <InfoLine
        label={t(HUB_LOC.mountainLifts)}
        value={<Num value={f.lifts} unit={Unit.Integer} />}
        tip={<TipLines lines={[t(HUB_LOC.mountainTipLifts),
          ...f.liftsByType.map((x) => ({ label: t(LIFT_TYPE[x.type]), value: <Num value={x.count} unit={Unit.Integer} /> }))]} />}
      />
      <CapacityLine row={row} lifts={areaLifts} summer={todaySummer(live)} t={t} />
      <InfoLine
        label={t(HUB_LOC.mountainSnowmaking)}
        value={f.snowmakingPct >= 0 ? <Num value={f.snowmakingPct} unit={Unit.Percentage} /> : DASH}
      />
      <InfoLine
        label={t(HUB_LOC.mountainNight)}
        value={<Num value={f.nightRuns} unit={Unit.Integer} />}
      />
      {patrolPct >= 0 && (
        <InfoLine
          label={t(HUB_LOC.mountainPatrol)}
          value={<Num value={patrolPct} unit={Unit.Percentage} />}
          tip={<TipLines lines={[
            t(HUB_LOC.mountainTipPatrol),
            <LocText key="sz" entry={HUB_FMT.mountainPatrolSize} args={{ AREA: areaArg(PATROL_HUT_HA, units.lengthImperial) }} />,
            // The lever, or the word that it is maxed (every trail covered)
            patrolPct >= 100 ? t(HUB_LOC.mountainTipPatrolMax)
              : <LocText key="lv" entry={HUB_FMT.mountainPatrolLever} args={{ DIST: numArg(PATROL_RADIUS_M, Unit.Length) }} />,
          ]} />}
        />
      )}
      {!folded && <InfoLine
        label={t(HUB_LOC.mountainSnowDepth)}
        mark={snowMark}
        value={depthCm < 0 ? DASH : inches
          ? <LocText entry={HUB_FMT.snowDepthIn} args={{ DEPTH: numArg(depthValue(depthCm, true), Unit.Integer) }} />
          : <LocText entry={HUB_FMT.snowDepth} args={{ DEPTH: numArg(depthCm, Unit.Integer) }} />}
        tip={(how || city.snowVisualsOff) && snowTip(t(HUB_LOC.mountainSnowDepth))}
      />}
      {!folded && <InfoLine
        label={t(HUB_LOC.mountainSnowCover)}
        mark={snowMark}
        value={snowPct >= 0 ? <Num value={snowPct} unit={Unit.Percentage} /> : DASH}
        tip={snowTip(t(HUB_LOC.mountainSnowCover), t(HUB_LOC.mountainTipSnow))}
      />}
    </>
  );
  if (folded) {
    // The header row carries the vertical (the section's headline number). The snow is on the status line above.
    return (
      <Fold view="attraction" id="mountain" header label={t(HUB_LOC.sectionMountain)} value={vertical}
        tip={t(HUB_LOC.mountainTipVertical)}>
        {rows}
      </Fold>
    );
  }
  return (
    <>
      <InfoLine header label={t(HUB_LOC.sectionMountain)} value={vertical} tip={t(HUB_LOC.mountainTipVertical)} />
      {rows}
    </>
  );
}


/** First problem row of an area with this code, or null. */
function problemOf(problems: readonly ProblemRow[] | null | undefined, sign: ResortRow["sign"], code: number): ProblemRow | null {
  for (const p of problems ?? []) if (p && p.code === code && sameEntity(p.sign, sign)) return p;
  return null;
}

/** The Variety row's flag shapes: the missing ratings as the Mountain legend draws them (black or harder: both diamonds). */
const NEED_BANDS: Record<VarietyNeed, readonly number[]> = { green: [BAND.Green], blue: [BAND.Blue], black: [BAND.Black, BAND.DoubleBlack] };

/** The Variety row's missing line: "Missing:" and one part per need. */
function varietyMissingLine(needs: readonly VarietyNeed[], l: ResortLive | null): JSX.Element {
  // "open green run" while green runs exist and none is open (hubRules.varietyClosed).
  return (
    <MissingLine key="m" head={HUB_LOC.receiptMissingVariety} parts={[
      needs.includes("green") && (varietyClosed(l, "green")
        ? <IconText key="g" entry={HUB_LOC.varietyNeedGreenOpen} line /> : <IconText key="g" entry={HUB_LOC.varietyNeedGreen} line />),
      needs.includes("blue") && (varietyClosed(l, "blue")
        ? <IconText key="b" entry={HUB_LOC.varietyNeedBlueOpen} line /> : <IconText key="b" entry={HUB_LOC.varietyNeedBlue} line />),
      needs.includes("black") && (varietyClosed(l, "black")
        ? <IconText key="k" entry={HUB_LOC.varietyNeedBlackOpen} line /> : <IconText key="k" entry={HUB_LOC.varietyNeedBlack} line />),
    ]} />
  );
}

function Receipt({ row, l, city, problems, build, areaRuns, areaLifts, waiting, t }: {
  row: ResortRow; l: ResortLive | null; city: CityStats; problems: readonly ProblemRow[]; build: readonly BuildItem[];
  areaRuns: readonly RunRow[]; areaLifts: readonly LiftRow[]; waiting: boolean; t: Translate;
}): JSX.Element {
  const held = !!l && l.attractionHeld;
  const attraction = l ? l.attraction : -1;
  const full = l ? l.attractionFull : -1;
  // While the first write is held, the game keeps the SAVED score. So neither the bar's fill nor its tooltip's "now" claims this
  // Result. The bar shows an empty track and "…".
  const [fill, ghost, rest] = scoreBarParts(held ? -1 : attraction, full);
  const factors = factorRowsOf(problems, row.sign);

  const lodgeLabel = HUB_LOC[lodgeBaseLabelKey(l)];
  const variant = resultVariant(l);
  // The best lodge's TIER name (it can be a merged building's tier, so never a building name; an unknown id shows
  // nothing) and the school variant of the parts line.
  const bestEntry = l && typeof l.lodgeBest === "string" && l.lodgeBest !== "" ? LODGE_TIER[l.lodgeBest as BuildItemId] : undefined;
  const parts = {
    RUNS: numArg(l ? l.runsValue : -1, Unit.FloatSingleFraction),
    LIFTS: numArg(l ? l.liftsValue : -1, Unit.FloatSingleFraction),
    // one multiplier style, a whole percent like Efficiency's ("115%", not "1.15")
    VARIETY: numArg(multiplierPct(l ? l.varietyMultiplier : -1), Unit.Percentage),
    VERTICAL: numArg(multiplierPct(l ? l.verticalMultiplier : -1), Unit.Percentage),
  };
  const partsVariant = receiptPartsVariant(l);   // The school and the terrain park terms join the sum while they add
  const partsAll = { ...parts, SCHOOL: numArg(l ? l.schoolValue : -1, Unit.FloatSingleFraction), PARKS: numArg(parkScore(l), Unit.FloatSingleFraction) };
  // The School row's flag. Built-but-0 has its own cause (the build strip's AlreadyBuilt lock = this shown sign has one).
  const schoolNow = schoolState(l, problems, row.sign, schoolBuiltOf(build));
  const why = closedWhy(l, waiting);   // why the resort closed the school and the lodges (the status line's reading)
  const schoolFlag = schoolFlagOf(schoolNow, why);
  const lk = lodgesClosedKey(why);   // the closed lodges line (its HUB_FMT entry below)
  // The missing lines (icon scheme): one caution line under a row's rule, only while something is missing. Every number is C#'s.
  const schoolMiss = schoolMissingOf(schoolNow);
  const needs = varietyMissing(l);
  const vShort = verticalShort(l);
  const liftsMiss = liftsMissing(row, l);
  const liftsShut = liftsClosedForDay(areaLifts);
  const liftsHeldKey = liftsSeasonKey(why);   // the held lifts' part: the count off-season, the reason in a closed winter
  const runsMiss = runsMissing(row, l, areaRuns);
  const lodgeShort = lodgeExtraShort(l);
  const K = numArg(city.scaleK, Unit.Integer);
  const noLodgeRow = variant === "noLodge" ? problemOf(problems, row.sign, PROBLEM.NoLodge) : null;
  const allOffRow = variant === "noLodge" && !noLodgeRow ? problemOf(problems, row.sign, PROBLEM.LodgesAllOff) : null;
  const barTip = <LocText entry={HUB_FMT.scoreBarTip} args={{ NOW: held ? "…" : numArg(attraction, Unit.Integer), FULL: numArg(full, Unit.Integer) }} />;

  return (
    <>
      {/* The score itself is the result row below. The bar's ticks are the attraction
          the stars 2 to 5 need. The cap is in its tooltip: never "44 of 300", it read as 15 %. */}
      <FlexBar
        className={styles.scoreBar}
        tip={barTip}
        parts={[
          { grow: fill, className: styles.scoreFill },
          { grow: ghost, className: styles.scoreGhost },
          { grow: rest, className: styles.barRest },
        ]}
      />
      {/* the ticks and a marker at the score (hubRules.scoreTickRow); each label centered under its tick (scoreLabelCells) */}
      <div className={styles.scoreTicks}>
        {scoreTickRow(held ? -1 : attraction).map((x, i) => x.kind === "space"
          ? <div key={i} className={styles.tickSpace} style={{ flexGrow: x.grow }} />
          : <div key={i} className={x.kind === "value" ? styles.tickValue : styles.tick} />)}
      </div>
      <div className={styles.scoreLabels}>
        {scoreLabelCells().map((c, i) => c.kind === "gap"
          ? <div key={i} className={styles.scoreGap} style={{ flexGrow: c.grow }} />
          : <div key={i} className={styles.scoreLabel} style={{ flexGrow: c.grow }}><div>{String(c.index + 2)}</div><Glyph src={STAR_GLYPH} className={styles.scoreLabelStar} /></div>)}
      </div>
      <InfoLine
        op=""
        label={t(lodgeLabel)}
        value={numArg(l ? l.lodgePart : -1, Unit.FloatSingleFraction)}
        tip={<TipLines lines={[
          receiptMaxed(l, "lodgeBase") ? t(HUB_LOC.receiptMaxLodgeBase) : t(HUB_LOC.receiptTipLodgeBase),
          l && l.lodgesActive >= 0 && <LocText key="n" entry={HUB_FMT.receiptTipLodges} args={{ N: numArg(l.lodgesActive, Unit.Integer) }} />,
          l && bestEntry && <LocText key="b" entry={HUB_FMT.receiptTipLodgeBest} args={{ NAME: t(bestEntry) }} />,
          lodgeShort >= 0 && <IconText key="m" entry={HUB_FMT.receiptMissingLodges} args={{ E: numArg(lodgeShort, Unit.FloatSingleFraction) }} line missing />,
        ]} />}
      />
      {/* The lodges the resort closed for the off-season are a fact here, not a problem row. */}
      {l && l.lodgesOffSeason > 0 && (
        <SubLine>{lk === "lodgesOffSeasonConvert" ? <LocText entry={HUB_FMT.lodgesOffSeasonConvert} args={{ N: numArg(l.lodgesOffSeason, Unit.Integer) }} />
          : lk === "lodgesOffSeasonNoTrail" ? <LocText entry={HUB_FMT.lodgesOffSeasonNoTrail} args={{ N: numArg(l.lodgesOffSeason, Unit.Integer) }} />
          : <LocText entry={HUB_FMT.lodgesOffSeason} args={{ N: numArg(l.lodgesOffSeason, Unit.Integer) }} />}</SubLine>
      )}
      {/* The section total. Its full equation is one layer down (the header's tooltip: RECEIPT_PARTS[_SCHOOL] +
          RECEIPT_ROOT). Then one labeled row per term. Every number is C#'s (D10). */}
      <Fold
        view="attraction"
        id="terrain"
        op="+"
        label={t(l && l.parkValue > 0 ? HUB_LOC.receiptTerrainParks : HUB_LOC.receiptTerrain)}
        value={l && l.terrain >= 0 ? numArg(l.terrain, Unit.FloatSingleFraction, true) : DASH}
        tip={<TipLines lines={[
          partsVariant === "schoolParks" ? <LocText key="p" entry={HUB_FMT.receiptPartsSchoolParks} args={partsAll} />
            : partsVariant === "parks" ? <LocText key="p" entry={HUB_FMT.receiptPartsParks} args={partsAll} />
              : partsVariant === "school" ? <LocText key="p" entry={HUB_FMT.receiptPartsSchool} args={partsAll} />
                : <LocText key="p" entry={HUB_FMT.receiptParts} args={parts} />,
          <LocText key="r" entry={HUB_FMT.receiptRoot} args={{ K, TERRAIN: l && l.terrain >= 0 ? numArg(l.terrain, Unit.FloatSingleFraction) : DASH }} />,
        ]} />}
      >
      {/* The open share (why the runs term drops in a thaw) is in the Runs row's tooltip with the all-open value. */}
      <InfoLine sub op="+" label={t(HUB_LOC.receiptRowRuns)} value={parts.RUNS}
        tip={<TipLines lines={[
          t(HUB_LOC.receiptTipRuns),
          l && l.openSharePct >= 0
            ? <LocText key="o" entry={HUB_FMT.receiptOpen} args={{ PCT: numArg(l.openSharePct, Unit.Percentage) }} />
            : t(HUB_LOC.receiptOpenNone),
          <LocText key="f" entry={HUB_FMT.receiptTipOpen} args={{ FULL: numArg(l ? l.runsValueFull : -1, Unit.FloatSingleFraction) }} />,
          runsMiss && <MissingLine key="m" head={HUB_LOC.receiptMissingRuns} parts={[
            runsMiss.closed > 0 && <IconText key="c" entry={HUB_FMT.runsMissingClosed} args={{ N: numArg(runsMiss.closed, Unit.Integer) }} line />,
            runsMiss.patchy > 0 && <IconText key="p" entry={HUB_FMT.runsMissingPatchy} args={{ N: numArg(runsMiss.patchy, Unit.Integer) }} line />,
            runsMiss.noLift > 0 && <IconText key="u" entry={HUB_FMT.runsMissingNoLift} args={{ N: numArg(runsMiss.noLift, Unit.Integer) }} line />,
          ]} />,
        ]} />} />
      <InfoLine sub op="+" label={t(HUB_LOC.receiptRowLifts)} value={parts.LIFTS}
        tip={<TipLines lines={[
          t(HUB_LOC.receiptTipLifts),
          !!findBuildItem(build, "liftTbar") && t(HUB_LOC.receiptTipLiftsTBar),
          liftsSightseeing(l) && t(HUB_LOC.receiptTipLiftsSightseeing),
          liftsShut > 0 && <LocText key="c" entry={HUB_FMT.liftsClosedForDay} args={{ N: numArg(liftsShut, Unit.Integer) }} />,
          liftsMiss && <MissingLine key="m" head={HUB_LOC.receiptMissingLifts} parts={[
            liftsMiss.noPower > 0 && <IconText key="p" entry={HUB_FMT.liftsMissingNoPower} args={{ N: numArg(liftsMiss.noPower, Unit.Integer) }} line />,
            liftsMiss.unfinished > 0 && <IconText key="u" entry={HUB_FMT.liftsMissingUnfinished} args={{ N: numArg(liftsMiss.unfinished, Unit.Integer) }} line />,
            liftsMiss.season > 0 && (liftsHeldKey === "liftsMissingSeason"
              ? <IconText key="s" entry={HUB_FMT.liftsMissingSeason} args={{ N: numArg(liftsMiss.season, Unit.Integer) }} line />
              : <IconText key="s" entry={HUB_LOC[liftsHeldKey]} line />),
          ]} />,
        ]} />} />
      {/* Item 3: no school / no green run is a 0 with the warning glyph and the cause, not a tooltip sentence. */}
      <InfoLine sub op="+" label={t(HUB_LOC.receiptRowSchool)}
        flag={schoolFlag ? t(HUB_LOC[schoolFlag]) : undefined} flagDim={schoolNow === "waiting" || schoolNow === "closed"}
        value={l && l.schoolValue >= 0 ? numArg(l.schoolValue, Unit.FloatSingleFraction, false, false) : DASH}
        tip={<TipLines lines={[
          receiptMaxed(l, "school") ? t(HUB_LOC.receiptMaxSchool) : <IconText key="r" entry={HUB_LOC.receiptTipSchool} />,
          schoolMiss && <IconText key="m" entry={HUB_LOC[schoolMiss]} line missing />,
        ]} />} />
      {/* The terrain park term, only while a park adds something (the best by size, 4 for each other, at most 24). */}
      {l && l.parkValue > 0 && (
        <InfoLine sub op="+" label={t(HUB_LOC.receiptRowParks)} value={numArg(parkScore(l), Unit.FloatSingleFraction, false, false)}
          tip={<TipLines lines={[
            t(receiptMaxed(l, "parks") ? HUB_LOC.receiptMaxParks : HUB_LOC.receiptTipParks),
            l.parkLiftValue > 0 && t(HUB_LOC.receiptTipParkLift),
          ]} />} />
      )}
      {/* The Variety row's flag at a glance (like the School row's "No green run"): the Warning glyph and the missing ratings' shapes. */}
      <InfoLine sub op="×" label={t(HUB_LOC.receiptRowVariety)}
        flagShapes={needs.length > 0 ? needs.flatMap((n) => NEED_BANDS[n].map((b) => <BandMarker key={`${n}-${b}`} band={b} />)) : undefined}
        value={parts.VARIETY}
        tip={<TipLines lines={[receiptMaxed(l, "variety") ? t(HUB_LOC.receiptMaxVariety) : <IconText key="r" entry={HUB_LOC.receiptTipVariety} />, needs.length > 0 && varietyMissingLine(needs, l)]} />} />
      <InfoLine sub op="×" label={t(HUB_LOC.receiptRowVertical)}
        value={parts.VERTICAL}
        tip={<TipLines lines={[
          <IconText key="v" entry={HUB_FMT.receiptTipVertical} args={{ STEP: numArg(6, Unit.Height), TOP: numArg(600, Unit.Height), M: numArg(l ? l.scoreVerticalM : -1, Unit.Height) }} />,
          receiptMaxed(l, "vertical") ? t(HUB_LOC.receiptMaxVertical) : t(HUB_LOC.receiptTipVerticalLever),
          vShort >= 0 && <IconText key="m" entry={HUB_FMT.receiptMissingVertical} args={{ M: numArg(vShort, Unit.Height) }} line missing />,
        ]} />} />
      {/* The terms' raw sum as its own row ("546 counts as +93.5" alone reads as jargon),
          then what it adds after diminishing returns (K x sqrt, the fold's own total). Both numbers are C#'s (terrainSum).
          The step is a factor in the operator column ("× 17%"), so Sum 550 -> +93.8 reads as the equation it is */}
      {l && l.terrainSum > 0 && l.terrain >= 0 && (
        <>
          <InfoLine sub op="=" label={t(HUB_LOC.receiptRowSum)} value={numArg(l.terrainSum, Unit.FloatSingleFraction)} />
          <InfoLine sub op="×" label={t(HUB_LOC.receiptRowDiminishing)} value={numArg(diminishingPct(l.terrain, l.terrainSum), Unit.Percentage)}
            tip={<LocText entry={HUB_FMT.receiptDiminishingTip} args={{
              K, SUM: numArg(l.terrainSum, Unit.FloatSingleFraction), TERRAIN: numArg(l.terrain, Unit.FloatSingleFraction),
            }} />} />
        </>
      )}
      </Fold>
      <InfoLine
        op="×"
        label={t(HUB_LOC.receiptEfficiency)}
        value={l && l.efficiencyPct >= 0 ? numArg(l.efficiencyPct, Unit.Percentage) : DASH}
        tip={<TipLines lines={[
          receiptMaxed(l, "efficiency") ? t(HUB_LOC.receiptMaxEfficiency) : t(HUB_LOC.receiptTipEfficiency),
          ...factors.map((f) => ({ label: t(factorEntry(f.factor)), value: numArg(f.pct, Unit.Percentage, true, false) })),
          l && l.jobs >= 0 && <LocText key="s" entry={HUB_FMT.staffLine} args={{ FILLED: numArg(l.jobsFilled, Unit.Integer), JOBS: numArg(l.jobs, Unit.Integer) }} />,
          efficiencyAtFloor(l) && <IconText key="m" entry={HUB_LOC.receiptMissingEfficiency} line missing />,
        ]} />}
      />
      <SignFold p={l ? l.signPanel : null} t={t} />
      <Divider />
      <InfoLine
        total
        op="="
        label={variant === "noLodge" ? t(HUB_LOC.receiptResultNoLodge) : t(HUB_LOC.receiptResult)}
        mark={null}
        value={held ? "…" : numArg(attraction, Unit.Integer)}
        tip={<TipLines lines={[t(HUB_LOC.receiptTipResult), held && t(HUB_LOC.tileTipHeld)]} />}
      />
      {noLodgeRow && gainShown(noLodgeRow.ifFixed, attraction) && (
        <SubLine><LocText entry={HUB_FMT.problemGainLodge} args={{ A: numArg(noLodgeRow.ifFixed, Unit.Integer) }} /></SubLine>
      )}
      {allOffRow && gainShown(allOffRow.ifFixed, attraction) && (
        <SubLine><LocText entry={HUB_FMT.problemGainLodgesOn} args={{ A: numArg(allOffRow.ifFixed, Unit.Integer) }} /></SubLine>
      )}
      <InfoLine
        label={t(HUB_LOC.detailShare)}
        value={l && l.sharePct >= 0 ? <Num value={l.sharePct} unit={Unit.PercentageSingleFraction} /> : DASH}
        tip={t(HUB_LOC.shareTip)}
      />
    </>
  );
}

/** 1.1 (WELCOME-SIGN-STATS-AUDIT 3.1): the Welcome Sign building alone, as its own info panel shows it, so a player never needs two
 *  places for the sign's numbers. Closed by default (one row). Efficiency with the panel's factor rows, Staff by education level (hidden
 *  while the sign hosts no jobs, like the panel's section), Upkeep and wages per month. The game's own words for factors and education. */
function SignFold({ p, t }: { p: SignPanel | null; t: Translate }): JSX.Element {
  const pct = p && p.efficiencyPct >= 0 ? numArg(p.efficiencyPct, Unit.Percentage) : DASH;
  const of = (a: number, b: number): JSX.Element => <LocText entry={HUB_FMT.todayOfTotal} args={{ N: numArg(a, Unit.Integer), TOTAL: numArg(b, Unit.Integer) }} />;
  const cost = p && p.upkeepMonth >= 0 && p.wagesMonth >= 0 ? p.upkeepMonth + p.wagesMonth : -1;
  const eduRows = p ? EDUCATION_LEVEL.map((e, i) => ({ e, jobs: p.eduJobs?.[i] ?? 0, filled: p.eduFilled?.[i] ?? 0 }))
    .filter((r) => r.jobs > 0 || r.filled > 0) : [];
  return (
    <Fold view="attraction" id="sign" op="" label={t(HUB_LOC.signFold)} value={pct} tip={t(HUB_LOC.signTipFold)}>
      <InfoLine sub label={t(HUB_LOC.signRowEfficiency)} value={pct}
        tip={<TipLines lines={[
          t(HUB_LOC.signTipEfficiency),
          ...(p ? p.factors ?? [] : []).map((f) => ({ label: t(factorEntry(f.factor)), value: numArg(f.pct, Unit.Percentage, true, false) })),
        ]} />} />
      {p && p.jobs > 0 && (
        <InfoLine sub label={t(HUB_LOC.signRowStaff)} value={of(p.filled, p.jobs)}
          tip={<TipLines lines={[...eduRows.map((r) => ({ label: t(r.e), value: of(r.filled, r.jobs) })), t(HUB_LOC.signTipJobs)]} />} />
      )}
      <InfoLine sub label={t(HUB_LOC.signRowCost)} value={cost >= 0 ? numArg(cost, Unit.MoneyPerMonth) : DASH}
        tip={<TipLines lines={[
          p && p.upkeepMonth >= 0 && { label: t(HUB_LOC.moneyRowBuildings), value: numArg(p.upkeepMonth, Unit.MoneyPerMonth) },
          p && p.wagesMonth >= 0 && { label: t(HUB_LOC.moneyRowWages), value: numArg(p.wagesMonth, Unit.MoneyPerMonth) },
          t(HUB_LOC.signTipCost),
        ]} />} />
    </Fold>
  );
}

/** The tourism group. "Tourist spending drawn" (the area's share of what tourists spend in
 *  the city, when the Money view's estimate row exists; never added to the resort's net, it is not city money), then the resort tourism bonus as a fold whose rows are the city's tourists (day mean)
 *  and the area's resort hotels (merged buildings, their own row). */
function TourismGroup({ l, city, t }: { l: ResortLive | null; city: CityStats; t: Translate }): JSX.Element {
  const value = touristSpendingDrawn(l, city);
  const parts = bonusParts(l);
  const off = city.tourismBonusCapPct <= 0;
  const pct = (v: number) => numArg(v, Unit.PercentageSingleFraction, false, false);
  return (
    <>
      {value !== null && l && (
        <InfoLine
          label={t(HUB_LOC.spendRow)}
          mark="≈"
          value={<LocText entry={HUB_FMT.spendMonth} args={{ MONEY: numArg(value, Unit.Money, false, false) }} />}
          tip={<TipLines lines={[t(HUB_LOC.spendTip), t(HUB_LOC.spendTipBusiness), city.tourismOverhaul && t(HUB_LOC.spendTipTo)]} />}
        />
      )}
      <Divider />
      <Fold view="attraction" id="tourism" header label={t(HUB_LOC.bonusRow)}
        value={off ? t(HUB_LOC.bonusOff)
          : <LocText entry={HUB_FMT.bonusValue} args={{ PCT: pct(city.tourismBonusPct), CAP: numArg(bonusMax(city), Unit.Percentage) }} />}
        tip={<TipLines lines={[
          t(HUB_LOC.bonusTip),
          off && t(HUB_LOC.bonusTipOff),
          !off && parts && <LocText key="a" entry={HUB_FMT.bonusTipArea} args={{ PCT: pct(l ? l.bonusPct : 0) }} />,
          !off && parts && { label: t(HUB_LOC.bonusTipBase), value: pct(parts.base) },
          !off && parts && { label: <LocText entry={HUB_FMT.bonusTipLifts} args={{ N: numArg(l ? l.bonusLiftLines : 0, Unit.Integer) }} />, value: <>+{pct(parts.lifts)}</> },
          !off && parts && { label: <LocText entry={HUB_FMT.bonusTipLodges} args={{ N: numArg(l ? l.bonusTierPoints : 0, Unit.Integer) }} />, value: <>+{pct(parts.lodges)}</> },
          !off && parts && { label: <LocText entry={HUB_FMT.bonusTipStars} args={{ N: numArg(l ? Math.max(0, l.bonusStars) : 0, Unit.Integer) }} />, value: <>+{pct(parts.stars)}</> },
          !off && parts && { label: t(HUB_LOC.bonusTipOpen), value: <>× {numArg(parts.openPct, Unit.Percentage)}</> },
          !off && bonusCapped(city) && <LocText key="c" entry={HUB_FMT.bonusTipCapped} args={{ SUM: pct(city.tourismBonusSumPct), CAP: numArg(city.tourismBonusCapPct, Unit.Percentage) }} />,
          !off && t(HUB_LOC.bonusTipSeason),
        ]} />}>
        <InfoLine sub
          label={t(HUB_LOC.touristsRow)}
          value={numArg(city.touristsDayMean, Unit.Integer)}
          tip={<TipLines lines={[t(HUB_LOC.touristsTip), t(HUB_LOC.touristsTipWeather), t(HUB_LOC.touristsTipSnow), city.tourismOverhaul && t(HUB_LOC.touristsTipTo)]} />}
        />
        {hotelShown(l) && l && (
          <InfoLine sub
            label={t(HUB_LOC.hotelRow)}
            value={numArg(l.hotelGuests, Unit.Integer)}
            tip={<LocText entry={HUB_FMT.hotelTip} args={{ M: numArg(RULE_DIST_M.walk, Unit.Length), RENTED: numArg(l.hotelRented, Unit.Integer), ROOMS: numArg(l.hotelRooms, Unit.Integer) }} />}
          />
        )}
      </Fold>
      <Divider />
    </>
  );
}

/** The way back, at the top of the page: the Overview is one step up. */
export function BackRow({ t }: { t: Translate }): JSX.Element {
  return (
    <div className={styles.backRow}>
      <Button focusKey={FOCUS_DISABLED} variant="flat" className={styles.segButton} onSelect={() => view$.update("overview")}>
        <Glyph src="Media/Glyphs/ThickStrokeArrowLeft.svg" className={styles.backGlyph} />
        <div>{t(HUB_LOC.tileOverview)}</div>
      </Button>
    </div>
  );
}

/** The trails and lifts that belong to no ski area: the Mountain section and what that means. */
export function UnlinkedArea(): JSX.Element | null {
  const t = useT();
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);
  const live = useValue(resortLive$);
  const runs = useValue(runs$);
  const lifts = useValue(lifts$);
  const city = useValue(city$);
  const row = currentResort(resortEntries(resorts), selected).row;
  if (!row) return null;
  const areaRuns = runsOf(runs, null);
  return (
    <>
      <MountainSection row={row} live={liveOf(live, null)} city={city} unrateable={unrateableCount(areaRuns)} areaRuns={areaRuns} areaLifts={liftsOf(lifts, null)} t={t} />
      <Divider />
      <div className={styles.noteArea}>
        <div className={styles.note2}>{t(HUB_LOC.unlinkedNote)}</div>
      </div>
    </>
  );
}

export function AttractionView(): JSX.Element {
  const t = useT();
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);
  const live = useValue(resortLive$);
  const runs = useValue(runs$);
  const lifts = useValue(lifts$);   // The Mountain fact sheet's lifts by type
  const problems = useValue(problems$);
  const city = useValue(city$);
  const build = useValue(build$); // the school tile's AlreadyBuilt lock (hubRules.schoolBuiltOf)
  const waiting = convertWaiting(useValue(convert$));   // the old runs wait for the conversion (why the school and lodges closed)

  const cur = currentResort(resortEntries(resorts), selected);
  const row = cur.row;
  if (!row) return <div className={styles.dimLine}>{DASH}</div>;
  if (cur.isUnlinked) return <><BackRow t={t} /><UnlinkedArea /></>;   // the player chose Not linked in the area list on this page
  const l = liveOf(live, row.sign);
  const areaRuns = runsOf(runs, row.sign);
  const areaLifts = liftsOf(lifts, row.sign);
  const unrateable = unrateableCount(areaRuns);
  return (
    <>
      {/* The view's named parts (PagePart, the pager's forward button) */}
      <PagePart name={t(HUB_LOC.pageOverviewAttraction)} />
      <BackRow t={t} />
      <Receipt row={row} l={l} city={city} problems={problems} build={build} areaRuns={areaRuns} areaLifts={areaLifts} waiting={waiting} t={t} />
      {/* One rule system. A divider stands above the total (Attraction) and above every uppercase lead
          (RESORT TOURISM BONUS, MOUNTAIN), nowhere else. So "Tourist spending drawn" joins the result group above. */}
      <PagePart name={t(HUB_LOC.pageOverviewTourism)} />
      <TourismGroup l={l} city={city} t={t} />
      <PagePart name={t(HUB_LOC.pageOverviewMountain)} />
      <MountainSection row={row} live={l} city={city} unrateable={unrateable} areaRuns={areaRuns} areaLifts={areaLifts} t={t} folded />
    </>
  );
}
