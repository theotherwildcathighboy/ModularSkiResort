/*
 * src/hub/RunPropControls.tsx - the Runs view's rows for the trail tool and the focused run (run types R3, DECISIONS 578; 1.1 T6).
 * Trail tool open (the Trail tile, contract 70): DrawRunRows. Trail or Bowl (the tool's stroke or bowl brush), then for a trail Groomed
 * and its Snow guns / Lights as On / Off (a trail's features are flags; the props stand at the Options density's spacing). A bowl carries
 * none of them: one note says so.
 * A picked trail (RunRow.trailKind > 0): its name line carries Edit (editTrail: the trail tool in the trail's mode, flown to it; a second
 * click closes the tool) and the trash (deleteTrail: refunded). Then Groomed (groomed and natural trails), Snow guns and Lights On / Off
 * (setTrailGuns / setTrailLights; a natural trail and a bowl carry none, the rows say why), then Signs On / Off (1.1 T7, setTrailSigns:
 * the trail's generated signs; a bowl carries none). A groomed trail then has Terrain park On / Off (1.1 T355c, setTrailPark) and, while on,
 * its facts line and Features: Edit (editParkFeatures: the trail tool's park mode on it, with the palette below), Auto line, Remove all.
 * The palette picks the park mode's feature (setDrawRun "parkPick"); DrawRunRows shows it alone when the park mode opened without the row.
 * A picked 1.0.x run area (trailKind 0): Groomed, then the spacing sliders as before (r3/sliders). It has no Reshape any more: no hub path
 * paints a 1.0-style area (1.1 T6). An old cat track keeps its trash (deleteCatTrack, not refunded).
 * The values are C#'s (RunRow.gunSpacingM / lightSpacingM: the spacing, 0 = off, -1 = it carries none). A click sends one trigger and C#
 * answers by pushing the row.
 * Panel file: no subscription of its own. RunsView passes the row and whether this trail's Edit opened the tool (reshapeRun$).
 */
import { useState } from "react";
import type { ReactNode } from "react";
import { Unit } from "cs2/l10n";
import { NULL_ENTITY, PARK_PICKS, RUN_KIND, RUN_PAID, RUN_PROP_SPACING_OFF, TRAIL_KIND, hubTriggers } from "../bindings";
import type { DrawRun, RunRow } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry, Translate } from "../l10n";
import { RUN_PROP_SPACING_STOPS } from "./hubRules";
import { HUB_FMT, HUB_LOC } from "./hubText";
import { LocText, TipLines, cx, numArg } from "./parts";
import { Slider } from "./Slider";
import { reshapeRun$ } from "./hubState";
import { TrashButton } from "./RunList";
import { Act, Caption } from "./QuickRunsControls";
import styles from "./hub.module.scss";

/** A spacing row (r3/sliders): caption, slider, readout. Left to right: Off, 200 m ... 20 m (RUN_PROP_SPACING_STOPS), so right is more
 *  guns or lights. A kind's default between two rungs (90 m) sits between them until the player moves it. C# gets one trigger, on
 *  release: a change re-emits the run, so dragging sends nothing. -1 = no row value (the run carries none): disabled, "–". */
function SpacingRow({ caption, tip, value, onSet }: { caption: string; tip: ReactNode; value: number; onSet: (meters: number) => void }): JSX.Element {
  const t = useT();
  const off = t(HUB_LOC.runPropsOff);
  const fmt = (v: number): ReactNode => (v <= RUN_PROP_SPACING_OFF ? off : numArg(v, Unit.Length));
  return (
    <div className={styles.quickRow}>
      <Caption text={caption} />
      <Slider ticks stops={RUN_PROP_SPACING_STOPS} value={value} format={fmt} samples={SPACING_SAMPLES.map(fmt)} tip={tip}
        onCommit={onSet} />
    </div>
  );
}
const SPACING_SAMPLES: readonly number[] = [RUN_PROP_SPACING_OFF, 200];

/* The feature tooltip, one idea per line (r3/sliders): what the spacing is on, what it does, what Off saves, and the one-time fee. */
function spacingTip(t: Translate, what: "guns" | "lights", catTrack: boolean, fee: string | null): JSX.Element {
  const lines = what === "guns"
    ? catTrack ? [t(HUB_LOC.runPropsSpacingTipCatTrack), t(HUB_LOC.runPropsGunsCatTrack), t(HUB_LOC.runPropsGunsOffCatTrack)]
      : [t(HUB_LOC.runPropsSpacingTip), t(HUB_LOC.runPropsGunsOff)]
    : catTrack ? [t(HUB_LOC.runPropsSpacingTipCatTrack), t(HUB_LOC.runPropsLightsCatTrack), t(HUB_LOC.runPropsLightsOff)]
      : [t(HUB_LOC.runPropsSpacingTip), t(HUB_LOC.runPropsLightsEvening), t(HUB_LOC.runPropsLightsOff)];
  return <TipLines lines={[...lines, fee]} />;
}

/* A trail feature's tooltip (On / Off): what it does and what Off saves. A cat track's own lines. */
function featureTip(t: Translate, what: "guns" | "lights", catTrack: boolean): string {
  const lines = what === "guns"
    ? catTrack ? [t(HUB_LOC.runPropsGunsCatTrack), t(HUB_LOC.runPropsGunsOffCatTrack)] : [t(HUB_LOC.runPropsGunsOff)]
    : catTrack ? [t(HUB_LOC.runPropsLightsCatTrack), t(HUB_LOC.runPropsLightsOff)] : [t(HUB_LOC.runPropsLightsEvening), t(HUB_LOC.runPropsLightsOff)];
  return [...lines, t(HUB_LOC.trailPropsSpacing)].join(" ");
}

/* An On / Off row. `on` null = the feature is not carried: both disabled, the tip says why. */
function OnOffRow({ caption, tip, on, onSet }: { caption: string; tip: string; on: boolean | null; onSet: (on: boolean) => void }): JSX.Element {
  const t = useT();
  const carried = on !== null;
  return (
    <div className={styles.quickRow}>
      <Caption text={caption} />
      <Act label={t(HUB_LOC.runPropsOn)} tip={tip} on={on === true} disabled={!carried} onSelect={() => onSet(true)} />
      <Act label={t(HUB_LOC.runPropsOff)} tip={tip} next on={on === false} disabled={!carried} onSelect={() => onSet(false)} />
    </div>
  );
}

/* The Trail tile's option rows while the trail tool is open (contract 70): what the next stroke builds. */
export function DrawRunRows({ draw }: { draw: DrawRun }): JSX.Element {
  const t = useT();
  const needs = t(HUB_LOC.trailPropsNeedsGroomed);
  if (draw.park)   // T355c: the park mode opened without the trail's row (the bridge, a refused pick): the palette alone
    return (
      <>
        <div className={styles.quickLine}>{t(HUB_LOC.trailParkFeatures)}</div>
        <ParkPalette pick={draw.parkPick} />
      </>
    );
  return (
    <>
      <div className={styles.quickLine}>{t(draw.bowl ? HUB_LOC.drawBowlTitle : HUB_LOC.drawRunTitle)}</div>
      <div className={styles.quickRow}>
        <Caption text={t(HUB_LOC.drawShape)} />
        <Act label={t(HUB_LOC.drawShapeTrail)} tip={t(HUB_LOC.drawShapeTrailTip)} on={!draw.bowl} onSelect={() => hubTriggers.setDrawRun("bowl", 0)} />
        <Act label={t(HUB_LOC.drawShapeBowl)} tip={t(HUB_LOC.trailBowlNote)} next on={draw.bowl} onSelect={() => hubTriggers.setDrawRun("bowl", 1)} />
      </div>
      {draw.bowl ? (
        <div className={styles.dimLine}>{t(HUB_LOC.trailBowlNote)}</div>
      ) : (
        <>
          <OnOffRow caption={t(HUB_LOC.runPropsGroomed)} tip={t(HUB_LOC.trailPropsGroomedTip)} on={draw.groomed}
            onSet={(on) => hubTriggers.setDrawRun("groomed", on ? 1 : 0)} />
          <OnOffRow caption={t(HUB_LOC.runPropsGuns)} tip={draw.groomed ? featureTip(t, "guns", false) : needs} on={draw.groomed ? draw.guns : null}
            onSet={(on) => hubTriggers.setDrawRun("guns", on ? 1 : 0)} />
          <OnOffRow caption={t(HUB_LOC.runPropsLights)} tip={draw.groomed ? featureTip(t, "lights", false) : needs} on={draw.groomed ? draw.lights : null}
            onSet={(on) => hubTriggers.setDrawRun("lights", on ? 1 : 0)} />
        </>
      )}
    </>
  );
}

/* A 1.0.x run area's Groomed row (a re-emit). */
function GroomedRow({ row }: { row: RunRow | undefined }): JSX.Element {
  const t = useT();
  const piste = !!row && row.kind !== RUN_KIND.CatTrack;
  const groomed = piste && row.kind !== RUN_KIND.Natural;
  const tip = !row ? t(HUB_LOC.runPropsGroomedTip) : `${t(HUB_LOC.runPropsGroomedTip)} ${paidNote(t, row, RUN_PAID.Groomed)}`;
  return (
    <div className={styles.quickRow}>
      <Caption text={t(HUB_LOC.runPropsGroomed)} />
      <Act label={t(HUB_LOC.runPropsOn)} tip={tip} on={groomed} disabled={!piste}
        onSelect={() => { if (row) hubTriggers.setRunGroomed(row.entity, true); }} />
      <Act label={t(HUB_LOC.runPropsOff)} tip={tip} next on={piste && !groomed} disabled={!piste}
        onSelect={() => { if (row) hubTriggers.setRunGroomed(row.entity, false); }} />
    </div>
  );
}

/* The paid-once note of a feature. The feature is free again once its step is paid. Otherwise its first time on pays a step.
 * A cat track pays its fee once at bind and nothing per feature (SkiRunFees), so its sliders say nothing about fees. */
function paidNote(t: Translate, row: RunRow, bit: number): string {
  return (row.paidSteps & bit) !== 0 ? t(HUB_LOC.runPropsPaid) : t(HUB_LOC.runPropsUnpaid);
}

/* The terrain park palette (1.1 T355c): one pick for the trail tool's park mode (setDrawRun "parkPick"; keys 1 to 8 do the same). Grouped
 * by kind, in PARK_PICKS order: kickers 0-2, rails 3-4, boxes 5-6, the halfpipe 7. */
const PARK_GROUPS: ReadonlyArray<{ caption: LocEntry; picks: ReadonlyArray<readonly [number, LocEntry]> }> = [
  { caption: HUB_LOC.parkGroupKickers, picks: [[0, HUB_LOC.parkPickSmall], [1, HUB_LOC.parkPickMedium], [2, HUB_LOC.parkPickLarge]] },
  { caption: HUB_LOC.parkGroupRails, picks: [[3, HUB_LOC.parkPickStraight], [4, HUB_LOC.parkPickKinked]] },
  { caption: HUB_LOC.parkGroupBoxes, picks: [[5, HUB_LOC.parkPickNarrow], [6, HUB_LOC.parkPickWide]] },
  { caption: HUB_LOC.parkGroupPipe, picks: [[7, HUB_LOC.parkFeaturePipe]] },
];
const PARK_FEATURE_TEXT: Readonly<Record<(typeof PARK_PICKS)[number], LocEntry>> = {
  KICKER_S: HUB_LOC.parkFeatureKickerS, KICKER_M: HUB_LOC.parkFeatureKickerM, KICKER_L: HUB_LOC.parkFeatureKickerL, RAIL: HUB_LOC.parkFeatureRail,
  RAIL_KINK: HUB_LOC.parkFeatureRailKink, BOX: HUB_LOC.parkFeatureBox, BOX_WIDE: HUB_LOC.parkFeatureBoxWide, PIPE: HUB_LOC.parkFeaturePipe,
};

function ParkPalette({ pick }: { pick: number }): JSX.Element {
  const t = useT();
  return (
    <>
      {PARK_GROUPS.map((g) => (
        <div key={g.caption[0]} className={styles.quickRow}>
          <Caption text={t(g.caption)} />
          {g.picks.map(([i, label], k) => (
            <Act key={i} label={t(label)} tip={t(PARK_FEATURE_TEXT[PARK_PICKS[i]])} next={k > 0} on={pick === i}
              onSelect={() => hubTriggers.setDrawRun("parkPick", i)} />
          ))}
        </div>
      ))}
    </>
  );
}

/* A groomed trail's terrain park rows: On / Off, then (on) the built and standing features with the month's upkeep, and Edit (the trail tool's
 * park mode on this trail), Auto line and Remove all (refunded). While Edit is on, the palette. */
function ParkRows({ row, editing, pick, why }: { row: RunRow; editing: boolean; pick: number; why: ParkWhy }): JSX.Element {
  const t = useT();
  const n = row.parkFeatures;
  return (
    <>
      <OnOffRow caption={t(HUB_LOC.trailPark)} tip={t(HUB_LOC.trailParkTip)} on={row.park}
        onSet={(on) => hubTriggers.setTrailPark(row.entity, on)} />
      {/* critique v1 M4: Off keeps the layout (saved and paid, not built, not billed) */}
      {!row.park && n > 0 && (
        <div className={styles.dimLine}>
          {n === 1 ? t(HUB_LOC.trailParkKeptOne) : <LocText entry={HUB_FMT.parkFactsKept} args={{ N: numArg(n, Unit.Integer) }} />}
        </div>
      )}
      {row.park && (
        <>
          <div className={styles.dimLine}>
            {n === 0 ? t(HUB_FMT.parkFactsNone)
              : n === 1 ? <LocText entry={HUB_FMT.parkFactsOne} args={{ S: numArg(row.parkStanding, Unit.Integer), MONEY: numArg(row.parkUpkeep, Unit.Money) }} />
                : <LocText entry={HUB_FMT.parkFacts} args={{ N: numArg(n, Unit.Integer), S: numArg(row.parkStanding, Unit.Integer), MONEY: numArg(row.parkUpkeep, Unit.Money) }} />}
          </div>
          {/* critique v1 M6: why it adds nothing to the Attraction (closed, or no lift serves the trail) */}
          {why && <div className={styles.dimLine}>{t(HUB_LOC[why])}</div>}
          <div className={styles.quickRow}>
            <Caption text={t(HUB_LOC.trailParkFeatures)} />
            <Act label={t(HUB_LOC.trailEdit)} tip={t(HUB_LOC.trailParkEditTip)} on={editing}
              onSelect={() => {
                reshapeRun$.update(editing ? NULL_ENTITY : row.entity);
                hubTriggers.editParkFeatures(row.entity);
              }} />
            <Act label={t(HUB_LOC.trailParkAuto)} tip={t(HUB_LOC.trailParkAutoTip)} next onSelect={() => hubTriggers.parkAutoLine(row.entity)} />
            <Act label={t(HUB_LOC.trailParkClear)} tip={t(HUB_LOC.trailParkClearTip)} next disabled={n === 0}
              onSelect={() => hubTriggers.parkClear(row.entity)} />
          </div>
          {editing && <ParkPalette pick={pick} />}
        </>
      )}
    </>
  );
}

/** 1.1 T355c: a park's "not counted" reason (hubRules parkUncounted), null = none. */
type ParkWhy = "trailParkUncountedClosed" | "trailParkUncountedNoLift" | null;

/* A picked trail's rows (1.1 T6). */
function TrailPropRows({ row, editing, draw, parkWhy }: { row: RunRow; editing: boolean; draw: DrawRun; parkWhy: ParkWhy }): JSX.Element {
  const t = useT();
  const [armed, setArmed] = useState(false);
  const kind = row.trailKind;
  const bowl = kind === TRAIL_KIND.Bowl;
  const catTrack = kind === TRAIL_KIND.CatTrack;
  const groomable = kind === TRAIL_KIND.Groomed || kind === TRAIL_KIND.Natural;
  const carries = kind === TRAIL_KIND.Groomed || catTrack;
  const needs = bowl ? t(HUB_LOC.trailBowlNote) : t(HUB_LOC.trailPropsNeedsGroomed);
  const del: readonly [string, string, string] = catTrack
    ? [t(HUB_LOC.runDelete), t(HUB_LOC.trailDeleteTip), t(HUB_LOC.runDeleteConfirm)]
    : [t(HUB_LOC.trailDelete), t(HUB_LOC.trailDeleteTip), t(HUB_LOC.trailDeleteConfirm)];
  return (
    <>
      <div className={cx(styles.quickLine, styles.quickLineRow)}>
        <div className={styles.quickLineText}>{row.name}</div>
        <Act label={t(HUB_LOC.trailEdit)} tip={t(bowl ? HUB_LOC.trailEditBowlTip : HUB_LOC.trailEditTip)} on={editing && !draw.park}
          onSelect={() => {
            reshapeRun$.update(editing && !draw.park ? NULL_ENTITY : row.entity);
            hubTriggers.editTrail(row.entity);
          }} />
        <TrashButton lines={del} armed={armed} setArmed={setArmed} onDelete={() => hubTriggers.deleteTrail(row.entity)} />
      </div>
      {groomable && (
        <OnOffRow caption={t(HUB_LOC.runPropsGroomed)} tip={t(HUB_LOC.trailPropsGroomedTip)} on={kind === TRAIL_KIND.Groomed}
          onSet={(on) => hubTriggers.setRunGroomed(row.entity, on)} />
      )}
      <OnOffRow caption={t(HUB_LOC.runPropsGuns)} tip={carries ? featureTip(t, "guns", catTrack) : needs}
        on={carries ? row.gunSpacingM > 0 : null} onSet={(on) => hubTriggers.setTrailGuns(row.entity, on)} />
      <OnOffRow caption={t(HUB_LOC.runPropsLights)} tip={carries ? featureTip(t, "lights", catTrack) : needs}
        on={carries ? row.lightSpacingM > 0 : null} onSet={(on) => hubTriggers.setTrailLights(row.entity, on)} />
      <OnOffRow caption={t(HUB_LOC.trailSigns)} tip={bowl ? t(HUB_LOC.trailSignsBowl) : t(HUB_LOC.trailSignsTip)}
        on={bowl ? null : !row.signsOff} onSet={(on) => hubTriggers.setTrailSigns(row.entity, on)} />
      {kind === TRAIL_KIND.Groomed && <ParkRows row={row} editing={editing && draw.park} pick={draw.parkPick} why={parkWhy} />}
    </>
  );
}

/* A picked 1.0.x run area's rows: Groomed and the spacing sliders. An old cat track keeps its trash. No Reshape (1.1 T6). */
function AreaPropRows({ row }: { row: RunRow }): JSX.Element {
  const t = useT();
  const [armed, setArmed] = useState(false);
  const guns = row.gunSpacingM;
  const lights = row.lightSpacingM;
  const catTrack = row.kind === RUN_KIND.CatTrack;
  const feeLine = (bit: number): string | null => (catTrack ? null : (row.paidSteps & bit) !== 0 ? t(HUB_LOC.runPropsFeePaid) : t(HUB_LOC.runPropsFeeFirst));
  return (
    <>
      <div className={cx(styles.quickLine, styles.quickLineRow)}>
        <div className={styles.quickLineText}>{row.name}</div>
        {catTrack && (
          <TrashButton lines={[t(HUB_LOC.runDelete), t(HUB_LOC.runDeleteTip), t(HUB_LOC.runDeleteConfirm)]} armed={armed} setArmed={setArmed}
            onDelete={() => hubTriggers.deleteCatTrack(row.entity)} />
        )}
      </div>
      {!catTrack && <GroomedRow row={row} />}
      <SpacingRow
        caption={t(HUB_LOC.runPropsGuns)}
        tip={guns < 0 ? t(HUB_LOC.runPropsNeedsGroomed) : spacingTip(t, "guns", catTrack, feeLine(RUN_PAID.Snowmaking))}
        value={guns}
        onSet={(m) => hubTriggers.setRunGunSpacing(row.entity, m)}
      />
      <SpacingRow
        caption={t(HUB_LOC.runPropsLights)}
        tip={lights < 0 ? t(HUB_LOC.runPropsNeedsGroomed) : spacingTip(t, "lights", catTrack, feeLine(RUN_PAID.Lights))}
        value={lights}
        onSet={(m) => hubTriggers.setRunLightSpacing(row.entity, m)}
      />
    </>
  );
}

/** The picked run's rows: a trail's (contract 70) or a 1.0.x run area's. `editing` = this trail's Edit opened the trail tool. */
export function RunPropRows({ row, editing, draw, parkWhy = null }: { row: RunRow; editing: boolean; draw: DrawRun; parkWhy?: ParkWhy }): JSX.Element {
  return row.trailKind > 0 ? <TrailPropRows row={row} editing={editing} draw={draw} parkWhy={parkWhy} /> : <AreaPropRows row={row} />;
}
