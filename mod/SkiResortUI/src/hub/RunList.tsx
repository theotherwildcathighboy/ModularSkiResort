/*
 * src/hub/RunList.tsx - one run row of the Runs view (RunLine) and the list header (RunHeader).
 * Row `div.runRow` (fixed 1.9 em): [fly part | pen]. The fly part leads with the state dot (RunDot). A cat track's trash lives in the
 * context area once the track is picked (TrashButton, exported for RunPropRows; 1.1 T6: a trail's too). The pen is a
 * sibling Button, never nested. While a row renames, the fly part is a plain div
 * with RenameField (an <input> is never inside a <button>).
 * Mouse enter sends hoverRun through hubState.sendHoverRun (dedup). Click -> onPick (every Button FOCUS_DISABLED, as in all of the hub: rule R15).
 * Number columns carry the useNumberSamples widths (no jitter).
 * RunLine is memoized on the row's own RunRow / RunLive fields, lift name, focus, renaming, settings, `t`, samples, state words and the stable callbacks.
 * Width (Overpass advances): name room 167 / 201 / 224 rem at 100 / 130 / 150 % text. The ellipsis is the net. The full name is tooltip line 1.
 */
import { memo, useEffect } from "react";
import type { MouseEvent } from "react";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit, useLocalization } from "cs2/l10n";
import { OPEN_STATE, RUN_END, RUN_GUN_WHY, RUN_HAZARD, RUN_KIND, RUN_SNOW_GAP, gradeScheme$ } from "../bindings";
import type { RunLive, RunRow } from "../bindings";
import type { Translate } from "../l10n";
import { isRunKind } from "./buildItems";
import { DANGER_WORDS, PATROL_RADIUS_M, SNOW_KEEP_CM, SNOW_OPEN_CM, hectares } from "./hubRules";
import { clockText } from "./trailMapRules";
import { sendHoverRun } from "./hubState";
import { HUB_FMT, HUB_LOC, bandEntry, runFeaturesEntry } from "./hubText";
import { BandMarker, HalfDot, KindStripe, LocText, Num, NumCell, Tip, TipLines, areaArg, cx, depthValue, numArg, slopeArg, useUnits } from "./parts";
import type { DisplayUnits } from "./units";
import type { NumberSamples } from "./parts";
import { RenameField } from "./RenameField";
import { trailLabel } from "./trailMapRules";
import styles from "./hub.module.scss";

/** The header buttons' guard (HubHeader noDrag, the vanilla close button's own, index.js@686490). On the pen,
*  preventDefault keeps the input focused. So a second click closes the field through the toggle (the unmount commits,
*  RenameField header). The alternative is a blur that commits, re-renders and lets the click land elsewhere. */
export function keepFocus(e: MouseEvent): void {
  e.preventDefault();
  e.stopPropagation();
}

export interface RunLineProps {
  row: RunRow;
  live: RunLive | undefined;
  /** Name of the lift that serves the run (LiftRow.name by RunRow.servedBy), or undefined. */
  liftName: string | undefined;
  t: Translate;
  samples: NumberSamples;
  focused: boolean;
  renaming: boolean;
  gating: boolean;
  backcountryPct: number;
  onPick: (row: RunRow) => void;
  /** Toggle the rename field of this row (id = entityId(row.entity)). */
  onPen: (row: RunRow) => void;
  onRename: (row: RunRow, text: string) => void;
  onRenameClose: () => void;
}

function runTip(p: RunLineProps, name: string, typeName: string, units: DisplayUnits, twelve: boolean): JSX.Element {
  const imperial = units.depthImperial;   // snow depth in cm or inches (Options > Weather)
  const { row, live, liftName, t, gating } = p;
  const rated = row.band >= 0;
  let openLine: string | JSX.Element | null = null;
  // r15 (slot 9 note): a trail a hazard keeps shut never reads "Open": its snow line says "Snow", and the hazard line below says why.
  // Contract 94 (r29): so does a trail the player closed (RunRow.closed), with the Closed line below
  const shut = (!!live && live.hazard !== RUN_HAZARD.None) || !!row.closed;
  if (!row.bound) openLine = t(HUB_LOC.runOpenNone);
  else if (!gating) openLine = t(HUB_LOC.runOpenGating);
  else if (live && live.snowEstimated) {
    // Nothing was read: the state alone, no share (T183)
    openLine = live.openState === 2 ? (shut ? null : t(HUB_LOC.runOpenEstOpen))
      : live.openState === 1 ? t(HUB_LOC.runOpenEstPartly)
        : live.openState === 0 ? t(HUB_LOC.runOpenEstClosed) : null;
  } else if (live && live.snowPct >= 0) {
    // The share is counted at the run's bar: SNOW_OPEN_CM while closed, SNOW_KEEP_CM once open (RunSnowRules.MeasuredShare). A patchy
    // run can be either (opening or closing), so its line names no depth
    const PCT = numArg(live.snowPct, Unit.Percentage);
    const depthArg = (cm: number) => imperial
      ? <LocText entry={HUB_FMT.snowDepthIn} args={{ DEPTH: numArg(depthValue(cm, true), Unit.Integer) }} />
      : <LocText entry={HUB_FMT.snowDepth} args={{ DEPTH: numArg(cm, Unit.Integer) }} />;
    openLine = live.openState === 2
      ? (shut ? <LocText key="o" entry={HUB_FMT.runOpenSnow} args={{ PCT, KEEP: depthArg(SNOW_KEEP_CM) }} />
        : <LocText key="o" entry={HUB_FMT.runOpenOpen} args={{ PCT, KEEP: depthArg(SNOW_KEEP_CM) }} />)
      : live.openState === 1 ? <LocText key="o" entry={HUB_FMT.runOpenPartly} args={{ PCT }} />
        : live.openState === 0
          // T268: while the top-to-bottom rule keeps it shut, "It opens at 60 %" would be false: the gap line below says why
          ? (live.snowGap
            ? <LocText key="o" entry={HUB_FMT.runOpenClosedGap} args={{ PCT, OPEN: depthArg(SNOW_OPEN_CM) }} />
            : <LocText key="o" entry={HUB_FMT.runOpenClosed} args={{ PCT, OPEN: depthArg(SNOW_OPEN_CM) }} />)
          : null;
  }
  // T268: where the snow is too thin for the run to open (the top-to-bottom rule), measured runs only
  const gapLine = !row.bound || !gating || !live ? null
    : live.snowGap === RUN_SNOW_GAP.Bottom ? t(HUB_LOC.runGapBottom)
      : live.snowGap === RUN_SNOW_GAP.Partway ? t(HUB_LOC.runGapPartway) : null;
  // 1.1 T6: a trail's stretches too thin to ski while some of it has snow, and its icy meters (TrailSnowModel segments)
  const thinLine = !live || !(live.thinM > 0) ? null
    : live.thinCount === 1 ? <LocText key="th" entry={HUB_FMT.runThinOne} args={{ M: numArg(live.thinM, Unit.Length) }} />
      : <LocText key="th" entry={HUB_FMT.runThin} args={{ M: numArg(live.thinM, Unit.Length), N: numArg(live.thinCount, Unit.Integer) }} />;
  const icyLine = live && live.icyM > 0 ? <LocText key="ic" entry={HUB_FMT.runIcy} args={{ M: numArg(live.icyM, Unit.Length) }} /> : null;
  // Why it is open or closed (the measured mean depth) and, on a gun run, what its snow guns do now
  const depthLine = row.bound && gating && live && live.snowDepthCm >= 0
    ? (imperial
      ? <LocText key="d" entry={HUB_FMT.runDepthIn} args={{ DEPTH: numArg(depthValue(live.snowDepthCm, true), Unit.Integer) }} />
      : <LocText key="d" entry={HUB_FMT.runDepth} args={{ DEPTH: numArg(live.snowDepthCm, Unit.Integer) }} />)
    : null;
  const gunWhy = live ? live.gunWhy : RUN_GUN_WHY.None;
  const gunLine = gunWhy === RUN_GUN_WHY.Making ? t(HUB_LOC.runGunsMaking)
    : gunWhy === RUN_GUN_WHY.DepthReached ? t(HUB_LOC.runGunsDepth)
      : gunWhy === RUN_GUN_WHY.TooWarm ? t(HUB_LOC.runGunsWarm)
        : gunWhy === RUN_GUN_WHY.OutOfSeason ? t(HUB_LOC.runGunsSeason)
          : gunWhy === RUN_GUN_WHY.Waiting ? t(HUB_LOC.runGunsWaiting)
            : gunWhy === RUN_GUN_WHY.Held ? t(HUB_LOC.runGunsHeld) : null;
  // 1.1 T354c (contract 88): why a trail takes no skiers for a hazard now, and its own danger word while it is Moderate or worse
  const hz = live ? live.hazard : RUN_HAZARD.None;
  const until = live ? clockText(live.hazardUntilMin, twelve) : null;
  const hazardLines: Array<string | JSX.Element | false> = [
    hz === RUN_HAZARD.Control && (until ? <LocText key="hc" entry={HUB_FMT.runHazardControl} args={{ TIME: until }} /> : t(HUB_LOC.runHazardControlNoTime)),
    hz === RUN_HAZARD.Danger && t(HUB_LOC.runHazardDanger),
    hz === RUN_HAZARD.Danger && <LocText key="hl" entry={HUB_FMT.runHazardLever} args={{ DIST: numArg(PATROL_RADIUS_M, Unit.Length) }} />,
    hz === RUN_HAZARD.Debris && (until ? <LocText key="hd" entry={HUB_FMT.runHazardDebrisTime} args={{ TIME: until }} /> : t(HUB_LOC.runHazardDebris)),
    !!live && live.hazardLevel >= 1 && live.hazardLevel < DANGER_WORDS.length
      && <LocText key="hv" entry={HUB_FMT.runHazardLevel} args={{ LEVEL: t(HUB_LOC[DANGER_WORDS[live.hazardLevel]]) }} />,
  ];
  let servedLine: string | JSX.Element | null = null;
  if (row.served) {
    servedLine = liftName ? <LocText key="s" entry={HUB_FMT.runServed} args={{ NAME: liftName }} /> : t(HUB_LOC.runServedAnon);
  } else if (row.member) {
    servedLine = <LocText key="s" entry={HUB_FMT.runNotServed} args={{ PCT: numArg(Math.round(row.servedFactor * 100), Unit.Percentage) }} />;
  }
  return (
    <TipLines
      lines={[
        name,
        `${typeName} · ${t(bandEntry(row.band, gradeScheme$.value, row.gradePct))}`,
        openLine,
        !!row.closed && t(HUB_LOC.trailClosed),
        ...hazardLines,
        gapLine,
        thinLine,
        icyLine,
        depthLine,
        gunLine,
        servedLine,
        // 1.1 S1b: a served run whose end reaches no lift (directly, by a run-out or through other runs) sends its skiers home there
        row.served && live && live.runEnd === RUN_END.Nowhere && t(HUB_LOC.runEndNowhere),
        row.member && row.typeFactor < 1 && row.kind !== RUN_KIND.CatTrack && t(HUB_LOC.runTypeNote),
        row.kind === RUN_KIND.CatTrack && t(HUB_LOC.runCatTrackNote),   // counts a quarter in the score and the capacity; always green
        row.member && {
          label: t(HUB_LOC.runValue),
          value: <LocText entry={HUB_FMT.runValueOf} args={{
            NOW: numArg(live ? live.valueNow : -1, Unit.FloatSingleFraction),
            FULL: numArg(row.valueFull, Unit.FloatSingleFraction),
          }} />,
        },
        row.member && <LocText key="v" entry={HUB_FMT.runValueParts} args={{
          B: numArg(row.bandValue, Unit.FloatTwoFractions),
          S: numArg(row.sizeFactor, Unit.FloatTwoFractions),
          T: numArg(row.typeFactor, Unit.FloatTwoFractions),
          L: numArg(row.servedFactor, Unit.FloatTwoFractions),
          O: numArg(live ? live.openFactor : -1, Unit.FloatTwoFractions),
        }} />,
        // A cat track's green is the tool's (graded under 25 %), not the rater's. The rater's crux / steepest read hairpins and
        // crossings higher (GradeBatch GR-20), so the rows stay off. Shown in degrees (T160); the data stays percent grade.
        rated && row.kind !== RUN_KIND.CatTrack && row.gradePct >= 0 && { label: t(HUB_LOC.cruxPitch), value: slopeArg(row.gradePct, units) },
        rated && row.kind !== RUN_KIND.CatTrack && row.steepestPct > row.gradePct && { label: t(HUB_LOC.steepestPatch), value: slopeArg(row.steepestPct, units) },
        { label: t(HUB_LOC.colArea), value: areaArg(hectares(row.areaM2), units.lengthImperial) },
        row.kind !== RUN_KIND.Natural && row.bound && {
          label: t(HUB_LOC.runCost),
          value: live && live.costMonth >= 0 ? <Num value={live.costMonth} unit={Unit.MoneyPerMonth} /> : "–",
        },
      ]}
    />
  );
}

/** The run's state as the lift rows' dot (hub redesign 2026-11-07, inventory #21). Open = filled. Partly open (patchy) = half-filled in the
*  caution color (icon scheme: the patchy icon of hub text, shape and color). Closed = a ring (the row dims too). Not linked = an empty slot
*  of the same width. The word is tooltip line 3. */
function RunDot({ state, hazard }: { state: number; hazard: number }): JSX.Element {
  // A trail the hazards keep shut (control, danger, debris) is a caution ring: closed, and not for want of snow
  if (hazard !== RUN_HAZARD.None) return <div className={cx(styles.liftDot, styles.liftDotRing, styles.liftRingWarn)} />;
  if (state === OPEN_STATE.Partly) return <HalfDot />;
  const cls = state === OPEN_STATE.Open ? styles.liftDotNormal
    : state === OPEN_STATE.Closed ? cx(styles.liftDotRing, styles.liftRingDim) : styles.liftDotNone;
  return <div className={cx(styles.liftDot, cls)} />;
}

/** A picked row's trash (the Runs view's context area, RunPropRows): an old cat track (deleteCatTrack) or a trail (1.1 T6, deleteTrail).
 *  The first click arms (tinted, the tooltip asks again). The second click calls onDelete. 4 s or leaving the row disarms. A plain
 *  two-click confirm: the hub has no modal confirm. `lines` = title, the fact line, the confirm line. */
export function TrashButton({ lines, armed, setArmed, onDelete }: {
  lines: readonly [string, string, string]; armed: boolean; setArmed: (on: boolean) => void; onDelete: () => void;
}): JSX.Element {
  useEffect(() => {
    if (!armed) return undefined;
    const id = setTimeout(() => setArmed(false), 4000);
    return () => clearTimeout(id);
  }, [armed, setArmed]);
  return (
    <Tip tip={<TipLines lines={[lines[0], armed ? lines[2] : lines[1]]} />}>
      <Button
        focusKey={FOCUS_DISABLED}
        variant="icon"
        src="Media/Glyphs/Trash.svg"
        tinted
        className={cx(styles.rowPen, armed && styles.rowTrashArmed)}
        onMouseDown={keepFocus}
        onSelect={() => {
          if (!armed) {
            setArmed(true);
            return;
          }
          setArmed(false);
          onDelete();
        }}
      />
    </Tip>
  );
}

function RunLineImpl(p: RunLineProps): JSX.Element {
  const { row, live, t, samples, focused, renaming, onPick, onPen, onRename, onRenameClose } = p;
  const typeName = isRunKind(row.kind) ? t(runFeaturesEntry(row.kind, row.gunSpacingM, row.lightSpacingM)) : "";
  const name = trailLabel(row.number, row.name || typeName);   // contract 87 (T355a): "12 Falcon Plunge" (number 0 = the name alone)
  const units = useUnits();   // the tooltip's area, slopes and snow depth (Options > Lengths and elevation, Slope, Weather)
  // Contract 94 (r29): a trail the player closed reads Closed (the ring, the row dimmed) whatever its snow says
  const state = row.closed ? OPEN_STATE.Closed : live ? live.openState : OPEN_STATE.None;
  const hazard = live ? live.hazard : RUN_HAZARD.None;
  const loc = useLocalization();
  const twelve = !!loc && !!loc.unitSettings && loc.unitSettings.timeFormat === 1;   // TimeFormat.TwelveHours (TodayCard's rule)
  const inner = (
    <>
      <RunDot state={state} hazard={hazard} />
      <BandMarker band={row.band} gradePct={row.gradePct} />
      <KindStripe kind={row.kind} />
      <div className={styles.rowName}>
        {renaming ? (
          <RenameField key="rename" initial={row.name} onCommit={(text) => onRename(row, text)} onClose={onRenameClose} />
        ) : name}
      </div>
      <div className={styles.liftMarkSlot}>{row.served ? "↑" : ""}</div>
      <NumCell samples={samples} kind="length" fallbackClass={styles.numLength} className={cx(row.approx && styles.numApprox)}>
        <Num value={row.lengthM} unit={Unit.Length} />
      </NumCell>
      <NumCell samples={samples} kind="height" fallbackClass={styles.numDrop} className={cx(row.approx && styles.numApprox)}>
        <Num value={row.dropM} unit={Unit.Height} />
      </NumCell>
    </>
  );
  return (
    <div
      className={cx(styles.runRow, focused && styles.runRowFocused, !row.bound && styles.listRowUnbound,
        (state === OPEN_STATE.Closed || hazard !== RUN_HAZARD.None) && !renaming && styles.runRowClosed, state === OPEN_STATE.Partly && styles.runRowPatchy)}
      onMouseEnter={() => sendHoverRun(row.entity)}
    >
      {renaming ? (
        <div className={styles.runFly}>{inner}</div>
      ) : (
        <Tip tip={runTip(p, name, typeName, units, twelve)}>
          <Button focusKey={FOCUS_DISABLED} theme={{ button: styles.runFly }} onSelect={() => onPick(row)}>
            {inner}
          </Button>
        </Tip>
      )}
      <Tip tip={<TipLines lines={[t(HUB_LOC.rename), t(HUB_LOC.renameTip)]} />}>
        <Button
          focusKey={FOCUS_DISABLED}
          variant="icon"
          src="Media/Glyphs/Pen.svg"
          tinted
          className={styles.rowPen}
          onMouseDown={keepFocus}
          onSelect={() => onPen(row)}
        />
      </Tip>
    </div>
  );
}

function sameRunRow(a: RunRow, b: RunRow): boolean {
  return a.name === b.name && a.number === b.number && a.kind === b.kind && a.bound === b.bound && a.lengthM === b.lengthM &&
    a.dropM === b.dropM && a.areaM2 === b.areaM2 && a.band === b.band && a.gradePct === b.gradePct &&
    a.steepestPct === b.steepestPct && a.approx === b.approx && a.member === b.member && a.served === b.served &&
    a.servedBy?.index === b.servedBy?.index && a.servedBy?.version === b.servedBy?.version &&
    a.valueFull === b.valueFull && a.bandValue === b.bandValue && a.sizeFactor === b.sizeFactor &&
    a.typeFactor === b.typeFactor && a.servedFactor === b.servedFactor &&
    a.gunSpacingM === b.gunSpacingM && a.lightSpacingM === b.lightSpacingM && a.trailKind === b.trailKind && a.signsOff === b.signsOff &&
    a.closed === b.closed &&   // contract 94 (r29)
    a.paidSteps === b.paidSteps &&   // wave 3 (T7 found it): the paid-once lines read it
    a.entity?.index === b.entity?.index && a.entity?.version === b.entity?.version;
}

function sameRunLive(a: RunLive | undefined, b: RunLive | undefined): boolean {
  if (a === b) return true;
  if (!a || !b) return false;
  return a.openState === b.openState && a.openFactor === b.openFactor && a.snowPct === b.snowPct &&
    a.snowEstimated === b.snowEstimated && a.valueNow === b.valueNow && a.costMonth === b.costMonth &&
    a.snowDepthCm === b.snowDepthCm && a.gunWhy === b.gunWhy &&
    a.snowGap === b.snowGap && a.runEnd === b.runEnd &&   // 1.1 T6: both drive tooltip lines and were missing here
    a.thinM === b.thinM && a.thinCount === b.thinCount && a.icyM === b.icyM &&
    a.hazard === b.hazard && a.hazardUntilMin === b.hazardUntilMin && a.hazardLevel === b.hazardLevel;   // 1.1 T354c
}

/** Re-render a row only when something it shows or uses changed. */
export const RunLine = memo(RunLineImpl, (a, b) =>
  a.t === b.t && a.samples === b.samples && a.focused === b.focused && a.renaming === b.renaming &&
  a.gating === b.gating && a.backcountryPct === b.backcountryPct && a.liftName === b.liftName &&
  a.onPick === b.onPick && a.onPen === b.onPen && a.onRename === b.onRename && a.onRenameClose === b.onRenameClose &&
  sameRunRow(a.row, b.row) && sameRunLive(a.live, b.live));

/** The list header: the name column's free cell (hubui round 2: the piste-map toggle moved to its own row above), then the Lift /
*  Length / Drop column labels and the pen column's spacer. It aligns with RunLine's cells (same padding, same NumCell blinds). */
export function RunHeader({ t, samples }: { t: Translate; samples: NumberSamples }): JSX.Element {
  return (
    <div className={styles.listHeader}>
      <div className={styles.listHeaderName} />
      <Tip tip={t(HUB_LOC.colLiftTip)}>
        <div className={styles.liftMarkSlot}>{t(HUB_LOC.colLift)}</div>
      </Tip>
      <Tip tip={t(HUB_LOC.colLengthTip)}>
        <div className={styles.headerCell}>
          <NumCell samples={samples} kind="length" fallbackClass={styles.numLength}>
            <span className={styles.colLabel}>{t(HUB_LOC.colLength)}</span>
          </NumCell>
        </div>
      </Tip>
      <Tip tip={t(HUB_LOC.colDropTip)}>
        <div className={styles.headerCell}>
          <NumCell samples={samples} kind="height" fallbackClass={styles.numDrop}>
            <span className={styles.colLabel}>{t(HUB_LOC.colDrop)}</span>
          </NumCell>
        </div>
      </Tip>
      <div className={styles.penSpacer} />
    </div>
  );
}
