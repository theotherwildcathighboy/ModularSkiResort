/*
 * src/hub/RunPropControls.tsx - the Runs view's per-trail rows for the picked trail or 1.0.x run area, in the dock's words (the
 * trail tool's draw rows and the park palette are in BuildDock.tsx).
 * The values are C#'s (RunRow fields; spacing 0 = off, -1 = it carries none): a click sends one trigger and C# answers by pushing the row.
 * No hub path paints a 1.0-style run area, so a picked run area has no Reshape.
 * Panel file: no subscription of its own. RunsView passes the row and whether this trail's Edit opened the tool (reshapeRun$).
 * Engine notes: EngineNotes/RunPropControls.tsx.md
 */
import { useState } from "react";
import type { ReactNode } from "react";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import { Button } from "cs2/ui";
import { NULL_ENTITY, PARK_PICKS, PARK_WAIT, RUN_KIND, RUN_PAID, RUN_PROP_SPACING_OFF, TRAIL_GROUND, TRAIL_KIND, hubTriggers } from "../bindings";
import type { DrawRun, JoinRefused, RunLive, RunRow } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry, Translate } from "../l10n";
import { RUN_PROP_SPACING_STOPS, isCatTrackRow } from "./hubRules";
import { HUB_FMT, HUB_LOC, JOIN_WHY, TRAIL_JOIN_WHY } from "./hubText";
import { Act, BandMarker, Caption, Glyph, LocText, Tip, TipLines, ToggleAct, TrashButton, cx, depthValue, numArg, useUnits } from "./parts";
import type { TipLine } from "./parts";
import { Slider } from "./Slider";
import { CLICK_SOUND } from "./sounds";
import { GLYPH_FOLD_OPEN } from "./fit";
import { NO_FOCUS, focused$, reshapeRun$ } from "./hubState";
import { TrailStats, runTitle } from "./RunList";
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
  const imperial = useUnits().depthImperial;   // the snow depth in cm or inches (Options > Weather)
  const depthArg = (cm: number) => imperial
    ? <LocText entry={HUB_FMT.snowDepthIn} args={{ DEPTH: numArg(depthValue(cm, true), Unit.Integer) }} />
    : <LocText entry={HUB_FMT.snowDepth} args={{ DEPTH: numArg(cm, Unit.Integer) }} />;
  // why a built feature waits (RunRow.parkWait: 1 snow guns off, 2 snow; the snow under it and the depth it stands at)
  const waitLine = n > 0 && row.parkStanding < n
    ? row.parkWait === PARK_WAIT.Guns ? t(HUB_LOC.parkWaitGuns)
      : row.parkWait === PARK_WAIT.Snow
        ? (row.parkWaitNowCm >= 0
          ? <LocText entry={HUB_FMT.parkWaitSnow} args={{ NOW: depthArg(row.parkWaitNowCm), NEED: depthArg(row.parkWaitNeedCm) }} />
          : <LocText entry={HUB_FMT.parkWaitSnowNew} args={{ NEED: depthArg(row.parkWaitNeedCm) }} />)
        : null
    : null;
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
          {waitLine && <div className={styles.dimLine}>{waitLine}</div>}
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
interface StatsProps { live: RunLive | undefined; liftName: string | undefined; gating: boolean; night: number; closedSeason?: boolean }

/** The names of the trails the picked trail's loose top / bottom stops short of (RunRow.joinTop / joinBottom), null = none. */
export interface JoinNames { top: string | null; bottom: string | null; refused: JoinRefused | null }

/* The picked run's title: band marker and name (area-name size, bold), the row's buttons at the right. The full name is the tooltip.
   A click on the name folds the detail, as a second click on the trail's row does: the list is back without scrolling to that row. */
function DetailTitle({ row, children }: { row: RunRow; children?: ReactNode }): JSX.Element {
  const t = useT();
  const name = runTitle(row, t);
  return (
    <div className={cx(styles.quickLine, styles.quickLineRow)}>
      <Tip tip={name}>
        <Button focusKey={FOCUS_DISABLED} theme={{ button: styles.detailFold }} selectSound={CLICK_SOUND.fold}
          onSelect={() => { reshapeRun$.update(NULL_ENTITY); focused$.update(NO_FOCUS); }}>
          <Glyph src={GLYPH_FOLD_OPEN} className={styles.foldMark} />
          <BandMarker band={row.band} gradePct={row.gradePct} catTrack={isCatTrackRow(row)} />
          <div className={styles.quickLineText}>{name}</div>
        </Button>
      </Tip>
      {children}
    </div>
  );
}

/* Why Connect left the picked trail's or cat track's end as it was, or why the trail was not graded. */
function JoinRefusedNote({ r, catTrack }: { r: JoinRefused; catTrack: boolean }): JSX.Element {
  const t = useT();
  const why = (catTrack || r.ground ? undefined : TRAIL_JOIN_WHY[r.why]) ?? JOIN_WHY[r.why];
  const title = r.ground ? HUB_LOC.trailGroundRefused : catTrack ? (r.partly ? HUB_LOC.joinPartly : HUB_LOC.joinRefused) : r.partly ? HUB_LOC.trailJoinPartly : HUB_LOC.trailJoinRefused;
  return (
    <div className={styles.noteArea}>
      <div className={styles.note1}>{t(title)}</div>
      <div className={styles.note1}>
        {why ? t(why) : <LocText entry={HUB_FMT.joinWhyTooSteep} args={{ SHORT: numArg(r.shortM, Unit.Length) }} />}
      </div>
    </div>
  );
}

/* The Ground option of a built trail: as it is, a graded road, or one that only digs. A road does not say which of the two it is. */
function GroundRow({ row }: { row: RunRow }): JSX.Element {
  const t = useT();
  const road = row.trailKind === TRAIL_KIND.CatTrack;
  const cost = (n: number): TipLine => (road ? null : n > 0
    ? <LocText key="cost" entry={HUB_FMT.trailGroundCost} args={{ COST: numArg(n, Unit.Money) }} /> : t(HUB_LOC.trailJoinEndTip));
  const set = (g: number) => () => hubTriggers.setTrailGround(row.entity, g);
  return (
    <div className={styles.quickRow}>
      <Caption text={t(HUB_LOC.trailGround)} />
      <Act label={t(HUB_LOC.trailGroundAsIs)} tip={road ? t(HUB_LOC.trailGroundAsIsTip) : undefined} on={!road} onSelect={set(TRAIL_GROUND.AsIs)} />
      <Act label={t(HUB_LOC.dockRoad)} tip={<TipLines lines={[t(HUB_LOC.dockRoadTip), cost(row.roadCost)]} />} next on={road} onSelect={set(TRAIL_GROUND.Graded)} />
      <Act label={t(HUB_LOC.catTrackSkiWay)} tip={<TipLines lines={[t(HUB_LOC.catTrackSkiWayTip), cost(row.digCost)]} />} next disabled={road}
        onSelect={set(TRAIL_GROUND.DigOnly)} />
    </div>
  );
}

/* A picked trail's rows. */
function TrailPropRows({ row, editing, draw, parkWhy, stats, joins }: { row: RunRow; editing: boolean; draw: DrawRun; parkWhy: ParkWhy; stats: StatsProps; joins: JoinNames }): JSX.Element {
  const t = useT();
  const [armed, setArmed] = useState(false);
  const kind = row.trailKind;
  const bowl = kind === TRAIL_KIND.Bowl;
  const catTrack = kind === TRAIL_KIND.CatTrack;
  const back = <LocText entry={HUB_FMT.trailRefund} args={{ MONEY: numArg(row.refund, Unit.Money) }} />;
  const del: readonly [string, JSX.Element, string] = catTrack
    ? [t(HUB_LOC.runDelete), back, t(HUB_LOC.runDeleteConfirm)]
    : [t(HUB_LOC.trailDelete), back, t(HUB_LOC.trailDeleteConfirm)];
  return (
    <>
      <DetailTitle row={row}>
        {/* No tooltip: Edit explains itself, and the drag readout shows the edit fee (TrailTooltipSystem) */}
        <Act label={t(HUB_LOC.trailEdit)} on={editing && !draw.park}
          onSelect={() => {
            reshapeRun$.update(editing && !draw.park ? NULL_ENTITY : row.entity);
            hubTriggers.editTrail(row.entity);
          }} />
        {/* only while an end stops short of another trail; the tooltip names it */}
        {(joins.top !== null || joins.bottom !== null) && (
          <Act label={t(HUB_LOC.trailJoinEnd)} next onSelect={() => hubTriggers.joinLooseEnd(row.entity)}
            tip={<TipLines lines={[
              joins.top !== null && <LocText key="top" entry={HUB_FMT.trailJoinEndTop} args={{ NAME: joins.top }} />,
              joins.bottom !== null && <LocText key="bottom" entry={HUB_FMT.trailJoinEndBottom} args={{ NAME: joins.bottom }} />,
              !catTrack && t(HUB_LOC.trailJoinEndWhy),   // skiers do not count for a cat track
              t(catTrack ? HUB_LOC.trailJoinEndTrackTip : HUB_LOC.trailJoinEndTip),
            ]} />} />
        )}
        {row.undo && <Act label={t(HUB_LOC.trailUndo)} next onSelect={() => hubTriggers.undoTrail(row.entity)} />}
        <TrashButton lines={del} armed={armed} setArmed={setArmed} onDelete={() => hubTriggers.deleteTrail(row.entity)} />
      </DetailTitle>
      {joins.refused && (joins.refused.ground || joins.top !== null || joins.bottom !== null) && <JoinRefusedNote r={joins.refused} catTrack={catTrack} />}
      <div className={styles.quickRow}>
        <ToggleAct label={t(HUB_LOC.trailClose)} tip={t(HUB_LOC.trailClosedTip)} on={!!row.closed}
          onSelect={() => hubTriggers.setTrailClosed(row.entity, !row.closed)} />
      </div>
      {/* The stats; Groomed / Snowmaking / Night lights are the row's toggles (RunList rowToggles) */}
      <TrailStats row={row} live={stats.live} liftName={stats.liftName} gating={stats.gating} night={stats.night} closedSeason={stats.closedSeason} />
      {!bowl && <GroundRow row={row} />}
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
      <DetailTitle row={row}>
        {catTrack && (
          <TrashButton lines={[t(HUB_LOC.runDelete), t(HUB_LOC.runDeleteTip), t(HUB_LOC.runDeleteConfirm)]} armed={armed} setArmed={setArmed}
            onDelete={() => hubTriggers.deleteCatTrack(row.entity)} />
        )}
      </DetailTitle>
      <TrailStats row={row} live={stats.live} liftName={stats.liftName} gating={stats.gating} night={stats.night} closedSeason={stats.closedSeason} />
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

/** The picked run's rows: a trail's or a 1.0.x run area's. `editing` = this trail's Edit opened the trail tool. */
export function RunPropRows({ row, editing, draw, parkWhy = null, live, liftName, gating, night, closedSeason = false, joins }: {
  row: RunRow; editing: boolean; draw: DrawRun; parkWhy?: ParkWhy; live: RunLive | undefined; liftName: string | undefined; gating: boolean; night: number; closedSeason?: boolean;
  joins: JoinNames;
}): JSX.Element {
  const stats = { live, liftName, gating, night, closedSeason };
  return row.trailKind > 0
    ? <TrailPropRows row={row} editing={editing} draw={draw} parkWhy={parkWhy} stats={stats} joins={joins} />
    : <AreaPropRows row={row} stats={stats} />;
}
