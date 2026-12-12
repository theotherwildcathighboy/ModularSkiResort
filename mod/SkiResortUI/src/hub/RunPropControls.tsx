/*
 * src/hub/RunPropControls.tsx - the Runs view's rows for the trail tool and the focused run.
 * the trail tool's draw rows (Mode, Groomed, Snowmaking, Night lights, Signs) and the park palette moved to the build dock
 * (BuildDock.tsx). The rows here are the per-trail ones, with the dock's words.
 * A picked trail (RunRow.trailKind > 0): its name line carries Edit (editTrail: the trail tool in the trail's mode, flown to it; a second
 * click closes the tool; no tooltip) and the trash (deleteTrail: refunded). Then Closed (contract 94: a check box, setTrailClosed; C# owns
 * the value, RunRow.closed, the saved FlagClosed; any trail kind). Then the trail's stats (RunList TrailStats; Groomed,
 * Snowmaking and Night lights are the row's toggles), then Signs On / Off (setTrailSigns:
 * the trail's generated signs; a bowl carries none). A groomed trail then has Terrain park On / Off (setTrailPark) and, while on,
 * its facts line and Features: Edit (editParkFeatures: the trail tool's park mode on it, with the palette below), Auto line, Remove all.
 * A picked 1.0.x run area (trailKind 0): Groomed, then the spacing sliders as before. It has no Reshape any more: no hub path
 * paints a 1.0-style area. An old cat track keeps its trash (deleteCatTrack, not refunded).
 * The values are C#'s (RunRow.gunSpacingM / lightSpacingM: the spacing, 0 = off, -1 = it carries none). A click sends one trigger and C#
 * answers by pushing the row.
 * Panel file: no subscription of its own. RunsView passes the row and whether this trail's Edit opened the tool (reshapeRun$).
 */
import { useState } from "react";
import type { ReactNode } from "react";
import { Unit } from "cs2/l10n";
import { NULL_ENTITY, PARK_PICKS, RUN_KIND, RUN_PAID, RUN_PROP_SPACING_OFF, TRAIL_KIND, hubTriggers } from "../bindings";
import type { DrawRun, RunLive, RunRow } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry, Translate } from "../l10n";
import { RUN_PROP_SPACING_STOPS } from "./hubRules";
import { HUB_FMT, HUB_LOC } from "./hubText";
import { Act, Caption, LocText, TipLines, ToggleAct, TrashButton, cx, numArg } from "./parts";
import { Slider } from "./Slider";
import { reshapeRun$ } from "./hubState";
import { TrailStats } from "./RunList";
import styles from "./hub.module.scss";

/** A spacing row: caption, slider, readout. Left to right: Off, 200 m ... 20 m (RUN_PROP_SPACING_STOPS), so right is more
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

/* The feature tooltip, one idea per line: what the spacing is on, what it does, what Off saves, and the one-time fee (paid or
 * not: RunRow.paidSteps). A cat track pays its fee once at bind and nothing per feature (SkiRunFees), so its sliders say nothing about fees.
 * every line ends a sentence (test-hub-rules T-join reads this body). */
function spacingTip(t: Translate, what: "guns" | "lights", catTrack: boolean, paid: boolean): JSX.Element {
  const lines = what === "guns"
    ? catTrack ? [t(HUB_LOC.runPropsSpacingTipCatTrack), t(HUB_LOC.runPropsGunsCatTrack), t(HUB_LOC.runPropsGunsOffCatTrack)]
      : [t(HUB_LOC.runPropsSpacingTip), t(HUB_LOC.runPropsGunsOff)]
    : catTrack ? [t(HUB_LOC.runPropsSpacingTipCatTrack), t(HUB_LOC.runPropsLightsCatTrack), t(HUB_LOC.runPropsLightsOff)]
      : [t(HUB_LOC.runPropsSpacingTip), t(HUB_LOC.runPropsLightsEvening), t(HUB_LOC.runPropsLightsOff)];
  const fee = catTrack ? null : paid ? t(HUB_LOC.runPropsFeePaid) : t(HUB_LOC.runPropsFeeFirst);
  return <TipLines lines={[...lines, fee]} />;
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

/** The terrain park features' tooltips, by PARK_PICKS name (the build dock's palette, BuildDock.tsx). */
export const PARK_FEATURE_TEXT: Readonly<Record<(typeof PARK_PICKS)[number], LocEntry>> = {
  KICKER_S: HUB_LOC.parkFeatureKickerS, KICKER_M: HUB_LOC.parkFeatureKickerM, KICKER_L: HUB_LOC.parkFeatureKickerL, RAIL: HUB_LOC.parkFeatureRail,
  RAIL_KINK: HUB_LOC.parkFeatureRailKink, BOX: HUB_LOC.parkFeatureBox, BOX_WIDE: HUB_LOC.parkFeatureBoxWide, PIPE: HUB_LOC.parkFeaturePipe,
};

/* A groomed trail's terrain park rows: On / Off, then (on) the built and standing features with the month's upkeep, and Edit (the trail tool's
 * park mode on this trail), Auto line and Remove all (refunded). While Edit is on, the build dock shows the palette. */
function ParkRows({ row, editing, why }: { row: RunRow; editing: boolean; why: ParkWhy }): JSX.Element {
  const t = useT();
  const n = row.parkFeatures;
  return (
    <>
      <OnOffRow caption={t(HUB_LOC.trailPark)} tip={t(HUB_LOC.trailParkTip)} on={row.park}
        onSet={(on) => hubTriggers.setTrailPark(row.entity, on)} />
      {/* Off keeps the layout (saved and paid, not built, not billed) */}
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
          {/* why it adds nothing to the Attraction (closed, or no lift serves the trail) */}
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
        </>
      )}
    </>
  );
}

/** a park's "not counted" reason (hubRules parkUncounted), null = none. */
type ParkWhy = "trailParkUncountedClosed" | "trailParkUncountedNoLift" | null;

/** What the picked trail's stats read beside the row (RunsView passes them: the live row, the serving lift's name, snow gating). */
interface StatsProps { live: RunLive | undefined; liftName: string | undefined; gating: boolean }

/* A picked trail's rows. */
function TrailPropRows({ row, editing, draw, parkWhy, stats }: { row: RunRow; editing: boolean; draw: DrawRun; parkWhy: ParkWhy; stats: StatsProps }): JSX.Element {
  const t = useT();
  const [armed, setArmed] = useState(false);
  const kind = row.trailKind;
  const bowl = kind === TRAIL_KIND.Bowl;
  const catTrack = kind === TRAIL_KIND.CatTrack;
  const del: readonly [string, string, string] = catTrack
    ? [t(HUB_LOC.runDelete), t(HUB_LOC.trailDeleteTip), t(HUB_LOC.runDeleteConfirm)]
    : [t(HUB_LOC.trailDelete), t(HUB_LOC.trailDeleteTip), t(HUB_LOC.trailDeleteConfirm)];
  return (
    <>
      <div className={cx(styles.quickLine, styles.quickLineRow)}>
        <div className={styles.quickLineText}>{row.name}</div>
        {/* No tooltip: Edit explains itself, and the drag readout shows the edit fee (TrailTooltipSystem) */}
        <Act label={t(HUB_LOC.trailEdit)} on={editing && !draw.park}
          onSelect={() => {
            reshapeRun$.update(editing && !draw.park ? NULL_ENTITY : row.entity);
            hubTriggers.editTrail(row.entity);
          }} />
        <TrashButton lines={del} armed={armed} setArmed={setArmed} onDelete={() => hubTriggers.deleteTrail(row.entity)} />
      </div>
      <div className={styles.quickRow}>
        <ToggleAct label={t(HUB_LOC.trailClosed)} tip={t(HUB_LOC.trailClosedTip)} on={!!row.closed}
          onSelect={() => hubTriggers.setTrailClosed(row.entity, !row.closed)} />
      </div>
      {/* The stats; Groomed / Snowmaking / Night lights are the row's toggles (RunList rowToggles) */}
      <TrailStats row={row} live={stats.live} liftName={stats.liftName} gating={stats.gating} />
      <OnOffRow caption={t(HUB_LOC.trailSigns)} tip={bowl ? t(HUB_LOC.trailSignsBowl) : t(HUB_LOC.trailSignsTip)}
        on={bowl ? null : !row.signsOff} onSet={(on) => hubTriggers.setTrailSigns(row.entity, on)} />
      {kind === TRAIL_KIND.Groomed && <ParkRows row={row} editing={editing && draw.park} why={parkWhy} />}
    </>
  );
}

/* A picked 1.0.x run area's rows: its stats and the spacing sliders (Groomed is the row's toggle). An old cat track keeps its trash. No Reshape. */
function AreaPropRows({ row, stats }: { row: RunRow; stats: StatsProps }): JSX.Element {
  const t = useT();
  const [armed, setArmed] = useState(false);
  const guns = row.gunSpacingM;
  const lights = row.lightSpacingM;
  const catTrack = row.kind === RUN_KIND.CatTrack;
  return (
    <>
      <div className={cx(styles.quickLine, styles.quickLineRow)}>
        <div className={styles.quickLineText}>{row.name}</div>
        {catTrack && (
          <TrashButton lines={[t(HUB_LOC.runDelete), t(HUB_LOC.runDeleteTip), t(HUB_LOC.runDeleteConfirm)]} armed={armed} setArmed={setArmed}
            onDelete={() => hubTriggers.deleteCatTrack(row.entity)} />
        )}
      </div>
      <TrailStats row={row} live={stats.live} liftName={stats.liftName} gating={stats.gating} />
      <SpacingRow
        caption={t(HUB_LOC.runPropsGuns)}
        tip={guns < 0 ? t(HUB_LOC.runPropsNeedsGroomed) : spacingTip(t, "guns", catTrack, (row.paidSteps & RUN_PAID.Snowmaking) !== 0)}
        value={guns}
        onSet={(m) => hubTriggers.setRunGunSpacing(row.entity, m)}
      />
      <SpacingRow
        caption={t(HUB_LOC.runPropsLights)}
        tip={lights < 0 ? t(HUB_LOC.runPropsNeedsGroomed) : spacingTip(t, "lights", catTrack, (row.paidSteps & RUN_PAID.Lights) !== 0)}
        value={lights}
        onSet={(m) => hubTriggers.setRunLightSpacing(row.entity, m)}
      />
    </>
  );
}

/** The picked run's rows: a trail's (contract 70) or a 1.0.x run area's. `editing` = this trail's Edit opened the trail tool. */
export function RunPropRows({ row, editing, draw, parkWhy = null, live, liftName, gating }: {
  row: RunRow; editing: boolean; draw: DrawRun; parkWhy?: ParkWhy; live: RunLive | undefined; liftName: string | undefined; gating: boolean;
}): JSX.Element {
  const stats = { live, liftName, gating };
  return row.trailKind > 0 ? <TrailPropRows row={row} editing={editing} draw={draw} parkWhy={parkWhy} stats={stats} /> : <AreaPropRows row={row} stats={stats} />;
}
