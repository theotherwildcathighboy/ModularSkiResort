/*
 * src/hub/RunPropControls.tsx - the card of the picked trail or 1.0.x run area under its row, in the dock's words (the
 * trail tool's draw rows and the park palette are in BuildDock.tsx).
 * The values are C#'s (RunRow fields; spacing 0 = off, -1 = it carries none): a click sends one trigger and C# answers by pushing the row.
 * No hub path paints a 1.0-style run area, so a picked run area has no Reshape.
 * Panel file: no subscription of its own. RunsView passes the row and whether this trail's Edit opened the tool (reshapeRun$).
 * Engine notes: EngineNotes/RunPropControls.tsx.md
 */
import type { ReactNode } from "react";
import { Unit } from "cs2/l10n";
import { PARK_PICKS, PARK_WAIT, RUN_KIND, RUN_PAID, RUN_PROP_SPACING_OFF, TRAIL_GROUND, TRAIL_KIND, hubTriggers } from "../bindings";
import type { DrawRun, JoinRefused, RunLive, RunRow } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry, Translate } from "../l10n";
import { CardButtons } from "./CardRow";
import { RUN_PROP_SPACING_STOPS } from "./hubRules";
import { HUB_FMT, HUB_LOC, JOIN_WHY, TRAIL_JOIN_WHY } from "./hubText";
import { Act, Caption, LocText, TipLines, ToggleAct, depthValue, numArg, useUnits } from "./parts";
import type { TipLine } from "./parts";
import { Slider } from "./Slider";
import { Fold } from "./fit";
import { reshapeRun$ } from "./hubState";
import { LitTrailTip } from "./RunList";
import { Problem } from "./cardParts";
import { TrailCard } from "./TrailCard";
import type { TrailCardProps } from "./TrailCard";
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
      : [t(HUB_LOC.runPropsSpacingTip), <LitTrailTip key="lit" />, t(HUB_LOC.runPropsLightsOff)];
  const fee = catTrack ? null : paid ? t(HUB_LOC.runPropsFeePaid) : t(HUB_LOC.runPropsFeeFirst);
  return <TipLines lines={[...lines, fee]} />;
}

/** The terrain park features' tooltips, by PARK_PICKS name (the build dock's palette, BuildDock.tsx). */
export const PARK_FEATURE_TEXT: Readonly<Record<(typeof PARK_PICKS)[number], LocEntry>> = {
  KICKER_S: HUB_LOC.parkFeatureKickerS, KICKER_M: HUB_LOC.parkFeatureKickerM, KICKER_L: HUB_LOC.parkFeatureKickerL, RAIL: HUB_LOC.parkFeatureRail,
  RAIL_KINK: HUB_LOC.parkFeatureRailKink, BOX: HUB_LOC.parkFeatureBox, BOX_WIDE: HUB_LOC.parkFeatureBoxWide, PIPE: HUB_LOC.parkFeaturePipe,
};

/* What keeps the terrain park back, on the open part of the trail's card: why a built feature waits (RunRow.parkWait: 1 snow guns off, 2 snow, with the
 * snow under it and the depth it stands at), and why the park adds nothing to the Attraction (the trail is closed, or no lift serves it). */
function ParkProblems({ row, why }: { row: RunRow; why: ParkWhy }): JSX.Element | null {
  const t = useT();
  const imperial = useUnits().depthImperial;   // the snow depth in cm or inches (Options > Weather)
  const depthArg = (cm: number) => imperial
    ? <LocText entry={HUB_FMT.snowDepthIn} args={{ DEPTH: numArg(depthValue(cm, true), Unit.Integer) }} />
    : <LocText entry={HUB_FMT.snowDepth} args={{ DEPTH: numArg(cm, Unit.Integer) }} />;
  if (!row.park) return null;
  const waits = row.parkFeatures > 0 && row.parkStanding < row.parkFeatures;
  return (
    <>
      {waits && row.parkWait === PARK_WAIT.Guns && <Problem>{t(HUB_LOC.parkWaitGuns)}</Problem>}
      {waits && row.parkWait === PARK_WAIT.Snow && (
        <Problem>
          {row.parkWaitNowCm >= 0 ? <LocText entry={HUB_FMT.parkWaitSnow} args={{ NOW: depthArg(row.parkWaitNowCm), NEED: depthArg(row.parkWaitNeedCm) }} />
            : <LocText entry={HUB_FMT.parkWaitSnowNew} args={{ NEED: depthArg(row.parkWaitNeedCm) }} />}
        </Problem>
      )}
      {why && <Problem>{t(HUB_LOC[why])}</Problem>}
    </>
  );
}

/* A groomed trail's terrain park rows: On / Off, then (on) the built and standing features with the month's upkeep, and Edit (the trail tool's
 * park mode on this trail), Auto line and Remove all (refunded). While Edit is on, the build dock shows the palette. */
function ParkRows({ row, editing }: { row: RunRow; editing: boolean }): JSX.Element {
  const t = useT();
  const n = row.parkFeatures;
  return (
    <>
      <div className={styles.quickRow}>
        <ToggleAct label={t(HUB_LOC.trailPark)} tip={t(HUB_LOC.trailParkTip)} on={row.park} onSelect={() => hubTriggers.setTrailPark(row.entity, !row.park)} />
      </div>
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
          <div className={styles.quickRow}>
            <Caption text={t(HUB_LOC.trailParkFeatures)} />
            <Act label={t(HUB_LOC.trailEdit)} tip={t(HUB_LOC.trailParkEditTip)} on={editing}
              onSelect={() => {
                reshapeRun$.update(row.entity);   // the closing tool clears it (BuildStrip)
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

/** What the picked trail's card reads beside the row (RunsView passes it). */
type StatsProps = Omit<TrailCardProps, "row" | "more">;

/** The names of the trails the picked trail's loose top / bottom stops short of (RunRow.joinTop / joinBottom), null = none. */
export interface JoinNames { top: string | null; bottom: string | null; refused: JoinRefused | null }

/* Why Connect left the picked trail's or cat track's end as it was, or why the trail was not graded. */
function JoinRefusedNote({ r, catTrack }: { r: JoinRefused; catTrack: boolean }): JSX.Element {
  const t = useT();
  const why = (catTrack || r.ground ? undefined : TRAIL_JOIN_WHY[r.why]) ?? JOIN_WHY[r.why];
  const title = r.ground ? HUB_LOC.trailGroundRefused : catTrack ? (r.partly ? HUB_LOC.joinPartly : HUB_LOC.joinRefused) : r.partly ? HUB_LOC.trailJoinPartly : HUB_LOC.trailJoinRefused;
  return (
    <Problem>
      <div>{t(title)}</div>
      <div>{why ? t(why) : <LocText entry={HUB_FMT.joinWhyTooSteep} args={{ SHORT: numArg(r.shortM, Unit.Length) }} />}</div>
    </Problem>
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

/* The card of a trail. */
function TrailPropRows({ row, editing, draw, parkWhy, stats, joins }: { row: RunRow; editing: boolean; draw: DrawRun; parkWhy: ParkWhy; stats: StatsProps; joins: JoinNames }): JSX.Element {
  const t = useT();
  const kind = row.trailKind;
  const bowl = kind === TRAIL_KIND.Bowl;
  const catTrack = kind === TRAIL_KIND.CatTrack;
  const back = <LocText entry={HUB_FMT.trailRefund} args={{ MONEY: numArg(row.refund, Unit.Money) }} />;
  return (
    <>
      {joins.refused && (joins.refused.ground || joins.top !== null || joins.bottom !== null) && <JoinRefusedNote r={joins.refused} catTrack={catTrack} />}
      {/* Groomed / Snowmaking / Night lights are the row's toggles (RunList rowToggles) */}
      <TrailCard row={row} {...stats} more={kind === TRAIL_KIND.Groomed && <ParkProblems row={row} why={parkWhy} />} />
      <Fold view="trailCard" id="settings" label={t(HUB_LOC.settings)} value={row.closed ? t(HUB_LOC.trailClosed) : catTrack ? t(HUB_LOC.dockRoad) : row.park ? t(HUB_LOC.trailPark) : ""}>
        {!bowl && <GroundRow row={row} />}
        <div className={styles.quickRow}>
          <ToggleAct label={t(HUB_LOC.trailSigns)} tip={bowl ? t(HUB_LOC.trailSignsBowl) : t(HUB_LOC.trailSignsTip)} on={!bowl && !row.signsOff} disabled={bowl}
            onSelect={() => hubTriggers.setTrailSigns(row.entity, row.signsOff)} />
        </div>
        {kind === TRAIL_KIND.Groomed && <ParkRows row={row} editing={editing && draw.park} />}
      </Fold>
      <CardButtons
        close={{ label: t(HUB_LOC.trailClose), tip: t(HUB_LOC.trailClosedTip), on: !!row.closed, onSelect: () => hubTriggers.setTrailClosed(row.entity, !row.closed) }}
        edit={{
          on: editing && !draw.park,
          onSelect: () => {
            reshapeRun$.update(row.entity);   // the closing tool clears it: cleared here, the panel would be the small card until then
            hubTriggers.editTrail(row.entity);
          },
        }}
        del={{ label: t(catTrack ? HUB_LOC.runDelete : HUB_LOC.trailDelete), lines: [back, catTrack && t(HUB_LOC.trailDeleteGround), t(HUB_LOC.trailDeleteUndo)], onDelete: () => hubTriggers.deleteTrail(row.entity) }}>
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
      </CardButtons>
    </>
  );
}

/* A picked 1.0.x run area's rows: its stats and the spacing sliders (Groomed is the row's toggle). An old cat track has its Delete, any other
 * run says what deletes it. `convert`: the old runs wait for the conversion, and the button opens its card. No Reshape. */
function AreaPropRows({ row, stats, convert }: { row: RunRow; stats: StatsProps; convert: boolean }): JSX.Element {
  const t = useT();
  const guns = row.gunSpacingM;
  const lights = row.lightSpacingM;
  const catTrack = row.kind === RUN_KIND.CatTrack;
  return (
    <>
      <TrailCard row={row} {...stats} />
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
      {!catTrack && <div className={styles.noteArea}><div className={styles.note1}>{t(HUB_LOC.runOldDelete)}</div></div>}
      {(convert || catTrack) && (
        <CardButtons del={catTrack ? { label: t(HUB_LOC.runDelete), lines: [t(HUB_LOC.runDeleteTip)], onDelete: () => hubTriggers.deleteCatTrack(row.entity) } : undefined}>
          {convert && <Act label={t(HUB_LOC.convertLineOffer)} onSelect={() => hubTriggers.convertCard(true)} />}
        </CardButtons>
      )}
    </>
  );
}

/** The picked run's rows: a trail's or a 1.0.x run area's. `editing` = this trail's Edit opened the trail tool. */
export function RunPropRows({ row, editing, draw, parkWhy = null, live, liftName, gating, night, closedSeason = false, joins, gain, convert }: {
  row: RunRow; editing: boolean; draw: DrawRun; parkWhy?: ParkWhy; live: RunLive | undefined; liftName: string | undefined; gating: boolean; night: number; closedSeason?: boolean;
  joins: JoinNames; gain: TrailCardProps["gain"]; convert: boolean;
}): JSX.Element {
  const stats = { live, liftName, gating, night, closedSeason, gain };
  return row.trailKind > 0
    ? <TrailPropRows row={row} editing={editing} draw={draw} parkWhy={parkWhy} stats={stats} joins={joins} />
    : <AreaPropRows row={row} stats={stats} convert={convert} />;
}
